Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Xml.Linq

Namespace SnapGene

    ''' <summary>
    ''' 序列的拓扑结构。SnapGene 在 DNA 块的首字节保存该标志位：
    ''' <c>0</c> 表示环状质粒，非零值表示线性序列（线性序列通常写作 1 或者 2）。
    ''' </summary>
    Public Enum DnaTopology As Byte
        Circular = 0
        Linear = 1
    End Enum

    ''' <summary>
    ''' SnapGene <c>.dna</c> 文件的读写模块。
    ''' 
    ''' <para>
    ''' 文件由若干个块首尾相接构成，每一个块的布局为
    ''' <c>1 字节块类型 + 4 字节大端序长度 + 数据负载</c>：
    ''' <list type="bullet">
    ''' <item><c>0x09</c> 文件标识块：<c>SnapGene</c> + 版本字节</item>
    ''' <item><c>0x00</c> 序列块：1 字节拓扑标志 + ASCII 碱基序列</item>
    ''' <item><c>0x03</c> 紧凑的酶切位点索引块（二进制，本模块只做原样保留）</item>
    ''' <item><c>0x0A</c> 特征注释块：<c>&lt;Features&gt;</c> XML</item>
    ''' <item><c>0x06</c> 注释信息块：<c>&lt;Notes&gt;</c> XML</item>
    ''' </list>
    ''' </para>
    ''' 
    ''' <para>
    ''' 读取的时候会保留全部块的原始顺序与原始数据；对于本模块不解析的块
    ''' （例如 <c>0x03</c> 紧凑索引块）在写入的时候原样写回，
    ''' 因此在没有修改内容的情况下可以实现逐字节的往返。
    ''' </para>
    ''' </summary>
    ''' <remarks>
    ''' 只依赖于 .NET 基础类库（<see cref="System.IO"/>、<see cref="System.Text"/>、<see cref="System.Xml.Linq"/>）。
    ''' </remarks>
    Public Class SnapGeneFile

        ''' <summary>
        ''' 新建文件的时候使用的标准块头部：<c>SnapGene</c> + <c>0x00 0x01 0x00 0x0F 0x00 0x13</c>。
        ''' </summary>
        Public Shared ReadOnly HeaderSignature As Byte() = Encoding.ASCII.GetBytes("SnapGene" & vbNullChar & ChrW(1) & vbNullChar & ChrW(15) & vbNullChar & ChrW(19))

        Private _header As Byte()
        Private _topologyRaw As Byte
        Private _sequence As String
        Private _originalSequence As String
        Private _featuresXml As String
        Private ReadOnly _blocks As New List(Of SnapGeneBlock)

        ''' <summary>
        ''' 文件标识块的原始数据负载。
        ''' </summary>
        Public Property Header As Byte()
            Get
                Return _header
            End Get
            Set(value As Byte())
                _header = value
            End Set
        End Property

        ''' <summary>
        ''' DNA 块首字节的原始拓扑标志。保留原始值可以保证线性序列的 1/2 差异在往返的时候不丢失。
        ''' </summary>
        Public Property TopologyRaw As Byte
            Get
                Return _topologyRaw
            End Get
            Set(value As Byte)
                _topologyRaw = value
            End Set
        End Property

        ''' <summary>
        ''' 序列的拓扑结构。
        ''' </summary>
        Public Property Topology As DnaTopology
            Get
                If _topologyRaw = 0 Then
                    Return DnaTopology.Circular
                Else
                    Return DnaTopology.Linear
                End If
            End Get
            Set(value As DnaTopology)
                If value = DnaTopology.Circular Then
                    _topologyRaw = 0
                ElseIf _topologyRaw = 0 Then
                    _topologyRaw = CByte(DnaTopology.Linear)
                End If
            End Set
        End Property

        ''' <summary>
        ''' 碱基序列，大小写会被原样保留（SnapGene 使用小写来表示被软屏蔽的区域）。
        ''' 设置的时候会自动去除空白字符。
        ''' </summary>
        Public Property Sequence As String
            Get
                Return _sequence
            End Get
            Set(value As String)
                _sequence = NormalizeSequence(value)
            End Set
        End Property

        ''' <summary>
        ''' 特征的集合。
        ''' </summary>
        Public ReadOnly Property Features As New List(Of SnapGeneFeature)

        ''' <summary>
        ''' <c>&lt;Features&gt;</c> 根元素的属性集合（例如 <c>recycledIDs</c>、<c>nextValidID</c>）。
        ''' </summary>
        Public ReadOnly Property FeaturesAttributes As New List(Of SnapGeneAttribute)

        ''' <summary>
        ''' 注释信息。
        ''' </summary>
        Public Property Notes As SnapGeneNotes

        ''' <summary>
        ''' 读取文件的时候保留下来的全部原始块，顺序与文件中的顺序一致。
        ''' </summary>
        Public ReadOnly Property Blocks As List(Of SnapGeneBlock)
            Get
                Return _blocks
            End Get
        End Property

        ''' <summary>
        ''' 文件的来源路径（如果是从文件加载的）。
        ''' </summary>
        Public Property SourceFile As String

        ''' <summary>
        ''' 是否为环状序列。
        ''' </summary>
        Public ReadOnly Property IsCircular As Boolean
            Get
                Return Topology = DnaTopology.Circular
            End Get
        End Property

        ''' <summary>
        ''' 序列的碱基长度。
        ''' </summary>
        Public ReadOnly Property SequenceLength As Integer
            Get
                If Sequence Is Nothing Then
                    Return 0
                Else
                    Return Sequence.Length
                End If
            End Get
        End Property

        ''' <summary>
        ''' 序列相对于原始文件是否被修改过。
        ''' </summary>
        Public ReadOnly Property SequenceChanged As Boolean
            Get
                Return _originalSequence Is Nothing OrElse
                       Not String.Equals(Sequence, _originalSequence, StringComparison.Ordinal)
            End Get
        End Property

        ''' <summary>
        ''' 从文件加载一个 SnapGene <c>.dna</c> 文件。
        ''' </summary>
        Public Shared Function Load(path As String) As SnapGeneFile
            Dim document As SnapGeneFile = Parse(File.ReadAllBytes(path))
            document.SourceFile = path
            Return document
        End Function

        ''' <summary>
        ''' 从字节流解析一个 SnapGene <c>.dna</c> 文件。
        ''' </summary>
        ''' <exception cref="InvalidDataException">文件结构不合法的时候会抛出</exception>
        Public Shared Function Parse(data As Byte()) As SnapGeneFile
            If data Is Nothing Then
                Throw New ArgumentNullException(NameOf(data))
            End If

            If data.Length < SnapGeneBlockIO.BlockHeaderSize Then
                Throw New InvalidDataException("the file is too small to be a SnapGene .dna file")
            End If

            If data(0) <> CByte(SnapGeneBlockType.Header) Then
                Throw New InvalidDataException($"not a SnapGene .dna file: the leading byte is 0x{data(0):X2} but 0x09 was expected")
            End If

            Dim document As New SnapGeneFile

            For Each block As SnapGeneBlock In SnapGeneBlockIO.ReadBlocks(data)
                document._blocks.Add(block)
                document.LoadBlock(block)
            Next

            If document.Sequence Is Nothing Then
                Throw New InvalidDataException("invalid SnapGene .dna file: no DNA sequence block was found")
            End If

            document._originalSequence = document.Sequence

            Return document
        End Function

        ''' <summary>
        ''' 新建一个 SnapGene 文档。写入的时候会自动补齐特征块与注释块。
        ''' </summary>
        ''' <param name="sequence">碱基序列</param>
        ''' <param name="topology">拓扑结构，默认为线性</param>
        Public Shared Function Create(sequence As String, Optional topology As DnaTopology = DnaTopology.Linear) As SnapGeneFile
            Dim document As New SnapGeneFile

            document.Sequence = sequence

            If document.Sequence Is Nothing OrElse document.Sequence.Length = 0 Then
                Throw New ArgumentException("the sequence can not be empty", NameOf(sequence))
            End If

            If Not IsValidSequence(document.Sequence) Then
                Throw New ArgumentException($"invalid DNA characters in the sequence", NameOf(sequence))
            End If

            document.Topology = topology
            document.Notes = SnapGeneNotes.CreateDefault(topology, document.SequenceLength)

            ' 其余块会在写入的时候按照 SnapGene 的顺序补齐
            document._blocks.Add(New SnapGeneBlock(SnapGeneBlockType.Header, HeaderSignature))
            document._blocks.Add(New SnapGeneBlock(SnapGeneBlockType.DNA, document.DnaPayload()))

            Return document
        End Function

        ''' <summary>
        ''' 判断序列是否只包含合法的 DNA 字符（大小写均可，允许 IUPAC 简并碱基）。
        ''' </summary>
        Public Shared Function IsValidSequence(sequence As String) As Boolean
            Const valid As String = "ACGTNRYKMSWBDHVacgtnrykmswbdhv"

            If String.IsNullOrEmpty(sequence) Then
                Return False
            End If

            For Each c As Char In sequence
                If valid.IndexOf(c) < 0 Then
                    Return False
                End If
            Next

            Return True
        End Function

        Private Sub LoadBlock(block As SnapGeneBlock)
            Select Case CByte(block.Type)
                Case &H9
                    If block.Length < 8 Then
                        Throw New InvalidDataException("invalid SnapGene .dna file: truncated header block")
                    End If

                    If Not String.Equals(Encoding.ASCII.GetString(block.Payload, 0, 8), "SnapGene", StringComparison.Ordinal) Then
                        Throw New InvalidDataException("invalid SnapGene .dna file: the header block is not a SnapGene signature")
                    End If

                    _header = block.Payload
                Case &H0
                    If block.Length < 1 Then
                        Throw New InvalidDataException("invalid SnapGene .dna file: empty DNA block")
                    End If

                    _topologyRaw = block.Payload(0)
                    _sequence = Encoding.ASCII.GetString(block.Payload, 1, block.Length - 1)
                Case &HA
                    Dim xml As String = Encoding.UTF8.GetString(block.Payload)

                    Call ParseFeaturesXml(xml)

                    If _featuresXml Is Nothing Then
                        _featuresXml = xml
                    Else
                        ' 文件被拆分为多个特征块的时候，只能按照合并后的特征重新生成 XML
                        _featuresXml = Nothing
                    End If
                Case &H6
                    If Notes Is Nothing Then
                        Notes = SnapGeneNotes.Parse(Encoding.UTF8.GetString(block.Payload))
                    End If
            End Select
        End Sub

        Private Sub ParseFeaturesXml(xml As String)
            Dim document As XDocument

            Try
                document = XDocument.Parse(xml, LoadOptions.PreserveWhitespace)
            Catch ex As Exception
                Throw New InvalidDataException("invalid SnapGene .dna file: the features block is not well-formed XML", ex)
            End Try

            Dim root As XElement = document.Root

            If root Is Nothing Then
                Return
            End If

            If FeaturesAttributes.Count = 0 Then
                For Each attribute As XAttribute In root.Attributes
                    FeaturesAttributes.Add(New SnapGeneAttribute(attribute.Name.LocalName, attribute.Value))
                Next
            End If

            For Each element As XElement In root.Elements()
                If String.Equals(element.Name.LocalName, "Feature", StringComparison.Ordinal) Then
                    Features.Add(SnapGeneFeature.Parse(element))
                End If
            Next
        End Sub

        ''' <summary>
        ''' 序列化为 <c>&lt;Features&gt;</c> 的 XML 文本。
        ''' </summary>
        Public Function BuildFeaturesXml() As String
            Dim xml As New StringBuilder

            Call xml.Append("<?xml version=""1.0""?>")
            Call xml.Append("<Features").Append(SnapGeneXml.AttributesText(FeaturesAttributes))

            If Features.Count = 0 Then
                Call xml.Append("/>")
            Else
                Call xml.Append(">")

                For Each feature As SnapGeneFeature In Features
                    Call xml.Append(feature.ToXml())
                Next

                Call xml.Append("</Features>")
            End If

            ' SnapGene 在 XML 的末尾保留一个换行符
            Call xml.Append(vbLf)

            Return xml.ToString()
        End Function

        ''' <summary>
        ''' 导出为 FASTA 格式的文本。
        ''' </summary>
        ''' <param name="width">每一行输出的碱基数量</param>
        ''' <param name="header">自定义的标题，为空的时候自动生成</param>
        Public Function ToFasta(Optional width As Integer = 60, Optional header As String = Nothing) As String
            If String.IsNullOrEmpty(header) Then
                header = $"sequence length={SequenceLength} topology={Topology.ToString().ToLower()}"
            End If

            Dim fasta As New StringBuilder

            Call fasta.Append(">").Append(header).Append(vbLf)

            For i As Integer = 0 To SequenceLength - 1 Step width
                Dim n As Integer = Math.Min(width, SequenceLength - i)
                Call fasta.Append(Sequence.Substring(i, n)).Append(vbLf)
            Next

            Return fasta.ToString()
        End Function

        ''' <summary>
        ''' 按照名称查找特征。
        ''' </summary>
        Public Function FindFeature(name As String) As SnapGeneFeature
            For Each feature As SnapGeneFeature In Features
                If String.Equals(feature.Name, name, StringComparison.Ordinal) Then
                    Return feature
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' 移除指定的特征。
        ''' </summary>
        Public Function RemoveFeature(feature As SnapGeneFeature) As Boolean
            Return Features.Remove(feature)
        End Function

        ''' <summary>
        ''' 添加一个单片段特征。
        ''' </summary>
        ''' <param name="name">特征名称</param>
        ''' <param name="type">特征类型，例如 <c>gene</c></param>
        ''' <param name="start">0 基的起始位置</param>
        ''' <param name="finish">0 基的结束位置（不包含）</param>
        ''' <param name="directionality">方向：1 正向，2 反向，0 无方向</param>
        Public Function AddFeature(name As String,
                                   type As String,
                                   start As Integer,
                                   finish As Integer,
                                   Optional directionality As Integer = 1) As SnapGeneFeature

            Dim feature As New SnapGeneFeature
            Dim segment As New SnapGeneSegment

            feature.RecentID = Features.Count
            feature.Name = name
            feature.Type = type
            feature.Directionality = directionality

            segment.Range = $"{start}-{finish}"
            segment.Color = "#ffffff"
            segment.Type = "standard"

            feature.Segments.Add(segment)
            Features.Add(feature)

            Return feature
        End Function

        ''' <summary>
        ''' 获取特征片段对应的碱基序列。
        ''' </summary>
        Public Function GetSegmentSequence(segment As SnapGeneSegment) As String
            If segment Is Nothing OrElse Sequence Is Nothing Then
                Return ""
            End If

            Dim start As Integer = Math.Max(0, segment.Start)
            Dim finish As Integer = segment.Finish

            If segment.Start < 0 OrElse finish < 0 Then
                Return ""
            End If

            If finish < start AndAlso IsCircular Then
                ' 跨越环状序列的原点
                Dim head As String = If(start < SequenceLength, Sequence.Substring(start), "")
                Dim tail As String = Sequence.Substring(0, Math.Min(finish, SequenceLength))
                Return head & tail
            End If

            finish = Math.Min(finish, SequenceLength)

            If finish <= start Then
                Return ""
            End If

            Return Sequence.Substring(start, finish - start)
        End Function

        ''' <summary>
        ''' 获取特征全部片段拼接之后的碱基序列。
        ''' </summary>
        Public Function GetFeatureSequence(feature As SnapGeneFeature) As String
            If feature Is Nothing Then
                Return ""
            End If

            Dim sequence As New StringBuilder

            For Each segment As SnapGeneSegment In feature.Segments
                Call sequence.Append(GetSegmentSequence(segment))
            Next

            Return sequence.ToString()
        End Function

        ''' <summary>
        ''' 将文档序列化为完整的 SnapGene <c>.dna</c> 字节流。
        ''' </summary>
        Public Function ToBytes() As Byte()
            Return SnapGeneBlockIO.WriteBlocks(BuildBlocks())
        End Function

        ''' <summary>
        ''' 将文档写入到 SnapGene <c>.dna</c> 文件。
        ''' </summary>
        Public Sub Save(path As String)
            If Sequence Is Nothing Then
                Throw New InvalidOperationException("the document does not contain any DNA sequence")
            End If

            Call File.WriteAllBytes(path, ToBytes())
        End Sub

        Private Function BuildBlocks() As List(Of SnapGeneBlock)
            Dim blocks As New List(Of SnapGeneBlock)
            Dim hasHeader As Boolean = False
            Dim hasDNA As Boolean = False
            Dim hasFeatures As Boolean = False
            Dim hasNotes As Boolean = False

            For Each block As SnapGeneBlock In _blocks
                Select Case CByte(block.Type)
                    Case &H9
                        If Not hasHeader Then
                            blocks.Add(New SnapGeneBlock(SnapGeneBlockType.Header, HeaderPayload()))
                            hasHeader = True
                        End If
                    Case &H0
                        If Not hasDNA Then
                            blocks.Add(New SnapGeneBlock(SnapGeneBlockType.DNA, DnaPayload()))
                            hasDNA = True
                        End If
                    Case &HA
                        If Not hasFeatures Then
                            blocks.Add(New SnapGeneBlock(SnapGeneBlockType.Features, FeaturesPayload()))
                            hasFeatures = True
                        End If
                    Case &H6
                        If Not hasNotes Then
                            blocks.Add(New SnapGeneBlock(SnapGeneBlockType.Notes, NotesPayload()))
                            hasNotes = True
                        End If
                    Case &H3
                        ' 序列被修改之后紧凑索引块会失效，丢弃该块交给 SnapGene 重新构建
                        If Not SequenceChanged Then
                            blocks.Add(block)
                        End If
                    Case Else
                        blocks.Add(block)
                End Select
            Next

            If Not hasHeader Then
                blocks.Insert(0, New SnapGeneBlock(SnapGeneBlockType.Header, HeaderPayload()))
            End If

            If Not hasDNA Then
                Dim index As Integer = 0

                If blocks.Count > 0 AndAlso CByte(blocks(0).Type) = &H9 Then
                    index = 1
                End If

                blocks.Insert(index, New SnapGeneBlock(SnapGeneBlockType.DNA, DnaPayload()))
            End If

            If Not hasNotes Then
                blocks.Add(New SnapGeneBlock(SnapGeneBlockType.Notes, NotesPayload()))
            End If

            If Not hasFeatures AndAlso Features.Count > 0 Then
                Dim index As Integer = blocks.FindIndex(Function(block) CByte(block.Type) = &H6)

                If index < 0 Then
                    index = blocks.Count
                End If

                blocks.Insert(index, New SnapGeneBlock(SnapGeneBlockType.Features, FeaturesPayload()))
            End If

            Return blocks
        End Function

        Private Function HeaderPayload() As Byte()
            If Header IsNot Nothing AndAlso Header.Length > 0 Then
                Return Header
            Else
                Return HeaderSignature
            End If
        End Function

        Private Function DnaPayload() As Byte()
            Dim sequence As Byte() = Encoding.ASCII.GetBytes(If(Me.Sequence, ""))
            Dim payload As Byte() = New Byte(sequence.Length) {}

            payload(0) = TopologyRaw

            If sequence.Length > 0 Then
                Call Buffer.BlockCopy(sequence, 0, payload, 1, sequence.Length)
            End If

            Return payload
        End Function

        Private Function FeaturesPayload() As Byte()
            Dim xml As String = BuildFeaturesXml()

            If Not String.IsNullOrEmpty(_featuresXml) AndAlso String.Equals(xml, _featuresXml, StringComparison.Ordinal) Then
                Return Encoding.UTF8.GetBytes(_featuresXml)
            Else
                Return Encoding.UTF8.GetBytes(xml)
            End If
        End Function

        Private Function NotesPayload() As Byte()
            Dim notes As SnapGeneNotes = Me.Notes

            If notes Is Nothing Then
                notes = SnapGeneNotes.CreateDefault(Topology, SequenceLength)
            End If

            Dim xml As String = notes.BuildXml()

            If Not String.IsNullOrEmpty(notes.RawXml) AndAlso String.Equals(xml, notes.RawXml, StringComparison.Ordinal) Then
                Return Encoding.UTF8.GetBytes(notes.RawXml)
            Else
                Return Encoding.UTF8.GetBytes(xml)
            End If
        End Function

        Private Shared Function NormalizeSequence(sequence As String) As String
            If sequence Is Nothing Then
                Return Nothing
            End If

            Dim normalized As New StringBuilder(sequence.Length)

            For Each c As Char In sequence
                Select Case c
                    Case ControlChars.Tab, ControlChars.LF, ControlChars.CR, " "c
                        ' 跳过空白字符
                    Case Else
                        Call normalized.Append(c)
                End Select
            Next

            Return normalized.ToString()
        End Function

        Public Overrides Function ToString() As String
            Return $"{Topology} {SequenceLength} nt, {Features.Count} features"
        End Function

    End Class

End Namespace
