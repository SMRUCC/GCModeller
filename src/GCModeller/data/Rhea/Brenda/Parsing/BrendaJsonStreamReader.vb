Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Brenda

    ''' <summary>
    ''' BRENDA JSON 下载文件的流式读取器。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 全量文件约 677MB，单个 EC 条目最大约 10MB。<see cref="System.Text.Json.JsonDocument"/> 会把
    ''' 整份文档载入内存（数 GB），因此这里采用「花括号配平切片 + 单条反序列化」：顺序扫描字符流，
    ''' 用「是否在字符串内 / 是否转义 / 花括号深度」状态机把 <c>data</c> 下每个 EC 条目切成独立片段，
    ''' 内存峰值等于单条条目大小。
    ''' </para>
    ''' <para>
    ''' 状态机必须跳过字符串内部的 <c>{</c> 与 <c>}</c>：BRENDA 的 <c>value</c> 里大量出现
    ''' <c>{1-butanol}</c>、<c>{ir}</c> 这类大括号，朴素计数会把片段切坏。
    ''' 切片只依赖花括号深度、不依赖缩进，因此对压缩后的 JSON 同样有效。
    ''' </para>
    ''' </remarks>
    Public Class BrendaJsonStreamReader

        ''' <summary>根对象内 <c>data</c> 属性的深度。</summary>
        Private Const DataDepth As Integer = 2

        ''' <summary>单个 EC 对象所在的深度。</summary>
        Private Const EntryDepth As Integer = 3

        ''' <summary>每扫描多少个条目输出一次进度日志。</summary>
        Private Const ProgressInterval As Integer = 500

        Private ReadOnly headerPattern As New Regex(
            """release""\s*:\s*""(?<release>[^""]+)""|""version""\s*:\s*""(?<version>[^""]+)""",
            RegexOptions.Compiled)

        ''' <summary>JSON 文件路径。</summary>
        Public ReadOnly Property Path As String

        ''' <summary>字符缓冲区大小。</summary>
        Public Property BufferSize As Integer = 65536

        ''' <summary>创建一个流式读取器。</summary>
        ''' <param name="path">BRENDA JSON 文件路径。</param>
        Public Sub New(path As String)
            Me.Path = path
        End Sub

        ''' <summary>
        ''' 读取文件头部的发布版本与 schema 版本。
        ''' </summary>
        ''' <param name="release">BRENDA 发布版本，例如 <c>2026.1</c>。</param>
        ''' <param name="version">schema 版本，例如 <c>2.0.0</c>。</param>
        Public Sub ReadHeader(ByRef release As String, ByRef version As String)
            release = ""
            version = ""

            If Not File.Exists(Path) Then Return

            Using stream As New FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                                           BufferSize, FileOptions.SequentialScan)
                Using reader As New StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks:=True)
                    Dim buffer As Char() = New Char(BufferSize - 1) {}
                    Dim readCount As Integer = reader.Read(buffer, 0, buffer.Length)

                    If readCount <= 0 Then Return

                    Dim head As String = New String(buffer, 0, readCount)

                    For Each match As Match In headerPattern.Matches(head)
                        If match.Groups("release").Success Then
                            release = match.Groups("release").Value
                        ElseIf match.Groups("version").Success Then
                            version = match.Groups("version").Value
                        End If
                    Next
                End Using
            End Using
        End Sub

        ''' <summary>
        ''' 逐个产出 <c>data</c> 下每个条目的原始 JSON 片段（形如 <c>{ "id": "1.1.1.1", ... }</c>）。
        ''' </summary>
        ''' <param name="take">最多产出多少条；小于等于 0 表示不限。</param>
        ''' <returns>单条 EC 条目的 JSON 文本。</returns>
        Public Iterator Function ReadRaw(Optional take As Integer = 0) As IEnumerable(Of String)
            Dim produced As Integer = 0

            Using stream As New FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                                           BufferSize, FileOptions.SequentialScan)
                Using reader As New StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks:=True)
                    Dim buffer As Char() = New Char(BufferSize - 1) {}
                    Dim depth As Integer = 0
                    Dim inString As Boolean = False
                    Dim escape As Boolean = False
                    Dim capture As StringBuilder = Nothing

                    Do
                        Dim readCount As Integer = reader.Read(buffer, 0, buffer.Length)

                        If readCount <= 0 Then Exit Do

                        For i As Integer = 0 To readCount - 1
                            Dim c As Char = buffer(i)

                            If inString Then
                                If escape Then
                                    escape = False
                                ElseIf c = "\"c Then
                                    escape = True
                                ElseIf c = """"c Then
                                    inString = False
                                End If

                                capture?.Append(c)
                                Continue For
                            End If

                            Select Case c
                                Case """"c
                                    inString = True
                                    capture?.Append(c)
                                Case "{"c
                                    depth += 1

                                    If depth = EntryDepth Then
                                        capture = New StringBuilder()
                                        capture.Append(c)
                                    Else
                                        capture?.Append(c)
                                    End If
                                Case "}"c
                                    If capture IsNot Nothing Then
                                        capture.Append(c)
                                    End If

                                    If depth = EntryDepth AndAlso capture IsNot Nothing Then
                                        Dim fragment As String = capture.ToString()

                                        capture = Nothing
                                        produced += 1

                                        Yield fragment

                                        If take > 0 AndAlso produced >= take Then Return
                                    End If

                                    depth -= 1
                                Case Else
                                    capture?.Append(c)
                            End Select
                        Next
                    Loop
                End Using
            End Using
        End Function

        ''' <summary>
        ''' 逐条解析并产出统一领域模型。
        ''' </summary>
        ''' <param name="take">最多产出多少条；小于等于 0 表示不限。</param>
        ''' <param name="filter">可选的 EC 号过滤条件（在反序列化之后应用）。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>酶记录序列。</returns>
        ''' <remarks>
        ''' 单条反序列化失败不会中断整体解析：异常被捕获、记入告警日志后继续下一条，
        ''' 保证上千条条目里个别脏数据不会毁掉整次运行。
        ''' </remarks>
        Public Iterator Function ReadRecords(Optional take As Integer = 0,
                                             Optional filter As Func(Of String, Boolean) = Nothing,
                                             Optional log As Action(Of String) = Nothing) As IEnumerable(Of BrendaEnzymeRecord)
            Dim produced As Integer = 0
            Dim scanned As Integer = 0

            For Each fragment As String In ReadRaw()
                scanned += 1

                If scanned Mod ProgressInterval = 0 Then
                    Call log?.Invoke($"json: scanned {scanned} entries, produced {produced}")
                End If

                Dim data As BrendaEnzymeData = Nothing
                Dim [error] As Exception = Nothing

                Try
                    data = fragment.LoadJSON(Of BrendaEnzymeData)(throwEx:=False, exception:=[error])
                Catch ex As Exception
                    [error] = ex
                End Try

                If data Is Nothing Then
                    Call log?.Invoke($"failed to deserialize BRENDA entry #{scanned}: {If([error]?.Message, "unknown error")}")
                    Continue For
                End If

                If filter IsNot Nothing AndAlso Not filter(data.id) Then
                    Continue For
                End If

                Yield BrendaJsonMapper.ToRecord(data)

                produced += 1

                If take > 0 AndAlso produced >= take Then Return
            Next
        End Function

    End Class

    ''' <summary>
    ''' 把 BRENDA JSON 的原始结构映射为统一领域模型。
    ''' </summary>
    Public Module BrendaJsonMapper

        ''' <summary>把单条 JSON 条目转换为酶记录。</summary>
        ''' <param name="data">JSON 反序列化得到的条目。</param>
        ''' <returns>统一领域模型。</returns>
        Public Function ToRecord(data As BrendaEnzymeData) As BrendaEnzymeRecord
            Dim record As New BrendaEnzymeRecord With {
                .Id = data.id,
                .RecommendedName = data.recommended_name,
                .SystematicName = data.systematic_name,
                .Source = "json"
            }

            record.Proteins = mapProteins(data.protein)
            record.Reactions = mapValues(data.reaction)
            record.SubstrateProducts = mapReactionEntries(data)
            record.Measurements = mapMeasurements(data)
            record.References = mapReferences(data.reference)

            Return record
        End Function

        Private Function mapProteins(source As Dictionary(Of String, ProteinData)) As BrendaProtein()
            If source Is Nothing OrElse source.Count = 0 Then Return New BrendaProtein() {}

            Dim list As New List(Of BrendaProtein)(source.Count)

            For Each item As KeyValuePair(Of String, ProteinData) In source
                Dim protein As ProteinData = item.Value

                If protein Is Nothing Then Continue For

                Call list.Add(New BrendaProtein With {
                    .Id = If(protein.id, item.Key),
                    .Organism = protein.organism,
                    .Source = protein.source,
                    .Accessions = If(protein.accessions, New String() {}),
                    .References = If(protein.references, New String() {}),
                    .Comment = protein.comment
                })
            Next

            Return list.ToArray()
        End Function

        Private Function mapValues(source As ValueData()) As String()
            If source Is Nothing Then Return New String() {}

            Return source.Where(Function(item) item IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(item.value)) _
                .Select(Function(item) item.value) _
                .ToArray()
        End Function

        Private Function mapReactionEntries(data As BrendaEnzymeData) As BrendaReactionEntry()
            Dim list As New List(Of BrendaReactionEntry)

            Call appendReactionEntries(list, data.natural_substrates_products, "natural_substrates_products")
            Call appendReactionEntries(list, data.substrates_products, "substrates_products")

            ' 若没有任何逐底物记录，退化为使用 EC 级官方反应方程，此时方向未知
            If list.Count = 0 Then
                For Each equation As String In mapValues(data.reaction)
                    Dim entry As BrendaReactionEntry = BrendaValueSyntax.ParseEquation(equation, "reaction")

                    entry.ProteinIds = New String() {}

                    Call list.Add(entry)
                Next
            End If

            Return list.ToArray()
        End Function

        Private Sub appendReactionEntries(list As List(Of BrendaReactionEntry),
                                          source As ValueData(), sourceName As String)
            If source Is Nothing Then Return

            For Each item As ValueData In source
                If item Is Nothing OrElse String.IsNullOrWhiteSpace(item.value) Then Continue For

                Dim entry As BrendaReactionEntry = BrendaValueSyntax.ParseEquation(item.value, sourceName)

                entry.ProteinIds = If(item.proteins, New String() {})
                entry.References = If(item.references, New String() {})
                entry.Comment = item.comment

                Call list.Add(entry)
            Next
        End Sub

        Private Function mapMeasurements(data As BrendaEnzymeData) As BrendaMeasurement()
            Dim list As New List(Of BrendaMeasurement)

            Call appendMeasurements(list, data.turnover_number, BrendaMeasurementKind.TurnoverNumber)
            Call appendMeasurements(list, data.km_value, BrendaMeasurementKind.Km)
            Call appendMeasurements(list, data.specific_activity, BrendaMeasurementKind.SpecificActivity)
            Call appendMeasurements(list, data.kcat_km_value, BrendaMeasurementKind.KcatKm)
            Call appendMeasurements(list, data.molecular_weight, BrendaMeasurementKind.MolecularWeight)

            Return list.ToArray()
        End Function

        Private Sub appendMeasurements(list As List(Of BrendaMeasurement), source As ValueData(),
                                       kind As BrendaMeasurementKind)
            If source Is Nothing Then Return

            For Each item As ValueData In source
                If item Is Nothing OrElse String.IsNullOrWhiteSpace(item.value) Then Continue For

                Call list.Add(BrendaValueSyntax.CreateMeasurement(kind, item.value,
                                                                  item.proteins,
                                                                  item.references,
                                                                  item.comment))
            Next
        End Sub

        Private Function mapReferences(source As Dictionary(Of String, ReferenceData)) As BrendaReference()
            If source Is Nothing OrElse source.Count = 0 Then Return New BrendaReference() {}

            Dim list As New List(Of BrendaReference)(source.Count)

            For Each item As KeyValuePair(Of String, ReferenceData) In source
                Dim reference As ReferenceData = item.Value

                If reference Is Nothing Then Continue For

                Call list.Add(New BrendaReference With {
                    .Id = If(reference.id, item.Key),
                    .Title = reference.title,
                    .Authors = If(reference.authors, New String() {}),
                    .Journal = reference.journal,
                    .Year = reference.YearText,
                    .Vol = reference.vol,
                    .Pages = reference.pages,
                    .Pmid = reference.PmidText
                })
            Next

            Return list.ToArray()
        End Function

    End Module

End Namespace
