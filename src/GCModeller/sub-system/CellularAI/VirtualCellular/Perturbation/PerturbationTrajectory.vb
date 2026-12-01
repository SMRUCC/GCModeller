Imports System
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

Namespace Perturbation

    ''' <summary>
    ''' 一次虚拟扰动的<b>伪时间轨迹</b>：逐步的基因均值曲线 + 末态单细胞矩阵。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>两步走</b>：松弛层（<see cref="RelaxationLayer"/>）在"基因均值 log2 z"空间迭代出
    ''' <c>x(0) … x(steps)</c>，其中 <c>x(0)</c> 是干预前基线、<c>x(∞)</c> 以 CellularAI 的合成终态
    ''' <c>z*</c> 为不动点；然后<b>只跑一次</b>计数合成拿到末态单细胞矩阵
    ''' （<see cref="Terminal"/>），再按 <c>2^(x(t,g) − x(steps,g))</c> 对每个细胞的计数做逐基因对数平移，
    ''' 得到每一步的样本向量。这样代价 ≈ 一次扰动，而不是 <c>steps</c> 次。
    ''' </para>
    ''' <para>
    ''' <b>为什么保留细胞级结构</b>：如果只给均值曲线，下游没法算"每个细胞的 z-score / 表达比例"；
    ''' 而按对数平移复用末态细胞的秩与离散度，既保持了单细胞异质性，又让
    ''' <c>t = steps</c> 严格等于合成结果（<see cref="Trajectory"/>(steps, g) 与
    ''' <see cref="Terminal"/> 的对应列逐元素相同）、<c>t = 0</c> 回到对照水平。
    ''' </para>
    ''' <para>
    ''' <b>内存</b>：只有<b>焦点基因</b>（<see cref="FocusGenes"/>）带样本向量，
    ''' 其余基因在 <see cref="Trajectory"/> 里是 <c>Nothing</c>。
    ''' 默认焦点头 100 个基因时约 <c>(steps+1) × 100 × 细胞数 × 8B</c>
    ''' （21 步 × 100 基因 × 1200 细胞 ≈ 20 MB）；全基因时按同一比例放大。
    ''' </para>
    ''' </remarks>
    Public Class PerturbationTrajectory

        ''' <summary>上下文名（未注入时为 <c>model</c>）。</summary>
        Public Property Context As String = "model"

        ''' <summary>扰动名（多基因用 <c>+</c> 连接）。</summary>
        Public Property Perturbation As String

        ''' <summary>目标基因（模型轴上的规范名；多基因联合时逐个列出）。</summary>
        Public Property Targets As String()

        ''' <summary>干预模式（小写）。</summary>
        Public Property Mode As String

        ''' <summary>剂量。</summary>
        Public Property Dose As Double = 1.0

        ''' <summary>阻尼系数 ω。</summary>
        Public Property Omega As Double

        ''' <summary>每步相对终态的最大偏移 Δ（log2 单位）。</summary>
        Public Property MaxShift As Double

        ''' <summary>耦合增益 α（<c>1</c> = 未限幅；见 <see cref="RelaxationLayer.Gain"/>）。</summary>
        Public Property CouplingGain As Double = 1.0

        ''' <summary>基因轴（<see cref="MeanZ"/> 与 <see cref="Trajectory"/> 的第二维）。</summary>
        Public Property Genes As String()

        ''' <summary>伪时间轴（长度 = steps + 1，取值 0 … 1）；仅用于画图 / 导出。</summary>
        Public Property Times As Double()

        ''' <summary>逐步的基因均值（<c>[step, gene]</c>，log2 z 空间；<c>[0, ·]</c> 为基线）。</summary>
        Public Property MeanZ As Double(,)

        ''' <summary>每步残差（<c>max|x(t)−x(t−1)|</c>，长度 = steps + 1，<c>[0]</c> 恒为 0）。</summary>
        Public Property Residual As Double()

        ''' <summary>是否在步数预算内收敛到不动点。</summary>
        Public Property Converged As Boolean

        ''' <summary>首次满足容差的步号；未收敛为 <c>-1</c>。</summary>
        Public Property ConvergedAt As Integer = -1

        ''' <summary>焦点基因的列下标（带样本向量的基因）。</summary>
        Public Property FocusGenes As Integer()

        ''' <summary>
        ''' 逐步的单细胞样本向量（<c>[step, gene] = samples</c>，长度 = 细胞数）；
        ''' 非焦点基因为 <c>Nothing</c>。
        ''' </summary>
        ''' <remarks>
        ''' 这个矩阵与 <see cref="InterventionResult.DynamicTrajectory"/> 是<b>同一个对象</b>：
        ''' 约定 <c>[0, g]</c> 是干预前基线、<c>[steps, g]</c> 是合成终态。
        ''' </remarks>
        Public Property Trajectory As Double(,)()

        ''' <summary>对照（干预前）逐基因均值 CPM，用于把 log2 z 还原成 CPM。</summary>
        Public Property Wildtype As Double()

        ''' <summary>末态扰动的完整产出（单细胞矩阵 + 差异表达汇总）。</summary>
        Public Property Terminal As PerturbationBlock

        ''' <summary>末态的差异表达汇总（已填充 <see cref="InterventionResult.DynamicTrajectory"/>）。</summary>
        Public Property Result As InterventionResult

        ''' <summary>实际迭代步数。</summary>
        Public ReadOnly Property Steps As Integer
            Get
                Return If(MeanZ Is Nothing, 0, MeanZ.GetLength(0) - 1)
            End Get
        End Property

        ''' <summary>细胞数（带样本向量的步内长度）。</summary>
        Public ReadOnly Property CellCount As Integer
            Get
                Return If(Terminal Is Nothing, 0, Terminal.CellCount)
            End Get
        End Property

        ''' <summary>某一步的伪时间（<c>frame / steps</c>）。</summary>
        Public Function PseudoTime(frame As Integer) As Double
            If Times Is Nothing OrElse Times.Length = 0 Then
                Return 0.0
            End If

            Return Times(std.Max(std.Min(frame, Times.Length - 1), 0))
        End Function

        ''' <summary>某一步、某个基因的均值 CPM（由 <see cref="MeanZ"/> 与对照均值还原）。</summary>
        Public Function MeanCpm(frame As Integer, gene As Integer) As Double
            If MeanZ Is Nothing OrElse Wildtype Is Nothing Then
                Return 0.0
            End If
            If gene < 0 OrElse gene >= Wildtype.Length Then
                Return 0.0
            End If

            Dim at As Integer = std.Max(std.Min(frame, MeanZ.GetLength(0) - 1), 0)
            Dim z As Double = MeanZ(at, gene)

            If Double.IsNaN(z) Then
                Return 0.0
            End If

            Return Wildtype(gene) * std.Pow(2.0, std.Max(std.Min(z, 20.0), -20.0))
        End Function

        ''' <summary>基因名 → 列下标；不在轴上返回 <c>-1</c>（大小写不敏感）。</summary>
        Public Function IndexOf(gene As String) As Integer
            Dim axis As String() = If(Genes, New String() {})

            For i As Integer = 0 To axis.Length - 1
                If String.Equals(axis(i), gene, StringComparison.OrdinalIgnoreCase) Then
                    Return i
                End If
            Next

            Return -1
        End Function

        ''' <summary>某个基因的 log2 z 曲线（长度 = steps + 1）；不在轴上返回 <c>Nothing</c>。</summary>
        Public Function TrackOf(gene As String) As Double()
            Dim at As Integer = IndexOf(gene)

            If at < 0 OrElse MeanZ Is Nothing Then
                Return Nothing
            End If

            Dim track(MeanZ.GetLength(0) - 1) As Double

            For t As Integer = 0 To track.Length - 1
                track(t) = MeanZ(t, at)
            Next

            Return track
        End Function

        ''' <summary>某个基因的逐步样本向量；不是焦点基因（或不在轴上）返回 <c>Nothing</c>。</summary>
        Public Function SamplesOf(gene As String) As Double()()
            Dim at As Integer = IndexOf(gene)

            If at < 0 OrElse Trajectory Is Nothing Then
                Return Nothing
            End If

            Dim steps As Integer = Trajectory.GetLength(0)
            Dim samples As Double()() = New Double(steps - 1)() {}

            For t As Integer = 0 To steps - 1
                samples(t) = Trajectory(t, at)
            Next

            Return samples
        End Function

        ''' <summary>是否带某个基因的样本向量。</summary>
        Public Function HasSamples(gene As String) As Boolean
            Dim at As Integer = IndexOf(gene)

            If at < 0 OrElse Trajectory Is Nothing Then
                Return False
            End If

            Return Trajectory(0, at) IsNot Nothing
        End Function

        Public Overrides Function ToString() As String
            Return $"{Context}/{Perturbation} [{Mode} x{Dose:0.###}]: {Steps} step(s) x {CellCount} cell, " &
                   $"omega={Omega:0.###}, gain={CouplingGain:0.####}, converged={Converged}(at {ConvergedAt}), " &
                   $"focus={If(FocusGenes, New Integer() {}).Length}"
        End Function

    End Class

End Namespace
