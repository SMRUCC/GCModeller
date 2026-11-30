Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Brenda

    ''' <summary>
    ''' BRENDA 纯文本（SwissProt 风格）格式的读取器。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 文件以 <c>///</c> 分隔 EC 条目，条目内的字段行固定为 <c>TAG\t值</c>，行首为空白/TAB 的行是
    ''' 上一条字段的续行（BRENDA 会把长文献列表折行）。字段内的 <c>#N#</c> 是蛋白质编号、
    ''' <c>{...}</c> 是字段专用信息、<c>(...)</c> 是注释、<c>&lt;...&gt;</c> 是文献编号。
    ''' </para>
    ''' <para>
    ''' 与 <see cref="BrendaJsonStreamReader"/> 共享 <see cref="BrendaValueSyntax"/> 的全部语法规则，
    ''' 因此两种格式产出的 <see cref="BrendaEnzymeRecord"/> 可以直接比较，用于交叉校验。
    ''' </para>
    ''' </remarks>
    Public Class BrendaTextReader

        ''' <summary>字段行的标签：大写字母开头，允许数字、下划线与斜杠。</summary>
        Private ReadOnly tagPattern As New Regex("^[A-Z][A-Z0-9_/]*$", RegexOptions.Compiled)

        ''' <summary>UniProt 登录号的特征：6 ~ 10 位大写字母或数字。</summary>
        Private ReadOnly accessionPattern As New Regex("^[A-Z0-9]{6,10}$", RegexOptions.Compiled)

        ''' <summary>PR 行中的大括号附加信息。</summary>
        Private ReadOnly bracePattern As New Regex("\{([^}]*)\}", RegexOptions.Compiled)

        ''' <summary>RF 行开头的文献编号。</summary>
        Private ReadOnly leadingIntegerPattern As New Regex("^\s*(?<id>\d+)\s*(?<rest>.*)$", RegexOptions.Compiled)

        ''' <summary>每产出多少个条目输出一次进度日志。</summary>
        Private Const ProgressInterval As Integer = 500

        ''' <summary>文本文件路径。</summary>
        Public ReadOnly Property Path As String

        ''' <summary>创建一个 TXT 读取器。</summary>
        ''' <param name="path">BRENDA TXT 文件路径。</param>
        Public Sub New(path As String)
            Me.Path = path
        End Sub

        ''' <summary>读取文件头部的发布版本（<c>BR</c> 字段）。</summary>
        ''' <returns>发布版本号；未找到时返回空字符串。</returns>
        Public Function ReadRelease() As String
            If Not File.Exists(Path) Then Return ""

            Using reader As New StreamReader(Path, Encoding.UTF8, detectEncodingFromByteOrderMarks:=True)
                For i As Integer = 1 To 50
                    Dim line As String = reader.ReadLine()

                    If line Is Nothing Then Exit For
                    If line.StartsWith("BR" & ControlChars.Tab, StringComparison.Ordinal) Then
                        Return line.Substring(3).Trim()
                    End If
                Next
            End Using

            Return ""
        End Function

        ''' <summary>逐条解析并产出统一领域模型。</summary>
        ''' <param name="take">最多产出多少条；小于等于 0 表示不限。</param>
        ''' <param name="filter">可选的 EC 号过滤条件。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>酶记录序列。</returns>
        Public Iterator Function ReadRecords(Optional take As Integer = 0,
                                             Optional filter As Func(Of String, Boolean) = Nothing,
                                             Optional log As Action(Of String) = Nothing) As IEnumerable(Of BrendaEnzymeRecord)
            If Not File.Exists(Path) Then
                Call log?.Invoke($"BRENDA text file not found: {Path}")
                Return
            End If

            Dim produced As Integer = 0

            Using reader As New StreamReader(Path, Encoding.UTF8, detectEncodingFromByteOrderMarks:=True)
                Dim block As New List(Of String)
                Dim line As String

                Do
                    line = reader.ReadLine()

                    If line Is Nothing Then

                        If block.Count > 0 Then
                            Dim tail As BrendaEnzymeRecord = mapBlock(block)

                            If tail IsNot Nothing Then
                                produced += 1

                                Yield tail
                            End If
                        End If

                        Exit Do
                    End If

                    If line.StartsWith("///", StringComparison.Ordinal) Then
                        If block.Count > 0 Then
                            Dim record As BrendaEnzymeRecord = mapBlock(block)

                            Call block.Clear()

                            If record IsNot Nothing Then
                                If filter Is Nothing OrElse filter(record.Id) Then
                                    produced += 1

                                    If produced Mod ProgressInterval = 0 Then
                                        Call log?.Invoke($"txt: produced {produced} entries")
                                    End If

                                    Yield record

                                    If take > 0 AndAlso produced >= take Then Return
                                End If
                            End If
                        End If
                    Else
                        Call block.Add(line)
                    End If
                Loop
            End Using
        End Function

        ''' <summary>把一个 EC 段落的多行文本映射为酶记录。</summary>
        ''' <param name="lines">该段落的原始行。</param>
        ''' <returns>酶记录；没有 <c>ID</c> 字段时返回 <c>Nothing</c>。</returns>
        Private Function mapBlock(lines As List(Of String)) As BrendaEnzymeRecord
            Dim merged As List(Of String) = mergeContinuations(lines)
            Dim record As New BrendaEnzymeRecord With {.Source = "txt"}

            Dim reactions As New List(Of String)
            Dim proteins As New List(Of BrendaProtein)
            Dim measurements As New List(Of BrendaMeasurement)
            Dim entries As New List(Of BrendaReactionEntry)
            Dim references As New List(Of BrendaReference)
            Dim warnings As New List(Of String)

            For Each raw As String In merged
                Dim tab As Integer = raw.IndexOf(ControlChars.Tab)

                If tab <= 0 Then Continue For

                Dim tag As String = raw.Substring(0, tab).Trim()
                Dim value As String = raw.Substring(tab + 1).Trim()

                If Not tagPattern.IsMatch(tag) Then Continue For

                Select Case tag
                    Case "ID"
                        record.Id = value
                    Case "RN"
                        record.RecommendedName = value
                    Case "SY"
                        record.SystematicName = value
                    Case "RE"
                        Call reactions.Add(value)
                    Case "PR"
                        Dim protein As BrendaProtein = parseProtein(value, warnings)

                        If protein IsNot Nothing Then
                            Call proteins.Add(protein)
                        End If
                    Case "TN"
                        Call addMeasurement(measurements, BrendaMeasurementKind.TurnoverNumber, value)
                    Case "KM"
                        Call addMeasurement(measurements, BrendaMeasurementKind.Km, value)
                    Case "SA"
                        Call addMeasurement(measurements, BrendaMeasurementKind.SpecificActivity, value)
                    Case "KKM"
                        Call addMeasurement(measurements, BrendaMeasurementKind.KcatKm, value)
                    Case "MW"
                        Call addMeasurement(measurements, BrendaMeasurementKind.MolecularWeight, value)
                    Case "SP"
                        Call addReactionEntry(entries, value, "substrates_products")
                    Case "NSP"
                        Call addReactionEntry(entries, value, "natural_substrates_products")
                    Case "RF"
                        Call addReference(references, value)
                End Select
            Next

            If String.IsNullOrWhiteSpace(record.Id) Then Return Nothing

            record.Reactions = reactions.ToArray()
            record.Proteins = proteins.ToArray()
            record.Measurements = measurements.ToArray()
            record.SubstrateProducts = entries.ToArray()
            record.References = references.ToArray()
            record.Warnings = warnings.ToArray()

            Return record
        End Function

        ''' <summary>
        ''' 把行首为空白或 TAB 的续行并入上一条字段行。
        ''' </summary>
        ''' <param name="lines">段落原始行。</param>
        ''' <returns>合并之后的字段行。</returns>
        Private Function mergeContinuations(lines As List(Of String)) As List(Of String)
            Dim merged As New List(Of String)(lines.Count)

            For Each line As String In lines
                If String.IsNullOrEmpty(line) Then Continue For

                Dim isContinuation As Boolean = Char.IsWhiteSpace(line(0))

                If isContinuation AndAlso merged.Count > 0 Then
                    merged(merged.Count - 1) = merged(merged.Count - 1) & " " & line.Trim()
                Else
                    Call merged.Add(line)
                End If
            Next

            Return merged
        End Function

        ''' <summary>解析 <c>PR</c> 行：编号、物种、UniProt 登录号与文献。</summary>
        Private Function parseProtein(value As String, warnings As List(Of String)) As BrendaProtein
            Dim ids As String() = Nothing
            Dim rest As String = Nothing

            If Not BrendaValueSyntax.TryTakeIdPrefix(value, ids, rest) Then
                Call warnings.Add($"protein line without id prefix: {value}")
                Return Nothing
            End If

            Dim accessions As New List(Of String)

            For Each match As Match In bracePattern.Matches(rest)
                For Each token As String In match.Groups(1).Value.Split({";"c, ","c}, StringSplitOptions.RemoveEmptyEntries)
                    Dim item As String = token.Trim()

                    If item.Length = 0 Then Continue For
                    If item.StartsWith("source", StringComparison.OrdinalIgnoreCase) Then Continue For
                    If accessionPattern.IsMatch(item) Then
                        Call accessions.Add(item)
                    End If
                Next
            Next

            Return New BrendaProtein With {
                .Id = ids(0),
                .Organism = BrendaValueSyntax.StripAnnotations(rest),
                .Source = If(accessions.Count > 0, "uniprot", ""),
                .Accessions = accessions.ToArray(),
                .References = BrendaValueSyntax.ExtractReferences(rest)
            }
        End Function

        ''' <summary>解析 <c>TN</c> / <c>KM</c> / <c>SA</c> / <c>KKM</c> / <c>MW</c> 行。</summary>
        Private Sub addMeasurement(list As List(Of BrendaMeasurement), kind As BrendaMeasurementKind, value As String)
            Dim ids As String() = Nothing
            Dim rest As String = Nothing

            If Not BrendaValueSyntax.TryTakeIdPrefix(value, ids, rest) Then
                ids = New String() {}
                rest = value
            End If

            ' TXT 里条件注释与文献编号仍混在值行中，交给语法层统一拆分
            Dim item As BrendaMeasurement = BrendaValueSyntax.CreateMeasurement(kind, rest, ids,
                                                                               BrendaValueSyntax.ExtractReferences(rest),
                                                                               extractComment(rest))
            Call list.Add(item)
        End Sub

        ''' <summary>解析 <c>SP</c> / <c>NSP</c> 行。</summary>
        Private Sub addReactionEntry(list As List(Of BrendaReactionEntry), value As String,
                                     source As String)
            Dim ids As String() = Nothing
            Dim rest As String = Nothing

            If Not BrendaValueSyntax.TryTakeIdPrefix(value, ids, rest) Then
                ids = New String() {}
                rest = value
            End If

            Dim entry As BrendaReactionEntry = BrendaValueSyntax.ParseEquation(rest, source)

            entry.ProteinIds = ids
            entry.References = BrendaValueSyntax.ExtractReferences(rest)
            entry.Comment = extractComment(rest)

            Call list.Add(entry)
        End Sub

        ''' <summary>解析 <c>RF</c> 行。TXT 中文献只有编号与自由文本，标题可能被折行。</summary>
        Private Sub addReference(list As List(Of BrendaReference), value As String)
            Dim rest As String = value
            Dim id As String = ""
            Dim match As Match = leadingIntegerPattern.Match(value)

            If match.Success Then
                id = match.Groups("id").Value
                rest = match.Groups("rest").Value
            End If

            Call list.Add(New BrendaReference With {
                .Id = id,
                .Title = rest.Trim()
            })
        End Sub

        ''' <summary>取出第一个圆括号注释的内容。</summary>
        Private Function extractComment(text As String) As String
            If String.IsNullOrWhiteSpace(text) Then Return ""

            Dim open As Integer = text.IndexOf("("c)

            If open < 0 Then Return ""

            Dim close As Integer = text.IndexOf(")"c, open + 1)

            If close < 0 Then Return text.Substring(open + 1).Trim()

            Return text.Substring(open + 1, close - open - 1).Trim()
        End Function

    End Class

End Namespace
