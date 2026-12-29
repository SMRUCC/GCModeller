Imports System.Globalization
Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.Assembly.NCBI.GenBank
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports gbFeature = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.Feature
Imports featureLocation = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.Location
Imports regionSegment = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.RegionSegment
Imports featureKey = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.FeatureQualifiers

Public Module GenBankHelper

    ''' <summary>
    ''' 将 Prodigal 基因预测结果组装为 NCBI GenBank 记录对象（<see cref="GBFF.File"/>）。
    ''' </summary>
    ''' <param name="predictions">单条序列的基因预测结果。</param>
    ''' <param name="origin">原始序列数据（FASTA 序列对象等实现了 <see cref="ISequenceProvider"/> 的对象）。</param>
    ''' <param name="accession">输出记录的编号；缺省时使用预测结果中的 SeqId。</param>
    <Extension>
    Public Function AssembleGenBank(predictions As PredictionResult, origin As ISequenceProvider, Optional accession As String = Nothing) As GBFF.File
        If predictions Is Nothing Then
            Throw New ArgumentNullException(NameOf(predictions))
        End If

        Dim seq As String = If(origin IsNot Nothing, origin.GetSequenceData(), "")
        If seq Is Nothing Then seq = ""

        Dim rawId As String = If(String.IsNullOrWhiteSpace(accession), predictions.SeqId, accession)
        If String.IsNullOrWhiteSpace(rawId) Then rawId = "unknown"

        Dim acc As String = rawId.Trim.Replace(" "c, "_"c)
        Dim seqLength As Integer = If(seq.Length > 0, seq.Length, Math.Max(predictions.SeqLength, 1))

        Dim gb As New GBFF.File With {
            .Locus = New LOCUS With {
                .AccessionID = acc,
                .Length = seqLength,
                .Type = "DNA",
                .Molecular = "linear",
                .Division = "UNK",
                .UpdateTime = Now.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
            },
            .Definition = New DEFINITION With {
                .Value = $"{acc} putative gene prediction by Prodigal"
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
                .KeyWordList = New List(Of String) From {"Prodigal", "gene prediction"}
            },
            .Source = New SOURCE With {
                .SpeciesName = acc,
                .OrganismHierarchy = New ORGANISM With {
                    .SpeciesName = acc,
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
                .Locations = {
                    New regionSegment With {.Left = 1, .Right = Math.Max(1, seqLength)}
                }
            }
        }
        Call source.SetValue(featureKey.mol_type, "genomic DNA")
        Call source.SetValue(featureKey.organism, acc)
        Call gb.Features.SetSourceFeature(source)

        ' 按预测基因生成 gene / CDS feature
        If predictions.Genes IsNot Nothing Then
            For Each gene As PredictedGene In predictions.Genes
                If gene Is Nothing Then Continue For

                Dim left As Integer = Math.Min(gene.Start, gene.[End])
                Dim right As Integer = Math.Max(gene.Start, gene.[End])
                If right < left Then Continue For

                Dim isMinus As Boolean = gene.Strand = "-"c
                Dim partialKind As String = If(gene.PartialType, "")
                Dim partial5 As Boolean = partialKind.Contains("5'")
                Dim partial3 As Boolean = partialKind.Contains("3'")

                Dim seg As New regionSegment With {
                    .Left = left,
                    .Right = right,
                    .Complement = isMinus,
                    .LeftPartial = If(isMinus, partial3, partial5),
                    .RightPartial = If(isMinus, partial5, partial3)
                }
                Dim loc As New featureLocation With {
                    .Complement = isMinus,
                    .IsPartial = partial5 OrElse partial3,
                    .Locations = {seg}
                }

                Dim locusTag As String = $"{acc}_{gene.GeneIndex}"

                Dim geneFeature As New gbFeature With {
                    .KeyName = "gene",
                    .Location = loc
                }
                Call geneFeature.SetValue(featureKey.gene, locusTag)
                Call geneFeature.SetValue(featureKey.locus_tag, locusTag)
                If partial5 OrElse partial3 Then
                    Call geneFeature.SetValue(featureKey.note, $"partial={partialKind}")
                End If
                Call gb.Features.Add(geneFeature)

                Dim cds As New gbFeature With {
                    .KeyName = "CDS",
                    .Location = loc
                }
                Call cds.SetValue(featureKey.gene, locusTag)
                Call cds.SetValue(featureKey.locus_tag, locusTag)
                Call cds.SetValue(featureKey.product, "hypothetical protein")
                Call cds.SetValue(featureKey.protein_id, locusTag)
                Call cds.SetValue(featureKey.codon_start, "1")
                Call cds.SetValue(featureKey.transl_table, "11")
                Call cds.SetValue(featureKey.inference, "ab initio prediction:Prodigal")

                Dim protein As String = If(gene.AaSequence, "").TrimEnd("*"c)
                If protein.Length > 0 Then
                    Call cds.SetValue(featureKey.translation, protein)
                End If

                Dim note As String = $"Prodigal score={gene.TotalScore:F2}; coding={gene.CodingScore:F2}; start={gene.StartScore:F2}; rbs_motif={If(gene.RbsMotif, "None")}"
                If partial5 OrElse partial3 Then
                    note &= $"; partial={partialKind}"
                End If
                Call cds.SetValue(featureKey.note, note)

                Call gb.Features.Add(cds)
            Next
        End If

        Return gb
    End Function

End Module
