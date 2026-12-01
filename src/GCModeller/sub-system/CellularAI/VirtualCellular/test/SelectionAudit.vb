Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner

''' <summary>
''' 通用选择器与元数据访问的审计（<b>纯内存、无 IO</b>）。
''' </summary>
''' <remarks>
''' <para>
''' 覆盖四类事实：
''' </para>
''' <list type="number">
''' <item><description>算子语义：等值 / 不等 / 集合 / 缺失 / 通配，全部忽略大小写；</description></item>
''' <item><description>命名与可追溯：缺省 <c>{field}_{value}</c>、文件名安全化、<c>Text</c> 往返；</description></item>
''' <item><description>非法语法必须 fail-fast（空文本、无算子、空字段、空取值、空集合）；</description></item>
''' <item><description>元数据访问是<b>列无关</b>的：任意列名都能枚举、去重、分组、交叉统计、过滤。</description></item>
''' </list>
''' <para>
''' 这里的列名（<c>donor</c> / <c>phase</c> / <c>site</c>）刻意选用<b>与任何具体场景都无关</b>的
''' 中性名称——如果算法偷偷内置了某个字段语义，这一组断言就会失败。
''' </para>
''' </remarks>
Public Module SelectionAudit

    Private Const ReportName As String = "virtualcellular-selection-report.json"

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, ReportName)

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 4096
        Call DebugAudit.Mark("virtualcellular selection audit started")

        Try
            Call CheckOperators()
            Call CheckNaming()
            Call CheckSyntaxErrors()
            Call CheckMetadata()
            Call CheckContrast()
        Catch ex As Exception
            Call DebugAudit.Mark("selection.crash", ex.ToString())
            DebugAudit.Test(False, $"the selection audit should not throw: {ex.Message}")
        Finally
            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")
        End Try

        Return DebugAudit.FailureCount
    End Function

#Region "operators"

    Private Sub CheckOperators()
        ' ---- 等值 ----
        Dim equals_ As Selection = Selection.Parse("donor==D1")

        DebugAudit.Test(equals_.[Operator] = SelectionOperator.Equals, "a==b parses as equality")
        Call Expect(equals_, "D1", True, "equality hits the exact value")
        Call Expect(equals_, "d1", True, "equality ignores case")
        Call Expect(equals_, "  D1  ", True, "equality trims the padding")
        Call Expect(equals_, "D2", False, "equality rejects another value")
        Call Expect(equals_, Nothing, False, "equality does not match a missing value")

        ' ---- 等值别名（冒号）----
        Dim alias_ As Selection = Selection.Parse("donor:D1")

        DebugAudit.Test(alias_.[Operator] = SelectionOperator.Equals, "a:b is an alias of a==b")
        Call Expect(alias_, "D1", True, "the colon alias hits the same value")

        ' ---- 不等（缺失值视为不等成立）----
        Dim notEquals As Selection = Selection.Parse("donor!=D1")

        DebugAudit.Test(notEquals.[Operator] = SelectionOperator.NotEquals, "a!=b parses as inequality")
        Call Expect(notEquals, "D2", True, "inequality hits another value")
        Call Expect(notEquals, "D1", False, "inequality rejects the same value")
        Call Expect(notEquals, "NA", True, "inequality treats a missing value as 'not equal'")

        ' ---- 集合 ----
        Dim set_ As Selection = Selection.Parse("phase in (I,II)")

        DebugAudit.Test(set_.[Operator] = SelectionOperator.In, "a in (..) parses as a set")
        Call Expect(set_, "II", True, "the set is case insensitive (II)")
        Call Expect(set_, "ii", True, "the set is case insensitive (ii)")
        Call Expect(set_, "III", False, "the set is exact, not a prefix match (III)")
        Call Expect(set_, "", False, "a missing value is not in the set")
        Call Expect(set_, "NA", False, "an NA value is not in the set")

        Dim setMissing As Selection = Selection.Parse("phase in (II,<missing>)")

        Call Expect(setMissing, "NA", True, "a set may carry the missing token")
        Call Expect(setMissing, "II", True, "a set with the missing token still hits real values")

        ' ---- 缺失 / 有值 ----
        Dim missing As Selection = Selection.Parse("phase==<missing>")
        Dim present As Selection = Selection.Parse("phase!=<missing>")

        DebugAudit.Test(missing.[Operator] = SelectionOperator.Missing, "==<missing> parses as the missing operator")
        DebugAudit.Test(present.[Operator] = SelectionOperator.Present, "!=<missing> parses as the present operator")

        For Each token As String In {"", "NA", "n/a", "null", "Unknown", "-", "   "}
            Call Expect(missing, token, True, $"the missing operator accepts '{token}'")
            Call Expect(present, token, False, $"the present operator rejects '{token}'")
        Next

        Call Expect(missing, "II", False, "the missing operator rejects a real value")
        Call Expect(present, "II", True, "the present operator accepts a real value")

        ' ---- 通配（替代原先"硬编码罗马数字亚期"的做法）----
        Dim glob As Selection = Selection.Parse("phase~IV*")

        DebugAudit.Test(glob.[Operator] = SelectionOperator.Glob, "a~pattern parses as a glob")
        Call Expect(glob, "IV", True, "the prefix pattern hits the bare value")
        Call Expect(glob, "IVB", True, "the prefix pattern hits the first sub-label")
        Call Expect(glob, "ivc", True, "the prefix pattern is case insensitive")
        Call Expect(glob, "III", False, "the prefix pattern does not hit a shorter label")
        Call Expect(glob, "II", False, "the prefix pattern does not hit an unrelated label")
        Call Expect(glob, "", False, "the prefix pattern does not hit a missing value")

        DebugAudit.Test(Selection.Wildcard("A549", "A*"), "the wildcard supports a trailing star")
        DebugAudit.Test(Selection.Wildcard("A549", "A?49"), "the wildcard supports a single-character placeholder")
        DebugAudit.Test(Selection.Wildcard("A549", "*549"), "the wildcard supports a leading star")
        DebugAudit.Test(Not Selection.Wildcard("A549", "B*"), "the wildcard rejects a different prefix")
        DebugAudit.Test(Selection.Wildcard("anything", "*"), "a bare star matches everything")

        ' ---- 确定性：同一文本解析两次结果一致 ----
        Dim again As Selection = Selection.Parse("phase in (I,II)")

        Call DebugAudit.AreEqual(set_.Text, again.Text, "parsing the same text twice yields the same text form")
        Call DebugAudit.AreEqual(set_.Name, again.Name, "parsing the same text twice yields the same name")

        ' ---- Text 往返 ----
        For Each text As String In {"donor==D1", "donor!=D1", "phase in (I,II)", "phase==<missing>", "phase~IV*"}
            Dim first As Selection = Selection.Parse(text)
            Dim second As Selection = Selection.Parse(first.Text)

            Call DebugAudit.AreEqual(first.[Operator], second.[Operator], $"'{text}' survives a text round trip (operator)")
            Call DebugAudit.Mark($"selection.roundtrip[{text}]", first.Text)
        Next
    End Sub

    Private Sub Expect(selection As Selection, value As String, expected As Boolean, message As String)
        Call DebugAudit.AreEqual(expected, selection.Matches(value), message)
    End Sub

#End Region

#Region "naming"

    Private Sub CheckNaming()
        Call DebugAudit.AreEqual("explicit", Selection.Parse("donor==D1", "explicit").Name,
                                 "an explicit name always wins")
        Call DebugAudit.AreEqual("donor_D1", Selection.Parse("donor==D1").Name,
                                 "the default name is field_value")
        Call DebugAudit.AreEqual("phase_missing", Selection.Parse("phase==<missing>").Name,
                                 "the missing operator is named phase_missing")
        Call DebugAudit.AreEqual("phase_present", Selection.Parse("phase!=<missing>").Name,
                                 "the present operator is named phase_present")
        Call DebugAudit.AreEqual("phase_not_II", Selection.Parse("phase!=II").Name,
                                 "the inequality is named phase_not_value")
        Call DebugAudit.AreEqual("phase_I-II", Selection.Parse("phase in (I,II)").Name,
                                 "a set joins its values with a dash")
        Call DebugAudit.AreEqual("phase_IV", Selection.Parse("phase~IV*").Name,
                                 "the glob drops the wildcard from its name")

        ' 文件名安全化：上下文名会直接用作目录名
        Call DebugAudit.AreEqual("with_space_and_comma", Selection.Parse("donor==D1", "with space/and,comma").Name,
                                 "the explicit name is sanitised for file names")
        Call DebugAudit.AreEqual("a_b", Selection.Sanitize("a/b"), "the sanitiser replaces a slash")
        Call DebugAudit.AreEqual("selection", Selection.Sanitize(""), "an empty name falls back to a constant")
    End Sub

#End Region

#Region "syntax errors"

    Private Sub CheckSyntaxErrors()
        Call Throws("", "an empty selection text is rejected")
        Call Throws("   ", "a blank selection text is rejected")
        Call Throws("phase", "a selection without an operator is rejected")
        Call Throws("==value", "a selection without a field is rejected")
        Call Throws("phase==", "a selection without a value is rejected")
        Call Throws("phase in ()", "a selection with an empty set is rejected")
        Call Throws("phase in ( , )", "a selection with only blanks in the set is rejected")
    End Sub

    Private Sub Throws(text As String, message As String)
        Dim failed As Boolean = False

        Try
            Dim ignored As Selection = Selection.Parse(text)
        Catch ex As ArgumentException
            failed = True
        End Try

        DebugAudit.Test(failed, message)
    End Sub

#End Region

#Region "metadata"

    ''' <summary>构造一份与任何具体场景无关的元数据（列名中立）。</summary>
    Private Function Fixture() As CellMetadata
        Dim rows As New List(Of SampleInfo)

        Call rows.Add(Record("c1", "D1", "I", "left"))
        Call rows.Add(Record("c2", "D1", "II", "right"))
        Call rows.Add(Record("c3", "D2", "II", "left"))
        Call rows.Add(Record("c4", "D2", "NA", "right"))
        Call rows.Add(Record("c5", "D3", "", "left"))
        Call rows.Add(Record("c6", "D3", "III", "right"))

        Return New CellMetadata(rows)
    End Function

    Private Function Record(id As String, donor As String, phase As String, site As String) As SampleInfo
        Return New SampleInfo With {
            .ID = id,
            .sample_name = id,
            .sample_info = "fixture",
            .metadata = New Dictionary(Of String, String) From {
                {"donor", donor},
                {"phase", phase},
                {"site", site}
            }
        }
    End Function

    Private Sub CheckMetadata()
        Dim metadata As CellMetadata = Fixture()

        Call DebugAudit.AreEqual(6, metadata.Count, "the fixture holds six records")

        ' ---- 列枚举（动态）----
        Dim columns As String() = metadata.Columns

        Call DebugAudit.Mark("selection.columns", String.Join(",", columns))
        Call DebugAudit.Test(columns.Length = 6, $"the column list covers every column, got {columns.Length}")
        Call DebugAudit.AreEqual("ID", columns(0), "ID comes first")
        Call DebugAudit.AreEqual("sample_name", columns(1), "sample_name comes second")
        Call DebugAudit.AreEqual("sample_info", columns(2), "sample_info comes third")

        For Each name As String In {"donor", "phase", "site"}
            DebugAudit.Test(Array.IndexOf(columns, name) >= 0, $"the column '{name}' is discovered from the metadata dictionary")
        Next

        ' ---- 字段取值（大小写不敏感的回退查找）----
        Call DebugAudit.AreEqual("D1", metadata.Field("c1", "donor"), "a metadata column is reachable by name")
        Call DebugAudit.AreEqual("D1", metadata.Field("c1", "DONOR"), "the column lookup is case insensitive")
        Call DebugAudit.AreEqual("c1", metadata.Field("c1", "ID"), "the strongly typed columns stay reachable")
        DebugAudit.Test(metadata.Field("nope", "donor") Is Nothing, "an unknown barcode has no field value")

        ' ---- 去重 ----
        Dim phases As String() = metadata.DistinctValues("phase")

        Call DebugAudit.Mark("selection.phases", String.Join(",", phases))
        Call DebugAudit.AreEqual(4, phases.Length, "the distinct values drop blanks and duplicates")
        Call DebugAudit.AreEqual("I", phases(0), "the distinct values keep the first-appearance order")

        ' ---- 选择器过滤（全表 / 子集）----
        Dim phaseII As Selection = Selection.Parse("phase==II")

        Call DebugAudit.AreEqual(2, metadata.BarcodesWhere(phaseII).Length, "a single selection filters the whole table")
        Call DebugAudit.AreEqual(1, metadata.BarcodesWhere({phaseII, Selection.Parse("site==left")}).Length,
                                 "two selections are ANDed")
        Call DebugAudit.AreEqual(0, metadata.BarcodesWhere({phaseII, Selection.Parse("site==nowhere")}).Length,
                                 "a selection that matches nothing yields an empty axis")

        Dim cells As String() = {"c1", "c2", "c3", "c4"}

        Call DebugAudit.AreEqual(2, metadata.Filter(cells, {phaseII}).Length, "the subset filter keeps the order and the hits")
        DebugAudit.Test(metadata.Filter(cells, {phaseII})(0) = "c2", "the subset filter keeps the input order")
        Call DebugAudit.AreEqual(4, metadata.Filter(cells, Nothing).Length, "no selection means no filtering")

        ' ---- 分组 ----
        Dim donors As Dictionary(Of String, String()) = metadata.GroupMembers("donor")

        Call DebugAudit.AreEqual(3, donors.Count, "the grouping yields one entry per distinct value")
        Call DebugAudit.AreEqual(2, donors("D1").Length, "the grouping keeps every member in table order")

        ' ---- 交叉统计（列集由调用方给出）----
        Dim crossTab As String = metadata.CrossTab({"phase", "site"})
        Dim lines As String() = crossTab.Split({ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)

        Call DebugAudit.Mark("selection.crosstab_lines", lines.Length)
        Call DebugAudit.AreEqual("phase" & vbTab & "site" & vbTab & "cells", lines(0), "the cross tab header is built from the given columns")
        DebugAudit.Test(lines.Length = 7, $"the cross tab has one line per combination, got {lines.Length - 1}")

        ' ---- 缺失值白名单（数据清洗约定，与列含义无关）----
        For Each token As String In {"", "NA", "N/A", "NaN", "NULL", "unknown", "-"}
            DebugAudit.Test(CellMetadata.IsMissingValue(token), $"'{token}' is a missing token")
        Next

        DebugAudit.Test(Not CellMetadata.IsMissingValue("I"), "a real label is not a missing token")

        ' ---- 缺少元数据的 barcode ----
        Call DebugAudit.AreEqual(1, metadata.MissingBarcodes({"c1", "ghost"}).Length,
                                 "an unknown barcode is reported as missing metadata")
    End Sub

#End Region

#Region "contrast"

    Private Sub CheckContrast()
        Dim pair As ContrastSpec = ContrastSpec.Parse("phase==II>phase==<missing>")

        DebugAudit.Test(pair.[Case] IsNot Nothing AndAlso pair.Control IsNot Nothing, "a contrast keeps both sides")
        Call DebugAudit.AreEqual("phase_II_vs_phase_missing", pair.Name,
                                 "the default contrast name is case_vs_control")

        Dim named As ContrastSpec = ContrastSpec.Parse("advance=phase==II;phase==<missing>")

        Call DebugAudit.AreEqual("advance", named.Name, "the name= prefix names the contrast")
        Call DebugAudit.AreEqual("advance=phase==II;phase==<missing>", named.Text,
                                 "the contrast keeps its original text for the manifest")

        Dim reversed As ContrastSpec = ContrastSpec.Parse("phase==I;phase==<missing>")

        Call DebugAudit.AreEqual("phase_I_vs_phase_missing", reversed.Name,
                                 "the semicolon form derives the same kind of name")

        ' 对照组缺省时回退到装配层的参考组
        Dim fallback As Selection = Selection.Parse("phase==<missing>")
        Dim inherited As New ContrastSpec With {.Name = "inherited", .[Case] = Selection.Parse("phase==II")}

        DebugAudit.Test(ReferenceEquals(inherited.Resolve(fallback), fallback),
                        "a contrast without a control falls back to the reference selection")
        DebugAudit.Test(ReferenceEquals(named.Resolve(fallback), named.Control),
                        "an explicit control always wins over the reference")

        ' 非法语法
        Dim failed As Boolean = False

        Try
            Dim ignored As ContrastSpec = ContrastSpec.Parse("phase==II")
        Catch ex As ArgumentException
            failed = True
        End Try

        DebugAudit.Test(failed, "a contrast without both sides is rejected")
    End Sub

#End Region

End Module
