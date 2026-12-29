#Region "Microsoft.VisualBasic::0909e1377b03300b9e6a9f9960319eab, annotations\Bifrost\Prodigal\Models\TrainingModel.vb"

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

'   Total Lines: 68
'    Code Lines: 35 (51.47%)
' Comment Lines: 18 (26.47%)
'    - Xml Docs: 100.00%
' 
'   Blank Lines: 15 (22.06%)
'     File Size: 2.44 KB


' Class TrainingModel
' 
'     Properties: AvgGeneLength, CodingHexamerCount, CodingHexamerTotal, GcContent, HexamerScores
'                 IterationCount, NoncodingHexamerCount, NoncodingHexamerTotal, RbsMotifs, RbsMotifScores
'                 RbsPwm, StartCodonFreq, Trained, TrainingGeneCount, Version
' 
'     Constructor: (+1 Overloads) Sub New
' 
' /********************************************************************************/

#End Region

Imports System.Globalization
Imports System.IO
Imports System.IO.Compression
Imports System.Text

''' <summary>
''' 训练模型 - 包含编码区模型、RBS模型、起始密码子模型
''' </summary>
Public Class TrainingModel

    ''' <summary>编码区六聚体频率（4096个值，索引=HexamerToIndex）</summary>
    Public Property CodingHexamerCount As Double()

    ''' <summary>非编码区六聚体频率</summary>
    Public Property NoncodingHexamerCount As Double()

    ''' <summary>六聚体对数似然比得分</summary>
    Public Property HexamerScores As Double()

    ''' <summary>起始密码子频率</summary>
    Public Property StartCodonFreq As Dictionary(Of String, Double)

    ''' <summary>RBS位置权重矩阵（行=位置，列=A/C/G/T）</summary>
    Public Property RbsPwm As Double(,)

    ''' <summary>RBS模体列表</summary>
    Public Property RbsMotifs As String()

    ''' <summary>RBS模体得分表</summary>
    Public Property RbsMotifScores As Dictionary(Of String, Double)

    ''' <summary>GC含量</summary>
    Public Property GcContent As Double

    ''' <summary>平均基因长度</summary>
    Public Property AvgGeneLength As Double

    ''' <summary>模型是否已训练</summary>
    Public Property Trained As Boolean

    ''' <summary>训练迭代次数</summary>
    Public Property IterationCount As Integer

    ''' <summary>训练使用的基因数量</summary>
    Public Property TrainingGeneCount As Integer

    ''' <summary>编码区六聚体总数</summary>
    Public Property CodingHexamerTotal As Double

    ''' <summary>非编码区六聚体总数</summary>
    Public Property NoncodingHexamerTotal As Double

    ''' <summary>模型版本号</summary>
    Public Property Version As String = "1.0"

    ''' <summary>起始位点得分权重（原始 Prodigal 的 st_wt，默认 4.35）</summary>
    Public Property StWeight As Double = 4.35

    ''' <summary>遗传密码表编号（标准细菌为 11）</summary>
    Public Property TransTable As Integer = 11

    ''' <summary>GC 三帧偏倚权重</summary>
    Public Property Bias As Double()

    ''' <summary>ATG/GTG/TTG 起始密码子类型权重</summary>
    Public Property TypeWt As Double()

    ''' <summary>是否使用 Shine-Dalgarno RBS 模型</summary>
    Public Property UsesSD As Boolean = True

    ''' <summary>28 类 RBS 模体/间距的权重</summary>
    Public Property RbsWt As Double()

    ''' <summary>上游碱基组成权重（32 个位置 × A/C/G/T）</summary>
    Public Property UpsComp As Double(,)

    ''' <summary>无 RBS 模体时的得分</summary>
    Public Property NoMot As Double = 0.0

    ''' <summary>编码区 dicodon 六聚体对数似然得分（原始 Prodigal 的 gene_dc，4096 项）</summary>
    Public Property GeneDC As Double()

    Public Sub New()
        ReDim CodingHexamerCount(4095)
        ReDim NoncodingHexamerCount(4095)
        ReDim HexamerScores(4095)
        ReDim Bias(2)
        ReDim TypeWt(2)
        ReDim RbsWt(27)
        ReDim UpsComp(31, 3)
        ReDim GeneDC(4095)
        StartCodonFreq = New Dictionary(Of String, Double) From {
            {"ATG", 0.75}, {"GTG", 0.15}, {"TTG", 0.1}
        }
        RbsPwm = New Double(5, 3) {}
        RbsMotifs = New String() {"AGGAGG", "AGGAG", "GGAGG", "AGGA", "GAGG", "GGAG", "GAG", "AGG", "GGG"}
        RbsMotifScores = New Dictionary(Of String, Double)
        GcContent = 0.5
        AvgGeneLength = 900
        Trained = False
        IterationCount = 0
        TrainingGeneCount = 0
        CodingHexamerTotal = 0
        NoncodingHexamerTotal = 0
    End Sub

    Private Const ManifestEntry As String = "manifest.txt"
    Private Const StartCodonEntry As String = "start_codon_freq.tsv"
    Private Const RbsMotifEntry As String = "rbs_motifs.txt"
    Private Const RbsMotifScoresEntry As String = "rbs_motif_scores.tsv"
    Private Const RbsPwmEntry As String = "rbs_pwm.bin"
    Private Const CodingHexamerEntry As String = "coding_hexamer.bin"
    Private Const NoncodingHexamerEntry As String = "noncoding_hexamer.bin"
    Private Const HexamerScoresEntry As String = "hexamer_scores.bin"
    Private Const ProdigalParamsEntry As String = "prodigal_params.txt"
    Private Const BiasEntry As String = "bias.bin"
    Private Const TypeWtEntry As String = "type_wt.bin"
    Private Const RbsWtEntry As String = "rbs_wt.bin"
    Private Const UpsCompEntry As String = "ups_comp.bin"
    Private Const GeneDCEntry As String = "gene_dc.bin"

    ''' <summary>
    ''' 将训练模型持久化为 zip 压缩包（写入指定的数据流，不关闭调用者的流）
    ''' </summary>
    Public Sub Save(file As Stream)
        If file Is Nothing Then
            Throw New ArgumentNullException(NameOf(file))
        End If

        Using zip As New ZipArchive(file, ZipArchiveMode.Create, leaveOpen:=True)
            ' 清单与标量参数
            Using writer As New StreamWriter(zip.CreateEntry(ManifestEntry, CompressionLevel.Optimal).Open(), New UTF8Encoding(False))
                Call writer.WriteLine("FORMAT=prodigal-vb-model-zip")
                Call writer.WriteLine($"VERSION={Version}")
                Call writer.WriteLine($"GC_CONTENT={FormatDouble(GcContent)}")
                Call writer.WriteLine($"AVG_GENE_LENGTH={FormatDouble(AvgGeneLength)}")
                Call writer.WriteLine($"TRAINED={Trained}")
                Call writer.WriteLine($"ITERATION_COUNT={IterationCount.ToString(CultureInfo.InvariantCulture)}")
                Call writer.WriteLine($"TRAINING_GENE_COUNT={TrainingGeneCount.ToString(CultureInfo.InvariantCulture)}")
                Call writer.WriteLine($"CODING_HEXAMER_TOTAL={FormatDouble(CodingHexamerTotal)}")
                Call writer.WriteLine($"NONCODING_HEXAMER_TOTAL={FormatDouble(NoncodingHexamerTotal)}")
                Call writer.WriteLine($"RBS_PWM_ROWS={If(RbsPwm Is Nothing, 0, RbsPwm.GetLength(0)).ToString(CultureInfo.InvariantCulture)}")
                Call writer.WriteLine($"RBS_PWM_COLS={If(RbsPwm Is Nothing, 0, RbsPwm.GetLength(1)).ToString(CultureInfo.InvariantCulture)}")
            End Using

            ' 起始密码子频率
            Using writer As New StreamWriter(zip.CreateEntry(StartCodonEntry, CompressionLevel.Optimal).Open(), New UTF8Encoding(False))
                If StartCodonFreq IsNot Nothing Then
                    For Each kv As KeyValuePair(Of String, Double) In StartCodonFreq
                        Call writer.WriteLine($"{kv.Key}{vbTab}{FormatDouble(kv.Value)}")
                    Next
                End If
            End Using

            ' RBS 模体列表与得分
            Using writer As New StreamWriter(zip.CreateEntry(RbsMotifEntry, CompressionLevel.Optimal).Open(), New UTF8Encoding(False))
                If RbsMotifs IsNot Nothing Then
                    For Each motif As String In RbsMotifs
                        If Not String.IsNullOrEmpty(motif) Then
                            Call writer.WriteLine(motif)
                        End If
                    Next
                End If
            End Using

            Using writer As New StreamWriter(zip.CreateEntry(RbsMotifScoresEntry, CompressionLevel.Optimal).Open(), New UTF8Encoding(False))
                If RbsMotifScores IsNot Nothing Then
                    For Each kv As KeyValuePair(Of String, Double) In RbsMotifScores
                        Call writer.WriteLine($"{kv.Key}{vbTab}{FormatDouble(kv.Value)}")
                    Next
                End If
            End Using

            ' 原始 Prodigal 模型参数
            Using writer As New StreamWriter(zip.CreateEntry(ProdigalParamsEntry, CompressionLevel.Optimal).Open(), New UTF8Encoding(False))
                Call writer.WriteLine($"ST_WEIGHT{vbTab}{FormatDouble(StWeight)}")
                Call writer.WriteLine($"TRANS_TABLE{vbTab}{TransTable.ToString(CultureInfo.InvariantCulture)}")
                Call writer.WriteLine($"USES_SD{vbTab}{If(UsesSD, 1, 0)}")
                Call writer.WriteLine($"NO_MOT{vbTab}{FormatDouble(NoMot)}")
            End Using
            Call WriteDoubleVector(zip, BiasEntry, Bias)
            Call WriteDoubleVector(zip, TypeWtEntry, TypeWt)
            Call WriteDoubleVector(zip, RbsWtEntry, RbsWt)
            Call WriteDoubleMatrix(zip, UpsCompEntry, UpsComp)
            Call WriteDoubleVector(zip, GeneDCEntry, GeneDC)

            ' 数值矩阵与向量（二进制小端）
            Call WriteDoubleVector(zip, CodingHexamerEntry, CodingHexamerCount)
            Call WriteDoubleVector(zip, NoncodingHexamerEntry, NoncodingHexamerCount)
            Call WriteDoubleVector(zip, HexamerScoresEntry, HexamerScores)
            Call WriteDoubleMatrix(zip, RbsPwmEntry, RbsPwm)
        End Using
    End Sub

    ''' <summary>
    ''' 从 zip 压缩包中加载训练模型（不关闭调用者的流）
    ''' </summary>
    Public Shared Function Load(file As Stream) As TrainingModel
        If file Is Nothing Then
            Throw New ArgumentNullException(NameOf(file))
        End If
        If file.CanSeek Then
            file.Position = 0
        End If

        Dim model As New TrainingModel()

        Using zip As New ZipArchive(file, ZipArchiveMode.Read, leaveOpen:=True)
            Dim manifest = ReadManifest(zip)

            Dim text As String = Nothing
            If manifest.TryGetValue("VERSION", text) AndAlso Not String.IsNullOrEmpty(text) Then
                model.Version = text
            End If
            Dim val As Double
            If manifest.TryGetValue("GC_CONTENT", val) Then
                model.GcContent = val
            End If
            If manifest.TryGetValue("AVG_GENE_LENGTH", val) Then
                model.AvgGeneLength = val
            End If
            Dim flag As Boolean
            If manifest.TryGetValue("TRAINED", flag) Then
                model.Trained = flag
            End If
            Dim ival As Integer
            If manifest.TryGetValue("ITERATION_COUNT", ival) Then
                model.IterationCount = ival
            End If
            If manifest.TryGetValue("TRAINING_GENE_COUNT", ival) Then
                model.TrainingGeneCount = ival
            End If
            If manifest.TryGetValue("CODING_HEXAMER_TOTAL", val) Then
                model.CodingHexamerTotal = val
            End If
            If manifest.TryGetValue("NONCODING_HEXAMER_TOTAL", val) Then
                model.NoncodingHexamerTotal = val
            End If

            ' 起始密码子频率
            Dim startCodon = ReadKeyValueTable(zip, StartCodonEntry)
            If startCodon IsNot Nothing Then
                model.StartCodonFreq.Clear()
                For Each kv In startCodon
                    model.StartCodonFreq(kv.Key) = kv.Value
                Next
            End If

            ' RBS 模体列表
            Dim motifs = ReadStringLines(zip, RbsMotifEntry)
            If motifs IsNot Nothing Then
                model.RbsMotifs = motifs
            End If

            ' RBS 模体得分
            Dim motifScores = ReadKeyValueTable(zip, RbsMotifScoresEntry)
            If motifScores IsNot Nothing Then
                model.RbsMotifScores.Clear()
                For Each kv In motifScores
                    model.RbsMotifScores(kv.Key) = kv.Value
                Next
            End If

            ' RBS PWM
            Dim pwm = ReadDoubleMatrix(zip, RbsPwmEntry)
            If pwm IsNot Nothing Then
                model.RbsPwm = pwm
            End If

            ' 原始 Prodigal 模型参数
            Dim paramValues = ReadKeyValueTable(zip, ProdigalParamsEntry)
            If paramValues IsNot Nothing Then
                If paramValues.ContainsKey("ST_WEIGHT") Then
                    model.StWeight = paramValues("ST_WEIGHT")
                End If
                If paramValues.ContainsKey("TRANS_TABLE") Then
                    model.TransTable = CInt(paramValues("TRANS_TABLE"))
                End If
                If paramValues.ContainsKey("USES_SD") Then
                    model.UsesSD = paramValues("USES_SD") <> 0.0
                End If
                If paramValues.ContainsKey("NO_MOT") Then
                    model.NoMot = paramValues("NO_MOT")
                End If
            End If
            Dim bias = ReadDoubleVector(zip, BiasEntry)
            If bias IsNot Nothing Then model.Bias = bias
            Dim typeWt = ReadDoubleVector(zip, TypeWtEntry)
            If typeWt IsNot Nothing Then model.TypeWt = typeWt
            Dim rbsWt = ReadDoubleVector(zip, RbsWtEntry)
            If rbsWt IsNot Nothing Then model.RbsWt = rbsWt
            Dim upsComp = ReadDoubleMatrix(zip, UpsCompEntry)
            If upsComp IsNot Nothing Then model.UpsComp = upsComp
            Dim geneDC = ReadDoubleVector(zip, GeneDCEntry)
            If geneDC IsNot Nothing Then model.GeneDC = geneDC

            ' 六聚体向量
            Dim coding = ReadDoubleVector(zip, CodingHexamerEntry)
            If coding IsNot Nothing Then
                model.CodingHexamerCount = coding
            End If
            Dim noncoding = ReadDoubleVector(zip, NoncodingHexamerEntry)
            If noncoding IsNot Nothing Then
                model.NoncodingHexamerCount = noncoding
            End If
            Dim scores = ReadDoubleVector(zip, HexamerScoresEntry)
            If scores IsNot Nothing Then
                model.HexamerScores = scores
            End If
        End Using

        Return model
    End Function

    Private Shared Function FormatDouble(value As Double) As String
        Return value.ToString("R", CultureInfo.InvariantCulture)
    End Function

    Private Shared Function ParseDouble(text As String) As Double
        Dim value As Double
        If Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then
            Return value
        End If
        Return 0.0
    End Function

    Private Shared Sub WriteDoubleVector(zip As ZipArchive, entryName As String, values As Double())
        Dim entry As ZipArchiveEntry = zip.CreateEntry(entryName, CompressionLevel.Optimal)
        Using writer As New BinaryWriter(entry.Open(), Encoding.UTF8, leaveOpen:=False)
            Dim n As Integer = If(values Is Nothing, 0, values.Length)
            Call writer.Write(n)
            For i As Integer = 0 To n - 1
                Call writer.Write(values(i))
            Next
        End Using
    End Sub

    Private Shared Sub WriteDoubleMatrix(zip As ZipArchive, entryName As String, values As Double(,))
        Dim entry As ZipArchiveEntry = zip.CreateEntry(entryName, CompressionLevel.Optimal)
        Using writer As New BinaryWriter(entry.Open(), Encoding.UTF8, leaveOpen:=False)
            If values Is Nothing Then
                Call writer.Write(0)
                Call writer.Write(0)
            Else
                Dim rows As Integer = values.GetLength(0)
                Dim cols As Integer = values.GetLength(1)
                Call writer.Write(rows)
                Call writer.Write(cols)
                For i As Integer = 0 To rows - 1
                    For j As Integer = 0 To cols - 1
                        Call writer.Write(values(i, j))
                    Next
                Next
            End If
        End Using
    End Sub

    Private Shared Function ReadDoubleVector(zip As ZipArchive, entryName As String) As Double()
        Dim entry As ZipArchiveEntry = zip.GetEntry(entryName)
        If entry Is Nothing Then Return Nothing

        Using reader As New BinaryReader(entry.Open(), Encoding.UTF8, leaveOpen:=False)
            Dim n As Integer = reader.ReadInt32()
            If n < 0 OrElse n > 1048576 Then
                Throw New InvalidDataException($"invalid vector length '{n}' in model entry '{entryName}'!")
            End If
            If n = 0 Then Return New Double() {}
            Dim values(n - 1) As Double
            For i As Integer = 0 To n - 1
                values(i) = reader.ReadDouble()
            Next
            Return values
        End Using
    End Function

    Private Shared Function ReadDoubleMatrix(zip As ZipArchive, entryName As String) As Double(,)
        Dim entry As ZipArchiveEntry = zip.GetEntry(entryName)
        If entry Is Nothing Then Return Nothing

        Using reader As New BinaryReader(entry.Open(), Encoding.UTF8, leaveOpen:=False)
            Dim rows As Integer = reader.ReadInt32()
            Dim cols As Integer = reader.ReadInt32()
            If rows < 0 OrElse cols < 0 OrElse rows > 4096 OrElse cols > 4096 Then
                Throw New InvalidDataException($"invalid matrix shape ({rows}, {cols}) in model entry '{entryName}'!")
            End If
            If rows = 0 OrElse cols = 0 Then Return Nothing
            Dim values(rows - 1, cols - 1) As Double
            For i As Integer = 0 To rows - 1
                For j As Integer = 0 To cols - 1
                    values(i, j) = reader.ReadDouble()
                Next
            Next
            Return values
        End Using
    End Function

    Private Shared Function ReadStringLines(zip As ZipArchive, entryName As String) As String()
        Dim entry As ZipArchiveEntry = zip.GetEntry(entryName)
        If entry Is Nothing Then Return Nothing

        Dim lines As New List(Of String)
        Using reader As New StreamReader(entry.Open(), Encoding.UTF8)
            Do While Not reader.EndOfStream
                Dim line As String = reader.ReadLine()
                If Not String.IsNullOrEmpty(line) Then
                    lines.Add(line.Trim())
                End If
            Loop
        End Using
        Return lines.ToArray()
    End Function

    Private Shared Function ReadKeyValueTable(zip As ZipArchive, entryName As String) As Dictionary(Of String, Double)
        Dim entry As ZipArchiveEntry = zip.GetEntry(entryName)
        If entry Is Nothing Then Return Nothing

        Dim table As New Dictionary(Of String, Double)(StringComparer.OrdinalIgnoreCase)
        Using reader As New StreamReader(entry.Open(), Encoding.UTF8)
            Do While Not reader.EndOfStream
                Dim line As String = reader.ReadLine()
                If String.IsNullOrEmpty(line) Then Continue Do
                Dim parts As String() = line.Split(ControlChars.Tab)
                If parts.Length >= 2 AndAlso Not String.IsNullOrEmpty(parts(0)) Then
                    table(parts(0).Trim()) = ParseDouble(parts(1).Trim())
                End If
            Loop
        End Using
        Return table
    End Function

    Private Shared Function ReadManifest(zip As ZipArchive) As Dictionary(Of String, String)
        Dim manifest As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Dim entry As ZipArchiveEntry = zip.GetEntry(ManifestEntry)
        If entry Is Nothing Then Return manifest

        Using reader As New StreamReader(entry.Open(), Encoding.UTF8)
            Do While Not reader.EndOfStream
                Dim line As String = reader.ReadLine()
                If String.IsNullOrEmpty(line) Then Continue Do
                Dim idx As Integer = line.IndexOf("="c)
                If idx > 0 Then
                    manifest(line.Substring(0, idx).Trim()) = line.Substring(idx + 1).Trim()
                End If
            Loop
        End Using
        Return manifest
    End Function
End Class
