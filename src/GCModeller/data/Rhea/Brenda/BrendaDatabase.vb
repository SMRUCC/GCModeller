Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Brenda

    ''' <summary>
    ''' BRENDA 数据文件的格式。
    ''' </summary>
    Public Enum BrendaFormat

        ''' <summary>根据扩展名或文件头自动判断。</summary>
        Auto

        ''' <summary>JSON 下载文件（推荐）。</summary>
        Json

        ''' <summary>SwissProt 风格的纯文本文件。</summary>
        Text

    End Enum

    ''' <summary>
    ''' BRENDA 数据库的内存聚合容器：按 EC 号索引全部酶记录，并提供统计与交叉校验入口。
    ''' </summary>
    ''' <remarks>
    ''' 本类型只做聚合，不包含任何文本解析逻辑；解析全部委托给
    ''' <see cref="BrendaJsonStreamReader"/> 与 <see cref="BrendaTextReader"/>。
    ''' </remarks>
    Public Class BrendaDatabase

        ''' <summary>BRENDA 发布版本，例如 <c>2026.1</c>。</summary>
        Public Property Release As String = ""

        ''' <summary>下载文件遵循的 schema 版本（仅 JSON 有）。</summary>
        Public Property Version As String = ""

        ''' <summary>数据来源格式。</summary>
        Public Property Format As BrendaFormat = BrendaFormat.Auto

        ''' <summary>全部酶记录。</summary>
        Public Property Enzymes As New List(Of BrendaEnzymeRecord)

        Private index As Dictionary(Of String, BrendaEnzymeRecord)

        ''' <summary>
        ''' 从文件加载 BRENDA 数据。
        ''' </summary>
        ''' <param name="path">JSON 或 TXT 文件路径。</param>
        ''' <param name="format">格式；<see cref="BrendaFormat.Auto"/> 时按扩展名与文件头判断。</param>
        ''' <param name="take">最多加载多少个 EC 条目；小于等于 0 表示全量。</param>
        ''' <param name="filter">可选的 EC 号过滤条件。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>聚合之后的数据库实例。</returns>
        Public Shared Function Load(path As String, Optional format As BrendaFormat = BrendaFormat.Auto,
                                    Optional take As Integer = 0,
                                    Optional filter As Func(Of String, Boolean) = Nothing,
                                    Optional log As Action(Of String) = Nothing) As BrendaDatabase
            If String.IsNullOrWhiteSpace(path) Then
                Throw New ArgumentException("BRENDA 数据文件路径不能为空", NameOf(path))
            End If
            If Not File.Exists(path) Then
                Throw New FileNotFoundException($"找不到 BRENDA 数据文件：{path}", path)
            End If

            Dim resolved As BrendaFormat = If(format = BrendaFormat.Auto, DetectFormat(path), format)
            Dim database As New BrendaDatabase With {.Format = resolved}

            Call log?.Invoke($"loading BRENDA {resolved} data: {path}")

            Select Case resolved
                Case BrendaFormat.Json
                    Dim reader As New BrendaJsonStreamReader(path)

                    Call reader.ReadHeader(database.Release, database.Version)

                    For Each record As BrendaEnzymeRecord In reader.ReadRecords(take, filter, log)
                        Call database.Enzymes.Add(record)
                    Next
                Case Else
                    Dim reader As New BrendaTextReader(path)

                    database.Release = reader.ReadRelease()

                    For Each record As BrendaEnzymeRecord In reader.ReadRecords(take, filter, log)
                        Call database.Enzymes.Add(record)
                    Next
            End Select

            Call log?.Invoke($"loaded {database.Enzymes.Count} EC entries")

            Return database
        End Function

        ''' <summary>
        ''' 按扩展名与文件头判断数据格式。
        ''' </summary>
        ''' <param name="path">文件路径。</param>
        ''' <returns>判断出的格式；无法判断时按文本处理。</returns>
        Public Shared Function DetectFormat(path As String) As BrendaFormat
            Dim extension As String = IO.Path.GetExtension(If(path, "")).ToLowerInvariant()

            Select Case extension
                Case ".json"
                    Return BrendaFormat.Json
                Case ".txt", ".dat"
                    Return BrendaFormat.Text
            End Select

            If Not File.Exists(path) Then Return BrendaFormat.Text

            Using stream As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                Dim buffer As Byte() = New Byte(63) {}
                Dim readCount As Integer = stream.Read(buffer, 0, buffer.Length)

                If readCount <= 0 Then Return BrendaFormat.Text

                Dim head As String = Encoding.UTF8.GetString(buffer, 0, readCount).TrimStart()

                If head.StartsWith("{", StringComparison.Ordinal) Then Return BrendaFormat.Json
            End Using

            Return BrendaFormat.Text
        End Function

        ''' <summary>按 EC 号查找酶记录。</summary>
        ''' <param name="ec">EC 号，例如 <c>1.1.1.1</c>。</param>
        ''' <returns>匹配的记录；未找到时返回 <c>Nothing</c>。</returns>
        Public Function ByEc(ec As String) As BrendaEnzymeRecord
            If String.IsNullOrWhiteSpace(ec) Then Return Nothing

            If index Is Nothing Then
                index = New Dictionary(Of String, BrendaEnzymeRecord)(StringComparer.Ordinal)

                For Each record As BrendaEnzymeRecord In Enzymes
                    If record IsNot Nothing AndAlso Not String.IsNullOrEmpty(record.Id) Then
                        index(record.Id) = record
                    End If
                Next
            End If

            Dim found As BrendaEnzymeRecord = Nothing

            Return If(index.TryGetValue(ec.Trim(), found), found, Nothing)
        End Function

        ''' <summary>按 UniProt 登录号查找所有相关酶记录。</summary>
        ''' <param name="accession">UniProt 登录号。</param>
        ''' <returns>包含该登录号的记录序列。</returns>
        Public Iterator Function ByAccession(accession As String) As IEnumerable(Of BrendaEnzymeRecord)
            If String.IsNullOrWhiteSpace(accession) Then Return

            For Each record As BrendaEnzymeRecord In Enzymes
                If record Is Nothing OrElse record.Proteins Is Nothing Then Continue For

                If record.Proteins.Any(Function(p) p IsNot Nothing AndAlso
                                               String.Equals(p.Accession, accession, StringComparison.OrdinalIgnoreCase)) Then
                    Yield record
                End If
            Next
        End Function

        ''' <summary>统计当前数据集。</summary>
        ''' <returns>统计结果。</returns>
        Public Function Statistics() As BrendaStatistics
            Dim result As New BrendaStatistics With {
                .Format = Format.ToString(),
                .Release = Release,
                .EnzymeCount = Enzymes.Count
            }

            Dim accessions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim warnings As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
            Dim proteins As Integer = 0

            For Each record As BrendaEnzymeRecord In Enzymes
                If record Is Nothing Then Continue For

                If record.Proteins IsNot Nothing Then
                    proteins += record.Proteins.Length

                    For Each protein As BrendaProtein In record.Proteins
                        If protein IsNot Nothing AndAlso Not String.IsNullOrEmpty(protein.Accession) Then
                            Call accessions.Add(protein.Accession)
                        End If
                    Next
                End If

                For Each warning As String In If(record.Warnings, New String() {})
                    Call countWarning(warnings, warning)
                Next

                If record.Measurements IsNot Nothing Then
                    For Each item As BrendaMeasurement In record.Measurements
                        If item Is Nothing Then Continue For

                        Select Case item.Kind
                            Case BrendaMeasurementKind.TurnoverNumber
                                result.TurnoverCount += 1
                                If item.IsValid Then result.ValidTurnoverCount += 1
                            Case BrendaMeasurementKind.Km
                                result.KmCount += 1
                                If item.IsValid Then result.ValidKmCount += 1
                            Case BrendaMeasurementKind.SpecificActivity
                                result.SpecificActivityCount += 1
                                If item.IsValid Then result.ValidSpecificActivityCount += 1
                            Case BrendaMeasurementKind.KcatKm
                                result.KcatKmCount += 1
                            Case BrendaMeasurementKind.MolecularWeight
                                result.MolecularWeightCount += 1
                        End Select

                        If Not String.IsNullOrEmpty(item.Warning) Then
                            Call countWarning(warnings, $"{item.Kind}: {item.Warning}")
                        End If
                    Next
                End If

                Select Case record.DirectionOf()
                    Case 1
                        result.IrreversibleCount += 1
                    Case 0
                        result.ReversibleCount += 1
                    Case Else
                        result.UnknownDirectionCount += 1
                End Select
            Next

            result.ProteinCount = proteins
            result.AccessionCount = accessions.Count
            result.Warnings = warnings.OrderByDescending(Function(kv) kv.Value) _
                .Take(20) _
                .Select(Function(kv) $"{kv.Value,8} x {kv.Key}") _
                .ToArray()

            Return result
        End Function

        Private Sub countWarning(warnings As Dictionary(Of String, Integer), warning As String)
            If String.IsNullOrEmpty(warning) Then Return

            Dim count As Integer = 0

            If warnings.TryGetValue(warning, count) Then
                warnings(warning) = count + 1
            Else
                warnings(warning) = 1
            End If
        End Sub

        ''' <summary>返回数据库的可读摘要。</summary>
        ''' <returns>包含版本与条目数量的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"BRENDA {Release} ({Format}) {Enzymes.Count} EC entries"
        End Function

    End Class

    ''' <summary>
    ''' BRENDA 数据集的统计摘要。
    ''' </summary>
    Public Class BrendaStatistics

        ''' <summary>数据来源格式。</summary>
        Public Property Format As String

        ''' <summary>发布版本。</summary>
        Public Property Release As String

        ''' <summary>EC 条目数量。</summary>
        Public Property EnzymeCount As Integer

        ''' <summary>蛋白质条目数量。</summary>
        Public Property ProteinCount As Integer

        ''' <summary>带 UniProt 登录号的唯一蛋白数量。</summary>
        Public Property AccessionCount As Integer

        ''' <summary>turnover number 条目数量（含无效值）。</summary>
        Public Property TurnoverCount As Integer

        ''' <summary>数值可用的 turnover number 数量。</summary>
        Public Property ValidTurnoverCount As Integer

        ''' <summary>Km 条目数量（含无效值）。</summary>
        Public Property KmCount As Integer

        ''' <summary>数值可用的 Km 数量。</summary>
        Public Property ValidKmCount As Integer

        ''' <summary>比活条目数量。</summary>
        Public Property SpecificActivityCount As Integer

        ''' <summary>数值可用的比活数量。</summary>
        Public Property ValidSpecificActivityCount As Integer

        ''' <summary>kcat/Km 条目数量。</summary>
        Public Property KcatKmCount As Integer

        ''' <summary>分子量条目数量。</summary>
        Public Property MolecularWeightCount As Integer

        ''' <summary>可判定为不可逆反应的 EC 数量。</summary>
        Public Property IrreversibleCount As Integer

        ''' <summary>可判定为可逆反应的 EC 数量。</summary>
        Public Property ReversibleCount As Integer

        ''' <summary>方向未标注的 EC 数量。</summary>
        Public Property UnknownDirectionCount As Integer

        ''' <summary>出现频次最高的告警。</summary>
        Public Property Warnings As String() = New String() {}

        ''' <summary>把统计摘要渲染为多行文本。</summary>
        ''' <returns>包含各字段计数的文本。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"release            : {Release}")
            Call sb.AppendLine($"format             : {Format}")
            Call sb.AppendLine($"EC entries         : {EnzymeCount}")
            Call sb.AppendLine($"proteins           : {ProteinCount} (with accession {AccessionCount})")
            Call sb.AppendLine($"turnover numbers   : {TurnoverCount} (valid {ValidTurnoverCount})")
            Call sb.AppendLine($"Km values          : {KmCount} (valid {ValidKmCount})")
            Call sb.AppendLine($"specific activity  : {SpecificActivityCount} (valid {ValidSpecificActivityCount})")
            Call sb.AppendLine($"kcat/Km values     : {KcatKmCount}")
            Call sb.AppendLine($"molecular weights  : {MolecularWeightCount}")
            Call sb.AppendLine($"direction          : irreversible={IrreversibleCount} reversible={ReversibleCount} " &
                               $"unknown={UnknownDirectionCount}")

            If Warnings IsNot Nothing AndAlso Warnings.Length > 0 Then
                Call sb.AppendLine("top warnings:")

                For Each warning As String In Warnings
                    Call sb.AppendLine("  " & warning)
                Next
            End If

            Return sb.ToString()
        End Function

        ''' <summary>返回摘要的单行形式。</summary>
        ''' <returns>包含条目数量与有效 kcat 数量的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"EC={EnzymeCount} proteins={ProteinCount} kcat={ValidTurnoverCount}/{TurnoverCount} " &
                   $"Km={ValidKmCount}/{KmCount}"
        End Function

    End Class

End Namespace
