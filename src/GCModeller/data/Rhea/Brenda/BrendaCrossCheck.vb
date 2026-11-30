Imports System.Linq
Imports System.Text

Namespace Brenda

    ''' <summary>
    ''' 单个 EC 条目在两个数据源中的测量条数对比。
    ''' </summary>
    Public Class BrendaCrossCheckEntry

        ''' <summary>EC 号。</summary>
        Public Property Ec As String

        ''' <summary>JSON 中的 turnover number 条数。</summary>
        Public Property JsonTurnover As Integer

        ''' <summary>TXT 中的 turnover number 条数。</summary>
        Public Property TextTurnover As Integer

        ''' <summary>JSON 中的 Km 条数。</summary>
        Public Property JsonKm As Integer

        ''' <summary>TXT 中的 Km 条数。</summary>
        Public Property TextKm As Integer

        ''' <summary>两个数据源在同一 EC 上的测量条数是否一致。</summary>
        Public ReadOnly Property IsConsistent As Boolean
            Get
                Return JsonTurnover = TextTurnover AndAlso JsonKm = TextKm
            End Get
        End Property

        ''' <summary>返回对比结果的可读文本。</summary>
        ''' <returns>包含 EC 号与两侧计数的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Ec,-12} TN {JsonTurnover,4}/{TextTurnover,-4} Km {JsonKm,4}/{TextKm,-4}"
        End Function

    End Class

    ''' <summary>
    ''' JSON 与 TXT 两个数据源的交叉校验结果。
    ''' </summary>
    Public Class BrendaCrossCheckResult

        ''' <summary>参与比较的 EC 数量。</summary>
        Public Property ComparedCount As Integer

        ''' <summary>JSON 中独有（TXT 缺失）的 EC。</summary>
        Public Property OnlyInJson As String() = New String() {}

        ''' <summary>TXT 中独有（JSON 缺失）的 EC。</summary>
        Public Property OnlyInText As String() = New String() {}

        ''' <summary>测量条数不一致的 EC。</summary>
        Public Property Mismatched As BrendaCrossCheckEntry() = New BrendaCrossCheckEntry() {}

        ''' <summary>条数完全一致的 EC 数量。</summary>
        Public Property MatchedCount As Integer

        ''' <summary>两侧 EC 集合是否完全一致且全部条数匹配。</summary>
        Public ReadOnly Property IsConsistent As Boolean
            Get
                Return OnlyInJson.Length = 0 AndAlso OnlyInText.Length = 0 AndAlso Mismatched.Length = 0
            End Get
        End Property

        ''' <summary>条数一致的 EC 占全部比较条目的比例。</summary>
        Public ReadOnly Property MatchRatio As Double
            Get
                If ComparedCount = 0 Then Return 0

                Return MatchedCount / CDbl(ComparedCount)
            End Get
        End Property

        ''' <summary>把校验结果渲染为多行文本。</summary>
        ''' <returns>包含集合差异与条数差异的文本。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"compared EC entries : {ComparedCount}")
            Call sb.AppendLine($"consistent entries  : {MatchedCount} ({MatchRatio:P1})")
            Call sb.AppendLine($"only in json        : {OnlyInJson.Length}")
            Call sb.AppendLine($"only in text        : {OnlyInText.Length}")
            Call sb.AppendLine($"count mismatches    : {Mismatched.Length}")

            If OnlyInJson.Length > 0 Then
                Call sb.AppendLine("  json-only: " & String.Join(", ", OnlyInJson.Take(20)))
            End If
            If OnlyInText.Length > 0 Then
                Call sb.AppendLine("  text-only: " & String.Join(", ", OnlyInText.Take(20)))
            End If

            For Each entry As BrendaCrossCheckEntry In Mismatched.Take(20)
                Call sb.AppendLine("  " & entry.ToString())
            Next

            Return sb.ToString()
        End Function

        ''' <summary>返回校验结果的单行摘要。</summary>
        ''' <returns>包含一致比例的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"cross-check EC={ComparedCount} consistent={MatchedCount} ({MatchRatio:P1})"
        End Function

    End Class

    ''' <summary>
    ''' JSON 与 TXT 两个数据源的交叉校验。
    ''' </summary>
    Public Module BrendaCrossCheck

        ''' <summary>
        ''' 比较两个已加载的数据库在同一批 EC 上的条目集合与测量条数。
        ''' </summary>
        ''' <param name="json">JSON 数据源。</param>
        ''' <param name="text">TXT 数据源。</param>
        ''' <param name="ecFilter">只比较这些 EC；为空时比较两侧的全部 EC。</param>
        ''' <returns>校验结果。</returns>
        ''' <remarks>
        ''' 只比较「条目是否都在」与「TN/KM 条数是否相同」，不逐条比对数值，
        ''' 避免为了校验而做一次全量重解析。
        ''' </remarks>
        Public Function Compare(json As BrendaDatabase, text As BrendaDatabase,
                                Optional ecFilter As IEnumerable(Of String) = Nothing) As BrendaCrossCheckResult
            If json Is Nothing Then Throw New ArgumentNullException(NameOf(json))
            If text Is Nothing Then Throw New ArgumentNullException(NameOf(text))

            Dim jsonMap As Dictionary(Of String, BrendaEnzymeRecord) = toMap(json)
            Dim textMap As Dictionary(Of String, BrendaEnzymeRecord) = toMap(text)
            Dim scope As String()

            If ecFilter Is Nothing Then
                scope = jsonMap.Keys.Union(textMap.Keys).OrderBy(Function(ec) ec, StringComparer.Ordinal).ToArray()
            Else
                scope = ecFilter.Where(Function(ec) Not String.IsNullOrWhiteSpace(ec)) _
                    .Distinct() _
                    .OrderBy(Function(ec) ec, StringComparer.Ordinal) _
                    .ToArray()
            End If

            Dim onlyJson As New List(Of String)
            Dim onlyText As New List(Of String)
            Dim mismatched As New List(Of BrendaCrossCheckEntry)
            Dim matched As Integer = 0
            Dim compared As Integer = 0

            For Each ec As String In scope
                Dim left As BrendaEnzymeRecord = Nothing
                Dim right As BrendaEnzymeRecord = Nothing

                Dim hasLeft As Boolean = jsonMap.TryGetValue(ec, left)
                Dim hasRight As Boolean = textMap.TryGetValue(ec, right)

                If hasLeft AndAlso Not hasRight Then
                    Call onlyJson.Add(ec)
                    Continue For
                End If
                If hasRight AndAlso Not hasLeft Then
                    Call onlyText.Add(ec)
                    Continue For
                End If
                If Not hasLeft AndAlso Not hasRight Then
                    Continue For
                End If

                compared += 1

                Dim entry As New BrendaCrossCheckEntry With {
                    .Ec = ec,
                    .JsonTurnover = countOf(left, BrendaMeasurementKind.TurnoverNumber),
                    .TextTurnover = countOf(right, BrendaMeasurementKind.TurnoverNumber),
                    .JsonKm = countOf(left, BrendaMeasurementKind.Km),
                    .TextKm = countOf(right, BrendaMeasurementKind.Km)
                }

                If entry.IsConsistent Then
                    matched += 1
                Else
                    Call mismatched.Add(entry)
                End If
            Next

            Return New BrendaCrossCheckResult With {
                .ComparedCount = compared,
                .MatchedCount = matched,
                .OnlyInJson = onlyJson.ToArray(),
                .OnlyInText = onlyText.ToArray(),
                .Mismatched = mismatched.ToArray()
            }
        End Function

        Private Function toMap(database As BrendaDatabase) As Dictionary(Of String, BrendaEnzymeRecord)
            Dim map As New Dictionary(Of String, BrendaEnzymeRecord)(StringComparer.Ordinal)

            For Each record As BrendaEnzymeRecord In database.Enzymes
                If record Is Nothing OrElse String.IsNullOrEmpty(record.Id) Then Continue For

                map(record.Id) = record
            Next

            Return map
        End Function

        Private Function countOf(record As BrendaEnzymeRecord, kind As BrendaMeasurementKind) As Integer
            If record Is Nothing OrElse record.Measurements Is Nothing Then Return 0

            Return record.Measurements.Count(Function(item) item IsNot Nothing AndAlso item.Kind = kind)
        End Function

    End Module

End Namespace
