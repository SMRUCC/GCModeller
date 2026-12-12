#Region "Microsoft.VisualBasic::d4b17f8ab0f96d5662a0f6a4e5e2d5a4, analysis\Motifs\PrimerDesigner\test\Program.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 40
    '    Code Lines: 30 (75.00%)
    ' Comment Lines: 1 (2.50%)
    '    - Xml Docs: 0.00%
    ' 
    '   Blank Lines: 9 (22.50%)
    '     File Size: 1.31 KB


    ' Module Program
    ' 
    '     Sub: Main, searchTest, SlicerTest
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.PrimerDesigner.Restriction_enzyme
Imports SMRUCC.genomics.Analysis.PrimerDesigner.SnapGene
Imports SMRUCC.genomics.Analysis.SequenceTools.SequencePatterns.Motif
Imports SMRUCC.genomics.Assembly.NCBI.GenBank
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.NucleotideModels

Module Program

    Const test_demo As String = "\GCModeller\src\GCModeller\visualize\data\addgene-plasmid-100854-sequence-189713.gbk"

    ''' <summary>
    ''' SnapGene 结果文件所在的文件夹
    ''' </summary>
    Const snapgene_data As String = "Z:\202512_Yarrowia"

    Sub Main(args As String())
        Dim dataDir As String = If(args.Length > 0, args(0), snapgene_data)

        Call SnapGeneRoundTripTest(dataDir)
        Call SnapGeneToGenBankTest(dataDir)
    End Sub

    Sub searchTest()
        Dim list = WikiLoader.PullAll.ToArray
        Dim plasmid As FastaSeq = GBFF.File.Load(test_demo).Origin.ToFasta
        Dim nt_scan As New Scanner(plasmid)
        Dim result As New List(Of SimpleSegment)

        For Each enzyme As Enzyme In list
            Dim motif = enzyme.TranslateRegular()
            Dim sites = motif.Scan(nt_scan)

            Call result.AddRange(sites)
        Next

        Pause()
    End Sub

    Sub SlicerTest()
        Dim plasmid As FastaSeq = GBFF.File.Load(test_demo).Origin.ToFasta
        Dim list = WikiLoader.PullAll.Shuffles.Take(5).ToArray
        Dim simulation As New Slicer(plasmid, list)
        Dim result = simulation.GetSegments.ToArray

        Pause()
    End Sub

    ''' <summary>
    ''' SnapGene .dna 文件的读写往返测试：
    ''' 读取 -> 写出 -> 重新读取，并校验序列、拓扑、特征、注释信息的一致性。
    ''' </summary>
    ''' <param name="dataDir">包含 .dna 文件的文件夹</param>
    Sub SnapGeneRoundTripTest(dataDir As String)
        Call DebugAudit.Reset()

        Dim outputDir As String = System.IO.Path.Combine(AppContext.BaseDirectory, "snapgene_roundtrip")
        Call Directory.CreateDirectory(outputDir)

        If Not Directory.Exists(dataDir) Then
            Call Console.WriteLine($"test data folder does not exist: {dataDir}")
            Return
        End If

        Dim files As String() = Directory.GetFiles(dataDir, "*.dna")

        Call DebugAudit.Test(files.Length > 0, $"no .dna file was found in {dataDir}")
        Call Console.WriteLine($"SnapGene round-trip test: {files.Length} file(s) from {dataDir}")
        Call Console.WriteLine($"test output: {outputDir}")

        For Each path As String In files
            Call RoundTripFile(path, outputDir)
        Next

        Call CreateNewDocumentTest(outputDir)
        Call ModifyFeatureTest(files(0), outputDir)
        Call ModifySequenceTest(files(0), outputDir)

        Call Console.WriteLine(DebugAudit.Dump())
        Call DebugAudit.SaveReport(System.IO.Path.Combine(outputDir, "snapgene_roundtrip_report.json"))
        Call Console.WriteLine($"test finished: {files.Length} file(s), {DebugAudit.FailureCount} failure(s)")
    End Sub

    ''' <summary>
    ''' SnapGene .dna -> NCBI GenBank 转换测试：
    ''' 转换对象 -> 写出平文件 -> 重新读取，并校验序列、拓扑、特征与限定符。
    ''' </summary>
    ''' <param name="dataDir">包含 .dna 文件的文件夹</param>
    Sub SnapGeneToGenBankTest(dataDir As String)
        Call DebugAudit.Reset()

        Dim outputDir As String = System.IO.Path.Combine(AppContext.BaseDirectory, "snapgene_to_genbank")
        Call Directory.CreateDirectory(outputDir)

        If Not Directory.Exists(dataDir) Then
            Call Console.WriteLine($"test data folder does not exist: {dataDir}")
            Return
        End If

        Dim files As String() = Directory.GetFiles(dataDir, "*.dna")

        Call DebugAudit.Test(files.Length > 0, $"no .dna file was found in {dataDir}")
        Call Console.WriteLine($"SnapGene -> GenBank test: {files.Length} file(s) from {dataDir}")
        Call Console.WriteLine($"test output: {outputDir}")

        For Each path As String In files
            Call ConvertFileTest(path, outputDir)
        Next

        Call Console.WriteLine(DebugAudit.Dump())
        Call DebugAudit.SaveReport(System.IO.Path.Combine(outputDir, "snapgene_to_genbank_report.json"))
        Call Console.WriteLine($"test finished: {files.Length} file(s), {DebugAudit.FailureCount} failure(s)")
    End Sub

    Private Sub ConvertFileTest(path As String, outputDir As String)
        Dim name As String = System.IO.Path.GetFileNameWithoutExtension(path).Replace(" ", "_")
        Dim snap As SnapGeneFile = SnapGeneFile.Load(path)
        Dim gb As GBFF.File = snap.ToGenBank()

        Call DebugAudit.Mark($"convert:{System.IO.Path.GetFileName(path)}",
                             $"{snap.SequenceLength} nt, {snap.Features.Count} features, {gb.Features.Count} gb features")
        Call DebugAudit.AreEqual(snap.SequenceLength, gb.Locus.Length, $"{name}: locus length")
        Call DebugAudit.AreEqual(snap.Sequence, gb.Origin.SequenceData, $"{name}: origin sequence")
        Call DebugAudit.AreEqual(snap.SequenceLength, gb.Origin.Size, $"{name}: origin size")
        Call DebugAudit.AreEqual(snap.IsCircular, gb.Locus.IsCircular, $"{name}: topology")
        Call DebugAudit.AreEqual(snap.Features.Count + 1, gb.Features.Count, $"{name}: feature count with source")
        Call DebugAudit.Test(gb.Features.Any(Function(feature) feature.KeyName = "source"), $"{name}: source feature")

        If snap.Features.Count > 0 Then
            Dim first As SnapGeneFeature = snap.Features(0)
            Dim converted As Feature = gb.Features.ToArray()(1)

            Call DebugAudit.AreEqual(first.Start + 1, CLng(converted.Location.Left), $"{name}: first feature left")
            Call DebugAudit.AreEqual(first.Finish, CLng(converted.Location.Right), $"{name}: first feature right")

            Dim original As SnapGeneFeature = snap.Features.FirstOrDefault(Function(feature) feature.Qualifiers.Count > 0)

            If original IsNot Nothing Then
                Dim qualifier As SnapGeneQualifier = original.Qualifiers(0)
                Dim convertedFeature As Feature = gb.Features _
                    .First(Function(feature) feature.KeyName = original.Type)

                Call DebugAudit.AreEqual(qualifier.Text, convertedFeature.Query(qualifier.Name),
                                         $"{name}: qualifier {qualifier.Name}")
            End If
        End If

        Dim output As String = System.IO.Path.Combine(outputDir, $"{name}.gb")

        Call DebugAudit.Test(gb.WriteGenbank(output), $"{name}: write genbank")
        Call DebugAudit.Test(System.IO.File.Exists(output) AndAlso New System.IO.FileInfo(output).Length > 0, $"{name}: genbank file created")

        Dim reloaded As GBFF.File = GBFF.File.Load(output)

        Call DebugAudit.AreEqual(gb.Origin.SequenceData, reloaded.Origin.SequenceData, $"{name}: reloaded sequence")
        Call DebugAudit.AreEqual(gb.Locus.Length, reloaded.Locus.Length, $"{name}: reloaded locus length")
        Call DebugAudit.AreEqual(gb.Locus.IsCircular, reloaded.Locus.IsCircular, $"{name}: reloaded topology")
        Call DebugAudit.AreEqual(gb.Features.Count, reloaded.Features.Count, $"{name}: reloaded feature count")
    End Sub

    Private Sub RoundTripFile(path As String, outputDir As String)
        Dim name As String = System.IO.Path.GetFileNameWithoutExtension(path).Replace(" ", "_")
        Dim source As Byte() = System.IO.File.ReadAllBytes(path)
        Dim document As SnapGeneFile = SnapGeneFile.Load(path)

        Call DebugAudit.Mark($"load:{System.IO.Path.GetFileName(path)}", document.ToString())
        Call DebugAudit.AreEqual(document.SequenceLength, GetNotesLength(document.Notes), $"{name}: sequence length vs notes")

        Dim written As String = System.IO.Path.Combine(outputDir, $"{name}.roundtrip.dna")
        Call document.Save(written)

        Dim output As Byte() = System.IO.File.ReadAllBytes(written)
        Call DebugAudit.AreEqual(Hash(source), Hash(output), $"{name}: byte identical round trip")

        Dim reloaded As SnapGeneFile = SnapGeneFile.Load(written)

        Call DebugAudit.AreEqual(document.Sequence, reloaded.Sequence, $"{name}: sequence after reload")
        Call DebugAudit.AreEqual(document.Topology, reloaded.Topology, $"{name}: topology")
        Call DebugAudit.AreEqual(document.TopologyRaw, reloaded.TopologyRaw, $"{name}: topology raw byte")
        Call DebugAudit.AreEqual(document.Blocks.Count, reloaded.Blocks.Count, $"{name}: block count")
        Call DebugAudit.AreEqual(document.Features.Count, reloaded.Features.Count, $"{name}: features count")
        Call DebugAudit.AreEqual(GetFeatureSignature(document), GetFeatureSignature(reloaded), $"{name}: features")
        Call DebugAudit.AreEqual(document.Notes.UUID, reloaded.Notes.UUID, $"{name}: notes UUID")

        Dim feature As SnapGeneFeature = document.Features(0)

        Call DebugAudit.AreEqual(feature.Length, document.GetFeatureSequence(feature).Length, $"{name}: first feature sequence length")
    End Sub

    ''' <summary>
    ''' 从零构建一个新的 .dna 文件并重新读取验证。
    ''' </summary>
    Private Sub CreateNewDocumentTest(outputDir As String)
        Dim sequence As String = "ATGCGTACGTAGCTAGCTAGCTAGC" & New String("A"c, 120)
        Dim document As SnapGeneFile = SnapGeneFile.Create(sequence, DnaTopology.Circular)
        Dim feature As SnapGeneFeature = document.AddFeature("test gene", "gene", 0, 20)
        Dim qualifier As New SnapGeneQualifier

        qualifier.Name = "gene"
        qualifier.Text = "test gene"
        feature.Qualifiers.Add(qualifier)

        Dim path As String = System.IO.Path.Combine(outputDir, "created_circular.dna")

        Call document.Save(path)

        Dim reloaded As SnapGeneFile = SnapGeneFile.Load(path)

        Call DebugAudit.AreEqual(sequence, reloaded.Sequence, "created: sequence")
        Call DebugAudit.AreEqual(DnaTopology.Circular, reloaded.Topology, "created: topology")
        Call DebugAudit.AreEqual(1, reloaded.Features.Count, "created: features")
        Call DebugAudit.AreEqual("test gene", reloaded.Features(0).Name, "created: feature name")
        Call DebugAudit.AreEqual("gene", reloaded.Features(0).Type, "created: feature type")
        Call DebugAudit.AreEqual("0-20", reloaded.Features(0).Segments(0).Range, "created: segment range")
        Call DebugAudit.AreEqual("ATGCGTACGTAGCTAGCTAG", reloaded.GetFeatureSequence(reloaded.Features(0)), "created: feature sequence")
        Call DebugAudit.AreEqual("test gene", reloaded.Features(0).GetQualifier("gene").Text, "created: qualifier text")
        Call DebugAudit.AreEqual($"s:circular length:i:{sequence.Length}", reloaded.Notes.Description, "created: notes description")
    End Sub

    ''' <summary>
    ''' 修改特征名称之后写出，验证特征 XML 重新生成的路径。
    ''' </summary>
    Private Sub ModifyFeatureTest(path As String, outputDir As String)
        Dim document As SnapGeneFile = SnapGeneFile.Load(path)
        Dim feature As SnapGeneFeature = document.Features(0)

        Call DebugAudit.Test(feature IsNot Nothing, "modify: no feature was found")

        feature.Name = "modified feature"

        Dim modified As String = System.IO.Path.Combine(outputDir, "modified_features.dna")
        Call document.Save(modified)

        Dim reloaded As SnapGeneFile = SnapGeneFile.Load(modified)

        Call DebugAudit.AreEqual("modified feature", reloaded.Features(0).Name, "modify: feature name written")
        Call DebugAudit.AreEqual(document.Features.Count, reloaded.Features.Count, "modify: feature count preserved")
        Call DebugAudit.AreEqual(document.Features(1).Name, reloaded.Features(1).Name, "modify: other features intact")
        Call DebugAudit.AreEqual(document.Sequence, reloaded.Sequence, "modify: sequence preserved")
        Call DebugAudit.Test(Hash(System.IO.File.ReadAllBytes(modified)) <> Hash(System.IO.File.ReadAllBytes(path)), "modify: file content has been changed")
    End Sub

    ''' <summary>
    ''' 修改序列之后写出，验证失效的紧凑索引块会被丢弃。
    ''' </summary>
    Private Sub ModifySequenceTest(path As String, outputDir As String)
        Dim document As SnapGeneFile = SnapGeneFile.Load(path)

        document.Sequence = document.Sequence.Substring(0, 1000)

        Dim modified As String = System.IO.Path.Combine(outputDir, "modified_sequence.dna")
        Call document.Save(modified)

        Dim reloaded As SnapGeneFile = SnapGeneFile.Load(modified)

        Call DebugAudit.AreEqual(1000, reloaded.SequenceLength, "modify seq: sequence length")
        Call DebugAudit.Test(reloaded.Blocks.All(Function(block) CByte(block.Type) <> 3), "modify seq: stale compact index block was dropped")
    End Sub

    Private Function GetFeatureSignature(document As SnapGeneFile) As String
        Dim signature As New StringBuilder

        For Each feature As SnapGeneFeature In document.Features
            Call signature.Append(feature.Name).Append("|").Append(feature.Type).Append("|")

            For Each segment As SnapGeneSegment In feature.Segments
                Call signature.Append(segment.Range).Append(",")
            Next

            For Each qualifier As SnapGeneQualifier In feature.Qualifiers
                Call signature.Append("|").Append(qualifier.Name).Append("=").Append(qualifier.Text)
            Next

            Call signature.Append(vbLf)
        Next

        Return Hash(Encoding.UTF8.GetBytes(signature.ToString()))
    End Function

    Private Function GetNotesLength(notes As SnapGeneNotes) As Integer
        Const tag As String = "length:i:"

        If notes Is Nothing OrElse String.IsNullOrEmpty(notes.Description) Then
            Return -1
        End If

        Dim index As Integer = notes.Description.IndexOf(tag, StringComparison.Ordinal)

        If index < 0 Then
            Return -1
        End If

        Dim parts As String() = notes.Description.Substring(index + tag.Length).Split(" "c)
        Dim value As Integer

        If Integer.TryParse(parts(0), value) Then
            Return value
        Else
            Return -1
        End If
    End Function

    Private Function Hash(data As Byte()) As String
        Using algorithm As MD5 = MD5.Create()
            Return BitConverter.ToString(algorithm.ComputeHash(data)).Replace("-", "").ToLowerInvariant()
        End Using
    End Function
End Module
