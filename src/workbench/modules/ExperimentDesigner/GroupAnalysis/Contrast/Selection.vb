Imports System.Text

Namespace Contrast

    ''' <summary>
    ''' 选择器的匹配算子。
    ''' </summary>
    Public Enum SelectionOperator

        ''' <summary>等值（忽略大小写与首尾空白）。</summary>
        Equals

        ''' <summary>不等（缺失值视为"不等于任何具体值"，因此成立）。</summary>
        NotEquals

        ''' <summary>通配（<c>*</c> 任意长度、<c>?</c> 单个字符，忽略大小写）。</summary>
        Glob

        ''' <summary>集合命中。</summary>
        [In]

        ''' <summary>集合之外。</summary>
        NotIn

        ''' <summary>该列缺失（空 / NA / NULL …）。</summary>
        Missing

        ''' <summary>该列有值。</summary>
        Present

    End Enum

    ''' <summary>
    ''' 通用选择器：<c>字段 + 算子 + 取值</c>，用于从细胞元数据中挑出细胞子集。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>本类型不认识任何具体字段名</b>：<c>stage</c> / <c>type</c> / <c>patient</c>
    ''' 只是调用方数据里的普通列，与 <c>batch</c> / <c>timepoint</c> 完全等价。
    ''' 选择器的语义完全由调用方给出的文本决定，算法层不做任何推断。
    ''' </para>
    ''' <para>支持的语法（<b>算子两侧不允许省略</b>，只有 <c>:</c> 是 <c>==</c> 的别名）：</para>
    ''' <code>
    ''' field==value         等值
    ''' field:value          等值（别名）
    ''' field!=value         不等（缺失值视为不等成立）
    ''' field in (a,b,c)     集合命中
    ''' field==&lt;missing&gt;     仅保留该列为空的细胞
    ''' field!=&lt;missing&gt;     仅保留该列有值的细胞
    ''' field~IV*            通配（前缀匹配由 <c>*</c> 表达）
    ''' </code>
    ''' <para>
    ''' <b>为什么用显式文本</b>：文本会原样写进模型清单（<c>reference=</c> / <c>filter=</c>），
    ''' 因此"这个模型是按什么分组契约训练的"永远可以追溯；同时 R# 脚本侧只需拼字符串，
    ''' 不需要构造对象图。
    ''' </para>
    ''' </remarks>
    Public Class Selection

        ''' <summary>缺失值标记（出现在算子右侧时表示"该列为空"）。</summary>
        Public Const MissingToken As String = "<missing>"

        ''' <summary>有值标记（出现在算子右侧时表示"该列不为空"）。</summary>
        Public Const PresentToken As String = "<present>"

        ''' <summary>元数据列名（大小写不敏感）。</summary>
        Public Property Field As String

        ''' <summary>匹配算子。</summary>
        Public Property [Operator] As SelectionOperator

        ''' <summary>算子右侧的取值（<see cref="SelectionOperator.In"/> / <see cref="SelectionOperator.NotIn"/> 时为集合）。</summary>
        Public Property Values As String()

        ''' <summary>原始文本（作为模型清单的可追溯记录）。</summary>
        Public Property Raw As String

        ''' <summary>上下文 / 视图名（缺省时由字段与取值派生）。</summary>
        Public Property Name As String

        ''' <summary>解析后的规范化取值（<see cref="SelectionOperator.In"/> 集合用）。</summary>
        Private m_set As HashSet(Of String)

        ''' <summary>解析后的单个取值。</summary>
        Private m_value As String

        ''' <summary>集合里是否包含缺失标记。</summary>
        Private m_hasMissing As Boolean

        ''' <summary>是否已完成编译。</summary>
        Private m_prepared As Boolean

        ''' <summary>编译结果（测试与诊断用的只读视图）。</summary>
        Public ReadOnly Property Value As String
            Get
                Call EnsurePrepared()

                Return m_value
            End Get
        End Property

        ''' <summary>
        ''' 解析一条选择器文本。
        ''' </summary>
        ''' <param name="text">选择器文本，语法见类型说明</param>
        ''' <param name="name">显式名称；<c>Nothing</c> 时按 <c>{field}_{value}</c> 派生</param>
        ''' <exception cref="ArgumentException">文本为空或语法不完整</exception>
        Public Shared Function Parse(text As String, Optional name As String = Nothing) As Selection
            Dim raw As String = If(text, "").Trim

            If raw.Length = 0 Then
                Throw New ArgumentException("the selection text is empty", NameOf(text))
            End If

            Dim selection As Selection = ParseCore(raw, name)

            selection.Raw = raw

            ' 立即编译：名称、取值规范化都在这里定下来，语法错误也在入口处暴露
            Call selection.EnsurePrepared()

            Return selection
        End Function

        ''' <summary>批量解析（<c>Nothing</c> / 空数组返回空数组）。</summary>
        Public Shared Function ParseAll(texts As String()) As Selection()
            If texts Is Nothing OrElse texts.Length = 0 Then
                Return New Selection() {}
            End If

            Dim result(texts.Length - 1) As Selection

            For i As Integer = 0 To texts.Length - 1
                result(i) = Parse(texts(i))
            Next

            Return result
        End Function

        ''' <summary>两组选择器合并（保持顺序，重复项按原文去重）。</summary>
        Public Shared Function Concat(left As Selection(), right As Selection()) As Selection()
            Dim result As New List(Of Selection)
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For Each item As Selection In If(left, New Selection() {})
                If item IsNot Nothing AndAlso seen.Add(item.Text) Then
                    Call result.Add(item)
                End If
            Next
            For Each item As Selection In If(right, New Selection() {})
                If item IsNot Nothing AndAlso seen.Add(item.Text) Then
                    Call result.Add(item)
                End If
            Next

            Return result.ToArray
        End Function

        Private Shared Function ParseCore(raw As String, name As String) As Selection
            Dim selection As New Selection With {.Name = name}
            Dim atEq As Integer = raw.IndexOf("==", StringComparison.Ordinal)
            Dim atNe As Integer = raw.IndexOf("!=", StringComparison.Ordinal)

            ' ---- 1) 等值 / 不等（先判定，避免 "field==a in (b)" 这类歧义被后面的算子抢先）----
            If atNe >= 0 AndAlso (atEq < 0 OrElse atNe < atEq) Then
                Return Finish(selection, raw, atNe, 2, SelectionOperator.NotEquals)
            ElseIf atEq >= 0 Then
                Return Finish(selection, raw, atEq, 2, SelectionOperator.Equals)
            End If

            ' ---- 2) 集合 ----
            Dim atIn As Integer = IndexOfToken(raw, " in ")

            If atIn >= 0 Then
                Return Finish(selection, raw, atIn, 4, SelectionOperator.In)
            End If

            ' ---- 3) 通配 ----
            Dim atGlob As Integer = raw.IndexOf("~"c)

            If atGlob >= 0 Then
                Return Finish(selection, raw, atGlob, 1, SelectionOperator.Glob)
            End If

            ' ---- 4) 等值别名 ----
            Dim atColon As Integer = raw.IndexOf(":"c)

            If atColon >= 0 Then
                Return Finish(selection, raw, atColon, 1, SelectionOperator.Equals)
            End If

            Throw New ArgumentException(
                $"the selection '{raw}' has no operator; use 'field==value', 'field!=value', 'field in (a,b)', 'field~prefix*' or '<missing>'",
                NameOf(raw))
        End Function

        ''' <summary>装配算子左右两侧并按需把 <c>&lt;missing&gt;</c> / <c>&lt;present&gt;</c> 折成专用算子。</summary>
        Private Shared Function Finish(selection As Selection, raw As String, at As Integer,
                                       width As Integer, op As SelectionOperator) As Selection
            Dim field As String = raw.Substring(0, at).Trim
            Dim value As String = raw.Substring(at + width).Trim

            If field.Length = 0 Then
                Throw New ArgumentException($"the selection '{raw}' has an empty field name", NameOf(raw))
            End If
            If value.Length = 0 Then
                Throw New ArgumentException($"the selection '{raw}' has an empty value", NameOf(raw))
            End If

            selection.Field = field

            Select Case op
                Case SelectionOperator.In, SelectionOperator.NotIn
                    value = TrimParentheses(value)
                    selection.Values = SplitSet(value)

                    If selection.Values.Length = 0 Then
                        Throw New ArgumentException($"the selection '{raw}' has an empty value set", NameOf(raw))
                    End If

                    selection.[Operator] = If(IsToken(selection.Values, PresentToken), SelectionOperator.Present, op)
                Case SelectionOperator.Equals, SelectionOperator.NotEquals
                    selection.Values = {value}

                    ' ==<missing> / !=<missing> 是互为反面的两种写法
                    Dim negative As Boolean = op = SelectionOperator.NotEquals

                    If IsToken(value, MissingToken) Then
                        selection.[Operator] = If(negative, SelectionOperator.Present, SelectionOperator.Missing)
                    ElseIf IsToken(value, PresentToken) Then
                        selection.[Operator] = If(negative, SelectionOperator.Missing, SelectionOperator.Present)
                    Else
                        selection.[Operator] = op
                    End If
                Case Else
                    selection.Values = {value}
                    selection.[Operator] = op
            End Select

            Return selection
        End Function

        ''' <summary>大小写不敏感地查找 <c>" in "</c>（要求前面有字段名）。</summary>
        Private Shared Function IndexOfToken(raw As String, token As String) As Integer
            Dim at As Integer = raw.IndexOf(token, StringComparison.OrdinalIgnoreCase)

            If at <= 0 Then
                Return -1
            End If

            Return at
        End Function

        Private Shared Function TrimParentheses(value As String) As String
            Dim text As String = value.Trim

            If text.Length >= 2 AndAlso text.StartsWith("(") AndAlso text.EndsWith(")") Then
                Return text.Substring(1, text.Length - 2)
            End If

            Return text
        End Function

        Private Shared Function SplitSet(value As String) As String()
            Dim parts As New List(Of String)

            For Each item As String In value.Split(","c)
                Dim text As String = If(item, "").Trim

                If text.Length > 0 Then
                    Call parts.Add(text)
                End If
            Next

            Return parts.ToArray
        End Function

        Private Shared Function IsToken(values As String(), token As String) As Boolean
            For Each value As String In values
                If IsToken(value, token) Then
                    Return True
                End If
            Next

            Return False
        End Function

        Private Shared Function IsToken(value As String, token As String) As Boolean
            Dim text As String = If(value, "").Trim

            If text.StartsWith("<") AndAlso text.EndsWith(">") Then
                Return String.Equals(text, token, StringComparison.OrdinalIgnoreCase)
            End If

            Return False
        End Function

        ''' <summary>
        ''' 编译成可直接用于匹配的形式（幂等；直接给属性赋值后第一次匹配时自动触发）。
        ''' </summary>
        Public Sub EnsurePrepared()
            If m_prepared Then
                Return
            End If
            If String.IsNullOrWhiteSpace(Field) Then
                Throw New InvalidOperationException("the selection has no field name")
            End If

            Dim values As String() = If(Me.Values, New String() {})

            Select Case [Operator]
                Case SelectionOperator.In, SelectionOperator.NotIn
                    m_set = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                    m_hasMissing = False

                    For Each value As String In values
                        Dim text As String = If(value, "").Trim

                        If IsToken(text, MissingToken) Then
                            m_hasMissing = True
                        ElseIf text.Length > 0 Then
                            Call m_set.Add(text)
                        End If
                    Next
                Case SelectionOperator.Glob
                    m_value = If(values.Length > 0, If(values(0), "").Trim, "")
                Case SelectionOperator.Missing, SelectionOperator.Present
                    m_value = ""
                Case Else
                    m_value = If(values.Length > 0, If(values(0), "").Trim, "")
            End Select

            If String.IsNullOrEmpty(Name) Then
                Name = DefaultName()
            Else
                Name = Sanitize(Name)
            End If

            m_prepared = True
        End Sub

        ''' <summary>缺省名称：<c>{field}_{value}</c>，并做文件名安全化（用作上下文目录名）。</summary>
        Public Function DefaultName() As String
            Dim values As String() = If(Me.Values, New String() {})
            Dim text As String

            Select Case [Operator]
                Case SelectionOperator.Missing
                    text = $"{Field}_missing"
                Case SelectionOperator.Present
                    text = $"{Field}_present"
                Case SelectionOperator.NotEquals
                    text = $"{Field}_not_{If(values.Length > 0, values(0), "")}"
                Case SelectionOperator.In
                    text = $"{Field}_{String.Join("-", values)}"
                Case SelectionOperator.NotIn
                    text = $"{Field}_not_{String.Join("-", values)}"
                Case SelectionOperator.Glob
                    ' 去掉通配符本身：stage~IV* → stage_IV
                    text = $"{Field}_{If(values.Length > 0, If(values(0), "").Trim().TrimEnd("*"c), "")}"
                Case Else
                    text = $"{Field}_{If(values.Length > 0, values(0), "")}"
            End Select

            Return Sanitize(text)
        End Function

        ''' <summary>把任意文本规整成可用作文件名 / 目录名的形式。</summary>
        Public Shared Function Sanitize(name As String) As String
            Dim text As String = If(name, "").Trim()

            If text.Length = 0 Then
                Return "selection"
            End If

            Dim builder As New StringBuilder(text.Length)

            For Each ch As Char In text
                If Char.IsLetterOrDigit(ch) OrElse ch = "_"c OrElse ch = "-"c OrElse ch = "."c Then
                    Call builder.Append(ch)
                Else
                    Call builder.Append("_"c)
                End If
            Next

            Return builder.ToString()
        End Function

        ''' <summary>某条元数据取值是否命中本选择器。</summary>
        Public Function Matches(value As String) As Boolean
            Call EnsurePrepared()

            Dim actual As String = If(value, "").Trim

            Select Case [Operator]
                Case SelectionOperator.Equals
                    Return String.Equals(actual, m_value, StringComparison.OrdinalIgnoreCase)
                Case SelectionOperator.NotEquals
                    Return Not String.Equals(actual, m_value, StringComparison.OrdinalIgnoreCase)
                Case SelectionOperator.Glob
                    If SampleMetadata.IsMissingValue(actual) Then
                        Return False
                    End If

                    Return Wildcard(actual, m_value)
                Case SelectionOperator.In
                    If SampleMetadata.IsMissingValue(actual) Then
                        Return m_hasMissing
                    End If

                    Return m_set.Contains(actual)
                Case SelectionOperator.NotIn
                    If SampleMetadata.IsMissingValue(actual) Then
                        Return Not m_hasMissing
                    End If

                    Return Not m_set.Contains(actual)
                Case SelectionOperator.Missing
                    Return SampleMetadata.IsMissingValue(actual)
                Case SelectionOperator.Present
                    Return Not SampleMetadata.IsMissingValue(actual)
                Case Else
                    Throw New ArgumentException($"unknown selection operator '{[Operator]}'")
            End Select
        End Function

        ''' <summary>按 barcode 列表过滤（保持原有顺序）。</summary>
        Public Function Apply(metadata As SampleMetadata, cells As String()) As String()
            If metadata Is Nothing Then
                Throw New ArgumentNullException(NameOf(metadata))
            End If

            Dim result As New List(Of String)

            For Each barcode As String In If(cells, New String() {})
                If Matches(metadata.Field(barcode, Field)) Then
                    Call result.Add(barcode)
                End If
            Next

            Return result.ToArray
        End Function

        ''' <summary>可持久化的文本形式（优先返回原始文本）。</summary>
        Public ReadOnly Property Text As String
            Get
                If Not String.IsNullOrWhiteSpace(Raw) Then
                    Return Raw
                End If

                Call EnsurePrepared()

                Dim values As String() = If(Me.Values, New String() {})

                Select Case [Operator]
                    Case SelectionOperator.Missing
                        Return $"{Field}=={MissingToken}"
                    Case SelectionOperator.Present
                        Return $"{Field}!={MissingToken}"
                    Case SelectionOperator.NotEquals
                        Return $"{Field}!={If(values.Length > 0, values(0), "")}"
                    Case SelectionOperator.Glob
                        Return $"{Field}~{If(values.Length > 0, values(0), "")}"
                    Case SelectionOperator.In
                        Return $"{Field} in ({String.Join(",", values)})"
                    Case SelectionOperator.NotIn
                        Return $"{Field} not in ({String.Join(",", values)})"
                    Case Else
                        Return $"{Field}=={If(values.Length > 0, values(0), "")}"
                End Select
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return $"{Text} [{ [Operator] }]"
        End Function

#Region "wildcard"

        ''' <summary>
        ''' 通配匹配（<c>*</c> 任意长度、<c>?</c> 单个字符），忽略大小写；无正则、无回溯爆炸。
        ''' </summary>
        ''' <param name="text">待匹配文本</param>
        ''' <param name="pattern">模式串</param>
        Public Shared Function Wildcard(text As String, pattern As String) As Boolean
            Dim s As String = If(text, "")
            Dim p As String = If(pattern, "")
            Dim i As Integer = 0
            Dim j As Integer = 0
            Dim star As Integer = -1
            Dim mark As Integer = 0

            While i < s.Length
                If j < p.Length AndAlso (p(j) = "?"c OrElse Char.ToUpperInvariant(p(j)) = Char.ToUpperInvariant(s(i))) Then
                    i += 1
                    j += 1
                ElseIf j < p.Length AndAlso p(j) = "*"c Then
                    star = j
                    mark = i
                    j += 1
                ElseIf star >= 0 Then
                    j = star + 1
                    mark += 1
                    i = mark
                Else
                    Return False
                End If
            End While

            While j < p.Length AndAlso p(j) = "*"c
                j += 1
            End While

            Return j = p.Length
        End Function

#End Region

    End Class
End Namespace
