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
    ''' 把虚拟扰动得到的单细胞计数矩阵写成文件。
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
    ''' <b>写后自检</b>：mtx 写完立刻用 <see cref="MTXFormat.ReadMatrix"/> 读回，
    ''' 比对行列数与非零数。这一步很便宜（毫秒级到百毫秒级），但能立刻暴露
    ''' "写了个空文件/截断文件"这类静默失败。
    ''' </para>
    ''' </remarks>
    Public Module CellMatrixExporter

        ''' <summary>默认导出格式。</summary>
        Public Const DefaultFormat As String = "mtx"

        ''' <summary>mtx 三件套的文件名。</summary>
        Public Const MatrixFile As String = "matrix.mtx"
        Public Const BarcodesFile As String = "barcodes.tsv"
        Public Const GenesFile As String = "genes.tsv"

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

            Call Directory.CreateDirectory(folder)

            Select Case If(format, DefaultFormat).Trim().ToLowerInvariant()
                Case "csv"
                    Return WriteCsv(block, folder)
                Case Else
                    Return WriteMtx(block, folder)
            End Select
        End Function

#Region "matrix market"

        Private Function WriteMtx(block As PerturbationBlock, folder As String) As String
            Dim target As String = Path.Combine(folder, MatrixFile)
            Dim temp As String = target & ".tmp"
            Dim counts As CsrMatrix = block.Counts

            ' CSR → (row, col, value) 三元组 → SparseMatrix
            Dim rr As Integer() = Nothing
            Dim cc As Integer() = Nothing
            Dim vv As Double() = Nothing

            Call Triplets(counts, rr, cc, vv)

            Dim sparse As New SparseMatrix(rr, cc, vv, counts.RowDimension, counts.ColumnDimension)

            Call MTXFormat.WriteMatrix(sparse, temp)
            Call Replace(temp, target)

            Call WriteLines(Path.Combine(folder, BarcodesFile), block.Barcodes)
            Call WriteLines(Path.Combine(folder, GenesFile), block.Genes)

            Call Verify(target, counts)

            Return target
        End Function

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
        Private Function WriteCsv(block As PerturbationBlock, folder As String) As String
            Dim target As String = Path.Combine(folder, $"matrix.csv")
            Dim temp As String = target & ".tmp"
            Dim counts As CsrMatrix = block.Counts
            Dim genes As String() = block.Genes
            Dim cells As String() = block.Barcodes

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
