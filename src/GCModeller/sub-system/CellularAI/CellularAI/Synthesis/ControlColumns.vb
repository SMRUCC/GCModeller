Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports std = System.Math

Namespace Synthesis

    ''' <summary>
    ''' 对照矩阵的<b>基因主序</b>视图：一次性把 <c>细胞 × 基因</c> 的 CSR 转成
    ''' "每个基因一列" 的稀疏列结构，之后逐基因取值是 <c>O(m)</c> 而不是 <c>O(nnz)</c>。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>为什么需要它</b>：合成内核是<b>逐基因</b>的（每个基因要一份"对照侧 CPM 的升序谱"），
    ''' 而对照矩阵是<b>细胞主序</b>的。若每次都沿 CSR 找某一列，单基因是 <c>O(nnz)</c>，
    ''' 全基因就是 <c>O(G·nnz)</c>——23k 基因、上亿非零时这是小时级的开销。
    ''' 这里用一次两遍扫描（计数 → 前缀和 → 填充）建好列结构，总代价 <c>O(nnz)</c>。
    ''' </para>
    ''' <para>
    ''' <b>数值语义必须与旧实现逐位一致</b>（<c>ZExact</c> 的 float32 栅格依赖它）：
    ''' 缺失细胞取 0、CPM 用 <c>1e6·count/librarySize</c>、再经 <see cref="CSng"/> 往返，
    ''' 最后整体升序排序。
    ''' </para>
    ''' </remarks>
    Public NotInheritable Class ControlColumns

        ''' <summary>基因数（列数）。</summary>
        Public ReadOnly Property GeneCount As Integer

        ''' <summary>对照细胞数（行数）。</summary>
        Public ReadOnly Property CellCount As Integer

        ''' <summary>每个对照细胞的总计数（行和，与 CSR 同源）。</summary>
        Public ReadOnly Property Libraries As Double()

        Private ReadOnly m_ptr As Integer()
        Private ReadOnly m_cells As Integer()
        Private ReadOnly m_values As Double()

        Public Sub New(controls As CsrMatrix)
            If controls Is Nothing Then
                Throw New ArgumentNullException(NameOf(controls))
            End If

            Dim n As Integer = controls.RowDimension
            Dim g As Integer = controls.ColumnDimension
            Dim indptr As Integer() = controls.Indptr
            Dim indices As Integer() = controls.Indices
            Dim values As Double() = controls.Values

            Me.CellCount = n
            Me.GeneCount = g
            Me.Libraries = controls.RowSums()

            ' ---- 第一遍：逐列计数 ----
            Dim counts(g - 1) As Integer

            For i As Integer = 0 To n - 1
                For k As Integer = indptr(i) To indptr(i + 1) - 1
                    counts(indices(k)) += 1
                Next
            Next

            ' ---- 前缀和 ----
            Dim ptr(g) As Integer
            Dim acc As Integer = 0

            For j As Integer = 0 To g - 1
                ptr(j) = acc
                acc += counts(j)
            Next

            ptr(g) = acc

            ' ---- 第二遍：填充（用 counts 当游标） ----
            Dim cells(acc - 1) As Integer
            Dim vals(acc - 1) As Double

            For j As Integer = 0 To g - 1
                counts(j) = ptr(j)
            Next

            For i As Integer = 0 To n - 1
                For k As Integer = indptr(i) To indptr(i + 1) - 1
                    Dim gene As Integer = indices(k)
                    Dim at As Integer = counts(gene)

                    counts(gene) = at + 1
                    cells(at) = i
                    vals(at) = values(k)
                Next
            Next

            m_ptr = ptr
            m_cells = cells
            m_values = vals
        End Sub

        ''' <summary>该基因在列结构中的起止区间。</summary>
        Private Sub Bounds(gene As Integer, ByRef start As Integer, ByRef ends As Integer)
            If gene < 0 OrElse gene >= GeneCount Then
                start = 0
                ends = 0

                Return
            End If

            start = m_ptr(gene)
            ends = m_ptr(gene + 1)
        End Sub

        ''' <summary>
        ''' 该基因在对照细胞上的 CPM 升序谱（float32 栅格，长度 = 对照细胞数）。
        ''' </summary>
        Public Function SortedCpm(gene As Integer) As Single()
            Dim buffer(CellCount - 1) As Single

            Call FillSortedCpm(gene, buffer)

            Return buffer
        End Function

        ''' <summary>把该基因的 CPM 升序谱写进给定缓冲（长度必须 ≥ 对照细胞数）。</summary>
        Public Sub FillSortedCpm(gene As Integer, buffer As Single())
            Call Array.Clear(buffer, 0, CellCount)

            Dim start As Integer
            Dim ends As Integer

            Call Bounds(gene, start, ends)

            Dim libs As Double() = Libraries

            For k As Integer = start To ends - 1
                Dim cell As Integer = m_cells(k)

                buffer(cell) = CSng(1000000.0 * m_values(k) / std.Max(libs(cell), 0.000000000001))
            Next

            Call Array.Sort(buffer, 0, CellCount)
        End Sub

        ''' <summary>升序谱的并列和 <c>Σ(t³−t)</c>。</summary>
        Public Function TieSum(gene As Integer) As Double
            Dim buffer As Single() = SortedCpm(gene)

            Return TieSum(buffer)
        End Function

        ''' <summary>由一份已升序的谱计算并列和 <c>Σ(t³−t)</c>。</summary>
        Public Shared Function TieSum(sorted As Single()) As Double
            Dim total As Double = 0.0
            Dim i As Integer = 0
            Dim n As Integer = sorted.Length

            While i < n
                Dim v As Single = sorted(i)
                Dim j As Integer = i

                While j + 1 < n AndAlso sorted(j + 1) = v
                    j += 1
                End While

                Dim group As Double = j - i + 1

                total += group * group * group - group
                i = j + 1
            End While

            Return total
        End Function

        ''' <summary>
        ''' 把升序谱映射成<b>保序</b>的 <see cref="Int32"/> 键（非负 float32 的位模式本身有序），
        ''' 供 <see cref="WilcoxonKernel"/> 用整数二分替代浮点二分。
        ''' </summary>
        Public Shared Function OrderKeys(sorted As Single()) As Integer()
            Dim keys(sorted.Length - 1) As Integer

            For i As Integer = 0 To sorted.Length - 1
                keys(i) = KeyOf(sorted(i))
            Next

            Return keys
        End Function

        ''' <summary>非负 float32 → 保序 Int32（负数夹到 0）。</summary>
        Public Shared Function KeyOf(value As Single) As Integer
            If value <= 0.0F Then
                Return 0
            End If

            Return BitConverter.SingleToInt32Bits(value)
        End Function

        ''' <summary>
        ''' 把若干基因的升序谱拼成 <c>[genes.Length × CellCount]</c> 的基因主序单块
        ''' （供 GPU 后端一次性上传）。
        ''' </summary>
        Public Function MaterializeCpm(genes As IEnumerable(Of Integer)) As Single()
            Dim list As Integer() = genes.ToArray
            Dim block(CInt(list.Length) * CellCount - 1) As Single
            Dim one(CellCount - 1) As Single

            For idx As Integer = 0 To list.Length - 1
                Call FillSortedCpm(list(idx), one)

                Dim offset As Integer = idx * CellCount

                For i As Integer = 0 To CellCount - 1
                    block(offset + i) = one(i)
                Next
            Next

            Return block
        End Function

        Public Overrides Function ToString() As String
            Return $"control columns: {GeneCount} gene x {CellCount} cell, {m_values.Length} non-zero(s)"
        End Function

    End Class
End Namespace
