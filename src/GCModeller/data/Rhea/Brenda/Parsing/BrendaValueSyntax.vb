Imports System.Globalization
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Brenda

    ''' <summary>
    ''' BRENDA 文本值的语法层：数值、底物、可逆性、蛋白编号、文献编号的解析与单位归一化。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 本模块完全不涉及 IO，JSON 与 TXT 两个读取器共用同一套规则，因此两种数据源对同一段文本
    ''' （例如 <c>"0.833 {1-butanol}"</c>、<c>"A + B = C  {ir}"</c>）会给出完全一致的解析结果，
    ''' 交叉校验才有意义。
    ''' </para>
    ''' <para>
    ''' BRENDA 的数值本身不带单位，单位只可能出现在注释里；而注释中又大量出现
    ''' <c>0.1 M glycine-NaOH</c> 这类缓冲液浓度，因此单位识别刻意保守：只接受紧贴数字的
    ''' 强特征记号，其余情况按 BRENDA 的默认单位（kcat = s^-1、Km = mM）处理并记录说明。
    ''' </para>
    ''' </remarks>
    Public Module BrendaValueSyntax

        ''' <summary>BRENDA 用来表示「无数据」的哨兵值。</summary>
        Public Const MissingSentinel As Double = -999.0

        ''' <summary>kcat 的默认单位。</summary>
        Public Const KcatUnit As String = "s^-1"

        ''' <summary>Km 的默认单位。</summary>
        Public Const KmUnit As String = "mM"

        ''' <summary>比活的默认单位。</summary>
        Public Const SpecificActivityUnit As String = "umol/min/mg"

        ''' <summary>分子量的默认单位。</summary>
        Public Const MolecularWeightUnit As String = "Da"

        Private ReadOnly ParenPattern As New Regex("\([^()]*\)", RegexOptions.Compiled)
        Private ReadOnly BracePattern As New Regex("\{[^{}]*\}", RegexOptions.Compiled)
        Private ReadOnly AnglePattern As New Regex("<[^<>]*>", RegexOptions.Compiled)
        Private ReadOnly NumberPattern As New Regex("[-+]?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?", RegexOptions.Compiled)
        Private ReadOnly RangePattern As New Regex(
            "^(?<a>-?\d+(?:\.\d+)?)\s*[-~]\s*(?<b>-?\d+(?:\.\d+)?)$", RegexOptions.Compiled)
        Private ReadOnly IdPrefixPattern As New Regex("^\s*#(?<ids>[0-9,\s]+)#", RegexOptions.Compiled)
        Private ReadOnly ReferencePattern As New Regex("<(?<ids>[0-9,\s]+)>", RegexOptions.Compiled)
        Private ReadOnly ConcentrationPattern As New Regex(
            "(?<value>\d+(?:\.\d+)?)\s*(?<unit>nM|uM|µM|μM|pM|mM)(?![A-Za-z])", RegexOptions.Compiled)
        Private ReadOnly ReversibilityPattern As New Regex(
            "\{(?<flag>ir|r|irreversible|reversible)\}", RegexOptions.Compiled Or RegexOptions.IgnoreCase)
        Private ReadOnly MolecularWeightUnitPattern As New Regex(
            "(?<value>\d+(?:[.,]\d+)?)\s*(?<unit>kDa|Da)(?![A-Za-z])", RegexOptions.Compiled Or RegexOptions.IgnoreCase)

        ''' <summary>缓冲液相关的关键词，用于避免把缓冲液浓度误判成 Km 的单位。</summary>
        Private ReadOnly BufferKeywords As String() = New String() {
            "buffer", "tris", "hepes", "glycine", "mes", "phosphate", "nacl", "kcl", "bsa", "dmso", "edta", "sds"
        }

        ''' <summary>判断原始文本是否就是「无数据」哨兵。</summary>
        ''' <param name="raw">原始值文本。</param>
        ''' <returns>是否为哨兵值。</returns>
        Public Function IsMissingSentinel(raw As String) As Boolean
            If String.IsNullOrWhiteSpace(raw) Then Return False

            Dim body As String = StripAnnotations(raw).Trim()

            Return String.Equals(body, "-999", StringComparison.Ordinal) OrElse
                   String.Equals(body, "-999.0", StringComparison.Ordinal) OrElse
                   String.Equals(body, "-999.00", StringComparison.Ordinal)
        End Function

        ''' <summary>
        ''' 从文本中解析第一个数值。
        ''' </summary>
        ''' <param name="text">数值文本，允许带比较符、区间、千分位与科学计数法。</param>
        ''' <param name="warning">解析说明；成功且无异常时为空字符串。</param>
        ''' <returns>解析出的数值；无法解析或命中哨兵时返回 <see cref="Double.NaN"/>。</returns>
        Public Function ParseNumber(text As String, ByRef warning As String) As Double
            warning = ""

            If String.IsNullOrWhiteSpace(text) Then
                warning = "empty value"
                Return Double.NaN
            End If

            Dim s As String = text.Trim()
            Dim trimmed As Char() = {">"c, "<"c, "="c, "~"c}

            s = s.TrimStart(trimmed).Trim()

            If s.StartsWith("ca.", StringComparison.OrdinalIgnoreCase) Then
                s = s.Substring(3).Trim()
            ElseIf s.StartsWith("approx.", StringComparison.OrdinalIgnoreCase) Then
                s = s.Substring(7).Trim()
            End If

            If s.Length = 0 Then
                warning = $"no numeric token in '{text}'"
                Return Double.NaN
            End If

            ' 去掉千分位分隔符，但保留小数点
            If s.Contains(",") AndAlso Not s.Contains(".") Then
                s = s.Replace(",", "")
            End If

            Dim range As Match = RangePattern.Match(s)

            If range.Success Then
                Dim low As Double
                Dim high As Double

                If Double.TryParse(range.Groups("a").Value, NumberStyles.Float, CultureInfo.InvariantCulture, low) AndAlso
                   Double.TryParse(range.Groups("b").Value, NumberStyles.Float, CultureInfo.InvariantCulture, high) Then
                    warning = "value is a range, midpoint is used"

                    Return (low + high) / 2
                End If
            End If

            Dim token As Match = NumberPattern.Match(s)

            If Not token.Success Then
                warning = $"no numeric token in '{text}'"
                Return Double.NaN
            End If

            Dim value As Double

            If Not Double.TryParse(token.Value, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then
                warning = $"cannot parse '{token.Value}' from '{text}'"
                Return Double.NaN
            End If

            If Math.Abs(value - MissingSentinel) < 0.000001 Then
                warning = "BRENDA missing-value sentinel (-999)"
                Return Double.NaN
            End If

            Return value
        End Function

        ''' <summary>
        ''' 移除值文本中的注释、引用与大括号附加信息，只保留数值/方程本体。
        ''' </summary>
        ''' <param name="text">原始值文本。</param>
        ''' <returns>去掉 <c>(...)</c>、<c>&lt;...&gt;</c>、<c>{...}</c> 与尾部 <c>|...</c> 之后的文本。</returns>
        Public Function StripAnnotations(text As String) As String
            If String.IsNullOrWhiteSpace(text) Then Return ""

            Dim s As String = text

            ' BRENDA 用 | 分隔「值 | 附加说明」
            Dim bar As Integer = s.IndexOf("|"c)

            If bar >= 0 Then
                s = s.Substring(0, bar)
            End If

            ' 大括号没有嵌套，单次替换即可；圆括号存在一层嵌套，迭代数次足够
            s = BracePattern.Replace(s, " ")
            s = AnglePattern.Replace(s, " ")

            For i As Integer = 1 To 4
                Dim replaced As String = ParenPattern.Replace(s, " ")

                If replaced = s Then Exit For

                s = replaced
            Next

            Return s.Trim()
        End Function

        ''' <summary>
        ''' 取最后一个大括号内的内容作为底物名，并排除 <c>{r}</c> / <c>{ir}</c> 可逆性标记。
        ''' </summary>
        ''' <param name="text">原始值文本。</param>
        ''' <returns>底物名；没有大括号内容时返回 <see cref="String.Empty"/>。</returns>
        Public Function TrailingSubstrate(text As String) As String
            If String.IsNullOrWhiteSpace(text) Then Return ""

            Dim matches As MatchCollection = BracePattern.Matches(text)

            For i As Integer = matches.Count - 1 To 0 Step -1
                Dim inner As String = matches(i).Value.Trim("{"c, "}"c).Trim()

                If inner.Length = 0 Then Continue For
                If isReversibilityFlag(inner) Then Continue For

                Return inner
            Next

            Return ""
        End Function

        ''' <summary>
        ''' 解析反应的可逆性标记。
        ''' </summary>
        ''' <param name="text">原始值文本。</param>
        ''' <returns>0 可逆、1 不可逆、-1 未标注。</returns>
        Public Function ParseReversibility(text As String) As Integer
            If String.IsNullOrWhiteSpace(text) Then Return -1

            Dim result As Integer = -1

            For Each match As Match In ReversibilityPattern.Matches(text)
                Dim flag As String = match.Groups("flag").Value.ToLowerInvariant()

                If flag.StartsWith("ir") Then Return 1

                result = 0
            Next

            Return result
        End Function

        ''' <summary>
        ''' 解析文本开头的 <c>#1,2,3#</c> 蛋白质编号前缀。
        ''' </summary>
        ''' <param name="text">原始行文本。</param>
        ''' <param name="ids">解析出的编号数组。</param>
        ''' <param name="rest">去掉前缀之后的剩余文本。</param>
        ''' <returns>是否成功取到前缀。</returns>
        Public Function TryTakeIdPrefix(text As String, ByRef ids As String(), ByRef rest As String) As Boolean
            ids = New String() {}
            rest = If(text, "")

            If String.IsNullOrWhiteSpace(text) Then Return False

            Dim match As Match = IdPrefixPattern.Match(text)

            If Not match.Success Then Return False

            ids = splitIds(match.Groups("ids").Value)
            rest = text.Substring(match.Length).Trim()

            Return ids.Length > 0
        End Function

        ''' <summary>
        ''' 从文本中提取全部 <c>&lt;1,2,3&gt;</c> 形式的文献编号。
        ''' </summary>
        ''' <param name="text">原始文本。</param>
        ''' <returns>去重后的文献编号。</returns>
        Public Function ExtractReferences(text As String) As String()
            If String.IsNullOrWhiteSpace(text) Then Return New String() {}

            Dim ids As New List(Of String)

            For Each match As Match In ReferencePattern.Matches(text)
                For Each id As String In splitIds(match.Groups("ids").Value)
                    If Not ids.Contains(id) Then
                        Call ids.Add(id)
                    End If
                Next
            Next

            Return ids.ToArray()
        End Function

        ''' <summary>
        ''' 解析反应方程，得到底物与产物名称列表。
        ''' </summary>
        ''' <param name="text">原始值文本，例如 <c>"A + B = C  {ir}"</c>。</param>
        ''' <param name="source">来源字段名，仅用于标注。</param>
        ''' <returns>反应条目。</returns>
        Public Function ParseEquation(text As String, Optional source As String = "") As BrendaReactionEntry
            Dim entry As New BrendaReactionEntry With {
                .Equation = If(text, ""),
                .Source = source,
                .Reversibility = ParseReversibility(text)
            }

            Dim body As String = StripAnnotations(text)

            If body.StringEmpty Then
                entry.Substrates = New String() {}
                entry.Products = New String() {}
                Return entry
            End If

            ' 只取第一条方程（少数条目用分号并列多个反应）
            Dim semicolon As Integer = body.IndexOf(";"c)

            If semicolon > 0 Then
                body = body.Substring(0, semicolon)
            End If

            Dim parts As String() = body.Split(New Char() {"="c}, 2)

            entry.HasUnknownCompound = body.Contains("?")

            entry.Substrates = splitCompounds(parts(0))

            If parts.Length > 1 Then
                entry.Products = splitCompounds(parts(1))
            Else
                entry.Products = New String() {}
            End If

            Return entry
        End Function

        ''' <summary>
        ''' 把 turnover number 归一化为 s^-1。
        ''' </summary>
        ''' <param name="value">原始数值。</param>
        ''' <param name="hint">原始值文本与注释的拼接，用于识别单位。</param>
        ''' <param name="unit">归一化之后的单位说明。</param>
        ''' <returns>换算后的数值；输入缺失时返回 <see cref="Double.NaN"/>。</returns>
        Public Function NormalizeKcat(value As Double, hint As String, ByRef unit As String) As Double
            unit = KcatUnit

            If Double.IsNaN(value) Then Return Double.NaN

            If hasUnit(hint, "min-1", "min^-1", "min⁻¹", "per min", "/min", "per minute") Then
                unit = "s^-1 (from min^-1)"

                Return value / 60
            End If

            If hasUnit(hint, "h-1", "h^-1", "h⁻¹", "per h", "/h", "per hour", "hour-1") Then
                unit = "s^-1 (from h^-1)"

                Return value / 3600
            End If

            Return value
        End Function

        ''' <summary>
        ''' 把米氏常数归一化为 mM。
        ''' </summary>
        ''' <param name="value">原始数值。</param>
        ''' <param name="valueText">原始值文本。</param>
        ''' <param name="comment">BRENDA 的条件注释。</param>
        ''' <param name="unit">归一化之后的单位说明。</param>
        ''' <param name="warning">单位识别说明；默认单位或忽略时给出提示。</param>
        ''' <returns>换算后的数值；输入缺失时返回 <see cref="Double.NaN"/>。</returns>
        Public Function NormalizeKm(value As Double, valueText As String, comment As String,
                                    ByRef unit As String, ByRef warning As String) As Double
            unit = KmUnit
            warning = ""

            If Double.IsNaN(value) Then Return Double.NaN

            Dim scale As Double = 0
            Dim detected As String = ""
            Dim hint As String = If(valueText, "")

            If tryDetectConcentration(hint, scale, detected) Then
                unit = $"{KmUnit} (from {detected})"

                Return value * scale
            End If

            hint = If(comment, "")

            If tryDetectConcentration(hint, scale, detected) Then
                If isBufferContext(hint) Then
                    warning = "concentration unit ignored because the comment looks like a buffer recipe"
                ElseIf hint.IndexOf("Km", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                       hint.IndexOf("Michaelis", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    unit = $"{KmUnit} (from {detected})"

                    Return value * scale
                Else
                    warning = "concentration unit in comment ignored, default mM is used"
                End If
            End If

            Return value
        End Function

        ''' <summary>
        ''' 解析分子量（Da），支持区间与 <c>kDa</c> 单位。
        ''' </summary>
        ''' <param name="text">原始值文本。</param>
        ''' <param name="warning">解析说明。</param>
        ''' <returns>分子量；缺失时返回 <see cref="Double.NaN"/>。</returns>
        Public Function ParseMolecularWeight(text As String, ByRef warning As String) As Double
            warning = ""

            Dim body As String = StripAnnotations(text)

            Dim unitMatch As Match = MolecularWeightUnitPattern.Match(body)

            If unitMatch.Success Then
                Dim v As Double

                If Double.TryParse(unitMatch.Groups("value").Value.Replace(",", ""), NumberStyles.Float,
                                   CultureInfo.InvariantCulture, v) Then
                    If unitMatch.Groups("unit").Value.Equals("kDa", StringComparison.OrdinalIgnoreCase) Then
                        v *= 1000
                    End If

                    If Math.Abs(v - MissingSentinel) < 0.000001 Then
                        warning = "BRENDA missing-value sentinel (-999)"
                        Return Double.NaN
                    End If

                    Return v
                End If
            End If

            Return ParseNumber(body, warning)
        End Function

        ''' <summary>
        ''' 把比活（umol/min/mg）折算成与 kcat 同量纲的代理值。
        ''' </summary>
        ''' <param name="specificActivity">比活，单位 umol/min/mg。</param>
        ''' <param name="molecularWeight">分子量，单位 Da。</param>
        ''' <returns>代理值，单位 s^-1；任一输入缺失时返回 <see cref="Double.NaN"/>。</returns>
        ''' <remarks>
        ''' 每毫克酶含 <c>1e-3 / MW</c> mol 活性中心，因此
        ''' <c>kcat = SA * MW / 60000</c>（1e6 umol/mol 与 60 s/min 化简的结果）。
        ''' </remarks>
        Public Function SpecificActivityToKcat(specificActivity As Double, molecularWeight As Double) As Double
            If Double.IsNaN(specificActivity) OrElse Double.IsNaN(molecularWeight) Then Return Double.NaN
            If specificActivity <= 0 OrElse molecularWeight <= 0 Then Return Double.NaN

            Return specificActivity * molecularWeight / 60000.0
        End Function

        ''' <summary>
        ''' 把 BRENDA 原始值文本解析为一条测量记录。
        ''' </summary>
        ''' <param name="kind">测量类型。</param>
        ''' <param name="rawValue">原始值文本。</param>
        ''' <param name="proteinIds">关联的蛋白质编号。</param>
        ''' <param name="references">关联的文献编号。</param>
        ''' <param name="comment">条件注释。</param>
        ''' <returns>测量记录。</returns>
        Public Function CreateMeasurement(kind As BrendaMeasurementKind, rawValue As String,
                                          Optional proteinIds As String() = Nothing,
                                          Optional references As String() = Nothing,
                                          Optional comment As String = Nothing) As BrendaMeasurement
            Dim item As New BrendaMeasurement With {
                .Kind = kind,
                .RawValue = If(rawValue, ""),
                .ProteinIds = If(proteinIds, New String() {}),
                .References = If(references, New String() {}),
                .Comment = If(comment, ""),
                .Substrate = Nothing,
                .Unit = defaultUnit(kind)
            }

            Dim body As String = StripAnnotations(item.RawValue)
            Dim parseWarning As String = ""
            Dim unitWarning As String = ""
            Dim value As Double

            Select Case kind
                Case BrendaMeasurementKind.TurnoverNumber
                    item.Substrate = TrailingSubstrate(item.RawValue)
                    value = ParseNumber(body, parseWarning)
                    item.Value = NormalizeKcat(value, item.RawValue & " " & item.Comment, item.Unit)
                Case BrendaMeasurementKind.Km, BrendaMeasurementKind.KcatKm
                    item.Substrate = TrailingSubstrate(item.RawValue)
                    value = ParseNumber(body, parseWarning)
                    item.Value = NormalizeKm(value, item.RawValue, item.Comment, item.Unit, unitWarning)
                Case BrendaMeasurementKind.MolecularWeight
                    item.Value = ParseMolecularWeight(item.RawValue, parseWarning)
                Case Else
                    value = ParseNumber(body, parseWarning)
                    item.Value = value
            End Select

            Dim warning As String = If(parseWarning.StringEmpty, unitWarning, parseWarning)

            If Double.IsNaN(item.Value) AndAlso warning.StringEmpty Then
                warning = "value is missing"
            End If

            item.Warning = If(warning, "")

            Return item
        End Function

        Private Function defaultUnit(kind As BrendaMeasurementKind) As String
            Select Case kind
                Case BrendaMeasurementKind.TurnoverNumber
                    Return KcatUnit
                Case BrendaMeasurementKind.Km, BrendaMeasurementKind.KcatKm
                    Return KmUnit
                Case BrendaMeasurementKind.MolecularWeight
                    Return MolecularWeightUnit
                Case Else
                    Return SpecificActivityUnit
            End Select
        End Function

        Private Function isReversibilityFlag(text As String) As Boolean
            Return ReversibilityPattern.IsMatch("{" & text.Trim("{"c, "}"c) & "}")
        End Function

        Private Function splitIds(text As String) As String()
            If String.IsNullOrWhiteSpace(text) Then Return New String() {}

            Return text.Split(","c) _
                .Select(Function(item) item.Trim()) _
                .Where(Function(item) item.Length > 0) _
                .ToArray()
        End Function

        Private Function splitCompounds(text As String) As String()
            If String.IsNullOrWhiteSpace(text) Then Return New String() {}

            Dim items As New List(Of String)

            ' BRENDA 的化合物之间用 " + " 分隔，"H+"、"NAD+" 这类带电物种不会被切开
            For Each part As String In text.Split(New String() {" + "}, StringSplitOptions.None)
                Dim name As String = part.Trim()

                If name.Length = 0 Then Continue For
                If name = "?" Then Continue For

                Call items.Add(name)
            Next

            Return items.ToArray()
        End Function

        ''' <summary>判断文本中是否出现指定的强特征单位记号。</summary>
        Private Function hasUnit(text As String, ParamArray tokens As String()) As Boolean
            If String.IsNullOrWhiteSpace(text) Then Return False

            Dim lower As String = text.ToLowerInvariant()

            Return tokens.Any(Function(token) lower.Contains(token))
        End Function

        ''' <summary>
        ''' 识别紧贴数字的浓度单位并给出换算到 mM 的倍率。
        ''' </summary>
        Private Function tryDetectConcentration(text As String, ByRef scale As Double, ByRef detected As String) As Boolean
            scale = 0
            detected = ""

            If String.IsNullOrWhiteSpace(text) Then Return False

            Dim match As Match = ConcentrationPattern.Match(text)

            If Not match.Success Then Return False

            detected = match.Groups("unit").Value

            Select Case detected
                Case "nM"
                    scale = 0.000001
                Case "uM", "µM", "μM"
                    scale = 0.001
                Case "pM"
                    scale = 0.000000001
                Case Else
                    scale = 1
            End Select

            Return True
        End Function

        Private Function isBufferContext(text As String) As Boolean
            If String.IsNullOrWhiteSpace(text) Then Return False

            Dim lower As String = text.ToLowerInvariant()

            Return BufferKeywords.Any(Function(keyword) lower.Contains(keyword))
        End Function

    End Module

End Namespace
