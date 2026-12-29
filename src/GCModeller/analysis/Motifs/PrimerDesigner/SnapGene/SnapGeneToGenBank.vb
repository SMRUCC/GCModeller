Imports System.Globalization
Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.Assembly.NCBI.GenBank
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES
Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace SnapGene

    ''' <summary>
    ''' 将 SnapGene <c>.dna</c> 对象模型转换为 NCBI GenBank (<c>GBFF.File</c>) 对象模型。
    ''' </summary>
    ''' <remarks>
    ''' 转换是纯对象级别的：<see cref="ToGenBank"/> 不执行任何文件 IO，
    ''' 调用方可以自行决定何时以及如何使用 <c>GbkWriter</c> 写出结果。
    ''' </remarks>
    Public Module SnapGeneToGenBank

        ''' <summary>
        ''' 将一个 SnapGene 文档转换为 GenBank 记录对象。
        ''' </summary>
        ''' <param name="snap">已经加载好的 SnapGene 文档</param>
        ''' <param name="accession">
        ''' 可选的记录名称。SnapGene 文件本身没有顶层名称字段，缺省时使用源文件的主文件名。
        ''' </param>
        ''' <returns>新的 GenBank 记录对象</returns>
        <Extension>
        Public Function ToGenBank(snap As SnapGeneFile, Optional accession As String = Nothing) As GBFF.File
            If snap Is Nothing Then
                Throw New ArgumentNullException(NameOf(snap))
            End If

            Dim name As String = SafeAccession(If(accession, System.IO.Path.GetFileNameWithoutExtension(snap.SourceFile)))
            Dim notes As SnapGeneNotes = snap.Notes
            Dim division As String = If(notes IsNot Nothing AndAlso
                                        String.Equals(notes.Type, "Synthetic", StringComparison.OrdinalIgnoreCase),
                                        "SYN", "UNC")

            Dim gb As New GBFF.File With {
                .Locus = New LOCUS With {
                    .AccessionID = name,
                    .Length = snap.SequenceLength,
                    .Type = "DNA",
                    .Molecular = If(snap.IsCircular, "circular", "linear"),
                    .Division = division,
                    .UpdateTime = DateTime.Now.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()
                },
                .Definition = New DEFINITION With {.Value = name},
                .Accession = New ACCESSION With {.AccessionId = name},
                .Version = New VERSION With {.AccessionID = name, .Ver = "1"},
                .Keywords = New KEYWORDS With {.KeyWordList = New List(Of String)},
                .Source = New SOURCE With {
                    .SpeciesName = "synthetic construct",
                    .OrganismHierarchy = New ORGANISM With {
                        .SpeciesName = "synthetic construct",
                        .Lineage = {"n/a"}
                    }
                },
                .Origin = New ORIGIN With {.SequenceData = snap.Sequence},
                .Features = New FEATURES
            }

            ' NCBI 规范要求 source feature 位于 FEATURES 段的第一条
            Dim source As New Feature With {
                .KeyName = "source",
                .Location = New Location With {
                    .Locations = {New RegionSegment With {.Left = 1, .Right = snap.SequenceLength}}
                }
            }

            Call source.SetValue(FeatureQualifiers.mol_type, "genomic DNA")
            Call gb.Features.Add(source)
            Call gb.Features.SetSourceFeature(source)

            For Each snapFeature As SnapGeneFeature In snap.Features
                Call gb.Features.Add(ConvertFeature(snapFeature, snap.SequenceLength))
            Next

            Return gb
        End Function

        <Extension>
        Public Function ExtractOrigin(snap As SnapGeneFile, Optional accession As String = Nothing) As FastaSeq
            Dim name As String = SafeAccession(If(accession, System.IO.Path.GetFileNameWithoutExtension(snap.SourceFile)))
            Return New FastaSeq(snap.Sequence, title:=name)
        End Function

        ''' <summary>
        ''' 文件级便捷流程：加载 SnapGene 文件、转换并写出为 GenBank 平文件。
        ''' </summary>
        ''' <param name="inputPath">输入的 <c>.dna</c> 文件路径</param>
        ''' <param name="outputPath">输出的 <c>.gb</c> 文件路径</param>
        ''' <param name="accession">可选的记录名称，缺省时使用输入文件的主文件名</param>
        ''' <returns>已经写出的 GenBank 记录对象</returns>
        Public Function ConvertFile(inputPath As String, outputPath As String, Optional accession As String = Nothing) As GBFF.File
            Dim snap As SnapGeneFile = SnapGeneFile.Load(inputPath)
            Dim gb As GBFF.File = snap.ToGenBank(accession)

            Call GbkWriter.WriteGenbank(gb, outputPath)

            Return gb
        End Function

        Private Function ConvertFeature(snapFeature As SnapGeneFeature, sequenceLength As Integer) As Feature
            Dim key As String = SafeKey(snapFeature.Type)
            Dim feature As New Feature With {
                .KeyName = key,
                .Location = ConvertLocation(snapFeature, sequenceLength)
            }

            For Each qualifier As SnapGeneQualifier In snapFeature.Qualifiers
                If String.IsNullOrWhiteSpace(qualifier.Name) Then
                    Continue For
                End If

                Dim value As String = qualifier.Text

                If String.IsNullOrEmpty(value) Then
                    value = qualifier.Value
                End If

                If String.IsNullOrEmpty(value) Then
                    ' 只有 RawXml、无法结构化的限定符在 GenBank 中没有对应表示
                    Continue For
                End If

                Call feature.SetValue(qualifier.Name.Trim, value)
            Next

            If Not String.IsNullOrWhiteSpace(snapFeature.Name) Then
                Dim nameQualifier As String = If(key = "gene" OrElse key = "CDS", "gene", "note")

                If String.IsNullOrEmpty(feature.Query(nameQualifier)) Then
                    Call feature.SetValue(nameQualifier, snapFeature.Name)
                End If
            End If

            Return feature
        End Function

        ''' <summary>
        ''' SnapGene 的 Segment 是 0 基左闭右开区间，GenBank 的 RegionSegment 是 1 基闭区间。
        ''' </summary>
        Private Function ConvertLocation(snapFeature As SnapGeneFeature, sequenceLength As Integer) As Location
            Dim location As New Location With {
                .Complement = (snapFeature.Directionality = 2)
            }
            Dim segments As New List(Of RegionSegment)
            Dim wrapped As RegionSegment = Nothing

            For Each segment As SnapGeneSegment In snapFeature.Segments
                Dim start As Integer = segment.Start
                Dim finish As Integer = segment.Finish

                If start < 0 OrElse finish < 0 Then
                    Continue For
                End If

                If finish < start Then
                    ' 环状序列上跨越原点的片段：拆成 start..末端 + 起点..finish 两段
                    If start + 1 <= sequenceLength Then
                        Call segments.Add(New RegionSegment With {.Left = start + 1, .Right = sequenceLength})
                    End If

                    If finish >= 1 Then
                        wrapped = New RegionSegment With {.Left = 1, .Right = finish}
                    End If
                Else
                    Call segments.Add(New RegionSegment With {.Left = start + 1, .Right = finish})
                End If
            Next

            If segments.Count > 0 Then
                location.Locations = segments.ToArray
            End If

            location.JoinLocation = wrapped

            Return location
        End Function

        Private Function SafeAccession(name As String) As String
            If String.IsNullOrWhiteSpace(name) Then
                Return "n/a"
            End If

            Dim text As New String(name.Trim.Select(
                Function(c As Char)
                    If Char.IsLetterOrDigit(c) OrElse c = "_"c OrElse c = "-"c OrElse c = "."c Then
                        Return c
                    Else
                        Return "_"c
                    End If
                End Function).ToArray)

            Return If(String.IsNullOrEmpty(text), "n/a", text)
        End Function

        Private Function SafeKey(key As String) As String
            If String.IsNullOrWhiteSpace(key) Then
                Return "misc_feature"
            End If

            Return key.Trim().Replace(" "c, "_"c)
        End Function

    End Module

End Namespace
