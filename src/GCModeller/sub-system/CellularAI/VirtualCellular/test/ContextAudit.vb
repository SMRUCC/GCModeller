Imports System
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data

''' <summary>
''' <see cref="ExpressionStream.LoadContexts"/> 的审计：选择器语义、分组切分、行序、切片正确性。
''' </summary>
''' <remarks>
''' <para>
''' 用一张"人造"的表达矩阵 + 元数据表覆盖五类边界：
''' </para>
''' <list type="bullet">
''' <item><description><c>kind==normal</c> 只命中 <c>kind=normal</c> 的细胞（与 phase 无关）；</description></item>
''' <item><description><c>phase~IV*</c> 命中 <c>IVB</c> 与 <c>IVC</c>（通配前缀，由<b>调用方</b>指定）；</description></item>
''' <item><description><c>phase~II*</c> 会连 <c>III</c> 一起命中（字面前缀，没有内置的期别推断）；</description></item>
''' <item><description>每个上下文的矩阵取值必须等于原始 CSV 对应列的取值（行切分没串行）；</description></item>
''' <item><description><c>limit</c> 生效时按表内顺序等距抽样。</description></item>
''' </list>
''' <para>
''' 列名刻意使用中性的 <c>kind</c> / <c>phase</c> / <c>donor</c>：算法只认列名，
''' 不认"分期"、"组织类型"、"患者"这些词。
''' </para>
''' </remarks>
Public Module ContextAudit

    Private genes As String() = {"g1", "g2", "g3", "g4", "g5", "g6"}
    Private cells As String() = {"cNormal1", "cII1", "cIII1", "cIVB1", "cIVC1", "cNormal2"}
    Private kinds As String() = {"normal", "tumor", "tumor", "tumor", "tumor", "normal"}
    Private phases As String() = {"NA", "II", "III", "IVB", "IVC", "NA"}

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "virtualcellular-context-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 4096
        Call DebugAudit.Mark("virtualcellular context audit started")

        Dim work As String = Path.Combine(Path.GetTempPath(), "vcell-context-" & Guid.NewGuid().ToString("N"))
        Dim expr As String = Path.Combine(work, "expression.csv")
        Dim meta As String = Path.Combine(work, "sampleinfo.csv")

        Try
            Call Directory.CreateDirectory(work)
            Call WriteFixture(expr, meta)

            ' ---- 全量选择 ----
            Dim selectors As String() = {"kind==normal", "phase==II", "phase==III", "phase~IV*"}
            Dim contexts As PerturbContext() = ExpressionStream.LoadContexts(
                expr, meta, Selection.ParseAll(selectors), 0, verbose:=False)

            Call DebugAudit.AreEqual(4, contexts.Length, "one context per selector")

            DebugAudit.Test(contexts(0).Name = "kind_normal", $"a selector is named field_value ({contexts(0).Name})")
            DebugAudit.Test(contexts(1).Name = "phase_II", $"a selector is named field_value ({contexts(1).Name})")
            DebugAudit.Test(contexts(3).Name = "phase_IV", $"a glob drops its wildcard from the name ({contexts(3).Name})")

            Call DebugAudit.AreEqual(2, contexts(0).Cells.Length, "kind==normal matches 2 cells")
            Call DebugAudit.AreEqual(1, contexts(1).Cells.Length, "phase==II matches 1 cell")
            Call DebugAudit.AreEqual(1, contexts(2).Cells.Length, "phase==III matches 1 cell")
            Call DebugAudit.AreEqual(2, contexts(3).Cells.Length, "phase~IV* matches IVB + IVC")

            DebugAudit.Test(Array.IndexOf(contexts(3).Cells, "cIVB1") >= 0, "phase~IV* includes IVB")
            DebugAudit.Test(Array.IndexOf(contexts(3).Cells, "cIVC1") >= 0, "phase~IV* includes IVC")

            For Each context As PerturbContext In contexts
                Call DebugAudit.AreEqual(genes.Length, context.Genes.Length, $"{context.Name}: gene axis length")
                Call DebugAudit.AreEqual(context.Cells.Length, context.Counts.RowDimension, $"{context.Name}: rows = cells")
                Call DebugAudit.AreEqual(genes.Length, context.Counts.ColumnDimension, $"{context.Name}: columns = genes")

                ' 取值必须与原始 CSV 一致
                Dim mismatch As Integer = 0

                For r As Integer = 0 To context.Cells.Length - 1
                    Dim source As Integer = Array.IndexOf(cells, context.Cells(r))

                    For g As Integer = 0 To genes.Length - 1
                        Dim expected As Double = ValueOf(source, g)
                        Dim actual As Double = Cell(context.Counts, r, g)

                        If expected <> actual Then
                            mismatch += 1
                        End If
                    Next
                Next

                Call DebugAudit.AreEqual(0, mismatch, $"{context.Name}: every count matches the source matrix")
            Next

            ' ---- 通配是字面前缀：II* 会连 III 一起命中 ----
            Dim prefix As PerturbContext() = ExpressionStream.LoadContexts(
                expr, meta, Selection.ParseAll({"phase~II*"}), 0, verbose:=False)

            Call DebugAudit.AreEqual(2, prefix(0).Cells.Length, "phase~II* literally matches II and III")
            DebugAudit.Test(Array.IndexOf(prefix(0).Cells, "cIII1") >= 0, "the literal prefix keeps III in the same context")

            ' ---- 精确集合可以表达"只要二期" ----
            Dim exact As PerturbContext() = ExpressionStream.LoadContexts(
                expr, meta, Selection.ParseAll({"phase in (II)"}), 0, verbose:=False)

            Call DebugAudit.AreEqual(1, exact(0).Cells.Length, "the exact set keeps II alone")

            ' ---- 显式命名 ----
            Dim renamed As PerturbContext() = ExpressionStream.LoadContexts(
                expr, meta, {Selection.Parse("phase==II", "my context!")}, 0, verbose:=False)

            Call DebugAudit.AreEqual("my_context_", renamed(0).Name,
                                     $"an explicit context name is sanitised ({renamed(0).Name})")

            ' ---- 抽样 ----
            Dim limited As PerturbContext() = ExpressionStream.LoadContexts(
                expr, meta, Selection.ParseAll({"kind==normal"}), 1, verbose:=False)

            Call DebugAudit.AreEqual(1, limited(0).Cells.Length, "limit keeps at most one cell per group")
            Call DebugAudit.AreEqual(1, limited(0).Counts.RowDimension, "limited context has one row")

            ' ---- 对齐到模型基因轴 ----
            Dim sample As Integer = Array.IndexOf(cells, limited(0).Cells(0))
            Dim wider As String() = {"g0", "g1", "g2", "g3", "g4", "g5", "g6"}
            Dim aligned As CsrMatrix = limited(0).AlignTo(wider)

            Call DebugAudit.Mark("context.align_axis", $"{limited(0).Genes.Length} -> {wider.Length}, got {aligned.ColumnDimension}")
            Call DebugAudit.Mark("context.source_genes", String.Join(",", limited(0).Genes))
            Call DebugAudit.Mark("context.wider_values", RowValues(aligned, 0))
            Call DebugAudit.Mark("context.shifted_values", RowValues(limited(0).AlignTo({"zz", "g0", "g1", "g2", "g3", "g4", "g5"}), 0))
            Call DebugAudit.AreEqual(wider.Length, aligned.ColumnDimension, "aligning onto a wider axis keeps the column count")
            ' 源轴是 g1..g6（g1 在该细胞上取值为 0），目标轴前插了一个 g0
            Call DebugAudit.AreEqual(ValueOf(sample, 1), Cell(aligned, 0, 2), "g2 lands on column 2")
            Call DebugAudit.AreEqual(ValueOf(sample, 5), Cell(aligned, 0, 6), "g6 lands on column 6")
            Call DebugAudit.AreEqual(0.0, Cell(aligned, 0, 1), "g1 (zero for this cell) stays empty")

            ' 目标轴前插 zz、末尾去掉 g6：整体右移一格，且 g6 必须被丢弃
            Dim shifted As String() = {"zz", "g0", "g1", "g2", "g3", "g4", "g5"}
            Dim remapped As CsrMatrix = limited(0).AlignTo(shifted)

            Call DebugAudit.AreEqual(0.0, Cell(remapped, 0, 0), "a gene missing from the source becomes zero")
            Call DebugAudit.AreEqual(ValueOf(sample, 1), Cell(remapped, 0, 3), "g2 shifts to column 3")
            Call DebugAudit.AreEqual(ValueOf(sample, 3), Cell(remapped, 0, 5), "g4 shifts to column 5")
            Call DebugAudit.AreEqual(0.0, Cell(remapped, 0, 6), "g6 is dropped when the target axis has no slot")

            ' ---- 空分组必须报错 ----
            Dim failed As Boolean = False

            Try
                Call ExpressionStream.LoadContexts(expr, meta, Selection.ParseAll({"phase==V"}), 0, verbose:=False)
            Catch ex As InvalidOperationException
                failed = True
            End Try

            DebugAudit.Test(failed, "a selector that matches nothing fails fast")

            ' ---- 引用了不存在的列也必须报错（列名拼写错误要能被发现）----
            Dim ghost As Boolean = False

            Try
                Call ExpressionStream.LoadContexts(expr, meta, Selection.ParseAll({"nosuchcolumn==x"}), 0, verbose:=False)
            Catch ex As InvalidOperationException
                ghost = True
            End Try

            DebugAudit.Test(ghost, "a selector on an unknown column fails fast")
        Catch ex As Exception
            Call DebugAudit.Mark("context.crash", ex.ToString())
            DebugAudit.Test(False, $"the context audit should not throw: {ex.Message}")
        Finally
            Try
                If Directory.Exists(work) Then
                    Call Directory.Delete(work, recursive:=True)
                End If
            Catch
                ' 忽略清理失败
            End Try

            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")
        End Try

        Return DebugAudit.FailureCount
    End Function

    ''' <summary>CSV 中第 <paramref name="cell"/> 列、第 <paramref name="gene"/> 行的值。</summary>
    Private Function ValueOf(cell As Integer, gene As Integer) As Double
        ' 取值规则：gene*10 + cellIndex + 1，稀疏（部分为 0），便于人工核对
        If (gene + cell) Mod 4 = 0 Then
            Return 0.0
        End If

        Return (gene + 1) * 10 + cell
    End Function

    Private Function RowValues(m As CsrMatrix, row As Integer) As String
        Dim parts As New List(Of String)

        For k As Integer = m.Indptr(row) To m.Indptr(row + 1) - 1
            Call parts.Add($"{m.Indices(k)}={m.Values(k)}")
        Next

        Return String.Join(" ", parts)
    End Function

    Private Function Cell(m As CsrMatrix, row As Integer, col As Integer) As Double
        For k As Integer = m.Indptr(row) To m.Indptr(row + 1) - 1
            If m.Indices(k) = col Then
                Return m.Values(k)
            End If
        Next

        Return 0.0
    End Function

    Private Sub WriteFixture(expr As String, meta As String)
        Using writer As New StreamWriter(expr, append:=False, encoding:=New UTF8Encoding(False))
            Call writer.WriteLine("name," & String.Join(",", cells))

            For g As Integer = 0 To genes.Length - 1
                Dim line As New StringBuilder(genes(g))

                For c As Integer = 0 To cells.Length - 1
                    Call line.Append(",").Append(ValueOf(c, g).ToString("0.###"))
                Next

                Call writer.WriteLine(line.ToString())
            Next
        End Using

        Using writer As New StreamWriter(meta, append:=False, encoding:=New UTF8Encoding(False))
            Call writer.WriteLine("ID,sample_name,sample_info,site,donor,library,kind,phase")

            For c As Integer = 0 To cells.Length - 1
                Call writer.WriteLine($"{cells(c)},{cells(c)},{cells(c)},unknown,D1,1,{kinds(c)},{phases(c)}")
            Next
        End Using
    End Sub

End Module
