Imports System
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports Microsoft.VisualBasic.Math.Matrix.MatrixMarket
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.Analysis.VirtualCellular.IO
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

''' <summary>
''' 单细胞结果输出的审计：默认 1200、上下文注入、矩阵形状与取值、mtx/csv 导出与回读、同 seed 可复现。
''' </summary>
''' <remarks>
''' 用内存里构造的模型（约 1500 基因 × 120 对照细胞）跑小规模扰动，秒级完成：
''' 不需要真实模型包，但覆盖了"上下文替换引擎""分块求解""矩阵导出"三条新链路。
''' </remarks>
Public Module CellBlockAudit

    Private Const Seed As Integer = 20261130
    Private Const Cells As Integer = 96

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "virtualcellular-cells-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 8192
        Call DebugAudit.Mark("virtualcellular single cell audit started")

        Dim work As String = Path.Combine(Path.GetTempPath(), "vcell-cells-" & Guid.NewGuid().ToString("N"))

        Try
            Call Directory.CreateDirectory(work)

            Dim model As VirtualCellModel = PerturbAudit.SyntheticModel(1500, 120)

            Call DebugAudit.Mark("cells.genes", model.GeneCount)
            Call DebugAudit.Mark("cells.controls", model.Controls.RowDimension)

            ' ---- 默认 1200 ----
            Dim experiment As New CellularAIPerturbation(model, Seed)

            Call DebugAudit.AreEqual(1200, experiment.DefaultCells, "the default synthetic cell count is 1200")
            DebugAudit.Test(experiment.ContextName = "model", "without a context the experiment reports 'model'")

            Dim target As String = model.Genes(0)

            ' ---- 无上下文：形状与取值 ----
            Dim plain As PerturbationBlock = experiment.RunBlock({target}, InterventionMode.Overexpression, Cells)

            Call DebugAudit.AreEqual(Cells, plain.CellCount, "the block carries one row per synthetic cell")
            Call DebugAudit.AreEqual(model.GeneCount, plain.Counts.ColumnDimension, "the block carries every gene as a column")
            Call DebugAudit.AreEqual(model.GeneCount, plain.Genes.Length, "the gene axis is reported")
            Call DebugAudit.AreEqual(Cells, plain.Barcodes.Length, "the barcode axis is reported")
            DebugAudit.Test(plain.Barcodes(0).StartsWith("model_", StringComparison.Ordinal),
                            $"barcodes carry the context prefix ({plain.Barcodes(0)})")

            Call DebugAudit.AreEqual(0, NonIntegral(plain.Counts), "every count is a non-negative integer")

            ' ---- 同 seed 可复现 ----
            Dim again As PerturbationBlock = experiment.RunBlock({target}, InterventionMode.Overexpression, Cells)

            DebugAudit.Test(SameMatrix(plain.Counts, again.Counts), "the same seed reproduces the same single cell matrix")

            ' ---- 上下文注入 ----
            Dim context As PerturbContext = MakeContext(model, 40)
            Dim replaced As New CellularAIPerturbation(model, Seed) With {.DefaultCells = Cells}

            Call replaced.SetContext(context)

            DebugAudit.Test(replaced.ContextName = context.Name, "the experiment reports the injected context name")

            Dim withContext As PerturbationBlock = replaced.RunBlock({target}, InterventionMode.Overexpression, Cells)

            Call DebugAudit.AreEqual(context.Counts.RowDimension, replaced.Diagnostics("context_cells"),
                                     "the engine is rebuilt on the injected context cells")
            DebugAudit.Test(Not SameMatrix(plain.Counts, withContext.Counts),
                            "a different context produces a different single cell matrix")

            ' ---- mtx 导出 + 回读 ----
            Dim mtxDir As String = Path.Combine(work, "mtx")
            Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
            Dim mtxPath As String = CellMatrixExporter.Write(withContext, mtxDir, "mtx")

            clock.Stop()
            Call DebugAudit.Mark("cells.mtx_ms", clock.ElapsedMilliseconds)
            Call DebugAudit.Mark("cells.mtx_bytes", New FileInfo(mtxPath).Length)

            DebugAudit.Test(File.Exists(mtxPath), "matrix.mtx is written")
            DebugAudit.Test(File.Exists(Path.Combine(mtxDir, CellMatrixExporter.BarcodesFile)), "barcodes.tsv is written")
            DebugAudit.Test(File.Exists(Path.Combine(mtxDir, CellMatrixExporter.GenesFile)), "genes.tsv is written")

            Dim readback As SparseMatrix = MTXFormat.ReadMatrix(mtxPath)

            Call DebugAudit.AreEqual(withContext.CellCount, readback.RowDimension, "the mtx row count round-trips")
            Call DebugAudit.AreEqual(model.GeneCount, readback.ColumnDimension, "the mtx column count round-trips")
            Call DebugAudit.AreEqual(CInt(withContext.NonZeros), readback.nnz, "the mtx non-zero count round-trips")

            Call DebugAudit.AreEqual(withContext.CellCount, CountLines(Path.Combine(mtxDir, CellMatrixExporter.BarcodesFile)),
                                     "barcodes.tsv has one line per cell")
            Call DebugAudit.AreEqual(model.GeneCount, CountLines(Path.Combine(mtxDir, CellMatrixExporter.GenesFile)),
                                     "genes.tsv has one line per gene")

            ' ---- csv 导出 + 取值一致性 ----
            Dim csvDir As String = Path.Combine(work, "csv")
            Dim csvPath As String = CellMatrixExporter.Write(withContext, csvDir, "csv")

            clock.Restart()

            Dim csv As String() = File.ReadAllLines(csvPath)

            clock.Stop()
            Call DebugAudit.Mark("cells.csv_read_ms", clock.ElapsedMilliseconds)

            Call DebugAudit.AreEqual(model.GeneCount + 1, csv.Length, "the csv has a header plus one line per gene")

            Dim header As String() = csv(0).Split(","c)

            Call DebugAudit.AreEqual(withContext.CellCount + 1, header.Length, "the csv header has the barcode axis")

            ' 抽查 3 个基因 × 前 3 个细胞
            Dim mismatch As Integer = 0

            For g As Integer = 0 To std.Min(2, model.GeneCount - 1)
                Dim fields As String() = csv(g + 1).Split(","c)

                For c As Integer = 0 To std.Min(2, withContext.CellCount - 1)
                    Dim expected As Double = Cell(withContext.Counts, c, g)
                    Dim actual As Double = Double.Parse(fields(c + 1), Globalization.CultureInfo.InvariantCulture)

                    If std.Abs(expected - actual) > 0.001 Then
                        mismatch += 1
                    End If
                Next
            Next

            Call DebugAudit.AreEqual(0, mismatch, "the csv cells match the in-memory matrix")

            ' ---- 大矩阵的流式 mtx 写出（上下文对照矩阵走这条路径）----
            ' 6000 × 6000 = 3600 万格 > DenseGridLimit，但非零只有几千，因此这个用例很快
            Dim large As CsrMatrix = SparseFixture(6000, 6000, 2000)
            Dim bigDir As String = Path.Combine(work, "big")
            Dim bigPath As String = CellMatrixExporter.WriteMatrix(
                large,
                Enumerable.Range(0, 6000).Select(Function(i) $"G{i:D5}").ToArray,
                Enumerable.Range(0, 6000).Select(Function(i) $"C{i:D5}").ToArray,
                bigDir, "mtx")

            Dim big As SparseMatrix = MTXFormat.ReadMatrix(bigPath)

            Call DebugAudit.AreEqual(6000, big.RowDimension, "the streamed mtx keeps the row count")
            Call DebugAudit.AreEqual(6000, big.ColumnDimension, "the streamed mtx keeps the column count")
            Call DebugAudit.AreEqual(CInt(large.NonZeros), big.nnz, "the streamed mtx keeps every non-zero")
            Call DebugAudit.AreEqual(6000, CountLines(Path.Combine(bigDir, CellMatrixExporter.BarcodesFile)),
                                     "the streamed mtx writes one barcode per cell")
        Catch ex As Exception
            Call DebugAudit.Mark("cells.crash", ex.ToString())
            DebugAudit.Test(False, $"the single cell audit should not throw: {ex.Message}")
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

#Region "helpers"

    ''' <summary>由模型对照矩阵的前 <paramref name="size"/> 个细胞构造一个"外部上下文"。</summary>
    Private Function MakeContext(model As VirtualCellModel, size As Integer) As PerturbContext
        Dim source As CsrMatrix = model.Controls
        Dim rows As Integer() = Enumerable.Range(0, std.Min(size, source.RowDimension)).ToArray

        Return New PerturbContext With {
            .Name = "stage_demo",
            .Genes = DirectCast(model.Genes.Clone(), String()),
            .Cells = Enumerable.Range(1, rows.Length).Select(Function(i) $"ctx_c{i:D4}").ToArray,
            .Counts = Slice(source, rows)
        }
    End Function

    Private Function Slice(source As CsrMatrix, rows As Integer()) As CsrMatrix
        Dim indptr As Integer() = source.Indptr
        Dim total As Integer = rows.Sum(Function(r) indptr(r + 1) - indptr(r))
        Dim ptr(rows.Length) As Integer
        Dim indices(total - 1) As Integer
        Dim values(total - 1) As Double
        Dim at As Integer = 0

        For i As Integer = 0 To rows.Length - 1
            Dim r As Integer = rows(i)
            Dim len As Integer = indptr(r + 1) - indptr(r)

            If len > 0 Then
                Call Array.Copy(source.Indices, indptr(r), indices, at, len)
                Call Array.Copy(source.Values, indptr(r), values, at, len)
                at += len
            End If

            ptr(i + 1) = at
        Next

        Return New CsrMatrix(rows.Length, source.ColumnDimension, ptr, indices, values)
    End Function

    ''' <summary>构造一个 <paramref name="rows"/> × <paramref name="cols"/> 的稀疏矩阵（每行若干非零）。</summary>
    Private Function SparseFixture(rows As Integer, cols As Integer, perRow As Integer) As CsrMatrix
        Dim ptr(rows) As Integer
        Dim indices As New List(Of Integer)
        Dim values As New List(Of Double)
        Dim rnd As New Random(7)

        For r As Integer = 0 To rows - 1
            Dim picked As New SortedSet(Of Integer)

            While picked.Count < perRow
                Call picked.Add(rnd.Next(cols))
            End While

            For Each col As Integer In picked
                Call indices.Add(col)
                Call values.Add(rnd.Next(1, 100))
            Next

            ptr(r + 1) = indices.Count
        Next

        Return New CsrMatrix(rows, cols, ptr, indices.ToArray, values.ToArray)
    End Function

    Private Function Cell(m As CsrMatrix, row As Integer, col As Integer) As Double
        For k As Integer = m.Indptr(row) To m.Indptr(row + 1) - 1
            If m.Indices(k) = col Then
                Return m.Values(k)
            End If
        Next

        Return 0.0
    End Function

    ''' <summary>非整数或负数的计数个数（应当为 0）。</summary>
    Private Function NonIntegral(m As CsrMatrix) As Integer
        Dim bad As Integer = 0

        For i As Integer = 0 To m.Values.Length - 1
            Dim v As Double = m.Values(i)

            If v < 0.0 OrElse v <> std.Floor(v) Then
                bad += 1
            End If
        Next

        Return bad
    End Function

    Private Function SameMatrix(a As CsrMatrix, b As CsrMatrix) As Boolean
        If a Is Nothing OrElse b Is Nothing Then
            Return a Is b
        End If
        If a.RowDimension <> b.RowDimension OrElse a.ColumnDimension <> b.ColumnDimension Then
            Return False
        End If
        If a.NonZeros <> b.NonZeros Then
            Return False
        End If

        For i As Integer = 0 To a.Indices.Length - 1
            If a.Indices(i) <> b.Indices(i) Then
                Return False
            End If
            If a.Values(i) <> b.Values(i) Then
                Return False
            End If
        Next

        Return True
    End Function

    Private Function CountLines(path As String) As Integer
        Dim total As Integer = 0

        Using reader As New StreamReader(path, Encoding.UTF8)
            While reader.ReadLine() IsNot Nothing
                total += 1
            End While
        End Using

        Return total
    End Function

#End Region

End Module
