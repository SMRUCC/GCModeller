Imports System.Linq
Imports System.Text
Imports System.Xml.Linq

Namespace SnapGene

    ''' <summary>
    ''' <c>&lt;Notes&gt;</c> 元素中的一个子元素，例如 <c>&lt;UUID&gt;</c>、<c>&lt;Created UTC="..."/&gt;</c>。
    ''' </summary>
    Public Class SnapGeneNoteItem
        Inherits SnapGeneAttributed

        ''' <summary>
        ''' 元素名称。
        ''' </summary>
        Public Property Name As String

        ''' <summary>
        ''' 元素的文本值。
        ''' </summary>
        Public Property Value As String

        ''' <summary>
        ''' 当元素包含无法识别的子元素的时候，原始 XML 文本会被原样写回。
        ''' </summary>
        Public Property RawXml As String

        ''' <summary>
        ''' 序列化为 XML 文本。
        ''' </summary>
        Public Function ToXml() As String
            If Not String.IsNullOrEmpty(RawXml) Then
                Return RawXml
            End If

            Dim xml As New StringBuilder

            Call xml.Append("<").Append(Name).Append(GetAttributeText()).Append(">")
            Call xml.Append(SnapGeneXml.Escape(Value))
            Call xml.Append("</").Append(Name).Append(">")

            Return xml.ToString()
        End Function

        Public Overrides Function ToString() As String
            Return $"{Name}={Value}"
        End Function

    End Class

    ''' <summary>
    ''' SnapGene 的注释信息块（<c>&lt;Notes&gt;</c>）。
    ''' 保存序列的 UUID、类型、创建时间以及长度等元数据。
    ''' </summary>
    Public Class SnapGeneNotes

        ''' <summary>
        ''' 有序的注释元素集合。
        ''' </summary>
        Public ReadOnly Property Items As New List(Of SnapGeneNoteItem)

        ''' <summary>
        ''' 读取文件的时候保存的原始 XML 文本，用于实现无修改情况下的逐字节往返。
        ''' </summary>
        Public Property RawXml As String

        ''' <summary>
        ''' 序列的全局唯一标识。
        ''' </summary>
        Public Property UUID As String
            Get
                Return GetText("UUID")
            End Get
            Set(value As String)
                Call SetText("UUID", value)
            End Set
        End Property

        ''' <summary>
        ''' 序列类型，例如 <c>Synthetic</c>、<c>Genomic</c>。
        ''' </summary>
        Public Property Type As String
            Get
                Return GetText("Type")
            End Get
            Set(value As String)
                Call SetText("Type", value)
            End Set
        End Property

        ''' <summary>
        ''' 是否已经通过实验确认。
        ''' </summary>
        Public Property ConfirmedExperimentally As Integer
            Get
                Dim value As Integer

                If Integer.TryParse(GetText("ConfirmedExperimentally"), value) Then
                    Return value
                Else
                    Return 0
                End If
            End Get
            Set(value As Integer)
                Call SetText("ConfirmedExperimentally", CStr(value))
            End Set
        End Property

        ''' <summary>
        ''' 序列的描述信息，SnapGene 的格式为 <c>s:linear length:i:93058</c>。
        ''' </summary>
        Public Property Description As String
            Get
                Return GetText("Description")
            End Get
            Set(value As String)
                Call SetText("Description", value)
            End Set
        End Property

        ''' <summary>
        ''' 创建日期，格式为 <c>yyyy.M.d</c>。
        ''' </summary>
        Public Property Created As String
            Get
                Return GetText("Created")
            End Get
            Set(value As String)
                Call SetText("Created", value)
            End Set
        End Property

        ''' <summary>
        ''' 创建时间的 UTC 属性，格式为 <c>h:mm:ss</c>。
        ''' </summary>
        Public Property CreatedUTC As String
            Get
                Return GetItemAttribute("Created", "UTC")
            End Get
            Set(value As String)
                Call SetItemAttribute("Created", "UTC", value)
            End Set
        End Property

        ''' <summary>
        ''' 最后一次修改的日期，格式为 <c>yyyy.M.d</c>。
        ''' </summary>
        Public Property LastModified As String
            Get
                Return GetText("LastModified")
            End Get
            Set(value As String)
                Call SetText("LastModified", value)
            End Set
        End Property

        ''' <summary>
        ''' 最后一次修改时间的 UTC 属性，格式为 <c>h:mm:ss</c>。
        ''' </summary>
        Public Property LastModifiedUTC As String
            Get
                Return GetItemAttribute("LastModified", "UTC")
            End Get
            Set(value As String)
                Call SetItemAttribute("LastModified", "UTC", value)
            End Set
        End Property

        ''' <summary>
        ''' 序列的分类，通常为 <c>UNA</c>。
        ''' </summary>
        Public Property SequenceClass As String
            Get
                Return GetText("SequenceClass")
            End Get
            Set(value As String)
                Call SetText("SequenceClass", value)
            End Set
        End Property

        ''' <summary>
        ''' 转化到的宿主信息，未指定的时候为 <c>unspecified</c>。
        ''' </summary>
        Public Property TransformedInto As String
            Get
                Return GetText("TransformedInto")
            End Get
            Set(value As String)
                Call SetText("TransformedInto", value)
            End Set
        End Property

        ''' <summary>
        ''' 按照名称查找元素。
        ''' </summary>
        Public Function GetItem(name As String) As SnapGeneNoteItem
            For Each item As SnapGeneNoteItem In Items
                If String.Equals(item.Name, name, StringComparison.Ordinal) Then
                    Return item
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' 读取指定元素的文本值。
        ''' </summary>
        Public Function GetText(name As String) As String
            Dim item As SnapGeneNoteItem = GetItem(name)

            If item Is Nothing Then
                Return Nothing
            Else
                Return item.Value
            End If
        End Function

        ''' <summary>
        ''' 设置指定元素的文本值，元素不存在的时候会追加到末尾。
        ''' </summary>
        Public Sub SetText(name As String, value As String)
            Dim item As SnapGeneNoteItem = GetItem(name)

            If item Is Nothing Then
                item = New SnapGeneNoteItem With {.Name = name}
                Items.Add(item)
            End If

            item.Value = value
        End Sub

        ''' <summary>
        ''' 读取指定元素的属性值。
        ''' </summary>
        Public Function GetItemAttribute(name As String, attribute As String) As String
            Dim item As SnapGeneNoteItem = GetItem(name)

            If item Is Nothing Then
                Return Nothing
            Else
                Return item.GetAttribute(attribute)
            End If
        End Function

        ''' <summary>
        ''' 设置指定元素的属性值。
        ''' </summary>
        Public Sub SetItemAttribute(name As String, attribute As String, value As String)
            Dim item As SnapGeneNoteItem = GetItem(name)

            If item Is Nothing Then
                item = New SnapGeneNoteItem With {.Name = name}
                Items.Add(item)
            End If

            Call item.SetAttribute(attribute, value)
        End Sub

        ''' <summary>
        ''' 从 <c>&lt;Notes&gt;</c> 的 XML 文本解析注释信息。
        ''' </summary>
        Public Shared Function Parse(xml As String) As SnapGeneNotes
            Dim notes As New SnapGeneNotes With {.RawXml = xml}

            If String.IsNullOrWhiteSpace(xml) Then
                Return notes
            End If

            Dim document As XDocument = XDocument.Parse(xml, LoadOptions.PreserveWhitespace)
            Dim root As XElement = document.Root

            If root Is Nothing Then
                Return notes
            End If

            For Each element As XElement In root.Elements()
                Dim item As New SnapGeneNoteItem With {.Name = element.Name.LocalName}

                For Each attribute As XAttribute In element.Attributes
                    item.Attributes.Add(New SnapGeneAttribute(attribute.Name.LocalName, attribute.Value))
                Next

                If element.HasElements Then
                    item.RawXml = element.ToString(SaveOptions.DisableFormatting)
                Else
                    item.Value = element.Value
                End If

                notes.Items.Add(item)
            Next

            Return notes
        End Function

        ''' <summary>
        ''' 序列化为 <c>&lt;Notes&gt;</c> 的 XML 文本。
        ''' </summary>
        Public Function BuildXml() As String
            Dim xml As New StringBuilder

            Call xml.Append("<Notes>")

            For Each item As SnapGeneNoteItem In Items
                Call xml.Append(vbLf)
                Call xml.Append(item.ToXml())
            Next

            Call xml.Append(vbLf)
            Call xml.Append("</Notes>")
            Call xml.Append(vbLf)

            Return xml.ToString()
        End Function

        ''' <summary>
        ''' 创建一个包含 SnapGene 标准字段的默认注释信息。
        ''' </summary>
        ''' <param name="topology">序列的拓扑结构</param>
        ''' <param name="length">序列的碱基长度</param>
        Public Shared Function CreateDefault(topology As DnaTopology, length As Integer) As SnapGeneNotes
            Dim now As Date = Date.Now
            Dim stamp As String = $"{now.Year}.{now.Month}.{now.Day}"
            Dim utc As String = $"{now.Hour}:{now.Minute}:{now.Second}"
            Dim notes As New SnapGeneNotes

            notes.UUID = Guid.NewGuid().ToString()
            notes.Type = "Synthetic"
            notes.ConfirmedExperimentally = 0
            notes.Description = $"s:{topology.ToString().ToLower()} length:i:{length}"
            notes.Created = stamp
            notes.CreatedUTC = utc
            notes.LastModified = stamp
            notes.LastModifiedUTC = utc
            notes.SequenceClass = "UNA"
            notes.TransformedInto = "unspecified"

            Return notes
        End Function

        Public Overrides Function ToString() As String
            Return $"{UUID} {Description}"
        End Function

    End Class

End Namespace
