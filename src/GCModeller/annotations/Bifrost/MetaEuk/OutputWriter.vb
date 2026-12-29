' ========================================================================
' MODULE 11: OUTPUT WRITERS (FASTA / GFF3 / TSV / NCBI GenBank)
' ========================================================================

Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES
Imports SMRUCC.genomics.ComponentModel.Loci
Imports gbFile = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.File
Imports gbFeature = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.Feature
Imports featureLocation = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.Location
Imports featureKey = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.FeatureQualifiers
Imports regionSegment = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.RegionSegment

Public Class OutputWriter

    ''' <summary>Write protein sequences in FASTA format</summary>
    Public Shared Sub WriteProteinFasta(predictions As IEnumerable(Of GenePrediction), filePath As String)
        Using writer As New StreamWriter(filePath)
            For Each pred In predictions
                If String.IsNullOrEmpty(pred.ProteinSequence) Then Continue For
                writer.WriteLine($">{pred.GeneID} target={pred.TargetID} contig={pred.ContigID} strand={CStr(pred.Strand)} score={pred.TotalScore:F2} evalue={pred.BestEvalue:E2} exons={pred.ExonCount}")
                Dim seq = pred.ProteinSequence
                Dim pos As Integer = 0
                While pos < seq.Length
                    Dim len = Math.Min(80, seq.Length - pos)
                    writer.WriteLine(seq.Substring(pos, len))
                    pos += len
                End While
            Next
        End Using
        Console.WriteLine($"[INFO] Wrote protein FASTA: {filePath}")
    End Sub

    ''' <summary>Write gene models in GFF3 format</summary>
    Public Shared Sub WriteGFF3(predictions As IEnumerable(Of GenePrediction), filePath As String)
        Using writer As New StreamWriter(filePath)
            writer.WriteLine("##gff-version 3")
            writer.WriteLine("##feature-ontology https://github.com/The-Sequence-Ontology/SO-Ontologies/blob/v3.1/Features.md")
            writer.WriteLine("##source metaeuk-vb")

            For Each pred In predictions
                Dim strandChar = If(pred.Strand = Strands.Forward, "+"c, "-"c)

                writer.WriteLine($"{pred.ContigID}{vbTab}metaeuk-vb{vbTab}gene{vbTab}{pred.DnaStart}{vbTab}{pred.DnaEnd}{vbTab}{pred.TotalScore:F2}{vbTab}{strandChar}{vbTab}.{vbTab}ID={pred.GeneID};target={pred.TargetID};evalue={pred.BestEvalue:E2}")

                Dim mrnaID = $"{pred.GeneID}.mRNA"
                writer.WriteLine($"{pred.ContigID}{vbTab}metaeuk-vb{vbTab}mRNA{vbTab}{pred.DnaStart}{vbTab}{pred.DnaEnd}{vbTab}{pred.TotalScore:F2}{vbTab}{strandChar}{vbTab}.{vbTab}ID={mrnaID};Parent={pred.GeneID}")

                For exonIdx = 0 To pred.Exons.Count - 1
                    Dim exon = pred.Exons(exonIdx)
                    Dim exonID = $"{pred.GeneID}.exon{exonIdx + 1}"
                    writer.WriteLine($"{pred.ContigID}{vbTab}metaeuk-vb{vbTab}exon{vbTab}{exon.DnaStart}{vbTab}{exon.DnaEnd}{vbTab}{exon.Score:F2}{vbTab}{strandChar}{vbTab}.{vbTab}ID={exonID};Parent={mrnaID};target_align={exon.TargetStart + 1}-{exon.TargetEnd + 1}")
                Next

                For exonIdx = 0 To pred.Exons.Count - 1
                    Dim exon = pred.Exons(exonIdx)
                    Dim cdsStart = If(exon.CdsStart > 0, exon.CdsStart, exon.DnaStart)
                    Dim cdsEnd = If(exon.CdsEnd > 0, exon.CdsEnd, exon.DnaEnd)
                    Dim cdsID = $"{pred.GeneID}.cds{exonIdx + 1}"
                    writer.WriteLine($"{pred.ContigID}{vbTab}metaeuk-vb{vbTab}CDS{vbTab}{cdsStart}{vbTab}{cdsEnd}{vbTab}{exon.Score:F2}{vbTab}{strandChar}{vbTab}0{vbTab}ID={cdsID};Parent={mrnaID}")
                Next
            Next
        End Using
        Console.WriteLine($"[INFO] Wrote GFF3: {filePath}")
    End Sub

    ''' <summary>Write summary in TSV format</summary>
    Public Shared Sub WriteTSV(predictions As IEnumerable(Of GenePrediction), filePath As String)
        Using writer As New StreamWriter(filePath)
            writer.WriteLine("gene_id" & vbTab & "contig" & vbTab & "strand" & vbTab &
                             "start" & vbTab & "end" & vbTab & "length_bp" & vbTab &
                             "exon_count" & vbTab & "target_id" & vbTab &
                             "total_score" & vbTab & "best_evalue" & vbTab &
                             "protein_length")

            For Each pred In predictions
                Dim protLen = If(pred.ProteinSequence IsNot Nothing, pred.ProteinSequence.Length, 0)
                writer.WriteLine($"{pred.GeneID}{vbTab}{pred.ContigID}{vbTab}{CStr(pred.Strand)}{vbTab}" &
                                 $"{pred.DnaStart}{vbTab}{pred.DnaEnd}{vbTab}{pred.DnaEnd - pred.DnaStart + 1}{vbTab}" &
                                 $"{pred.ExonCount}{vbTab}{pred.TargetID}{vbTab}" &
                                 $"{pred.TotalScore:F2}{vbTab}{pred.BestEvalue:E2}{vbTab}{protLen}")
            Next
        End Using
        Console.WriteLine($"[INFO] Wrote TSV summary: {filePath}")
    End Sub

    ''' <summary>
    ''' Convert the MetaEuk gene predictions into NCBI GenBank records, one record per
    ''' chromosome/contig. This is the workflow used in non-metagenomic mode where the
    ''' input consists of complete chromosomes instead of short MAG contigs.
    ''' </summary>
    ''' <param name="predictions">prediction results carrying the contig sequence context</param>
    ''' <param name="organism">organism name written into the GenBank record (default: contig accession)</param>
    Public Shared Function AsGenBank(predictions As IEnumerable(Of GenePrediction), Optional organism As String = Nothing) As IEnumerable(Of gbFile)
        Dim records As New List(Of gbFile)()
        Dim groups As New List(Of KeyValuePair(Of String, List(Of GenePrediction)))()
        Dim groupIndex As New Dictionary(Of String, Integer)()

        For Each pred In predictions.SafeQuery
            If pred Is Nothing Then Continue For
            If String.IsNullOrEmpty(pred.ContigSequence) Then Continue For

            Dim idx As Integer
            If Not groupIndex.TryGetValue(pred.ContigID, idx) Then
                idx = groups.Count
                groupIndex.Add(pred.ContigID, idx)
                groups.Add(New KeyValuePair(Of String, List(Of GenePrediction))(pred.ContigID, New List(Of GenePrediction)))
            End If
            groups(idx).Value.Add(pred)
        Next

        For Each contigGroup In groups
            Dim contigID = contigGroup.Key
            Dim preds = contigGroup.Value
            If preds.Count = 0 Then Continue For

            Dim seq = preds(0).ContigSequence
            If String.IsNullOrEmpty(seq) Then Continue For
            Dim seqLength = seq.Length
            Dim acc = sanitizeAccession(contigID)
            Dim gb = buildGenBankRecord(acc, If(String.IsNullOrEmpty(organism), acc, organism), seq, preds)
            records.Add(gb)
        Next

        Return records
    End Function

    Private Shared Function sanitizeAccession(id As String) As String
        If String.IsNullOrWhiteSpace(id) Then Return "unknown"
        Dim chars = id.Trim().Select(Function(c) If(Char.IsWhiteSpace(c) OrElse c = "|"c OrElse c = "/"c OrElse c = "\"c, "_"c, c)).ToArray()
        Return New String(chars)
    End Function

    Private Shared Function buildGenBankRecord(acc As String, organism As String, seq As String, preds As List(Of GenePrediction)) As gbFile
        Dim seqLength = seq.Length
        Dim gb As New gbFile With {
            .Locus = New LOCUS With {
                .AccessionID = acc,
                .Length = seqLength,
                .Type = "DNA",
                .Molecular = "linear",
                .Division = "UNK",
                .UpdateTime = DateTime.Now.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
            },
            .Definition = New DEFINITION With {
                .Value = $"{acc} genome assembly gene prediction by MetaEuk"
            },
            .Accession = New ACCESSION With {
                .AccessionId = acc,
                .Alternative = acc
            },
            .Version = New VERSION With {
                .AccessionID = acc,
                .Ver = "1"
            },
            .Keywords = New KEYWORDS With {
                .KeyWordList = New List(Of String) From {"MetaEuk", "gene prediction"}
            },
            .Source = New SOURCE With {
                .SpeciesName = organism,
                .OrganismHierarchy = New ORGANISM With {
                    .SpeciesName = organism,
                    .Lineage = {"Unclassified"}
                }
            },
            .Features = New FEATURES,
            .Origin = New ORIGIN With {
                .SequenceData = seq
            }
        }

        ' source feature
        Dim source As New gbFeature With {
            .KeyName = "source",
            .Location = New featureLocation With {
                .Complement = False,
                .Locations = {New regionSegment With {.Left = 1, .Right = Math.Max(1, seqLength)}}
            }
        }
        Call source.SetValue(featureKey.mol_type, "genomic DNA")
        Call source.SetValue(featureKey.organism, organism)
        Call gb.Features.SetSourceFeature(source)

        Dim geneIndex As Integer = 0
        For Each pred In preds.OrderBy(Function(p) p.DnaStart)
            If pred.Exons.Count = 0 Then Continue For
            geneIndex += 1
            Dim isMinus = pred.Strand = Strands.Reverse
            Dim lowCoord = pred.DnaStart
            Dim highCoord = pred.DnaEnd
            Dim locusTag = $"{acc}_gene_{geneIndex:D4}"
            Dim geneName = If(String.IsNullOrEmpty(pred.GeneID), locusTag, pred.GeneID)
            Dim noteText = $"MetaEuk target={pred.TargetID}; score={pred.TotalScore:F2}; evalue={pred.BestEvalue:E2}; exons={pred.ExonCount}"

            ' gene feature
            Dim geneLoc As New featureLocation With {
                .Complement = isMinus,
                .Locations = {New regionSegment With {.Left = lowCoord, .Right = highCoord}}
            }
            Dim geneFeature As New gbFeature With {
                .KeyName = "gene",
                .Location = geneLoc
            }
            Call geneFeature.SetValue(featureKey.gene, geneName)
            Call geneFeature.SetValue(featureKey.locus_tag, locusTag)
            Call geneFeature.SetValue(featureKey.note, $"target={pred.TargetID}")
            Call gb.Features.Add(geneFeature)

            ' mRNA feature
            Dim exonSegments = pred.Exons.OrderBy(Function(e) e.DnaStart).Select(
                Function(e) New regionSegment With {.Left = e.DnaStart, .Right = e.DnaEnd}).ToArray()
            Dim mrnaLoc As New featureLocation With {
                .Complement = isMinus,
                .Locations = exonSegments
            }
            Dim mrna As New gbFeature With {
                .KeyName = "mRNA",
                .Location = mrnaLoc
            }
            Call mrna.SetValue(featureKey.gene, geneName)
            Call mrna.SetValue(featureKey.locus_tag, locusTag)
            Call mrna.SetValue("transcript_id", locusTag & ".t1")
            Call mrna.SetValue(featureKey.product, "hypothetical protein")
            Call mrna.SetValue(featureKey.note, $"homology to {pred.TargetID}")
            Call gb.Features.Add(mrna)

            ' exon features (numbered in 5'->3' transcription order)
            Dim exonNumber As Integer = 0
            Dim orderedExons As IEnumerable(Of CandidateExon)
            If isMinus Then
                orderedExons = pred.Exons.OrderByDescending(Function(e) e.DnaEnd)
            Else
                orderedExons = pred.Exons.OrderBy(Function(e) e.DnaStart)
            End If
            For Each exon In orderedExons
                exonNumber += 1
                Dim exonFeature As New gbFeature With {
                    .KeyName = "exon",
                    .Location = New featureLocation With {
                        .Complement = isMinus,
                        .Locations = {New regionSegment With {.Left = exon.DnaStart, .Right = exon.DnaEnd}}
                    }
                }
                Call exonFeature.SetValue(featureKey.gene, geneName)
                Call exonFeature.SetValue(featureKey.locus_tag, locusTag)
                Call exonFeature.SetValue(featureKey.number, exonNumber.ToString())
                Call gb.Features.Add(exonFeature)
            Next

            ' CDS feature (trimmed exon coordinates)
            Dim cdsSegments = pred.Exons.OrderBy(Function(e) e.DnaStart).Select(
                Function(e)
                    Dim s = If(e.CdsStart > 0, e.CdsStart, e.DnaStart)
                    Dim t = If(e.CdsEnd > 0, e.CdsEnd, e.DnaEnd)
                    Return New regionSegment With {.Left = Math.Min(s, t), .Right = Math.Max(s, t)}
                End Function).Where(Function(seg) seg.Right >= seg.Left).ToArray()

            If cdsSegments.Length > 0 Then
                Dim cdsLoc As New featureLocation With {
                    .Complement = isMinus,
                    .Locations = cdsSegments
                }
                Dim cds As New gbFeature With {
                    .KeyName = "CDS",
                    .Location = cdsLoc
                }
                Call cds.SetValue(featureKey.gene, geneName)
                Call cds.SetValue(featureKey.locus_tag, locusTag)
                Call cds.SetValue(featureKey.product, "hypothetical protein")
                Call cds.SetValue(featureKey.protein_id, locusTag)
                Call cds.SetValue(featureKey.codon_start, "1")
                Call cds.SetValue(featureKey.transl_table, "1")
                Call cds.SetValue(featureKey.inference, "ab initio prediction:MetaEuk")
                Call cds.SetValue(featureKey.note, noteText)

                Dim protein = If(pred.ProteinSequence, "").TrimEnd("*"c)
                If protein.Length > 0 Then
                    Call cds.SetValue(featureKey.translation, protein)
                End If
                Call gb.Features.Add(cds)
            End If
        Next

        Return gb
    End Function

    ''' <summary>
    ''' Workflow function: export MetaEuk prediction results as a complete NCBI GenBank file
    ''' in non-metagenomic (chromosome-level) mode.
    ''' </summary>
    ''' <param name="predictions">gene predictions with contig sequence context</param>
    ''' <param name="filePath">output GenBank file path</param>
    ''' <param name="organism">organism name for the GenBank record</param>
    Public Shared Function WriteGenBank(predictions As IEnumerable(Of GenePrediction), filePath As String, Optional organism As String = Nothing) As Boolean
        Dim records = AsGenBank(predictions, organism).ToList()
        If records.Count = 0 Then
            Console.WriteLine("[WARN] No contig sequence context available, skipped GenBank export.")
            Return False
        End If

        Dim ok = GbkWriter.WriteGenbank(records, filePath)
        If ok Then
            Console.WriteLine($"[INFO] Wrote NCBI GenBank: {filePath} ({records.Count} records)")
        End If
        Return ok
    End Function

End Class
