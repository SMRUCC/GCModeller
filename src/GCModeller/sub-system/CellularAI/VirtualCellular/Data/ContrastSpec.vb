Imports System

Namespace Data

    ''' <summary>
    ''' 一次"处理组 vs 对照组"的声明：两侧都是<b>调用方给出的</b> <see cref="Selection"/>。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 本类型只描述"拿哪两组细胞做差"，不关心这两组的生物学含义：
    ''' 分期递进、给药 vs 未给药、时间点对比、批次对比都是同一种结构。
    ''' </para>
    ''' <para>语法（两种写法等价）：</para>
    ''' <code>
    ''' treatment==drug>treatment==vehicle          处理组 > 对照组
    ''' drug=treatment==drug;treatment==vehicle     显式命名 + 处理组;对照组
    ''' </code>
    ''' <para>这里的列名只是示例：实际用哪一列、取什么值，完全由调用方的数据决定。</para>
    ''' <para>
    ''' <see cref="Control"/> 可以省略吗——不可以：对比必须两侧都明确，
    ''' 否则"这一列到底拿谁做基数"在模型里就不可追溯了。若确实想复用全局参考组，
    ''' 请显式写出同样的选择器，或使用 <see cref="Resolve"/> 的语义（<c>Nothing</c> 时才回退）。
    ''' </para>
    ''' </remarks>
    Public Class ContrastSpec

        ''' <summary>对比名（写入 <c>SummaryRow.EffectPerts</c>）。</summary>
        Public Property Name As String

        ''' <summary>处理组（case）。</summary>
        Public Property [Case] As Selection

        ''' <summary>对照组（control）。</summary>
        Public Property Control As Selection

        ''' <summary>原始文本（写入模型清单，便于追溯）。</summary>
        Public Property Raw As String

        ''' <summary>
        ''' 解析一条对比声明。
        ''' </summary>
        ''' <param name="text">对比文本，见类型说明</param>
        ''' <param name="name">显式名称；<c>Nothing</c> 时按 <c>{case}&gt;{control}</c> 派生</param>
        Public Shared Function Parse(text As String, Optional name As String = Nothing) As ContrastSpec
            Dim raw As String = If(text, "").Trim

            If raw.Length = 0 Then
                Throw New ArgumentException("the contrast text is empty", NameOf(text))
            End If

            Dim title As String = name
            Dim body As String = raw
            Dim atName As Integer = NameSeparator(raw)

            If atName > 0 Then
                If String.IsNullOrWhiteSpace(title) Then
                    title = raw.Substring(0, atName).Trim()
                End If

                body = raw.Substring(atName + 1).Trim()
            End If

            Dim spec As New ContrastSpec With {.Raw = raw}
            Dim atSemi As Integer = body.IndexOf(";"c)
            Dim atGt As Integer = -1

            If atSemi < 0 Then
                atGt = SeparatorGt(body)
            End If

            If atSemi > 0 AndAlso atSemi < body.Length - 1 Then
                spec.[Case] = Selection.Parse(body.Substring(0, atSemi))
                spec.Control = Selection.Parse(body.Substring(atSemi + 1))
            ElseIf atGt > 0 AndAlso atGt < body.Length - 1 Then
                spec.[Case] = Selection.Parse(body.Substring(0, atGt))
                spec.Control = Selection.Parse(body.Substring(atGt + 1))
            Else
                Throw New ArgumentException(
                    $"the contrast '{raw}' must be written as 'case>control' or 'name=case;control'",
                    NameOf(text))
            End If

            spec.Name = If(String.IsNullOrWhiteSpace(title), spec.DefaultName(), Selection.Sanitize(title))

            Return spec
        End Function

        ''' <summary>批量解析（<c>Nothing</c> / 空数组返回空数组）。</summary>
        Public Shared Function ParseAll(texts As String()) As ContrastSpec()
            If texts Is Nothing OrElse texts.Length = 0 Then
                Return New ContrastSpec() {}
            End If

            Dim result(texts.Length - 1) As ContrastSpec

            For i As Integer = 0 To texts.Length - 1
                result(i) = Parse(texts(i))
            Next

            Return result
        End Function

        ''' <summary>缺省名称：<c>{case}_vs_{control}</c>（可直接用作文件名 / 目录名）。</summary>
        Public Function DefaultName() As String
            Dim left As String = If([Case] Is Nothing, "", [Case].DefaultName())
            Dim right As String = If(Control Is Nothing, "", Control.DefaultName())

            Return Selection.Sanitize($"{left}_vs_{right}")
        End Function

        ''' <summary>
        ''' 取实际使用的对照组：本身为 <c>Nothing</c> 时回退到 <paramref name="fallback"/>。
        ''' </summary>
        Public Function Resolve(fallback As Selection) As Selection
            Return If(Control, fallback)
        End Function

        ''' <summary>可持久化的文本形式（优先返回原始文本）。</summary>
        Public ReadOnly Property Text As String
            Get
                If Not String.IsNullOrWhiteSpace(Raw) Then
                    Return Raw
                End If

                Return $"{Name}={[Case].Text};{Control.Text}"
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return $"{Name}: {[Case].Text} > {Control.Text}"
        End Function

        ''' <summary>
        ''' 找出作分隔符的 <c>&gt;</c>：跳过 <c>&lt;missing&gt;</c> / <c>&lt;present&gt;</c> 里的那个尖括号。
        ''' </summary>
        Private Shared Function SeparatorGt(body As String) As Integer
            Dim at As Integer = body.IndexOf(">"c)

            While at >= 0
                Dim head As String = body.Substring(0, at).TrimEnd()

                If Not (head.EndsWith("<missing", StringComparison.OrdinalIgnoreCase) OrElse
                        head.EndsWith("<present", StringComparison.OrdinalIgnoreCase)) Then

                    Return at
                End If

                at = body.IndexOf(">"c, at + 1)
            End While

            Return -1
        End Function

        ''' <summary>
        ''' 找出"显式命名"的分隔 <c>=</c>：它两侧都不是算子的一部分。
        ''' </summary>
        ''' <remarks>
        ''' 判定规则：<c>=</c> 的前一个字符不是 <c>! = &lt; &gt;</c>，且后一个字符不是 <c>= &lt;</c>。
        ''' 于是 <c>field==value</c> / <c>field!=value</c> 不会被误判成"名字=...",
        ''' 而 <c>name=field==value;...</c> 的第一个 <c>=</c> 会被识别为命名分隔符。
        ''' </remarks>
        Private Shared Function NameSeparator(raw As String) As Integer
            Dim at As Integer = raw.IndexOf("="c)

            While at >= 0
                Dim before As Char = If(at > 0, raw(at - 1), " "c)
                Dim after As Char = If(at + 1 < raw.Length, raw(at + 1), " "c)
                Dim isName As Boolean = at > 0 AndAlso
                                        before <> "!"c AndAlso before <> "="c AndAlso
                                        before <> "<"c AndAlso before <> ">"c AndAlso
                                        after <> "="c AndAlso after <> "<"c

                If isName Then
                    Return at
                End If

                at = raw.IndexOf("="c, at + 1)
            End While

            Return -1
        End Function

    End Class
End Namespace
