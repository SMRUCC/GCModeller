Imports System
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports std = System.Math

Namespace Perturbation

    ''' <summary>
    ''' 由模型签名面板导出的<b>低秩耦合算子</b> <c>W</c>：把"某个基因被上调后的下游响应"
    ''' 投影到当前状态上，供松弛层计算一步驱动量 <c>W·x</c>。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>为什么不是 G×G 矩阵</b>：hsa 模型的基因轴是 18,533，稠密矩阵要 18533² × 8B ≈ 2.7 GB，
    ''' 而 CellularAI 本来也<b>不学习 GRN</b>。它学到的是每个应答分层视图下
    ''' <c>&lt;gene&gt;_high</c> 面板的 log2FC 效应向量（基因 × 面板），
    ''' 这正是"该基因被抬高后整个转录组如何响应"的实测记录。
    ''' </para>
    ''' <para>
    ''' 因此把每个面板当成一个基向量 <c>u_p</c>（长度 G），定义
    ''' <c>W·x = Σ_p u_p · (&lt;u_p, x&gt; / ‖u_p‖²)</c>，
    ''' 即"到签名子空间的正交投影"。这条式子的好处是：
    ''' </para>
    ''' <list type="bullet">
    ''' <item><description>内存 <c>O(G·P)</c>、每步 <c>O(G·P)</c>：4 个面板时约 0.6 MB、单步 7 万次乘加；</description></item>
    ''' <item><description>量纲一致：投影是幂等的，<c>W·x</c> 与 <c>x</c> 同量级，不会像"未归一化的效应矩阵"那样把驱动量压成 0；</description></item>
    ''' <item><description><c>P = 0</c>（模型没有应答分层视图）时严格退化为零算子，松弛层自动降级为一阶弛豫。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>聚合口径</b>：同一面板名可能在多行（多细胞系）里出现，这里取<b>行间真均值</b>
    ''' （<c>Σ / 行数</c>）。注意这与 <see cref="CellularAIPerturbation"/> 里下游响应面板的
    ''' <c>1/(hits × nModels)</c> 口径<b>不同</b>——后者是历史遗留的既有语义（刻意保留），
    ''' 若耦合基照抄，列会被压到接近 0，轨迹退化成阶跃。
    ''' </para>
    ''' <para>
    ''' 面板数超过上限时按"面板总效应能量"（<c>Σ v²</c>）取前 <c>maxPanels</c> 个：
    ''' 第一遍只算能量（不保存向量，<c>O(1)</c> 额外内存），第二遍只为入选面板分配内存。
    ''' </para>
    ''' </remarks>
    Public Class ResponseCoupling

        ''' <summary>默认保留的签名面板数上限。</summary>
        ''' <remarks>
        ''' 512 个面板 × 18,533 基因 × 8 B ≈ 76 MB；再往上就应该改成分块投影而不是整体常驻。
        ''' </remarks>
        Public Const DefaultMaxPanels As Integer = 512

        ''' <summary>能量低于该值的面板视为"无效应"，直接丢弃。</summary>
        Private Const MinEnergy As Double = 1.0E-12

        Private ReadOnly m_basis As Double()()      ' 面板 → 基因向量（已做行间平均）
        Private ReadOnly m_norm As Double()         ' 面板 → ‖u‖²
        Private ReadOnly m_panels As String()
        Private ReadOnly m_sources As String()      ' 面板 → 来源基因（非应答面板为 Nothing）
        Private ReadOnly m_genes As String()

        Private Sub New(genes As String(), panels As String(), sources As String(),
                        basis As Double()(), norm As Double())
            m_genes = genes
            m_panels = panels
            m_sources = sources
            m_basis = basis
            m_norm = norm
        End Sub

        ''' <summary>模型的基因轴（耦合算子的作用空间）。</summary>
        Public ReadOnly Property Genes As String()
            Get
                Return m_genes
            End Get
        End Property

        ''' <summary>入选的面板名（形如 <c>&lt;gene&gt;_high</c>）。</summary>
        Public ReadOnly Property PanelNames As String()
            Get
                Return m_panels
            End Get
        End Property

        ''' <summary>入选面板各自的来源基因（不是应答面板时为 <c>Nothing</c>）。</summary>
        Public ReadOnly Property PanelGenes As String()
            Get
                Return m_sources
            End Get
        End Property

        ''' <summary>入选面板数 <c>P</c>。</summary>
        Public ReadOnly Property PanelCount As Integer
            Get
                Return m_panels.Length
            End Get
        End Property

        ''' <summary>基因数 <c>G</c>。</summary>
        Public ReadOnly Property GeneCount As Integer
            Get
                Return If(m_genes, New String() {}).Length
            End Get
        End Property

        ''' <summary>算子是否为空（没有任何可用面板）。</summary>
        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return m_panels.Length = 0
            End Get
        End Property

        ''' <summary>构造算子时被能量筛选丢弃的面板数（诊断用）。</summary>
        Public Property DroppedPanels As Integer

        ''' <summary>某个基因名对应的列下标；不在轴上时返回 <c>-1</c>（大小写不敏感）。</summary>
        Public Function IndexOf(gene As String) As Integer
            If String.IsNullOrEmpty(gene) Then
                Return -1
            End If

            For i As Integer = 0 To m_genes.Length - 1
                If String.Equals(m_genes(i), gene, StringComparison.OrdinalIgnoreCase) Then
                    Return i
                End If
            Next

            Return -1
        End Function

        ''' <summary>
        ''' 一步耦合驱动量 <c>W·x = Σ_p u_p · (&lt;u_p, x&gt; / ‖u_p‖²)</c>。
        ''' </summary>
        ''' <param name="x">状态向量（长度 G，log2 z 空间）</param>
        ''' <returns>长度 G 的驱动量；算子为空时返回全零</returns>
        Public Function Multiply(x As Double()) As Double()
            Dim y(GeneCount - 1) As Double

            If x Is Nothing OrElse x.Length <> GeneCount Then
                Throw New ArgumentException(
                    $"the state vector has {If(x, New Double() {}).Length} element(s) but the coupling expects {GeneCount}",
                    NameOf(x))
            End If

            For p As Integer = 0 To m_panels.Length - 1
                Dim weight As Double = m_norm(p)

                If weight <= MinEnergy Then
                    Continue For
                End If

                Dim basis As Double() = m_basis(p)
                Dim dot As Double = 0.0

                For g As Integer = 0 To x.Length - 1
                    Dim v As Double = basis(g)

                    If v <> 0.0 Then
                        dot += v * x(g)
                    End If
                Next

                If dot = 0.0 Then
                    Continue For
                End If

                Dim scale As Double = dot / weight

                For g As Integer = 0 To x.Length - 1
                    Dim v As Double = basis(g)

                    If v <> 0.0 Then
                        y(g) += v * scale
                    End If
                Next
            Next

            Return y
        End Function

        ''' <summary>
        ''' 算子的谱半径 <c>ρ(W)</c>：松弛层用它把耦合项归一成压缩映射。
        ''' </summary>
        ''' <param name="iterations">幂迭代次数（算子很"平"时多迭代几次更准）</param>
        ''' <remarks>
        ''' <para>
        ''' <c>W</c> 是半正定投影，<c>ρ(W) = ‖W‖₂</c>。显式构造 <c>G×G</c> 矩阵算特征值是不可能的
        ''' （18533² 个格），所以直接对算子做幂迭代：每次只调 <see cref="Multiply"/>（<c>O(G·P)</c>），
        ''' 起点取第一个面板方向（必在列空间内，且与主特征向量不交的概率为 0）。
        ''' </para>
        ''' <para>
        ''' 面板数很少（典型 2~4 个）时几毫秒即可收敛；结果按 <c>Gain</c> 缓存在
        ''' <see cref="SpectralRadiusValue"/> 里，不会每步重算。
        ''' </para>
        ''' </remarks>
        Public Function SpectralRadius(Optional iterations As Integer = 24) As Double
            If IsEmpty OrElse GeneCount = 0 Then
                Return 0.0
            End If
            If SpectralRadiusValue > 0.0 Then
                Return SpectralRadiusValue
            End If

            Dim v As Double() = DirectCast(m_basis(0).Clone(), Double())
            Dim norm As Double = length(v)

            If norm <= MinEnergy Then
                Return 0.0
            End If

            For g As Integer = 0 To v.Length - 1
                v(g) /= norm
            Next

            Dim rho As Double = 0.0

            For i As Integer = 1 To std.Max(iterations, 1)
                Dim w As Double() = Multiply(v)

                norm = length(w)

                If norm <= MinEnergy Then
                    rho = 0.0
                    Exit For
                End If

                For g As Integer = 0 To v.Length - 1
                    v(g) = w(g) / norm
                Next

                rho = norm
            Next

            SpectralRadiusValue = rho

            Return rho
        End Function

        ''' <summary>谱半径的缓存（首次调用 <see cref="SpectralRadius"/> 时写入）。</summary>
        Private Property SpectralRadiusValue As Double = 0.0

        Private Shared Function length(value As Double()) As Double
            Dim sum As Double = 0.0

            For g As Integer = 0 To value.Length - 1
                sum += value(g) * value(g)
            Next

            Return std.Sqrt(sum)
        End Function

        Public Overrides Function ToString() As String
            Return $"response coupling: {PanelCount} panel(s) x {GeneCount} gene(s), rho={SpectralRadiusValue:0.####}"
        End Function

        ''' <summary>
        ''' 从模型的应答分层视图（<see cref="VirtualCellModel.ResponseRows"/>）构造算子。
        ''' </summary>
        ''' <param name="model">虚拟细胞模型</param>
        ''' <param name="maxPanels">保留的面板数上限（按总效应能量排序）</param>
        ''' <remarks>
        ''' 基因轴一律通过 <see cref="VirtualCellModel.Index"/> 对齐到模型轴，
        ''' 面板基因轴上多出来的基因被丢弃、模型轴上缺失的基因按 0 处理；
        ''' <c>NaN</c>（"未测"）跳过而不是当 0 累加，避免把未测与实测 0 混为一谈。
        ''' </remarks>
        Public Shared Function Create(model As VirtualCellModel,
                                      Optional maxPanels As Integer = DefaultMaxPanels) As ResponseCoupling
            If model Is Nothing Then
                Throw New ArgumentNullException(NameOf(model))
            End If

            Dim genes As String() = If(model.Genes, New String() {})
            Dim limit As Integer = std.Max(maxPanels, 0)
            Dim rows As SummaryRow() = If(model.ResponseRows, New SummaryRow() {})

            If genes.Length = 0 OrElse rows.Length = 0 OrElse limit = 0 Then
                Return New ResponseCoupling(genes, New String() {}, New String() {}, New Double()() {}, New Double() {})
            End If

            ' ---- 第一遍：逐面板累计能量（不保存向量）----
            Dim energy As New Dictionary(Of String, Double)(StringComparer.Ordinal)
            Dim seen As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
            Dim order As New List(Of String)

            For Each row As SummaryRow In rows
                Dim panels As String() = If(row.EffectPerts, New String() {})
                Dim effects As Double()() = row.Effect
                Dim axis As String() = If(row.EffectGenes, New String() {})

                If effects Is Nothing OrElse panels.Length = 0 OrElse axis.Length = 0 Then
                    Continue For
                End If

                For p As Integer = 0 To panels.Length - 1
                    Dim panel As String = panels(p)

                    If String.IsNullOrEmpty(panel) Then
                        Continue For
                    End If

                    Dim total As Double = 0.0

                    For i As Integer = 0 To std.Min(axis.Length, effects.Length) - 1
                        Dim effect As Double() = effects(i)

                        If effect Is Nothing OrElse p >= effect.Length Then
                            Continue For
                        End If

                        Dim v As Double = effect(p)

                        If IsFinite(v) Then
                            total += v * v
                        End If
                    Next

                    Dim current As Double

                    If energy.TryGetValue(panel, current) Then
                        energy(panel) = current + total
                    Else
                        energy(panel) = total
                        seen(panel) = order.Count
                        Call order.Add(panel)
                    End If
                Next
            Next

            ' ---- 选取：能量降序，同能量按首次出现顺序（确定性）----
            Dim ranked As New List(Of (Panel As String, Energy As Double, Ordinal As Integer))

            For Each panel As String In order
                If energy(panel) > MinEnergy Then
                    Call ranked.Add((panel, energy(panel), seen(panel)))
                End If
            Next

            Call ranked.Sort(Function(a, b)
                                 Dim order2 As Integer = b.Energy.CompareTo(a.Energy)

                                 If order2 <> 0 Then
                                     Return order2
                                 End If

                                 Return a.Ordinal.CompareTo(b.Ordinal)
                             End Function)

            Dim selected(If(ranked.Count = 0, -1, std.Min(ranked.Count, limit) - 1)) As String
            Dim dropped As Integer = ranked.Count - If(ranked.Count = 0, 0, selected.Length)

            For p As Integer = 0 To selected.Length - 1
                selected(p) = ranked(p).Panel
            Next

            If selected.Length = 0 Then
                Return New ResponseCoupling(genes, New String() {}, New String() {}, New Double()() {}, New Double() {})
            End If

            ' ---- 第二遍：只为入选面板分配并累加 ----
            Dim index As Dictionary(Of String, Integer) = model.Index
            Dim basis As Double()() = New Double(selected.Length - 1)() {}
            Dim counts(selected.Length - 1) As Integer

            For p As Integer = 0 To selected.Length - 1
                basis(p) = New Double(genes.Length - 1) {}
            Next

            For Each row As SummaryRow In rows
                Dim panels As String() = If(row.EffectPerts, New String() {})
                Dim effects As Double()() = row.Effect
                Dim axis As String() = If(row.EffectGenes, New String() {})

                If effects Is Nothing OrElse panels.Length = 0 OrElse axis.Length = 0 Then
                    Continue For
                End If

                For p As Integer = 0 To panels.Length - 1
                    Dim slot As Integer = Array.IndexOf(selected, panels(p))

                    If slot < 0 Then
                        Continue For
                    End If

                    Dim target As Double() = basis(slot)
                    Dim touched As Boolean = False

                    For i As Integer = 0 To std.Min(axis.Length, effects.Length) - 1
                        Dim effect As Double() = effects(i)

                        If effect Is Nothing OrElse p >= effect.Length Then
                            Continue For
                        End If

                        Dim v As Double = effect(p)

                        If Not IsFinite(v) Then
                            Continue For
                        End If

                        Dim at As Integer = -1

                        If Not index.TryGetValue(If(axis(i), ""), at) Then
                            Continue For
                        End If
                        If at < 0 OrElse at >= target.Length Then
                            Continue For
                        End If

                        target(at) += v
                        touched = True
                    Next

                    If touched Then
                        counts(slot) += 1
                    End If
                Next
            Next

            Dim norm(selected.Length - 1) As Double
            Dim sources(selected.Length - 1) As String

            For p As Integer = 0 To selected.Length - 1
                Dim vector As Double() = basis(p)
                Dim n As Integer = std.Max(counts(p), 1)
                Dim sq As Double = 0.0

                For g As Integer = 0 To vector.Length - 1
                    vector(g) /= n
                    sq += vector(g) * vector(g)
                Next

                norm(p) = sq
                sources(p) = SummaryAssembly.ResponseTargetOf(selected(p))
            Next

            Return New ResponseCoupling(genes, selected, sources, basis, norm) With {
                .DroppedPanels = dropped
            }
        End Function

        Private Shared Function IsFinite(v As Double) As Boolean
            Return Not (Double.IsNaN(v) OrElse Double.IsInfinity(v))
        End Function

    End Class

End Namespace
