Imports System.Linq
Imports System.Text
Imports System.Xml.Linq

Namespace SnapGene

    ''' <summary>
    ''' 一个有序的 XML 属性。SnapGene 在写出 XML 的时候对属性的顺序有固定要求，
    ''' 所以这里使用有序的列表而不是字典来保存属性，以保证读写往返的一致性。
    ''' </summary>
    Public Class SnapGeneAttribute

        ''' <summary>
        ''' 属性名称。
        ''' </summary>
        Public Property Name As String

        ''' <summary>
        ''' 属性值（已经解码的原文，不包含 XML 转义字符）。
        ''' </summary>
        Public Property Value As String

        Public Sub New()
        End Sub

        Public Sub New(name As String, value As String)
            Me.Name = name
            Me.Value = value
        End Sub

        Public Overrides Function ToString() As String
            Return $"{Name}=""{Value}"""
        End Function

    End Class

    ''' <summary>
    ''' 带有任意 XML 属性集合的对象的基类。
    ''' </summary>
    Public MustInherit Class SnapGeneAttributed

        ''' <summary>
        ''' 有序的 XML 属性集合。
        ''' </summary>
        Public ReadOnly Property Attributes As New List(Of SnapGeneAttribute)

        ''' <summary>
        ''' 读取指定名称的属性值，不存在的时候返回空。
        ''' </summary>
        Public Function GetAttribute(name As String) As String
            For Each attribute As SnapGeneAttribute In Attributes
                If String.Equals(attribute.Name, name, StringComparison.Ordinal) Then
                    Return attribute.Value
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' 读取指定名称的整数属性值，不存在或者无法解析的时候返回默认值。
        ''' </summary>
        Public Function GetAttributeInteger(name As String, Optional defaultValue As Integer = 0) As Integer
            Dim text As String = GetAttribute(name)
            Dim value As Integer

            If Integer.TryParse(text, value) Then
                Return value
            Else
                Return defaultValue
            End If
        End Function

        ''' <summary>
        ''' 设置属性的值，属性已经存在的时候会保持原有的顺序进行更新，否则追加到末尾。
        ''' </summary>
        Public Sub SetAttribute(name As String, value As String)
            For Each attribute As SnapGeneAttribute In Attributes
                If String.Equals(attribute.Name, name, StringComparison.Ordinal) Then
                    attribute.Value = value
                    Return
                End If
            Next

            Attributes.Add(New SnapGeneAttribute(name, value))
        End Sub

        ''' <summary>
        ''' 移除指定名称的属性。
        ''' </summary>
        Public Sub RemoveAttribute(name As String)
            Call Attributes.RemoveAll(Function(attribute) String.Equals(attribute.Name, name, StringComparison.Ordinal))
        End Sub

        ''' <summary>
        ''' 将全部属性序列化为 XML 属性文本（以空格开头）。
        ''' </summary>
        Public Function GetAttributeText() As String
            Return SnapGeneXml.AttributesText(Attributes)
        End Function

    End Class

    ''' <summary>
    ''' SnapGene 特征的片段（<c>&lt;Segment&gt;</c>）。
    ''' 坐标采用 SnapGene 的约定：0 基、左闭右开，即 <c>range="4625-4872"</c>
    ''' 对应序列的 <c>Substring(4625, 247)</c>。
    ''' </summary>
    Public Class SnapGeneSegment
        Inherits SnapGeneAttributed

        ''' <summary>
        ''' 原始的坐标文本，例如 <c>4625-4872</c>。
        ''' </summary>
        Public Property Range As String
            Get
                Return GetAttribute("range")
            End Get
            Set(value As String)
                Call SetAttribute("range", value)
            End Set
        End Property

        ''' <summary>
        ''' 片段显示颜色，例如 <c>#ffffff</c>。
        ''' </summary>
        Public Property Color As String
            Get
                Return GetAttribute("color")
            End Get
            Set(value As String)
                Call SetAttribute("color", value)
            End Set
        End Property

        ''' <summary>
        ''' 片段类型，通常为 <c>standard</c>。
        ''' </summary>
        Public Property Type As String
            Get
                Return GetAttribute("type")
            End Get
            Set(value As String)
                Call SetAttribute("type", value)
            End Set
        End Property

        ''' <summary>
        ''' 0 基的起始位置，无法解析的时候返回 -1。
        ''' </summary>
        Public ReadOnly Property Start As Integer
            Get
                Return ParseRangePart(True)
            End Get
        End Property

        ''' <summary>
        ''' 0 基的结束位置（不包含），无法解析的时候返回 -1。
        ''' </summary>
        Public ReadOnly Property Finish As Integer
            Get
                Return ParseRangePart(False)
            End Get
        End Property

        ''' <summary>
        ''' 片段的碱基长度。
        ''' </summary>
        Public ReadOnly Property Length As Integer
            Get
                Dim s As Integer = Start
                Dim e As Integer = Finish

                If s < 0 OrElse e < s Then
                    Return 0
                Else
                    Return e - s
                End If
            End Get
        End Property

        Private Function ParseRangePart(isStart As Boolean) As Integer
            Dim text As String = Range
            Dim value As Integer = -1

            If String.IsNullOrEmpty(text) Then
                Return -1
            End If

            Dim index As Integer = text.IndexOf("-"c)

            If index < 0 Then
                Return -1
            End If

            If isStart Then
                Call Integer.TryParse(text.Substring(0, index), value)
            Else
                Call Integer.TryParse(text.Substring(index + 1), value)
            End If

            Return value
        End Function

        ''' <summary>
        ''' 从 <c>&lt;Segment&gt;</c> 元素解析片段信息。
        ''' </summary>
        Public Shared Function Parse(element As XElement) As SnapGeneSegment
            Dim segment As New SnapGeneSegment

            For Each attribute As XAttribute In element.Attributes
                segment.Attributes.Add(New SnapGeneAttribute(attribute.Name.LocalName, attribute.Value))
            Next

            Return segment
        End Function

        ''' <summary>
        ''' 序列化为 <c>&lt;Segment .../&gt;</c> 文本。
        ''' </summary>
        Public Function ToXml() As String
            Return $"<Segment{GetAttributeText()}/>"
        End Function

        Public Overrides Function ToString() As String
            Return Range
        End Function

    End Class

    ''' <summary>
    ''' SnapGene 特征的限定符（<c>&lt;Q name="gene"&gt;&lt;V text="..."/&gt;&lt;/Q&gt;</c>）。
    ''' </summary>
    Public Class SnapGeneQualifier
        Inherits SnapGeneAttributed

        ''' <summary>
        ''' 限定符的名称，即 <c>&lt;Q name="..."&gt;</c> 的 name 属性。
        ''' </summary>
        Public Property Name As String
            Get
                Return GetAttribute("name")
            End Get
            Set(value As String)
                Call SetAttribute("name", value)
            End Set
        End Property

        ''' <summary>
        ''' 内嵌 <c>&lt;V&gt;</c> 元素的属性集合（例如 <c>text</c>、<c>int</c>、<c>predef</c>）。
        ''' </summary>
        Public ReadOnly Property ValueAttributes As New List(Of SnapGeneAttribute)

        ''' <summary>
        ''' 限定符的文本值，即 <c>&lt;V text="..."&gt;</c> 的 text 属性。
        ''' </summary>
        Public Property Text As String
            Get
                Return GetValueAttribute("text")
            End Get
            Set(value As String)
                Call SetValueAttribute("text", value)
            End Set
        End Property

        ''' <summary>
        ''' 限定符的数值，即 <c>&lt;V value="..."&gt;</c> 的 value 属性。
        ''' </summary>
        Public Property Value As String
            Get
                Return GetValueAttribute("value")
            End Get
            Set(value As String)
                Call SetValueAttribute("value", value)
            End Set
        End Property

        ''' <summary>
        ''' 当 <c>&lt;Q&gt;</c> 元素包含无法识别的结构的时候，这里的原始 XML 文本会被原样写回。
        ''' </summary>
        Public Property RawXml As String

        ''' <summary>
        ''' 读取 <c>&lt;V&gt;</c> 元素的指定属性值。
        ''' </summary>
        Public Function GetValueAttribute(name As String) As String
            For Each attribute As SnapGeneAttribute In ValueAttributes
                If String.Equals(attribute.Name, name, StringComparison.Ordinal) Then
                    Return attribute.Value
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' 设置 <c>&lt;V&gt;</c> 元素的指定属性值。
        ''' </summary>
        Public Sub SetValueAttribute(name As String, value As String)
            For Each attribute As SnapGeneAttribute In ValueAttributes
                If String.Equals(attribute.Name, name, StringComparison.Ordinal) Then
                    attribute.Value = value
                    Return
                End If
            Next

            ValueAttributes.Add(New SnapGeneAttribute(name, value))
        End Sub

        ''' <summary>
        ''' 从 <c>&lt;Q&gt;</c> 元素解析限定符信息。
        ''' </summary>
        Public Shared Function Parse(element As XElement) As SnapGeneQualifier
            Dim qualifier As New SnapGeneQualifier

            For Each attribute As XAttribute In element.Attributes
                qualifier.Attributes.Add(New SnapGeneAttribute(attribute.Name.LocalName, attribute.Value))
            Next

            Dim children As XElement() = element.Elements().ToArray

            If children.Length = 1 AndAlso String.Equals(children(0).Name.LocalName, "V", StringComparison.Ordinal) Then
                For Each attribute As XAttribute In children(0).Attributes
                    qualifier.ValueAttributes.Add(New SnapGeneAttribute(attribute.Name.LocalName, attribute.Value))
                Next
            ElseIf children.Length > 0 Then
                ' 未知的嵌套结构：原样保留，避免在写入的时候丢失信息
                qualifier.RawXml = element.ToString(SaveOptions.DisableFormatting)
            End If

            Return qualifier
        End Function

        ''' <summary>
        ''' 序列化为 <c>&lt;Q name="..."&gt;&lt;V .../&gt;&lt;/Q&gt;</c> 文本。
        ''' </summary>
        Public Function ToXml() As String
            If Not String.IsNullOrEmpty(RawXml) Then
                Return RawXml
            End If

            Dim xml As New StringBuilder

            Call xml.Append("<Q").Append(GetAttributeText()).Append(">")
            Call xml.Append("<V").Append(SnapGeneXml.AttributesText(ValueAttributes)).Append("/>")
            Call xml.Append("</Q>")

            Return xml.ToString()
        End Function

        Public Overrides Function ToString() As String
            Return $"{Name}={Text}"
        End Function

    End Class

    ''' <summary>
    ''' SnapGene 的特征注释（<c>&lt;Feature&gt;</c>），由若干个片段以及若干组限定符构成。
    ''' </summary>
    Public Class SnapGeneFeature
        Inherits SnapGeneAttributed

        ''' <summary>
        ''' 特征在文件内的编号（<c>recentID</c>）。
        ''' </summary>
        Public Property RecentID As Integer
            Get
                Return GetAttributeInteger("recentID")
            End Get
            Set(value As Integer)
                Call SetAttribute("recentID", CStr(value))
            End Set
        End Property

        ''' <summary>
        ''' 特征的名称。
        ''' </summary>
        Public Property Name As String
            Get
                Return GetAttribute("name")
            End Get
            Set(value As String)
                Call SetAttribute("name", value)
            End Set
        End Property

        ''' <summary>
        ''' 方向：<c>1</c> 表示正向，<c>2</c> 表示反向，<c>0</c> 表示无方向。
        ''' </summary>
        Public Property Directionality As Integer
            Get
                Return GetAttributeInteger("directionality")
            End Get
            Set(value As Integer)
                Call SetAttribute("directionality", CStr(value))
            End Set
        End Property

        ''' <summary>
        ''' 特征的类型，例如 <c>gene</c>、<c>primer_bind</c>、<c>terminator</c>。
        ''' </summary>
        Public Property Type As String
            Get
                Return GetAttribute("type")
            End Get
            Set(value As String)
                Call SetAttribute("type", value)
            End Set
        End Property

        ''' <summary>
        ''' 特征的片段集合。
        ''' </summary>
        Public ReadOnly Property Segments As New List(Of SnapGeneSegment)

        ''' <summary>
        ''' 特征的限定符集合。
        ''' </summary>
        Public ReadOnly Property Qualifiers As New List(Of SnapGeneQualifier)

        ''' <summary>
        ''' 特征的起始位置（第一个片段的 0 基起点）。
        ''' </summary>
        Public ReadOnly Property Start As Integer
            Get
                If Segments.Count = 0 Then
                    Return -1
                Else
                    Return Segments.Min(Function(segment) segment.Start)
                End If
            End Get
        End Property

        ''' <summary>
        ''' 特征的结束位置（全部片段的最大 0 基终点，不包含）。
        ''' </summary>
        Public ReadOnly Property Finish As Integer
            Get
                If Segments.Count = 0 Then
                    Return -1
                Else
                    Return Segments.Max(Function(segment) segment.Finish)
                End If
            End Get
        End Property

        ''' <summary>
        ''' 全部片段的碱基总长度。
        ''' </summary>
        Public ReadOnly Property Length As Integer
            Get
                Return Segments.Sum(Function(segment) segment.Length)
            End Get
        End Property

        ''' <summary>
        ''' 按照名称查找第一个限定符。
        ''' </summary>
        Public Function GetQualifier(name As String) As SnapGeneQualifier
            For Each qualifier As SnapGeneQualifier In Qualifiers
                If String.Equals(qualifier.Name, name, StringComparison.Ordinal) Then
                    Return qualifier
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' 从 <c>&lt;Feature&gt;</c> 元素解析特征信息。
        ''' </summary>
        Public Shared Function Parse(element As XElement) As SnapGeneFeature
            Dim feature As New SnapGeneFeature

            For Each attribute As XAttribute In element.Attributes
                feature.Attributes.Add(New SnapGeneAttribute(attribute.Name.LocalName, attribute.Value))
            Next

            For Each child As XElement In element.Elements()
                Select Case child.Name.LocalName
                    Case "Segment"
                        feature.Segments.Add(SnapGeneSegment.Parse(child))
                    Case "Q"
                        feature.Qualifiers.Add(SnapGeneQualifier.Parse(child))
                End Select
            Next

            Return feature
        End Function

        ''' <summary>
        ''' 序列化为 <c>&lt;Feature&gt;...&lt;/Feature&gt;</c> 文本。
        ''' </summary>
        Public Function ToXml() As String
            Dim xml As New StringBuilder

            Call xml.Append("<Feature").Append(GetAttributeText())

            If Segments.Count = 0 AndAlso Qualifiers.Count = 0 Then
                Call xml.Append("/>")
                Return xml.ToString()
            End If

            Call xml.Append(">")

            For Each segment As SnapGeneSegment In Segments
                Call xml.Append(segment.ToXml())
            Next

            For Each qualifier As SnapGeneQualifier In Qualifiers
                Call xml.Append(qualifier.ToXml())
            Next

            Call xml.Append("</Feature>")

            Return xml.ToString()
        End Function

        Public Overrides Function ToString() As String
            Dim spans As String = String.Join(",", Segments.Select(Function(segment) segment.Range))

            Return $"{Name} [{Type}] {spans}"
        End Function

    End Class

    ''' <summary>
    ''' SnapGene XML 文本的底层序列化工具。
    ''' </summary>
    Friend Module SnapGeneXml

        ''' <summary>
        ''' 对 XML 文本进行转义，转义规则与 SnapGene 保持一致。
        ''' </summary>
        Public Function Escape(value As String) As String
            If String.IsNullOrEmpty(value) Then
                Return ""
            End If

            Dim xml As New StringBuilder(value.Length + 16)

            For Each c As Char In value
                Select Case c
                    Case "&"c
                        Call xml.Append("&amp;")
                    Case "<"c
                        Call xml.Append("&lt;")
                    Case ">"c
                        Call xml.Append("&gt;")
                    Case ChrW(34)
                        Call xml.Append("&quot;")
                    Case Else
                        Call xml.Append(c)
                End Select
            Next

            Return xml.ToString()
        End Function

        ''' <summary>
        ''' 将属性集合序列化为 XML 属性文本（以空格开头）。
        ''' </summary>
        Public Function AttributesText(attributes As IEnumerable(Of SnapGeneAttribute)) As String
            Dim xml As New StringBuilder

            For Each attribute As SnapGeneAttribute In attributes
                If attribute Is Nothing OrElse String.IsNullOrEmpty(attribute.Name) Then
                    Continue For
                End If

                Call xml.Append(" ").Append(attribute.Name).Append("=""").Append(Escape(attribute.Value)).Append("""")
            Next

            Return xml.ToString()
        End Function

    End Module

End Namespace
