Imports System
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports Microsoft.VisualBasic.Math.Matrix.MatrixMarket
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports std = System.Math

Namespace IO

    ''' <summary>
    ''' 把"细胞 × 基因"的稀疏计数矩阵写成单细胞工具链可读的文件。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>默认 MatrixMarket</b>（<c>matrix.mtx</c> + <c>barcodes.tsv</c> + <c>genes.tsv</c>）：
    ''' 这是单细胞工具链（scanpy / anndata / Seurat / Matrix::readMM）的通用交换格式，
    ''' 1200 × 23,450 的稀疏矩阵只有几 MB，而稠密 CSV 要上百 MB。
    ''' </para>
    ''' <para>
    ''' <b>CSV 备选</b>：<c>格式 = "csv"</c> 时写出"基因 × 细胞"的稠密表（与输入的
    ''' <c>expression.csv</c> 同向，可以直接回灌上游流程），首列是基因名、首行是 barcode。
    ''' </para>
    ''' <para>
    ''' <b>两条 mtx 写出路径</b>：
    ''' </para>
    ''' <list type="bullet">
    ''' <item><description><b>小矩阵</b>（行×列 ≤ <see cref="DenseGridLimit"/>）：走
    ''' <see cref="MTXFormat.WriteMatrix"/>，并用 <see cref="MTXFormat.ReadMatrix"/> 读回来
    ''' 逐个核对维度与非零数——扰动结果（1200 × 23,450）属于这一类，几秒钟就能完成自检。</description></item>
    ''' <item><description><b>大矩阵</b>（上下文对照矩阵可达 4 万细胞 × 2.3 万基因 = 十亿格）：
    ''' <c>WriteMatrix</c> 内部要对整个 <c>M×N</c> 稠密栅格做字典探测，十亿级会到几分钟且毫无必要；
    ''' 这里改为按 CSR 行序流式写出同一个格式，并核对写出的条目数与文件头声明一致。</description></item>
    ''' </list>
    ''' </remarks>
    Public Module CellMatrixExporter

        ''' <summary>默认导出格式。</summary>
        Public Const DefaultFormat As String = "mtx"

        ''' <summary>mtx 三件套的文件名。</summary>
        Public Const MatrixFile As String = "matrix.mtx"
        Public Const BarcodesFile As String = "barcodes.tsv"
        Public Const GenesFile As String = "genes.tsv"

        ''' <summary>
        ''' 走"稠密栅格遍历 + 读回自检"的规模上限（行 × 列）。
        ''' </summary>
        ''' <remarks>
        ''' 3200 万格（约 1200 × 26,000）在 3 秒内可以完成写出 + 回读校验；
        ''' 再往上就应该换成流式写出，否则时间全花在空格的字典探测上。
        ''' </remarks>
        Public Const DenseGridLimit As Long = 32000000L

        ''' <summary>
        ''' 导出一次扰动的单细胞矩阵，返回写出文件的路径（mtx 返回 <c>matrix.mtx</c>）。
        ''' </summary>
        ''' <param name="block">扰动结果</param>
        ''' <param name="folder">输出目录（不存在会自动创建）</param>
        ''' <param name="format">
        ''' <c>"mtx"</c>（默认）或 <c>"csv"</c>；大小写不敏感，其它值按默认处理
        ''' </param>
        Public Function Write(block As PerturbationBlock, folder As String,
                              Optional format As String = DefaultFormat) As String
            If block Is Nothing Then
                Throw New ArgumentNullException(NameOf(block))
            End If
            If block.Counts Is Nothing Then
                Throw New InvalidOperationException("the perturbation block carries no single cell matrix")
            End If

            Return WriteMatrix(block.Counts, block.Genes, block.Barcodes, folder, format)
        End Function

        ''' <summary>
        ''' 把任意"细胞 × 基因"的计数矩阵写成单细胞文件（mtx 三件套或稠密 CSV）。
        ''' </summary>
        ''' <param name="counts">计数矩阵（行 = 细胞，列 = 基因）</param>
        ''' <param name="genes">基因轴（列名）</param>
        ''' <param name="barcodes">细胞轴（行名）</param>
        ''' <param name="folder">输出目录</param>
        ''' <param name="format"><c>"mtx"</c>（默认）或 <c>"csv"</c></param>
        ''' <returns>写出的矩阵文件路径</returns>
        Public Function WriteMatrix(counts As CsrMatrix, genes As String(), barcodes As String(),
                                    folder As String,
                                    Optional format As String = DefaultFormat) As String
            If counts Is Nothing Then
                Throw New ArgumentNullException(NameOf(counts))
            End If

            Call Directory.CreateDirectory(folder)

            Select Case If(format, DefaultFormat).Trim().ToLowerInvariant()
                Case "csv"
                    Return WriteCsv(counts, genes, barcodes, folder)
                Case Else
                    Return WriteMtx(counts, genes, barcodes, folder)
            End Select
        End Function

#Region "matrix market"

        Private Function WriteMtx(counts As CsrMatrix, genes As String(), barcodes As String(),
                                  folder As String) As String
            Dim target As String = Path.Combine(folder, MatrixFile)
            Dim grid As Long = CLng(counts.RowDimension) * CLng(counts.ColumnDimension)

            If grid <= DenseGridLimit Then
                Dim temp As String = target & ".tmp"

                ' CSR → (row, col, value) 三元组 → SparseMatrix → MTXFormat
                Dim rr As Integer() = Nothing
                Dim cc As Integer() = Nothing
                Dim vv As Double() = Nothing

                Call Triplets(counts, rr, cc, vv)

                Dim sparse As New SparseMatrix(rr, cc, vv, counts.RowDimension, counts.ColumnDimension)

                Call MTXFormat.WriteMatrix(sparse, temp)
                Call Replace(temp, target)

                Call Verify(target, counts)
            Else
                Call WriteMtxStreaming(target, counts)
            End If

            Call WriteLines(Path.Combine(folder, BarcodesFile), barcodes)
            Call WriteLines(Path.Combine(folder, GenesFile), genes)

            Return target
        End Function

        ''' <summary>
        ''' 大矩阵的流式 mtx 写出：逐行（细胞）顺序输出非零条目，格式与
        ''' <see cref="MTXFormat.WriteMatrix"/> 完全一致（1-based、coordinate real general）。
        ''' </summary>
        Private Sub WriteMtxStreaming(target As String, counts As CsrMatrix)
            Dim temp As String = target & ".tmp"
            Dim rows As Integer = counts.RowDimension
            Dim cols As Integer = counts.ColumnDimension
            Dim indptr As Integer() = counts.Indptr
            Dim indices As Integer() = counts.Indices
            Dim values As Double() = counts.Values

            ' 文件头里的条目数必须等于真正写出的非零行数（显式 0 不计入）
            Dim entries As Long = 0

            For k As Integer = 0 To values.Length - 1
                If values(k) <> 0.0 Then
                    entries += 1
                End If
            Next

            Using writer As New StreamWriter(temp, append:=False, encoding:=New UTF8Encoding(False), bufferSize:=1 << 20)
                Call writer.WriteLine("%%MatrixMarket matrix coordinate real general")
                Call writer.WriteLine("% written by sciBASIC# MTXFormat")
                Call writer.WriteLine($"{rows}  {cols}  {entries}")

                Dim line As New StringBuilder(64)

                For r As Integer = 0 To rows - 1
                    For k As Integer = indptr(r) To indptr(r + 1) - 1
                        Dim v As Double = values(k)

                        If v <> 0.0 Then
                            Call line.Clear()
                            Call line.Append(r + 1).Append("  ").Append(indices(k) + 1).
                                Append("  ").Append(v.ToString("g", Globalization.CultureInfo.InvariantCulture))
                            Call writer.WriteLine(line.ToString())
                        End If
                    Next
                Next
            End Using

            Call Replace(temp, target)
            Call VerifyHeader(target, rows, cols, entries)
        End Sub

        ''' <summary>只核对文件头（大矩阵不做整表回读，避免为了自检再扫一遍几 GB）。</summary>
        Private Sub VerifyHeader(path As String, rows As Integer, cols As Integer, entries As Long)
            Using reader As New StreamReader(path, Encoding.UTF8)
                Dim banner As String = reader.ReadLine()

                If banner Is Nothing OrElse Not banner.StartsWith("%%MatrixMarket", StringComparison.Ordinal) Then
                    Throw New InvalidDataException($"the mtx banner is broken: {path}")
                End If

                Call reader.ReadLine()      ' 注释行

                Dim dims As String = reader.ReadLine()
                Dim parts As String() = If(dims, "").Split(New Char() {" "c, vbTab}, StringSplitOptions.RemoveEmptyEntries)

                If parts.Length <> 3 Then
                    Throw New InvalidDataException($"the mtx dimension line is broken: '{dims}' ({path})")
                End If
                If parts(0) <> rows.ToString() OrElse parts(1) <> cols.ToString() OrElse parts(2) <> entries.ToString() Then
                    Throw New InvalidDataException(
                        $"the mtx dimension line does not match: '{dims}' vs {rows} x {cols} x {entries} ({path})")
                End If
            End Using
        End Sub

        ''' <summary>把写出的 mtx 读回来核对维度与非零数。</summary>
        Private Sub Verify(path As String, expected As CsrMatrix)
            Dim readback As SparseMatrix = MTXFormat.ReadMatrix(path)

            If readback.RowDimension <> expected.RowDimension Then
                Throw New InvalidDataException(
                    $"mtx row dimension mismatch: {readback.RowDimension} vs {expected.RowDimension} ({path})")
            End If
            If readback.ColumnDimension <> expected.ColumnDimension Then
                Throw New InvalidDataException(
                    $"mtx column dimension mismatch: {readback.ColumnDimension} vs {expected.ColumnDimension} ({path})")
            End If
            If readback.nnz <> expected.NonZeros Then
                Throw New InvalidDataException(
                    $"mtx non-zero mismatch: {readback.nnz} vs {expected.NonZeros} ({path})")
            End If
        End Sub

#End Region

#Region "csv"

        ''' <summary>写"基因 × 细胞"的稠密 CSV（与输入表达矩阵同向）。</summary>
        Private Function WriteCsv(counts As CsrMatrix, genes As String(), cells As String(),
                                  folder As String) As String
            Dim target As String = Path.Combine(folder, "matrix.csv")
            Dim temp As String = target & ".tmp"

            ' 先转成"基因主序"，这样逐行写出时内存访问是连续的
            Dim ptr As Integer()
            Dim rowIdx As Integer()
            Dim values As Double()

            Call Transpose(counts, ptr, rowIdx, values)

            Using writer As New StreamWriter(temp, append:=False, encoding:=New UTF8Encoding(False))
                Dim header As New StringBuilder("name")

                For c As Integer = 0 To cells.Length - 1
                    Call header.Append(",").Append(cells(c))
                Next

                Call writer.WriteLine(header.ToString())

                Dim column As Double() = New Double(cells.Length - 1) {}
                Dim batch As Integer = 0

                For g As Integer = 0 To genes.Length - 1
                    Call Array.Clear(column, 0, column.Length)

                    For k As Integer = ptr(g) To ptr(g + 1) - 1
                        column(rowIdx(k)) = values(k)
                    Next

                    Dim line As New StringBuilder(genes(g))

                    For c As Integer = 0 To column.Length - 1
                        Call line.Append(",").Append(column(c).ToString("0.###", Globalization.CultureInfo.InvariantCulture))
                    Next

                    Call writer.WriteLine(line.ToString())

                    batch += 1

                    If batch Mod 500 = 0 Then
                        Call writer.Flush()
                    End If
                Next
            End Using

            Call Replace(temp, target)

            Return target
        End Function

        ''' <summary>CSR（细胞主序）→ 基因主序的压缩结构（计数排序，<c>O(nnz)</c>）。</summary>
        Private Sub Transpose(source As CsrMatrix, ByRef ptr As Integer(), ByRef rowIdx As Integer(), ByRef values As Double())
            Dim rows As Integer = source.RowDimension
            Dim cols As Integer = source.ColumnDimension
            Dim nnz As Integer = CInt(source.NonZeros)
            Dim counts(cols - 1) As Integer

            For r As Integer = 0 To rows - 1
                For k As Integer = source.Indptr(r) To source.Indptr(r + 1) - 1
                    counts(source.Indices(k)) += 1
                Next
            Next

            ptr = New Integer(cols) {}

            Dim acc As Integer = 0

            For j As Integer = 0 To cols - 1
                ptr(j) = acc
                acc += counts(j)
            Next

            ptr(cols) = acc

            For j As Integer = 0 To cols - 1
                counts(j) = ptr(j)
            Next

            rowIdx = New Integer(nnz - 1) {}
            values = New Double(nnz - 1) {}

            For r As Integer = 0 To rows - 1
                For k As Integer = source.Indptr(r) To source.Indptr(r + 1) - 1
                    Dim gene As Integer = source.Indices(k)
                    Dim at As Integer = counts(gene)

                    counts(gene) = at + 1
                    rowIdx(at) = r
                    values(at) = source.Values(k)
                Next
            Next
        End Sub

#End Region

#Region "helpers"

        ''' <summary>把 CSR 展开成 MatrixMarket 需要的 (row, col, value) 三元组（0-based）。</summary>
        Private Sub Triplets(source As CsrMatrix, ByRef rows As Integer(), ByRef cols As Integer(), ByRef values As Double())
            Dim total As Integer = 0

            For r As Integer = 0 To source.RowDimension - 1
                For k As Integer = source.Indptr(r) To source.Indptr(r + 1) - 1
                    If source.Values(k) <> 0.0 Then
                        total += 1
                    End If
                Next
            Next

            rows = New Integer(total - 1) {}
            cols = New Integer(total - 1) {}
            values = New Double(total - 1) {}

            Dim at As Integer = 0

            For r As Integer = 0 To source.RowDimension - 1
                For k As Integer = source.Indptr(r) To source.Indptr(r + 1) - 1
                    Dim v As Double = source.Values(k)

                    If v <> 0.0 Then
                        rows(at) = r
                        cols(at) = source.Indices(k)
                        values(at) = v
                        at += 1
                    End If
                Next
            Next
        End Sub

        Private Sub WriteLines(path As String, lines As String())
            Using writer As New StreamWriter(path, append:=False, encoding:=New UTF8Encoding(False))
                For Each line As String In If(lines, New String() {})
                    Call writer.WriteLine(If(line, ""))
                Next
            End Using
        End Sub

        ''' <summary>原子替换（先写 <c>.tmp</c> 再改名，避免中断后留下半个文件）。</summary>
        Private Sub Replace(temp As String, target As String)
            If File.Exists(target) Then
                Call File.Delete(target)
            End If

            Call File.Move(temp, target)
        End Sub

        ''' <summary>导出差异表达表（复用既有实现）。</summary>
        Public Function WriteDe(block As PerturbationBlock, path As String) As String
            Call ResultExporter.WriteDe(block.Result, path)

            Return path
        End Function

        ''' <summary>导出 Top 变化清单（复用既有实现）。</summary>
        Public Function WriteSummary(block As PerturbationBlock, path As String, Optional topN As Integer = 200) As String
            Call ResultExporter.WriteSummary(block.Result, path, topN)

            Return path
        End Function

#End Region

    End Module
End Namespace
