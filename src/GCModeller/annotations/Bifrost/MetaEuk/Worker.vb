' ============================================================================
' MetaEuk - Eukaryotic Gene Prediction Tool (VB.NET Implementation)
' Based on MetaEuk algorithm: homology-based exon chain optimization
'
' Algorithm Pipeline:
'   1. Six-frame translation of contigs -> candidate coding fragments
'   2. k-mer seeded homology search (banded Smith-Waterman) against reference proteins
'   3. Group by (Target, Contig, Strand) -> TCS groups
'   4. Dynamic programming: optimal exon set per TCS
'   5. Redundancy removal: cluster predictions sharing exons, pick representative
'   6. Same-strand conflict resolution: keep best E-value
'   7. Output: Protein FASTA, GFF3, TSV summary and NCBI GenBank (chromosome mode)
' ============================================================================

Imports System.IO
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.SequenceModel.FASTA

Public Module MetaEukWorker

    Public Function Predict(contigsFile As String, referenceFile As String, config As MetaEukConfig) As IEnumerable(Of GenePrediction)
        If String.IsNullOrEmpty(contigsFile) OrElse String.IsNullOrEmpty(referenceFile) Then
            Throw New InvalidDataException("[ERROR] Both --contigs and --reference are required.")
        End If

        Console.WriteLine("[STEP 1] Reading input files...")

        Dim contigs = FastaFile.Read(contigsFile)
        Dim references = FastaFile.Read(referenceFile)

        Return Predict(contigs, references, config)
    End Function

    Public Function Predict(contigs As FastaFile, references As FastaFile, config As MetaEukConfig) As IEnumerable(Of GenePrediction)
        If config Is Nothing Then config = New MetaEukConfig

        Console.WriteLine($"  Contigs: {contigs.Count} sequences, total {contigs.Sum(Function(c) c.SequenceData.Length):N0} bp")
        Console.WriteLine($"  References: {references.Count} protein sequences")

        If contigs.Count = 0 Then
            Throw New InvalidDataException("[ERROR] No contigs found. Check input file.")
        End If
        If references.Count = 0 Then
            Throw New InvalidDataException("[ERROR] No reference proteins found. Check reference file.")
        End If

        Return config.Predict(contigs, references)
    End Function

    <Extension>
    Public Function Predict(config As MetaEukConfig, contigs As IEnumerable(Of FastaSeq), references As IEnumerable(Of FastaSeq)) As IEnumerable(Of GenePrediction)
        If config Is Nothing Then config = New MetaEukConfig

        Dim contigList = contigs.ToList()
        Dim referenceList = references.ToList()

        ' ----------------------------------------------------------
        ' STEP 2: Six-frame translation & candidate fragment generation
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 2] Six-frame translation and candidate fragment generation...")

        Dim allFragments As New List(Of CandidateFragment)
        For Each contig In contigList
            Dim frags = SixFrameTranslator.GenerateFragments(contig, config)
            allFragments.AddRange(frags)
            If config.Verbose Then
                Console.WriteLine($"  {contig.locus_tag}: {frags.Count} candidate fragments")
            End If
        Next
        Console.WriteLine($"  Total candidate fragments: {allFragments.Count}")

        ' ----------------------------------------------------------
        ' STEP 3: Homology search (k-mer seeded + banded Smith-Waterman)
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 3] Homology search against reference proteins...")
        Dim hits = HomologySearchEngine.SearchAll(allFragments, referenceList, config)
        Console.WriteLine($"  Significant hits: {hits.Count}")

        If hits.Count = 0 Then
            Console.WriteLine("[WARN] No significant homology hits found. Try relaxing E-value threshold.")
            Return New List(Of GenePrediction)
        End If

        Dim totalDBAA As Long = 0
        For Each r In referenceList
            totalDBAA += r.SequenceData.Length
        Next

        ' ----------------------------------------------------------
        ' STEP 4: TCS grouping (Target-Contig-Strand)
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 4] Grouping hits by Target-Contig-Strand...")
        Dim tcsGroups = TCSGrouper.GroupHits(hits, config)
        Console.WriteLine($"  TCS groups: {tcsGroups.Count}")

        ' ----------------------------------------------------------
        ' STEP 5: Dynamic programming - optimal exon chain
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 5] Dynamic programming: optimal exon chain selection...")
        ExonChainOptimizer.OptimizeAll(tcsGroups, config, totalDBAA)

        ' ----------------------------------------------------------
        ' STEP 6: Redundancy removal
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 6] Redundancy removal...")
        Dim predictions = RedundancyReducer.Reduce(tcsGroups, config)

        ' ----------------------------------------------------------
        ' STEP 7: Same-strand conflict resolution
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 7] Same-strand conflict resolution...")
        predictions = ConflictResolver.Resolve(predictions, config)

        ' assign stable gene ids
        Dim geneNo = 0
        For Each pred In predictions.OrderBy(Function(p) p.ContigID).ThenBy(Function(p) p.DnaStart).ThenBy(Function(p) p.Strand)
            geneNo += 1
            pred.GeneID = $"gene_{geneNo:D6}"
        Next

        ' ----------------------------------------------------------
        ' STEP 8: Reconstruct protein sequences & attach contig context
        ' ----------------------------------------------------------
        Console.WriteLine("[STEP 8] Reconstructing protein sequences...")
        ProteinReconstructor.ReconstructAll(predictions, contigList, config)

        Console.WriteLine($"[INFO] Prediction finished: {predictions.Count} genes from {tcsGroups.Count} TCS groups")
        Return predictions
    End Function

    <Extension>
    Public Sub ExportResult(predictions As IReadOnlyCollection(Of GenePrediction), outdir As String,
                            Optional outputPrefix As String = "metaeuk_out",
                            Optional exportGenBank As Boolean = True,
                            Optional organism As String = Nothing)

        If predictions Is Nothing Then predictions = New List(Of GenePrediction)
        If String.IsNullOrEmpty(outdir) Then outdir = "."
        Call Directory.CreateDirectory(outdir)

        Dim prefix = Path.Combine(outdir, If(String.IsNullOrEmpty(outputPrefix), "metaeuk_out", outputPrefix))

        Console.WriteLine("[STEP 9] Writing output files...")
        OutputWriter.WriteProteinFasta(predictions, $"{prefix}.faa")
        OutputWriter.WriteGFF3(predictions, $"{prefix}.gff3")
        OutputWriter.WriteTSV(predictions, $"{prefix}.tsv")

        Dim gbkPath As String = Nothing
        If exportGenBank AndAlso predictions.Any(Function(p) Not String.IsNullOrEmpty(p.ContigSequence)) Then
            gbkPath = $"{prefix}.gbk"
            If Not OutputWriter.WriteGenBank(predictions, gbkPath, organism:=organism) Then
                gbkPath = Nothing
            End If
        End If

        Console.WriteLine()
        Console.WriteLine("============================================================")
        Console.WriteLine("  PREDICTION SUMMARY")
        Console.WriteLine("============================================================")
        Console.WriteLine($"  Total gene predictions:  {predictions.Count}")
        Console.WriteLine($"  Total exons:             {predictions.Sum(Function(p) p.ExonCount)}")
        Console.WriteLine($"  Avg exons per gene:      {If(predictions.Count > 0, predictions.Average(Function(p) p.ExonCount).ToString("F1"), "N/A")}")
        Console.WriteLine($"  Avg protein length:      {If(predictions.Count > 0, predictions.Average(Function(p) If(p.ProteinSequence?.Length, 0)).ToString("F0"), "N/A")} AA")

        Console.WriteLine()
        Console.WriteLine($"  Output files:")
        Console.WriteLine($"    Protein FASTA:  {prefix}.faa")
        Console.WriteLine($"    Gene models:    {prefix}.gff3")
        Console.WriteLine($"    Summary table:  {prefix}.tsv")
        If gbkPath IsNot Nothing Then
            Console.WriteLine($"    GenBank:        {gbkPath}")
        End If
        Console.WriteLine("============================================================")
    End Sub

End Module
