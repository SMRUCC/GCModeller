Imports std = System.Math

Namespace Synthesis

    ''' <summary>
    ''' 由"分位锚点"生成整数计数，并保证<b>质量守恒</b>（总量精确等于设计总量）。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 每个细胞拿到的是"对照 CPM 分层分位表"上的一个值：<c>idx = ⌊(shift + q − 0.5)·m⌋</c>，
    ''' 再按该细胞的文库大小折算成计数并四舍五入。这样得到的边缘分布与对照细胞一致，
    ''' 而 <c>q</c>（每个细胞的名次）由 copula 决定，因此基因之间、基因与文库大小之间
    ''' 都能保持想要的秩相关。
    ''' </para>
    ''' <para>
    ''' <b>总量通常不会自动对上</b>（四舍五入会漏一点或多一点），因此必须显式修正：
    ''' </para>
    ''' <list type="bullet">
    ''' <item><description><b>不足</b>：把差额平摊给分位最高的 <c>ntop</c> 个细胞（先各得 <c>⌊D/nd⌋</c>，
    ''' 余数按名次依次加 1），这样不会破坏"高表达细胞更高"的排序；</description></item>
    ''' <item><description><b>超出</b>：从最大的计数开始做"水位削平"——找到第一个满足
    ''' <c>Σ(前 i 个) − (i+1)·下一个值 ≥ E</c> 的前缀，把前缀整体压到同一个水位，
    ''' 余数同样按名次分配。这比"随机扣减"更稳定：不会把某个基因扣成 0 而破坏秩结构。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>性能</b>：内层版本（<c>*Into</c>）把排序换成"稳定基数排序 + 复用缓冲"，
    ''' 且削平顺序与 <c>OrderByDescending(counts).ThenBy(i)</c> 完全一致（键降序、并列按下标升序）。
    ''' </para>
    ''' </remarks>
    Public Module QuantileBuilder

        ''' <summary>
        ''' 由分位生成整数计数。
        ''' </summary>
        ''' <param name="q">每个细胞的名次分位（0~1，长度 n）</param>
        ''' <param name="ordering">按分位<b>降序</b>排列的细胞下标</param>
        ''' <param name="sortedCpm">对照侧已排序的 CPM（升序，长度 m）</param>
        ''' <param name="librarySizes">每个细胞的目标文库大小</param>
        ''' <param name="total">设计总量</param>
        ''' <param name="shift">分位平移量（外层二分求解的变量）</param>
        ''' <param name="ntop">质量不足时接受补足的细胞数上限</param>
        Public Function Build(q As Double(), ordering As Integer(), sortedCpm As Double(),
                              librarySizes As Double(), total As Double,
                              shift As Double, ntop As Integer) As Double()
            Dim counts(q.Length - 1) As Double
            Dim window(q.Length - 1) As Single
            Dim ws As New Workspace

            Call BuildInto(ws, q, ordering, window, librarySizes, total, shift, ntop, counts)

            Return counts
        End Function

        ''' <summary>
        ''' 由分位生成整数计数（内层热路径：零分配）。
        ''' </summary>
        ''' <param name="ws">线程内复用缓冲</param>
        ''' <param name="counts">输出缓冲（长度 = 细胞数），本方法会完全覆盖它</param>
        Friend Sub BuildInto(ws As Workspace, q As Double(), ordering As Integer(), sortedCpm As Single(),
                             librarySizes As Double(), total As Double,
                             shift As Double, ntop As Integer, counts As Double())
            Dim n As Integer = q.Length
            Dim m As Integer = If(sortedCpm Is Nothing, 0, sortedCpm.Length)

            If n = 0 Then
                Return
            End If

            If m = 0 Then
                Call Array.Clear(counts, 0, n)

                Return
            End If

            Dim mass As Double = 0.0

            For c As Integer = 0 To n - 1
                Dim position As Double = shift + (q(c) - 0.5)
                Dim value As Single = 0.0F

                If position > 0.0 Then
                    Dim index As Integer = CInt(std.Floor(position * m))

                    If index >= m Then
                        index = m - 1
                    End If
                    If index < 0 Then
                        index = 0
                    End If

                    value = sortedCpm(index)
                End If

                Dim scaled As Double = std.Floor(value * librarySizes(c) * 0.000001 + 0.5)
                Dim count As Double = If(scaled > 0.0, scaled, 0.0)

                counts(c) = count
                mass += count
            Next

            If mass < total Then
                Call FillShortfall(counts, ordering, total - mass, ntop)
            ElseIf mass > total Then
                Call TrimExcess(ws, counts, mass - total)
            End If
        End Sub

        ''' <summary>
        ''' 稀疏化：只让 <c>nz = n − round(w·n)</c> 个细胞持有计数（总量不变），
        ''' 用于"该基因的 z 冲得太高、需要压低非零细胞数"的过冲修复。
        ''' </summary>
        Public Function BuildSparse(ordering As Integer(), total As Double, w As Double) As Double()
            Dim counts(ordering.Length - 1) As Double

            Call BuildSparseInto(ordering, total, w, counts)

            Return counts
        End Function

        ''' <summary>稀疏化的零分配版本。</summary>
        Friend Sub BuildSparseInto(ordering As Integer(), total As Double, w As Double, counts As Double())
            Dim n As Integer = ordering.Length

            If n = 0 Then
                Return
            End If

            Call Array.Clear(counts, 0, n)

            Dim nonzero As Integer = n - CInt(std.Floor(w * n + 0.5))

            If nonzero < 1 Then
                nonzero = 1
            End If

            Dim share As Double = std.Floor(total / nonzero)
            Dim remainder As Double = total - share * nonzero

            For j As Integer = 0 To nonzero - 1
                counts(ordering(j)) = share + If(j < remainder, 1.0, 0.0)
            Next
        End Sub

        ''' <summary>
        ''' copula 混合：<c>e = r·z_l + √(1−r²)·e₀</c>，再按 <c>e</c> 的名次给出分位与降序下标。
        ''' </summary>
        ''' <param name="noise">独立的噪声样本（长度 n）</param>
        ''' <param name="libraryRank">文库大小的秩得分（长度 n）</param>
        ''' <param name="correlation">目标相关系数 <c>r</c></param>
        Public Function QuantilesFrom(noise As Double(), libraryRank As Double(),
                                      correlation As Double) As (Q As Double(), Ordering As Integer())
            Dim n As Integer = noise.Length
            Dim q(n - 1) As Double
            Dim ordering(n - 1) As Integer
            Dim ws As New Workspace

            Call QuantilesInto(ws, noise, libraryRank, correlation, q, ordering)

            Return (q, ordering)
        End Function

        ''' <summary>
        ''' copula 分位的零分配版本：稳定排序保证"值相同则按下标升序"，
        ''' 与 <c>OrderBy(e).ThenBy(i)</c> 的排列逐位一致。
        ''' </summary>
        Friend Sub QuantilesInto(ws As Workspace, noise As Double(), libraryRank As Double(),
                                 correlation As Double, q As Double(), ordering As Integer())
            Dim n As Integer = noise.Length

            If n = 0 Then
                Return
            End If

            Call ws.Ensure(n, ws.ControlCount)

            Dim keyed As Long() = ws.Keyed
            Dim index As Integer() = ws.Index
            Dim scale As Double = std.Sqrt(std.Max(1.0 - correlation * correlation, 0.0))

            For i As Integer = 0 To n - 1
                Dim latent As Double = correlation * libraryRank(i) + scale * noise(i)

                keyed(i) = RadixSort.KeyOf(latent)
                index(i) = i
            Next

            Call RadixSort.SortInt64(keyed, index, n, ws.KeyedTemp, ws.IndexTemp, ws.Buckets)

            For i As Integer = 0 To n - 1
                q(index(i)) = (i + 0.5) / n
                ordering(i) = index(n - 1 - i)
            Next
        End Sub

        ''' <summary>该扰动下的平均 CPM（<c>1e6·Σ x/L / n</c>）。</summary>
        Public Function MeanCpm(counts As Double(), librarySizes As Double()) As Double
            If counts.Length = 0 Then
                Return 0.0
            End If

            Dim acc As Double = 0.0

            For c As Integer = 0 To counts.Length - 1
                If librarySizes(c) > 0.0 Then
                    acc += 1000000.0 * counts(c) / librarySizes(c)
                End If
            Next

            Return acc / counts.Length
        End Function

#Region "mass conservation"

        ''' <summary>总量不足：把差额平摊给分位最高的若干细胞。</summary>
        Private Sub FillShortfall(counts As Double(), ordering As Integer(), deficit As Double, ntop As Integer)
            Dim n As Integer = counts.Length
            Dim share As Integer = std.Min(ntop, CInt(deficit))

            If share > n Then
                share = n
            End If
            If share < 1 Then
                share = 1
            End If

            Dim perCell As Double = std.Floor(deficit / share)
            Dim remainder As Double = deficit - perCell * share

            For j As Integer = 0 To share - 1
                counts(ordering(j)) += perCell + If(j < remainder, 1.0, 0.0)
            Next
        End Sub

        ''' <summary>
        ''' 总量超出：从最大的计数开始做水位削平。
        ''' </summary>
        ''' <remarks>
        ''' 遍历顺序必须是"计数降序、并列按下标升序"（与 <c>OrderByDescending(counts).ThenBy(i)</c> 一致），
        ''' 否则余数会落到不同的细胞上。这里用稳定基数排序得到"升序 + 并列按下标升序"，
        ''' 再按"同值游程从后往前、游程内部从前往后"的顺序遍历，得到完全相同的次序。
        ''' </remarks>
        Private Sub TrimExcess(ws As Workspace, counts As Double(), excess As Double)
            Dim n As Integer = counts.Length

            If n <= 0 Then
                Return
            End If

            Call ws.Ensure(n, ws.ControlCount)

            Dim keyed As Long() = ws.Keyed
            Dim index As Integer() = ws.Index

            For i As Integer = 0 To n - 1
                keyed(i) = RadixSort.KeyOf(counts(i))
                index(i) = i
            Next

            Call RadixSort.SortInt64(keyed, index, n, ws.KeyedTemp, ws.IndexTemp, ws.Buckets)

            ' 升序稳定排序 → 按"同值游程从后往前、游程内从前往后"展平，
            ' 得到与 OrderByDescending(counts).ThenBy(i) 完全一致的次序
            Dim order As Integer() = ws.SortedCell
            Dim write As Integer = 0
            Dim cursor As Integer = n - 1

            While cursor >= 0
                Dim key As Long = keyed(cursor)
                Dim start As Integer = cursor

                While start > 0 AndAlso keyed(start - 1) = key
                    start -= 1
                End While

                For k As Integer = start To cursor
                    order(write) = index(k)
                    write += 1
                Next

                cursor = start - 1
            End While

            Dim cumulative As Double = 0.0

            For i As Integer = 0 To n - 1
                cumulative += counts(order(i))

                Dim following As Double = If(i + 1 < n, counts(order(i + 1)), 0.0)

                If cumulative - (i + 1) * following >= excess Then
                    Dim keep As Double = cumulative - excess
                    Dim level As Double = std.Floor(keep / (i + 1))
                    Dim remainder As Double = keep - level * (i + 1)

                    For j As Integer = 0 To i
                        counts(order(j)) = level + If(j < remainder, 1.0, 0.0)
                    Next

                    Return
                End If
            Next
        End Sub

#End Region

    End Module
End Namespace
