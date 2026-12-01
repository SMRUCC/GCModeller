Imports System
Imports std = System.Math

Namespace Perturbation

    ''' <summary>
    ''' 松弛迭代的数值结果：逐步状态、每步残差与收敛信息。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <see cref="States"/>(0) 是初值（伪时间轴的 <c>t = 0</c>，即干预前基线），
    ''' <see cref="States"/>(n) 是第 n 步的状态；<see cref="Residual"/>(n) 是 <c>n − 1 → n</c>
    ''' 这一步的 <c>max|x(t) − x(t−1)|</c>。
    ''' </para>
    ''' <para>
    ''' 提前收敛后，剩余的时间步会<b>复制</b>收敛状态（残差记 0），
    ''' 这样上层拿到的状态矩阵始终是 <c>(steps + 1) × G</c> 的规整形状，
    ''' 画图 / 导出不必再处理锯齿。
    ''' </para>
    ''' </remarks>
    Public Class RelaxationResult

        ''' <summary>逐步状态（<c>[step, gene]</c>，长度 = steps + 1）。</summary>
        Public Property States As Double()()

        ''' <summary>每步残差（<c>[step]</c>，长度 = steps + 1，<c>[0]</c> 恒为 0）。</summary>
        Public Property Residual As Double()

        ''' <summary>首次满足容差的步号；未收敛时为 <c>-1</c>。</summary>
        Public Property ConvergedAt As Integer = -1

        ''' <summary>本次迭代使用的阻尼系数 ω。</summary>
        Public Property Omega As Double

        ''' <summary>每步相对终态的最大偏移（log2 单位）。</summary>
        Public Property MaxShift As Double

        ''' <summary>耦合增益 α（<c>1</c> = 未限幅；<c>0</c> = 耦合被完全抑制）。</summary>
        Public Property CouplingGain As Double = 1.0

        ''' <summary>实际迭代步数（= <c>States.Length − 1</c>）。</summary>
        Public ReadOnly Property Steps As Integer
            Get
                Return If(States Is Nothing, 0, States.Length - 1)
            End Get
        End Property

        ''' <summary>是否在预算内收敛。</summary>
        Public ReadOnly Property Converged As Boolean
            Get
                Return ConvergedAt >= 0
            End Get
        End Property

        ''' <summary>末端状态（<c>t = steps</c>）。</summary>
        Public ReadOnly Property Terminal As Double()
            Get
                Return If(States Is Nothing OrElse States.Length = 0, Nothing, States(States.Length - 1))
            End Get
        End Property

        ''' <summary>取某一步的状态（越界时返回末端状态）。</summary>
        Public Function State(frame As Integer) As Double()
            If States Is Nothing OrElse States.Length = 0 Then
                Return Nothing
            End If

            Return States(std.Max(std.Min(frame, States.Length - 1), 0))
        End Function

        Public Overrides Function ToString() As String
            Return $"relaxation: {Steps} step(s), omega={Omega:0.###}, gain={CouplingGain:0.####}, " &
                   $"converged at {ConvergedAt}, residual={If(Residual Is Nothing OrElse Residual.Length = 0, Double.NaN, Residual(Residual.Length - 1)):E3}"
        End Function

    End Class

    ''' <summary>
    ''' 显式松弛层：<c>x(t+1) = x(t) + ω·(f(W·x(t)) − x(t))</c>，
    ''' 以 CellularAI 的合成终态 <c>z*</c> 为 <c>t → ∞</c> 的严格约束。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>驱动量的构造</b>：把 <c>f</c> 取成"锚定在 <c>z*</c> 上的有界传播算子"
    ''' </para>
    ''' <code>f(W·x) = z* + Δ·tanh( α·(W·(x − z*)) / Δ )</code>
    ''' <para>
    ''' 三项性质直接由构造保证：
    ''' </para>
    ''' <list type="number">
    ''' <item><description><b>终态是不动点</b>：<c>x = z*</c> 时 <c>W·(x − z*) = 0</c> ⇒
    ''' <c>f = z*</c> ⇒ <c>x(t+1) = z*</c>。这不是"调参调出来的"，是恒等式。</description></item>
    ''' <item><description><b>每步偏离有界</b>：<c>tanh</c> 把驱动量钳在 <c>z* ± Δ</c> 之内，
    ''' 轨迹不会出现"先冲到 +6 再崩到 −12"那种越界瞬态。</description></item>
    ''' <item><description><b>收敛</b>：<c>α = min(1, 0.9 / ρ(W))</c>（<c>ρ</c> 是耦合算子的谱半径），
    ''' 于是 <c>α‖W‖ ≤ 0.9 &lt; 1</c>，整体迭代是压缩比为
    ''' <c>(1−ω) + 0.9ω &lt; 1</c> 的压缩映射，不动点唯一 ⇒ 必然收敛到 <c>z*</c>。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>为什么必须做谱半径归一</b>：<c>W</c> 是"到签名子空间的正交投影"（半正定），
    ''' 面板集中时它的范数可以远大于 1。早期实现直接把 <c>W·x</c> 送进饱和函数、
    ''' 再用一个常数偏置去补偿不动点：不动点仍然对，但<b>瞬态不收敛</b>——
    ''' 实测某个模型上靶基因先升到 +6.4 再一路掉到 −12.3（被另一个负饱和不动点吸走）。
    ''' 归一之后同一份数据给出单调、有界、可解释的曲线。
    ''' </para>
    ''' <para>
    ''' <b>降级路径</b>：<c>W = 0</c>（模型没有应答分层视图）时 <c>f ≡ z*</c>，
    ''' 迭代退化为"每一步朝 <c>z*</c> 走 <c>ω</c> 比例的几何收敛"；
    ''' <c>z* = 0</c>（<c>dose = 0</c>）时系统原地不动。
    ''' </para>
    ''' <para>
    ''' 本模块是<b>纯数值内核</b>：不依赖模型、不做 IO，可以直接单测。
    ''' </para>
    ''' </remarks>
    Public Module RelaxationLayer

        ''' <summary>默认饱和尺度（<see cref="Saturate"/> / <see cref="InverseSaturate"/> 的默认值）。</summary>
        Public Const DefaultSaturation As Double = 12.5

        ''' <summary>默认的每步偏离上界 Δ（log2 单位）。</summary>
        ''' <remarks>
        ''' 2 个 log2 单位 = 4 倍表达量：足够让网络结构把曲线"弯"出来，
        ''' 又不至于让中间帧变成物理上不可读的极端值。
        ''' </remarks>
        Public Const DefaultMaxShift As Double = 2.0

        ''' <summary>耦合项的目标 Lipschitz 上界：<c>α‖W‖ ≤ 0.25</c>。</summary>
        ''' <remarks>
        ''' 这个值直接决定收敛速度：偏差的对数衰减率约为 <c>(1−ω) + ω·α‖W‖</c>。
        ''' 取 0.9 时衰减率 ≈ 0.94/步，40 步只压到 1E-2 量级，"末帧 = 合成细胞"就不成立；
        ''' 取 0.25 时衰减率 ≈ 0.62/步（ω = 0.5），20 余步即可进容差。
        ''' 代价是网络结构对曲线的形变被限制在 <c>0.25·Δ ≈ 0.5</c> 个 log2 单位——
        ''' 仍然足以让不同基因的时间先后分明，又不会把轨迹拉成"假振荡"。
        ''' </remarks>
        Private Const ContractTarget As Double = 0.25

        ''' <summary>饱和激活 <c>f(y) = zsat·tanh(y / zsat)</c>。</summary>
        Public Function Saturate(y As Double, Optional zsat As Double = DefaultSaturation) As Double
            If zsat <= 0.0 Then
                Return y
            End If

            Return zsat * std.Tanh(y / zsat)
        End Function

        ''' <summary>饱和激活的逆 <c>f⁻¹(v) = zsat·atanh(v / zsat)</c>（诊断 / 单测用）。</summary>
        Public Function InverseSaturate(v As Double, Optional zsat As Double = DefaultSaturation) As Double
            If zsat <= 0.0 Then
                Return v
            End If

            Const margin As Double = 0.999999
            Dim ratio As Double = std.Max(std.Min(v / zsat, margin), -margin)

            Return zsat * std.Atanh(ratio)
        End Function

        ''' <summary>
        ''' 耦合增益 <c>α</c>：把耦合算子的谱半径归一到 <c>0.9</c> 以内（已足够小时返回 1）。
        ''' </summary>
        ''' <param name="coupling">耦合算子（<c>Nothing</c> / 空算子时返回 1，等价于退化成一阶弛豫）</param>
        Public Function Gain(coupling As ResponseCoupling) As Double
            If coupling Is Nothing OrElse coupling.IsEmpty Then
                Return 1.0
            End If

            Dim rho As Double = coupling.SpectralRadius()

            If rho <= ContractTarget OrElse rho <= 0.0 Then
                Return 1.0
            End If

            Return ContractTarget / rho
        End Function

        ''' <summary>
        ''' 迭代求轨迹：<c>x(t+1) = x(t) + ω·(f(W·x(t)) − x(t))</c>，
        ''' <c>f(W·x) = z* + Δ·tanh(α·W·(x − z*) / Δ)</c>。
        ''' </summary>
        ''' <param name="coupling">耦合算子（<c>Nothing</c> / 空算子 = 一阶弛豫）</param>
        ''' <param name="zStar">合成终态目标（长度 G），同时是迭代的不动点</param>
        ''' <param name="x0">初值（长度 G）；<c>Nothing</c> 或长度不符时用全零（干预前基线）</param>
        ''' <param name="omega">阻尼系数，必须在 <c>(0, 1]</c> 内</param>
        ''' <param name="steps">迭代步数（≥ 0）</param>
        ''' <param name="tolerance">收敛容差（<c>max|x(t)−x(t−1)|</c> 小于它即停）；<c>≤ 0</c> 表示不提前停</param>
        ''' <param name="maxShift">每步相对终态的最大偏移 Δ（log2 单位）；<c>≤ 0</c> 表示用 <see cref="DefaultMaxShift"/></param>
        Public Function Solve(coupling As ResponseCoupling, zStar As Double(),
                              x0 As Double(), omega As Double, steps As Integer,
                              tolerance As Double,
                              Optional maxShift As Double = DefaultMaxShift) As RelaxationResult
            If zStar Is Nothing OrElse zStar.Length = 0 Then
                Throw New ArgumentException("the terminal state is empty", NameOf(zStar))
            End If
            If omega <= 0.0 OrElse omega > 1.0 OrElse Double.IsNaN(omega) Then
                Throw New ArgumentOutOfRangeException(NameOf(omega), omega, "omega must fall in (0, 1]")
            End If
            If steps < 0 Then
                Throw New ArgumentOutOfRangeException(NameOf(steps), steps, "the step budget can not be negative")
            End If

            Dim n As Integer = zStar.Length
            Dim shift As Double = If(maxShift > 0.0, maxShift, DefaultMaxShift)
            Dim alpha As Double = Gain(coupling)
            Dim useCoupling As Boolean = coupling IsNot Nothing AndAlso Not coupling.IsEmpty AndAlso
                                         coupling.GeneCount = n
            Dim states As Double()() = New Double(steps)() {}
            Dim residual(steps) As Double
            Dim idle As Double() = New Double(n - 1) {}

            states(0) = If(x0 Is Nothing OrElse x0.Length <> n,
                           New Double(n - 1) {},
                           DirectCast(x0.Clone(), Double()))

            Dim convergedAt As Integer = -1

            For t As Integer = 1 To steps
                Dim previous As Double() = states(t - 1)
                Dim current(n - 1) As Double
                Dim worst As Double = 0.0

                If useCoupling Then
                    Dim deviation(n - 1) As Double

                    For g As Integer = 0 To n - 1
                        deviation(g) = previous(g) - zStar(g)
                    Next

                    Dim drive As Double() = coupling.Multiply(deviation)
                    Dim projected As Double() = projection(drive, alpha, shift)

                    For g As Integer = 0 To n - 1
                        Dim activated As Double = zStar(g) + projected(g)
                        Dim nextValue As Double = previous(g) + omega * (activated - previous(g))
                        Dim delta As Double = std.Abs(nextValue - previous(g))

                        current(g) = nextValue

                        If delta > worst Then
                            worst = delta
                        End If
                    Next
                Else
                    ' 无耦合：f ≡ z*，退化成朝终态的几何收敛
                    For g As Integer = 0 To n - 1
                        Dim nextValue As Double = previous(g) + omega * (zStar(g) - previous(g))
                        Dim delta As Double = std.Abs(nextValue - previous(g))

                        current(g) = nextValue

                        If delta > worst Then
                            worst = delta
                        End If
                    Next
                End If

                states(t) = current
                residual(t) = worst

                If tolerance > 0.0 AndAlso worst <= tolerance Then
                    convergedAt = t

                    ' 预算内已收敛：剩余时间步复制收敛态，保持状态矩阵形状规整
                    For k As Integer = t + 1 To steps
                        states(k) = DirectCast(current.Clone(), Double())
                        residual(k) = 0.0
                    Next

                    Exit For
                End If
            Next

            Return New RelaxationResult With {
                .States = states,
                .Residual = residual,
                .ConvergedAt = convergedAt,
                .Omega = omega,
                .MaxShift = shift,
                .CouplingGain = alpha
            }
        End Function

        ''' <summary><c>Δ·tanh(α·y/Δ)</c>：把耦合位移钳到 <c>±Δ</c> 且保持符号。</summary>
        Private Function projection(value As Double(), alpha As Double, shift As Double) As Double()
            Dim result(value.Length - 1) As Double

            For g As Integer = 0 To value.Length - 1
                result(g) = shift * std.Tanh(alpha * value(g) / shift)
            Next

            Return result
        End Function

    End Module

End Namespace
