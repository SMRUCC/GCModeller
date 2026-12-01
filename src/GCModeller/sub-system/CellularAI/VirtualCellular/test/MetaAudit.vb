Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner

''' <summary>
''' 细胞元数据审计：<c>SampleInfo</c> 反序列化、列发现、按任意列分组 / 交叉统计 / 选择器过滤。
''' </summary>
''' <remarks>
''' <para>
''' 两种输入：
''' </para>
''' <list type="bullet">
''' <item><description>给定元数据 CSV 时直接审计真实数据（列名与取值完全由该文件决定）；</description></item>
''' <item><description>不给路径时写一份<b>中立列名</b>的临时 fixture（<c>donor</c> / <c>phase</c> / <c>site</c>），
''' 断言具体数值，适合快速回归。</description></item>
''' </list>
''' <para>
''' 这里刻意<b>不</b>断言任何"分期"、"组织类型"、"患者"语义：算法不认识这些词，
''' 只认"某列"与"某取值"。
''' </para>
''' </remarks>
Public Module MetaAudit

    Private Const ReportName As String = "virtualcellular-metadata-report.json"

    Public Function Run(Optional metaPathArg As String = Nothing) As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, ReportName)
        Dim temp As String = Nothing

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 4096
        Call DebugAudit.Mark("virtualcellular metadata audit started")

        Try
            Dim metaPath As String = metaPathArg
            Dim synthetic As Boolean = False

            If String.IsNullOrWhiteSpace(metaPath) OrElse Not File.Exists(metaPath) Then
                temp = Path.Combine(Path.GetTempPath(), $"vcell-meta-{Guid.NewGuid():N}.csv")
                Call WriteFixture(temp)
                metaPath = temp
                synthetic = True
            End If

            Call DebugAudit.Mark("metadata.path", metaPath)
            Call DebugAudit.Mark("metadata.synthetic", synthetic)

            Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
            Dim metadata As CellMetadata = CellMetadata.Load(metaPath)

            clock.Stop()
            Call DebugAudit.Mark("metadata.rows", metadata.Count)
            Call DebugAudit.Mark("metadata.elapsed_ms", clock.ElapsedMilliseconds)

            Call CheckMetadata(metadata, synthetic)
        Catch ex As Exception
            Call DebugAudit.Mark("metadata.crash", ex.ToString())
            DebugAudit.Test(False, $"the metadata audit should not throw unhandled exceptions: {ex.Message}")
        Finally
            If temp IsNot Nothing Then
                Try
                    Call File.Delete(temp)
                Catch
                    ' 清理失败不影响审计结果
                End Try
            End If

            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")
        End Try

        Return DebugAudit.FailureCount
    End Function

    Private Sub CheckMetadata(metadata As CellMetadata, synthetic As Boolean)
        DebugAudit.Test(metadata.Count > 0, "the metadata table holds at least one record")

        ' ---- 强类型字段 ----
        Dim first As SampleInfo = metadata.Samples(0)

        DebugAudit.Test(Not String.IsNullOrEmpty(first.ID), "the ID column maps onto SampleInfo.ID")
        DebugAudit.Test(Not String.IsNullOrEmpty(first.sample_name), "the sample_name column maps onto SampleInfo.sample_name")

        ' ---- 列发现（列集完全由数据决定）----
        Dim columns As String() = metadata.Columns

        Call DebugAudit.Mark("metadata.columns", String.Join(",", columns))
        Call DebugAudit.Test(columns.Length >= 3, $"at least the three typed columns are discovered, got {columns.Length}")
        Call DebugAudit.AreEqual("ID", columns(0), "ID is the first column")
        Call DebugAudit.AreEqual("sample_name", columns(1), "sample_name is the second column")
        Call DebugAudit.AreEqual("sample_info", columns(2), "sample_info is the third column")

        ' ---- 任取一个"业务列"做通用审计 ----
        If columns.Length < 4 Then
            Call DebugAudit.Mark("metadata.probe", "<none>")
            Return
        End If

        Dim probe As String = columns(3)
        Dim values As String() = metadata.DistinctValues(probe)

        Call DebugAudit.Mark("metadata.probe", probe)
        Call DebugAudit.Mark($"metadata.distinct[{probe}]", values.Length)

        DebugAudit.Test(values.Length > 0, $"the column '{probe}' carries at least one value")

        If values.Length = 0 Then
            Return
        End If

        ' ---- 选择器过滤：结果必须等于手工统计 ----
        Dim expected As New List(Of String)

        For i As Integer = 0 To metadata.Count - 1
            Dim info As SampleInfo = metadata.Samples(i)

            If String.Equals((If(CellMetadata.ValueOf(info, probe), "")).Trim(), values(0), StringComparison.OrdinalIgnoreCase) Then
                Call expected.Add(info.ID)
            End If
        Next

        Dim selected As String() = metadata.BarcodesWhere(Selection.Parse($"{probe}=={values(0)}"))

        Call DebugAudit.Mark($"metadata.hits[{probe}={values(0)}]", selected.Length)
        Call DebugAudit.AreEqual(expected.Count, selected.Length, $"the selector '{probe}=={values(0)}' reproduces the manual count")

        If expected.Count = 1 Then
            Call DebugAudit.AreEqual(expected(0), selected(0), "the selector keeps the table order")
        End If

        ' ---- 分组：成员数之和必须等于总记录数（缺失取值的记录归入空串键）----
        Dim groups As Dictionary(Of String, String()) = metadata.GroupMembers(probe)
        Dim total As Integer = 0

        For Each pair As KeyValuePair(Of String, String()) In groups
            total += pair.Value.Length
        Next

        Call DebugAudit.Mark($"metadata.groups[{probe}]", groups.Count)
        Call DebugAudit.AreEqual(metadata.Count, total, "every record lands in exactly one group")

        ' ---- 交叉统计：表头由给定列拼装 ----
        Dim crossTab As String = metadata.CrossTab({probe})
        Dim lines As String() = crossTab.Split({ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)

        Call DebugAudit.Mark("metadata.crosstab_lines", lines.Length)
        Call DebugAudit.AreEqual($"{probe}{vbTab}cells", lines(0), "the cross tab header is built from the requested column")
        DebugAudit.Test(lines.Length = groups.Count + 1,
                        $"the cross tab has one line per distinct value, got {lines.Length - 1} of {groups.Count}")

        ' ---- 文件里出现的任何列都能取到值（大小写不敏感）----
        Dim upper As String = metadata.Field(first.ID, probe.ToUpperInvariant())

        Call DebugAudit.AreEqual(metadata.Field(first.ID, probe), upper,
                                 "a column is reachable regardless of the requested case")

        ' ---- 缺失值判定（数据清洗约定，与被判定列的含义无关）----
        DebugAudit.Test(CellMetadata.IsMissingValue(""), "an empty string is missing")
        DebugAudit.Test(CellMetadata.IsMissingValue("NA"), "NA is missing")
        DebugAudit.Test(Not CellMetadata.IsMissingValue(values(0)), "a real label is not missing")

        ' ---- 合成 fixture 的确定性断言 ----
        If synthetic Then
            Call CheckFixture(metadata)
        End If
    End Sub

    ''' <summary>对合成 fixture 的具体断言（列名中立，用于证明算法不认识任何业务字段）。</summary>
    Private Sub CheckFixture(metadata As CellMetadata)
        Call DebugAudit.AreEqual(6, metadata.Count, "the synthetic fixture holds six records")
        Call DebugAudit.AreEqual(4, metadata.DistinctValues("phase").Length,
                                 "the fixture has four non-empty phase labels")
        Call DebugAudit.AreEqual(2, metadata.BarcodesWhere(Selection.Parse("donor==D1")).Length,
                                 "donor==D1 selects two cells")

        ' 通配是<b>字面</b>的前缀匹配：II* 会连 III 一起命中，这正是"由调用方决定语义"的体现
        Call DebugAudit.AreEqual(3, metadata.BarcodesWhere(Selection.Parse("phase~II*")).Length,
                                 "the glob II* literally matches II and III")
        ' 想要"只要二期"就必须写精确集合，不存在任何内置的期别推断
        Call DebugAudit.AreEqual(3, metadata.BarcodesWhere(Selection.Parse("phase in (I,II)")).Length,
                                 "the exact set selects I and II only")

        Dim missing As String() = metadata.BarcodesWhere(Selection.Parse("phase==<missing>"))

        Call DebugAudit.Mark("metadata.missing_cells", String.Join(",", missing))
        Call DebugAudit.AreEqual(2, missing.Length, "the empty label and NA both count as missing")

        For Each barcode As String In {"c4", "c5"}
            DebugAudit.Test(Array.IndexOf(missing, barcode) >= 0, $"'{barcode}' is reported as missing")
        Next

        ' 任意列都能交叉统计（这里换成 site，证明没有列名特判）
        Dim crossTab As String = metadata.CrossTab({"donor", "site"})

        DebugAudit.Test(crossTab.StartsWith("donor" & vbTab & "site" & vbTab & "cells"),
                        "the cross tab accepts an arbitrary column set")
    End Sub

    Private Sub WriteFixture(path As String)
        Dim text As String =
            "ID,sample_name,sample_info,donor,phase,site" & vbCrLf &
            "c1,c1,fixture,D1,I,left" & vbCrLf &
            "c2,c2,fixture,D1,II,right" & vbCrLf &
            "c3,c3,fixture,D2,II,left" & vbCrLf &
            "c4,c4,fixture,D2,NA,right" & vbCrLf &
            "c5,c5,fixture,D3,,left" & vbCrLf &
            "c6,c6,fixture,D3,III,right" & vbCrLf

        Call File.WriteAllText(path, text)
    End Sub

End Module
