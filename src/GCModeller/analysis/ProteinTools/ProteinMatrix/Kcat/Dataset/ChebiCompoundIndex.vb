Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.Text.Xml.Models
Imports SMRUCC.genomics.foundation.OBO_Foundry.IO.Models

Namespace Kcat.Dataset

    ''' <summary>
    ''' ChEBI 本体中「化合物名称 → SMILES」的索引。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 数据源是 260MB 级别的 <c>chebi.obo</c>；SMILES 存放在
    ''' <c>property_value: chemrof:smiles_string "..." xsd:string</c> 行里，
    ''' 而 <c>BasicTerm</c> 只暴露 id/name/def/is_a/namespace，因此必须走
    ''' <see cref="RawTerm.GetData"/> 读取原始字段。
    ''' </para>
    ''' <para>
    ''' BRENDA 的化合物命名与 ChEBI 不完全一致（希腊字母、正负号、括号、空格），
    ''' 因此这里维护两级索引：<c>exact</c> 是原样小写键，<c>loose</c> 是归一化键。
    ''' 查询先精确后归一化，仍未命中则记入 <see cref="Unmatched"/> 供人工补全。
    ''' </para>
    ''' <para>
    ''' <see cref="OBOFile.GetRawTerms"/> 首次遍历会把全部 term 缓存在内存中，
    ''' 所以解析一次之后必须把紧凑索引写入 TSV 缓存，后续运行直接读缓存。
    ''' </para>
    ''' </remarks>
    Public Class ChebiCompoundIndex

        ''' <summary>缓存文件的格式版本，版本不匹配时强制重建。</summary>
        Public Const CacheVersion As String = "chebi-smiles-v1"

        ''' <summary>每解析多少个 term 输出一次进度。</summary>
        Private Const ProgressInterval As Integer = 50000

        Private ReadOnly exact As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private ReadOnly loose As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private ReadOnly misses As New HashSet(Of String)(StringComparer.Ordinal)

        ''' <summary>索引对应的 ChEBI 数据版本（obo 头部 <c>data-version</c>）。</summary>
        Public Property Version As String = ""

        ''' <summary>精确索引的条目数量。</summary>
        Public ReadOnly Property Count As Integer
            Get
                Return exact.Count
            End Get
        End Property

        ''' <summary>归一化索引的条目数量。</summary>
        Public ReadOnly Property LooseCount As Integer
            Get
                Return loose.Count
            End Get
        End Property

        ''' <summary>已经查询过但没有命中的化合物名称。</summary>
        Public ReadOnly Property Unmatched As String()
            Get
                Return misses.OrderBy(Function(item) item, StringComparer.Ordinal).ToArray()
            End Get
        End Property

        ''' <summary>索引是否已经装载了内容。</summary>
        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return exact.Count = 0
            End Get
        End Property

        ''' <summary>
        ''' 查询化合物名称对应的 SMILES。
        ''' </summary>
        ''' <param name="name">BRENDA 中的化合物名称。</param>
        ''' <param name="smiles">命中的 SMILES。</param>
        ''' <param name="method">命中方式：<c>exact</c> 或 <c>loose</c>。</param>
        ''' <returns>是否命中。</returns>
        Public Function TryGetSmiles(name As String, ByRef smiles As String, ByRef method As String) As Boolean
            smiles = Nothing
            method = Nothing

            If String.IsNullOrWhiteSpace(name) Then Return False

            Dim key As String = name.Trim().ToLowerInvariant()

            If key.Length = 0 Then Return False

            If exact.TryGetValue(key, smiles) Then
                method = "exact"
                Return True
            End If

            Dim looseKey As String = normalizeKey(name)

            If looseKey.Length > 0 AndAlso loose.TryGetValue(looseKey, smiles) Then
                method = "loose"
                Return True
            End If

            Call misses.Add(name.Trim())

            Return False
        End Function

        ''' <summary>
        ''' 把索引写入 TSV 缓存文件。
        ''' </summary>
        ''' <param name="cachePath">缓存文件路径，父目录会被自动创建。</param>
        Public Sub SaveCache(cachePath As String)
            If String.IsNullOrWhiteSpace(cachePath) Then Return

            Dim folder As String = Path.GetDirectoryName(Path.GetFullPath(cachePath))

            If Not String.IsNullOrEmpty(folder) Then
                Call Directory.CreateDirectory(folder)
            End If

            Using writer As New StreamWriter(cachePath, append:=False, encoding:=Encoding.UTF8)
                Call writer.WriteLine("#" & CacheVersion & ControlChars.Tab & Version)

                ' 精确键与归一化键都写出来，重建时无需再次归一化，保证两次运行结果一致
                For Each item As KeyValuePair(Of String, String) In exact
                    Call writer.WriteLine($"{item.Key}{ControlChars.Tab}{item.Value}{ControlChars.Tab}{normalizeKey(item.Key)}")
                Next
            End Using
        End Sub

        ''' <summary>
        ''' 装载索引：优先读缓存，缓存缺失或要求重建时解析 obo 文件。
        ''' </summary>
        ''' <param name="oboPath">ChEBI 的 obo 文件路径。</param>
        ''' <param name="cachePath">缓存文件路径；为空表示不落盘。</param>
        ''' <param name="rebuild">是否强制重新解析 obo。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>装载好的索引。</returns>
        Public Shared Function Load(oboPath As String, Optional cachePath As String = Nothing,
                                    Optional rebuild As Boolean = False,
                                    Optional log As Action(Of String) = Nothing) As ChebiCompoundIndex
            If String.IsNullOrWhiteSpace(oboPath) Then
                Throw New ArgumentException("ChEBI obo 路径不能为空", NameOf(oboPath))
            End If
            If Not File.Exists(oboPath) Then
                Throw New FileNotFoundException($"找不到 ChEBI obo 文件：{oboPath}", oboPath)
            End If

            If Not rebuild AndAlso Not String.IsNullOrWhiteSpace(cachePath) AndAlso File.Exists(cachePath) Then
                Dim cached As ChebiCompoundIndex = loadCache(cachePath, log)

                If cached IsNot Nothing AndAlso Not cached.IsEmpty Then
                    Return cached
                End If
            End If

            Dim index As ChebiCompoundIndex = parseObo(oboPath, log)

            If Not String.IsNullOrWhiteSpace(cachePath) Then
                Call log?.Invoke($"writing chebi index cache: {index.Count} entries -> {cachePath}")

                Try
                    Call index.SaveCache(cachePath)
                Catch ex As Exception
                    Call log?.Invoke($"failed to write the chebi cache: {ex.Message}")
                End Try
            End If

            Return index
        End Function

        ''' <summary>直接从 obo 文件解析索引。</summary>
        Private Shared Function parseObo(oboPath As String, log As Action(Of String)) As ChebiCompoundIndex
            Dim index As New ChebiCompoundIndex()
            Dim watch As Stopwatch = Stopwatch.StartNew()
            Dim scanned As Integer = 0
            Dim withSmiles As Integer = 0

            Call log?.Invoke($"parsing chebi obo: {oboPath}")

            Using obo As New OBOFile(oboPath)
                index.Version = If(obo.header Is Nothing, "", If(obo.header.DataVersion, ""))

                For Each term As RawTerm In obo.GetRawTerms()
                    scanned += 1

                    If scanned Mod ProgressInterval = 0 Then
                        Call log?.Invoke($"chebi: scanned {scanned} terms, indexed {withSmiles}")
                    End If

                    If Not String.Equals(term.type, "[Term]", StringComparison.OrdinalIgnoreCase) Then Continue For

                    Dim data As Dictionary(Of String, String()) = term.GetData()

                    If data Is Nothing Then Continue For

                    Dim smiles As String = smilesOf(data)

                    If String.IsNullOrWhiteSpace(smiles) Then Continue For

                    withSmiles += 1

                    ' 主名称优先，其次是 EXACT 作用域的同义名，最后才是其它同义名
                    Dim primary As String = firstOf(data, RawTerm.Key_name)

                    Call index.register(primary, smiles)

                    Dim synonyms As String() = Nothing

                    If data.TryGetValue(RawTerm.Key_synonym, synonyms) AndAlso synonyms IsNot Nothing Then
                        Call index.registerSynonyms(synonyms, smiles)
                    End If
                Next
            End Using

            watch.Stop()

            Call log?.Invoke($"chebi index built: {index.Count} exact / {index.LooseCount} loose entries, " &
                             $"{withSmiles} terms with smiles, {watch.ElapsedMilliseconds} ms")

            Return index
        End Function

        ''' <summary>从缓存文件装载索引。</summary>
        Private Shared Function loadCache(cachePath As String, log As Action(Of String)) As ChebiCompoundIndex
            Try
                Dim lines As String() = File.ReadAllLines(cachePath, Encoding.UTF8)

                If lines.Length = 0 Then Return Nothing

                Dim header As String() = lines(0).Split(ControlChars.Tab)

                If header.Length < 2 OrElse Not String.Equals(header(0).TrimStart("#"c), CacheVersion, StringComparison.Ordinal) Then
                    Call log?.Invoke($"chebi cache version mismatch, rebuilding: {cachePath}")
                    Return Nothing
                End If

                Dim index As New ChebiCompoundIndex With {.Version = header(1)}

                For i As Integer = 1 To lines.Length - 1
                    Dim line As String = lines(i)

                    If line.Length = 0 Then Continue For

                    Dim parts As String() = line.Split(ControlChars.Tab)

                    If parts.Length < 3 Then Continue For

                    Dim key As String = parts(0)
                    Dim smiles As String = parts(1)
                    Dim looseKey As String = parts(2)

                    If key.Length = 0 OrElse smiles.Length = 0 Then Continue For

                    If Not index.exact.ContainsKey(key) Then
                        index.exact(key) = smiles
                    End If
                    If looseKey.Length > 0 AndAlso Not index.loose.ContainsKey(looseKey) Then
                        index.loose(looseKey) = smiles
                    End If
                Next

                Call log?.Invoke($"chebi index loaded from cache: {index.Count} entries ({cachePath})")

                Return index
            Catch ex As Exception
                Call log?.Invoke($"failed to load the chebi cache, rebuilding: {ex.Message}")
                Return Nothing
            End Try
        End Function

        Private Sub register(name As String, smiles As String)
            If String.IsNullOrWhiteSpace(name) OrElse String.IsNullOrWhiteSpace(smiles) Then Return

            Dim key As String = name.Trim().ToLowerInvariant()

            If key.Length = 0 Then Return

            If Not exact.ContainsKey(key) Then
                exact(key) = smiles
            End If

            Dim looseKey As String = normalizeKey(name)

            If looseKey.Length > 0 AndAlso Not loose.ContainsKey(looseKey) Then
                loose(looseKey) = smiles
            End If
        End Sub

        Private Sub registerSynonyms(synonyms As String(), smiles As String)
            Dim exactScope As New List(Of String)
            Dim others As New List(Of String)

            For Each line As String In synonyms
                Dim scope As String = "RELATED"
                Dim name As String = synonymName(line, scope)

                If name.Length = 0 Then Continue For

                If String.Equals(scope, "EXACT", StringComparison.OrdinalIgnoreCase) Then
                    Call exactScope.Add(name)
                Else
                    Call others.Add(name)
                End If
            Next

            For Each name As String In exactScope
                Call register(name, smiles)
            Next
            For Each name As String In others
                Call register(name, smiles)
            Next
        End Sub

        ''' <summary>取出 <c>property_value</c> 中的 SMILES 字符串。</summary>
        Private Shared Function smilesOf(data As Dictionary(Of String, String())) As String
            Dim raw As String() = Nothing

            If Not data.TryGetValue(RawTerm.Key_property_value, raw) Then Return ""
            If raw Is Nothing OrElse raw.Length = 0 Then Return ""

            Dim parsed As Dictionary(Of String, NamedValue())

            Try
                ' 全限定名：data/Rhea 里也有一个全局的 TextParser 模块，避免解析歧义
                parsed = SMRUCC.genomics.foundation.OBO_Foundry.IO.Models.TextParser.ParsePropertyValues(raw)
            Catch ex As Exception
                Return ""
            End Try

            If parsed Is Nothing Then Return ""

            For Each item As KeyValuePair(Of String, NamedValue()) In parsed
                If Not item.Key.EndsWith("smiles_string", StringComparison.OrdinalIgnoreCase) Then Continue For

                Dim values As NamedValue() = item.Value

                If values Is Nothing OrElse values.Length = 0 Then Continue For

                ' Microsoft.VisualBasic.Text.Xml.Models.NamedValue 的值字段名是 text
                Dim value As String = CStr(values(0).text)

                If Not String.IsNullOrWhiteSpace(value) Then Return value.Trim()
            Next

            Return ""
        End Function

        Private Shared Function firstOf(data As Dictionary(Of String, String()), key As String) As String
            Dim values As String() = Nothing

            If Not data.TryGetValue(key, values) Then Return ""
            If values Is Nothing OrElse values.Length = 0 Then Return ""

            Return values(0).Trim()
        End Function

        ''' <summary>从 <c>synonym: "name" SCOPE [ref]</c> 行中取出名称与作用域。</summary>
        Private Shared Function synonymName(line As String, ByRef scope As String) As String
            scope = "RELATED"

            If String.IsNullOrWhiteSpace(line) Then Return ""

            Dim text As String = line.Trim()

            If Not text.StartsWith(""""c) Then Return ""

            Dim endQuote As Integer = text.IndexOf(""""c, 1)

            If endQuote <= 1 Then Return ""

            Dim name As String = text.Substring(1, endQuote - 1)
            Dim rest As String = text.Substring(endQuote + 1).Trim()
            Dim tokens As String() = rest.Split(New Char() {" "c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries)

            If tokens.Length > 0 Then
                scope = tokens(0).ToUpperInvariant()
            End If

            Return name
        End Function

        ''' <summary>
        ''' 生成用于模糊匹配的归一化键：大小写、希腊字母、正负号、空格与常见标点全部统一。
        ''' </summary>
        ''' <param name="name">化合物名称。</param>
        ''' <returns>归一化之后的键；输入为空时返回空字符串。</returns>
        Public Shared Function normalizeKey(name As String) As String
            If String.IsNullOrWhiteSpace(name) Then Return ""

            Dim sb As New StringBuilder(name.Length)

            For Each ch As Char In name.Trim().ToLowerInvariant()
                Select Case ch
                    Case "α"c : Call sb.Append("alpha")
                    Case "β"c : Call sb.Append("beta")
                    Case "γ"c : Call sb.Append("gamma")
                    Case "δ"c : Call sb.Append("delta")
                    Case "ε"c : Call sb.Append("epsilon")
                    Case "ω"c : Call sb.Append("omega")
                    Case "µ"c, "μ"c : Call sb.Append("u")
                    Case " "c, "-"c, "_"c, ","c, "."c, ";"c, ":"c,
                         "("c, ")"c, "["c, "]"c, "{"c, "}"c, "'"c, """"c,
                         "+"c, "/"c, "\"c, "*"c, "#"c, "@"c
                        ' 这些字符在 BRENDA 与 ChEBI 之间的写法差异最大，统一丢弃
                    Case Else
                        Call sb.Append(ch)
                End Select
            Next

            Return sb.ToString()
        End Function

        ''' <summary>返回索引的可读摘要。</summary>
        ''' <returns>包含条目数量与数据版本的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"chebi index v{Version}: {Count} exact / {LooseCount} loose"
        End Function

    End Class

End Namespace
