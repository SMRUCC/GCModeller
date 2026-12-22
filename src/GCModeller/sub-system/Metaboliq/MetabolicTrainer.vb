Imports Microsoft.VisualBasic.DeepLearning.LiquidNeuralNetwork
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports std = System.Math

''' <summary>
''' PINN 风格多目标训练的损失权重与优化超参数
''' </summary>
Public Class MetabolicTrainerConfig

    ''' <summary>λ_data：浓度轨迹拟合项权重</summary>
    Public Property LambdaData As Double = 1.0

    ''' <summary>λ1：质量守恒项 ‖S·v̂‖² 权重</summary>
    Public Property LambdaMass As Double = 1.0

    ''' <summary>
    ''' λ2：热力学可行性项（ΔG 方向性）权重。
    ''' 判据：有净通量的反应不得逆着浓度梯度运行，罚 <c>Σ_j max(0, â_j·dg_j)²</c>，
    ''' 其中 <c>dg_j = ln(Q_j/Keq_j) = ΔG_j/RT</c>，<c>â_j = tanh(v_j/FluxScale)</c>。
    ''' </summary>
    Public Property LambdaThermo As Double = 0.5

    ''' <summary>λ3：通量监督项 ‖v̂ − v_MFA‖² 权重（无真值通量时设为 0）</summary>
    Public Property LambdaFlux As Double = 0.1

    ''' <summary>混合动力学模式；Off 保持旧 LTC 行为，FluxReadout/StateCoupled 启用混合机理通量</summary>
    Public Property KineticsMode As KineticsHybridMode = KineticsHybridMode.Off

    ''' <summary>StateCoupled 模式下机理质量平衡项对隐藏状态的耦合系数</summary>
    Public Property KineticsCoupling As Double = 1.0

    ''' <summary>
    ''' 热力学可行性项的可调参数（活跃度门控尺度、浓度下限、推动力钳制等）
    ''' 由 <see cref="ThermoContext.Config"/> 持有，经 <see cref="MetabolicTrainer.SetThermo"/> 注入；
    ''' 这里保留一份默认值，是为了让 <see cref="MetabolicTrainer.SetThermo(ThermoContext, ThermoConfig)"/>
    ''' 的重载可以在没有显式构造上下文时覆盖它。
    ''' </summary>
    Public Property Thermo As ThermoConfig

    Public Sub New()
        Me.Thermo = New ThermoConfig()
    End Sub

    ''' <summary>学习率</summary>
    Public Property LearningRate As Double = 0.005

    ''' <summary>训练轮数</summary>
    Public Property Epochs As Integer = 300

    ''' <summary>学习率预热轮数（在前 N 轮线性放大学习率，稳定 ODE 训练初期）</summary>
    Public Property WarmupEpochs As Integer = 20

    ''' <summary>梯度裁剪阈值（按全部参数的全局 L2 范数）</summary>
    Public Property GradientClip As Double = 5.0

    ''' <summary>teacher forcing 初始概率（训练早期用真实浓度覆盖状态）</summary>
    Public Property TeacherForcingStart As Double = 0.9

    ''' <summary>teacher forcing 结束概率（后期切换到自由运行）</summary>
    Public Property TeacherForcingEnd As Double = 0.0

    ''' <summary>是否打印训练进度</summary>
    Public Property Verbose As Boolean = True

    ''' <summary>每隔多少轮打印一次</summary>
    Public Property LogEvery As Integer = 10

    ''' <summary>随机种子（teacher forcing 采样）</summary>
    Public Property Seed As Integer = 123

End Class

''' <summary>
''' 单轮（或一次评估）的四路损失分解
''' </summary>
Public Class EpochLoss

    Public Property Epoch As Integer
    Public Property Data As Double
    Public Property Mass As Double
    Public Property Thermo As Double
        Public Property Flux As Double

        ''' <summary>混合机理通量的诊断量：有效动力学反应上 |v - v_mech| 的均值</summary>
        Public Property Kinetic As Double

        ''' <summary>
        ''' 只读诊断：不可逆反应出现负通量的条数（按"反应 × 时刻"累计）。
        ''' 通量读取头对不可逆反应取 v = e·σ(·)（e ≥ 0），结构上保证 v ≥ 0，
        ''' 因此正常应为 0；不为 0 说明硬约束被破坏，需要排查。
        ''' </summary>
        Public Property NegFlux As Integer

        Public ReadOnly Property Total As Double
            Get
                Return Data + Mass + Thermo + Flux
            End Get
        End Property

    Public Overrides Function ToString() As String
        Return $"epoch {Epoch,4}: total={Total:F6} (data={Data:F6} mass={Mass:F6} thermo={Thermo:F6} flux={Flux:F6} neg={NegFlux})"
    End Function

End Class

''' <summary>
''' 轻量 Adam 优化器，用于更新不属于 <see cref="LiquidNeuralNetwork"/> 的自持参数
''' （本项目中是通量读取头）
''' </summary>
Public Class AdamOptimizer

    Private ReadOnly _m As New Dictionary(Of String, Tensor)()
    Private ReadOnly _v As New Dictionary(Of String, Tensor)()
    Private _t As Integer = 0

    Public Property LearningRate As Double = 0.005
    Public Property Beta1 As Double = 0.9
    Public Property Beta2 As Double = 0.999
    Public Property Epsilon As Double = 0.00000001

    ''' <summary>
    ''' 按梯度配对列表做一步 Adam 更新
    ''' </summary>
    Public Sub [Step](pairs As IEnumerable(Of ParameterPair), Optional learningRateScale As Double = 1.0)
        _t += 1

        Dim b1 = std.Pow(Beta1, _t)
        Dim b2 = std.Pow(Beta2, _t)

        For Each pair In pairs
            Dim key = pair.Name

            If Not _m.ContainsKey(key) Then
                _m.Add(key, Tensor.Zeros(pair.Value.Shape))
                _v.Add(key, Tensor.Zeros(pair.Value.Shape))
            End If

            Dim m = _m(key)
            Dim v = _v(key)
            Dim p = pair.Value
            Dim g = pair.Gradient
            Dim lr = LearningRate * learningRateScale

            For i = 0 To p.Length - 1
                m(i) = Beta1 * m(i) + (1 - Beta1) * g(i)
                v(i) = Beta2 * v(i) + (1 - Beta2) * g(i) * g(i)

                Dim mHat = m(i) / (1 - b1)
                Dim vHat = v(i) / (1 - b2)

                p(i) -= lr * mHat / (std.Sqrt(vHat) + Epsilon)
            Next
        Next
    End Sub

    ''' <summary>计算全部梯度的全局 L2 范数</summary>
    Public Shared Function GlobalNorm(pairs As IEnumerable(Of ParameterPair)) As Double
        Dim sq As Double = 0.0

        For Each pair In pairs
            Dim g = pair.Gradient

            For i = 0 To g.Length - 1
                sq += g(i) * g(i)
            Next
        Next

        Return std.Sqrt(sq)
    End Function

    ''' <summary>按全局 L2 范数原地裁剪全部梯度</summary>
    Public Shared Sub ClipGlobal(pairs As IEnumerable(Of ParameterPair), threshold As Double)
        Dim norm = GlobalNorm(pairs)

        If norm <= threshold OrElse norm = 0.0 Then
            Return
        End If

        Dim scale = threshold / norm

        For Each pair In pairs
            Dim g = pair.Gradient

            For i = 0 To g.Length - 1
                g(i) = g(i) * scale
            Next
        Next
    End Sub

    ''' <summary>检测梯度中是否出现 NaN / Inf（ODE 训练中常见的数值故障）</summary>
    Public Shared Function HasNonFinite(pairs As IEnumerable(Of ParameterPair)) As Boolean
        For Each pair In pairs
            Dim g = pair.Gradient

            For i = 0 To g.Length - 1
                If Double.IsNaN(g(i)) OrElse Double.IsInfinity(g(i)) Then
                    Return True
                End If
            Next
        Next

        Return False
    End Function

End Class

''' <summary>
''' 代谢网络的 BPTT 训练器
''' </summary>
''' <remarks>
''' 损失函数（readme 第五节，PINN 风格）：
''' <code>
''' L = λ_data·‖ĉ − c‖²            (仅在观测点计算，天然支持不规则采样与缺失值)
'''   + λ1·‖S·v̂‖²                  (质量守恒 / 稳态软约束)
'''   + λ2·Σ_j max(0, â_j·dg_j)²    (热力学可行性：有通量的反应不得逆浓度梯度运行)
'''   + λ3·‖v̂ − v_MFA‖²             (通量监督，可选)
''' </code>
''' 其中 <c>dg_j = ln(Q_j/Keq_j)</c> 由模型预测的浓度算出，<c>â_j = tanh(v_j/FluxScale)</c> 为活跃度门控。
''' 
''' 反向传播分两条路径汇合到隐藏状态：
''' 浓度拟合项与热力学项（经 ĉ）走 <c>Liquid.BackwardOutput</c>，
''' 通量相关项（质量守恒、热力学、通量监督）经 <c>FluxBackward</c>，
''' 两者相加后再交给 <c>Liquid.BackwardLiquid</c> 完成跨时间步的 BPTT。
''' 
''' 注意：热力学项对 ĉ 的梯度<strong>必须在调用 BackwardOutput 之前</strong>并入 dOut，顺序不可颠倒。
''' </remarks>
Public Class MetabolicTrainer

#Region "字段与属性"

    Public ReadOnly Property Model As MetabolicLiquidNetwork
    Public ReadOnly Property Config As MetabolicTrainerConfig

    ''' <summary>LNN 侧参数（τ / W / U / b / 门控 / 输出层）的优化器</summary>
    Private ReadOnly _lnnTrainer As LNNTrainer

    ''' <summary>通量读取头参数的优化器</summary>
    Private ReadOnly _adam As AdamOptimizer

    Private ReadOnly _rng As Random
    Private ReadOnly _m As Integer
    Private ReadOnly _r As Integer
    Private ReadOnly _nAll As Integer

    ''' <summary>热力学可行性项的实现（未注入上下文时为 Nothing，该项不参与训练）</summary>
    Private _thermo As ThermoFeasibility

    ''' <summary>最近一次前向中不可逆反应出现负通量的累计条数（只读诊断）</summary>
    Private _negFlux As Integer

#End Region

    ''' <summary>
    ''' 注入热力学上下文以启用 λ2；传 Nothing 则关闭该项
    ''' </summary>
    ''' <param name="context">反归一化参数 + Keq 先验</param>
    Public Sub SetThermo(context As ThermoContext)
        _thermo = If(context Is Nothing, Nothing, New ThermoFeasibility(Model.Graph, context))

        If context IsNot Nothing AndAlso Model.Kinetics IsNot Nothing Then
            Model.Kinetics.SetNormalization(
                context.InternalMeans, context.InternalStds,
                context.BoundaryMeans, context.BoundaryStds)
        End If
    End Sub

    ''' <summary>
    ''' 在给定上下文的基础上覆盖热力项配置（内部会以新配置重建一份 <see cref="ThermoContext"/>）
    ''' </summary>
    Public Sub SetThermo(context As ThermoContext, config As ThermoConfig)
        If context Is Nothing OrElse config Is Nothing Then
            Call SetThermo(context)
            Exit Sub
        End If

        Call SetThermo(New ThermoContext(context.InternalMeans, context.InternalStds,
                                         context.BoundaryMeans, context.BoundaryStds,
                                         context.Keq, context.MissingKeqCount, config))
    End Sub

    ''' <summary>当前生效的热力学可行性项（未启用时为 Nothing）</summary>
    Public ReadOnly Property Thermo As ThermoFeasibility
        Get
            Return _thermo
        End Get
    End Property

    ''' <summary>最近一次前向中不可逆反应出现负通量的累计条数（结构应保证恒为 0）</summary>
    Public ReadOnly Property NegativeFluxCount As Integer
        Get
            Return _negFlux
        End Get
    End Property

    Public Sub New(model As MetabolicLiquidNetwork, Optional config As MetabolicTrainerConfig = Nothing)
        Me.Model = model
        Me.Config = If(config, New MetabolicTrainerConfig())

        ' 梯度裁剪统一在本训练器里按"全部参数"做，避免两处裁剪尺度不一致
        _lnnTrainer = New LNNTrainer(model.Liquid, Me.Config.LearningRate) With {
            .OptimizerType = "adam",
            .Verbose = False,
            .UseGradientClipping = False
        }
        _adam = New AdamOptimizer With {.LearningRate = Me.Config.LearningRate}
        _rng = New Random(Me.Config.Seed)

        _m = model.MetaboliteCount
        _r = model.ReactionCount
        _nAll = model.Graph.MetaboliteIds.Length
    End Sub

    ''' <summary>模型全部可训练参数的 (名称, 参数, 梯度) 配对</summary>
    Public Function GetAllParameterPairs() As List(Of ParameterPair)
        Return Model.Liquid.GetParameterPairs().Concat(Model.GetFluxHeadPairs()).ToList()
    End Function

#Region "训练"

    ''' <summary>
    ''' 在单条件时序数据上训练
    ''' </summary>
    ''' <param name="times">时间网格（可不规则）</param>
    ''' <param name="observed">观测浓度，形状 (T × m)；NaN 表示该点缺失，会被跳过</param>
    ''' <param name="enzymeSeries">酶表达序列，形状 (T × r)</param>
    ''' <param name="boundarySeries">边界代谢物浓度序列，形状 (T × 边界数)</param>
    ''' <param name="observedFlux">真值通量（可选），形状 (T × r)；传入则启用 λ3 通量监督</param>
    ''' <returns>逐轮损失分解</returns>
    Public Function Fit(times As Double(), observed As Tensor, enzymeSeries As Tensor,
                        boundarySeries As Tensor, Optional observedFlux As Tensor = Nothing) As List(Of EpochLoss)
        ValidateShapes(times, observed, enzymeSeries, boundarySeries)

        Dim T = times.Length
        Dim h0 = Row(observed, 0)
        Dim history As New List(Of EpochLoss)()

        For epoch = 1 To Config.Epochs
            Dim loss = TrainEpoch(times, observed, enzymeSeries, boundarySeries, observedFlux, h0, epoch)

            history.Add(loss)

            If Config.Verbose AndAlso (epoch Mod Config.LogEvery = 0 OrElse epoch = 1) Then
                Console.WriteLine(loss.ToString())
            End If
        Next

        ' 训练完成之后把酶表达的统计量交给模型，供上下文对齐使用
        Call attachContextReference(enzymeSeries)

        Return history
    End Function

    ''' <summary>
    ''' 从训练用的酶序列提取逐反应的最小值/极差/种群，注册到模型上。
    ''' </summary>
    ''' <param name="enzymeSeries">酶表达序列，形状 (T × r)</param>
    ''' <remarks>
    ''' 网络输入是 MinMax 归一化之后的酶表达量，因此上下文对齐必须使用同一组 <c>min</c> 与
    ''' <c>max − min</c>（见 <see cref="MetabolicLiquidNetwork.ContextAlignmentMode"/>）。
    ''' </remarks>
    Private Sub attachContextReference(enzymeSeries As Tensor)
        If enzymeSeries Is Nothing OrElse Model Is Nothing Then
            Return
        End If

        Dim r As Integer = Model.ReactionCount
        Dim bins As Integer = enzymeSeries.Shape(0)
        Dim minimum(r - 1) As Double
        Dim range(r - 1) As Double
        Dim population(r - 1)() As Double

        For j As Integer = 0 To r - 1
            Dim values(bins - 1) As Double
            Dim min As Double = Double.MaxValue
            Dim max As Double = Double.MinValue

            For t As Integer = 0 To bins - 1
                Dim v As Double = enzymeSeries(t, j)

                values(t) = v

                If v < min Then min = v
                If v > max Then max = v
            Next

            population(j) = values
            minimum(j) = If(min = Double.MaxValue, 0.0R, min)
            range(j) = If(max > min, max - min, 1.0R)
        Next

        Call Model.SetContextReference(minimum, range, population)
    End Sub

    ''' <summary>
    ''' 跑一个 epoch。
    ''' </summary>
    ''' <param name="keepGradients">
    ''' 为 True 时只累积梯度、不做参数更新也不清零梯度（供梯度校验使用）
    ''' </param>
    Public Function TrainEpoch(times As Double(), observed As Tensor, enzymeSeries As Tensor,
                               boundarySeries As Tensor, observedFlux As Tensor, h0 As Tensor,
                               epoch As Integer, Optional keepGradients As Boolean = False) As EpochLoss
        ' teacher forcing 概率随训练进程线性衰减
        Dim progress = std.Min(1.0, (epoch - 1) / std.Max(1.0, Config.Epochs - 1))
        Dim tfProb = Config.TeacherForcingStart + (Config.TeacherForcingEnd - Config.TeacherForcingStart) * progress

        Dim trace = ForwardPass(times, observed, enzymeSeries, boundarySeries, observedFlux, h0, tfProb)

        If keepGradients Then
            Call BackwardPass(trace, times, observed, observedFlux)
            Return trace.Loss
        End If

        Call BackwardPass(trace, times, observed, observedFlux)
        Call ApplyGradients(epoch, trace.Loss)

        Return trace.Loss
    End Function

    ''' <summary>
    ''' 只做前向，返回四路损失（不产生梯度、不更新参数）
    ''' </summary>
    Public Function Evaluate(times As Double(), observed As Tensor, enzymeSeries As Tensor,
                             boundarySeries As Tensor, Optional observedFlux As Tensor = Nothing) As EpochLoss
        ValidateShapes(times, observed, enzymeSeries, boundarySeries)

        Dim h0 = Row(observed, 0)
        Dim trace = ForwardPass(times, observed, enzymeSeries, boundarySeries, observedFlux, h0, 0.0)

        Return trace.Loss
    End Function

    Private Sub ValidateShapes(times As Double(), observed As Tensor,
                               enzymeSeries As Tensor, boundarySeries As Tensor)
        Dim T = times.Length

        If observed.Shape(0) <> T OrElse observed.Shape(1) <> _m Then
            Throw New ArgumentException($"观测浓度形状应为 ({T}, {_m})，实际为 ({observed.Shape(0)}, {observed.Shape(1)})")
        End If
        If enzymeSeries.Shape(0) <> T OrElse enzymeSeries.Shape(1) <> _r Then
            Throw New ArgumentException($"酶序列形状应为 ({T}, {_r})，实际为 ({enzymeSeries.Shape(0)}, {enzymeSeries.Shape(1)})")
        End If
        If boundarySeries.Shape(0) <> T Then
            Throw New ArgumentException($"边界序列长度应为 {T}，实际为 {boundarySeries.Shape(0)}")
        End If
    End Sub

#End Region

#Region "前向"

    ''' <summary>一次前向的逐步缓存</summary>
    Private Class ForwardTrace
        Public hTrace As Tensor()
        Public outTrace As Tensor()
        Public uTrace As Tensor()
        Public vTrace As Tensor()
        ''' <summary>每个观测区间内部实际执行的 ODE 子步数（逆序回传时需要按同样步数回退）</summary>
        Public stepCounts As Integer()
        ''' <summary>混合通量每步的缓存（启用动力学时用于反向）</summary>
        Public kineticsSteps As HybridFluxStep()
        ''' <summary>热力学项每步的评估缓存（反向时复用，避免重复反归一化与取对数）</summary>
        Public thermoSteps As ThermoStep()
        ''' <summary>不可逆反应出现负通量的累计条数（只读诊断）</summary>
        Public negFlux As Integer
        Public Loss As EpochLoss
    End Class

    Private Function ForwardPass(times As Double(), observed As Tensor, enzymeSeries As Tensor,
                                 boundarySeries As Tensor, observedFlux As Tensor,
                                 h0 As Tensor, tfProb As Double) As ForwardTrace
        ' 注意：VB 不区分大小写，标量不要命名为 T 以免与循环变量 t 冲突
        Dim steps = times.Length
        Dim liquid = Model.Liquid
        Dim cell = liquid.LiquidLayer.Cells(0)
        Dim m = _m
        Dim r = _r

        liquid.ResetState()
        liquid.Training = True
        cell.SetState(h0)
        Call Model.ResetHybridHistory()

        Dim hTrace(steps - 1) As Tensor
        Dim outTrace(steps - 1) As Tensor
        Dim uTrace(steps - 1) As Tensor
        Dim vTrace(steps - 1) As Tensor
        Dim stepCounts(steps - 1) As Integer
        Dim thermoSteps As ThermoStep() = If(_thermo IsNot Nothing, New ThermoStep(steps - 1) {}, Nothing)
        Dim useHybrid As Boolean = Model.KineticsMode <> KineticsHybridMode.Off AndAlso
                                   Model.Kinetics IsNot Nothing AndAlso Model.Kinetics.HasActiveSpecs
        Dim kineticsSteps As HybridFluxStep() = If(useHybrid, New HybridFluxStep(steps - 1) {}, Nothing)

        Dim lData As Double = 0.0, lMass As Double = 0.0, lThermo As Double = 0.0, lFlux As Double = 0.0
        Dim lKinetic As Double = 0.0
        Dim negFlux As Integer = 0

        For t = 0 To steps - 1
            Dim boundaryRow As Tensor = Row(boundarySeries, t)
            Dim u = Model.BuildInput(Row(enzymeSeries, t), boundaryRow)
            Dim h = CType(cell.State.Clone(), Tensor)
            Dim out = liquid.ComputeOutputFrom(h)
            Dim v As Tensor

            If useHybrid Then
                Dim hs As HybridFluxStep = Model.EvaluateHybridFlux(
                    h, u, out, boundaryRow, needBackward:=True)

                kineticsSteps(t) = hs
                v = hs.Flux

                Dim activeCnt As Integer = 0
                Dim sumDiff As Double = 0.0

                If hs.Active IsNot Nothing AndAlso hs.MechanisticFlux IsNot Nothing Then
                    For j As Integer = 0 To r - 1
                        If hs.Active(j) Then
                            activeCnt += 1
                            sumDiff += System.Math.Abs(v(j) - hs.MechanisticFlux(j))
                        End If
                    Next
                End If

                If activeCnt > 0 Then
                    lKinetic += sumDiff / activeCnt
                End If
            Else
                v = Model.ComputeFlux(h, u)
            End If

            uTrace(t) = u
            hTrace(t) = h
            outTrace(t) = out
            vTrace(t) = v

            ' ---- (1) 浓度拟合项 ----
            Dim obs = Row(observed, t)
            Dim cnt As Integer = 0
            Dim sq As Double = 0.0

            For i = 0 To m - 1
                If Double.IsNaN(obs(i)) Then Continue For
                Dim d = out(i) - obs(i)
                sq += d * d
                cnt += 1
            Next

            lData += Config.LambdaData * sq / std.Max(1, cnt)

            ' ---- (2) 质量守恒项 ‖S·v‖² ----
            Dim residual = Model.Graph.SteadyStateResidual(v)
            Dim rsq As Double = 0.0

            For i = 0 To _nAll - 1
                rsq += residual(i) * residual(i)
            Next

            lMass += Config.LambdaMass * rsq / _nAll

            ' ---- (3) 热力学可行性：有通量的反应不得逆着浓度梯度运行 ----
            ' dg_j = ln(Q_j/Keq_j)，Q 由模型预测浓度反归一化后算出；
            ' â_j = tanh(v/FluxScale) 使无通量的反应完全不受约束。
            If thermoSteps IsNot Nothing Then
                Dim tStep = _thermo.Evaluate(out, Row(boundarySeries, t), v)

                thermoSteps(t) = tStep
                lThermo += Config.LambdaThermo * tStep.Penalty / r
                negFlux += tStep.NegativeIrreversibleCount
            End If

            ' ---- (4) 通量监督 ----
            If observedFlux IsNot Nothing Then
                Dim fluxObs = Row(observedFlux, t)

                For j = 0 To r - 1
                    If Not Double.IsNaN(fluxObs(j)) Then
                        Dim df = v(j) - fluxObs(j)
                        lFlux += Config.LambdaFlux * df * df / r
                    End If
                Next
            End If

            ' ---- teacher forcing：用真实浓度覆盖状态，提升长程稳定性 ----
            If t < steps - 1 Then
                If tfProb > 0 AndAlso _rng.NextDouble() < tfProb Then
                    cell.SetState(Row(observed, t))
                End If

                stepCounts(t) = Model.StepInterval(u, times(t + 1) - times(t))
            End If
        Next

        liquid.Training = False
        _negFlux = negFlux

        Return New ForwardTrace With {
            .hTrace = hTrace,
            .outTrace = outTrace,
            .uTrace = uTrace,
            .vTrace = vTrace,
            .stepCounts = stepCounts,
            .kineticsSteps = kineticsSteps,
            .thermoSteps = thermoSteps,
            .negFlux = negFlux,
            .Loss = New EpochLoss With {
                .Data = lData / steps,
                .Mass = lMass / steps,
                .Thermo = lThermo / steps,
                .Flux = lFlux / steps,
                .Kinetic = lKinetic / steps,
                .NegFlux = negFlux
            }
        }
    End Function

#End Region

#Region "反向"

    Private Sub BackwardPass(trace As ForwardTrace, times As Double(),
                             observed As Tensor, observedFlux As Tensor)
        Dim steps = times.Length
        Dim liquid = Model.Liquid
        Dim m = _m
        Dim r = _r

        For t = steps - 1 To 0 Step -1
            Dim obs = Row(observed, t)

            ' ---------- (1) 浓度拟合项 ----------
            Dim cnt As Integer = 0

            For i = 0 To m - 1
                If Not Double.IsNaN(obs(i)) Then cnt += 1
            Next

            Dim scale = Config.LambdaData * 2.0 / (std.Max(1, cnt) * steps)
            Dim dOut = New Tensor(m)

            For i = 0 To m - 1
                If Double.IsNaN(obs(i)) Then
                    dOut(i) = 0.0
                Else
                    dOut(i) = scale * (trace.outTrace(t)(i) - obs(i))
                End If
            Next

            ' ---------- (3) 热力学项：对 ĉ 的梯度必须在 BackwardOutput 之前并入 dOut ----------
            ' 同一个 adjoint 里还含有对 v 的梯度，稍后再并入 adjV。
            Dim thermoAdj As ThermoAdjoint = Nothing

            If _thermo IsNot Nothing AndAlso trace.thermoSteps IsNot Nothing Then
                Dim tStep = trace.thermoSteps(t)

                If tStep IsNot Nothing Then
                    thermoAdj = _thermo.Backward(tStep, steps, Config.LambdaThermo)

                    For i = 0 To m - 1
                        dOut(i) += thermoAdj.dOut(i)
                    Next
                End If
            End If

            ' ---------- (2)(3)(4) 通量相关的三项 ----------
            Dim adjV = New Tensor(r)
            Dim v = trace.vTrace(t)

            If thermoAdj IsNot Nothing Then
                For j = 0 To r - 1
                    adjV(j) += thermoAdj.adjV(j)
                Next
            End If

            If Config.LambdaMass > 0 Then
                Dim residual = Model.Graph.SteadyStateResidual(v)
                Dim toFlux = Model.Graph.ResidualGradientToFlux(residual)
                Dim ms = Config.LambdaMass * 2.0 / (_nAll * steps)

                For j = 0 To r - 1
                    adjV(j) += ms * toFlux(j)
                Next
            End If

            If observedFlux IsNot Nothing AndAlso Config.LambdaFlux > 0 Then
                Dim fluxObs = Row(observedFlux, t)
                Dim fs = Config.LambdaFlux * 2.0 / (r * steps)

                For j = 0 To r - 1
                    If Not Double.IsNaN(fluxObs(j)) Then
                        adjV(j) += fs * (v(j) - fluxObs(j))
                    End If
                Next
            End If

            ' ---------- 混合机理通量：把机理梯度并入 dOut / nn adjoint ----------
            Dim adjVNeural As Tensor = adjV
            Dim fluxStep As HybridFluxStep = If(trace.kineticsSteps IsNot Nothing, trace.kineticsSteps(t), Nothing)

            If fluxStep IsNot Nothing AndAlso fluxStep.HasKinetics Then
                Dim kinAdj As HybridFluxAdjoint = Model.HybridFluxBackward(adjV, fluxStep)

                If kinAdj.DOut IsNot Nothing Then
                    For i = 0 To m - 1
                        dOut(i) += kinAdj.DOut(i)
                    Next
                End If

                adjVNeural = kinAdj.AdjVNeural
            End If

            Dim adjH = liquid.BackwardOutput(dOut, trace.hTrace(t), trace.outTrace(t))
            Dim adjHFlux = Model.FluxBackward(adjVNeural, trace.hTrace(t), trace.uTrace(t))

            For i = 0 To m - 1
                adjH(i) += adjHFlux(i)
            Next

            ' ---------- 回传液态层（t = 0 没有对应的前向步记录） ----------
            If t >= 1 Then
                Dim n = trace.stepCounts(t - 1)

                If Model.KineticsMode = KineticsHybridMode.StateCoupled Then
                    Call Model.BackwardStateCoupledInterval(adjH, n)
                Else
                    ' 观测区间内部被细分为 n 个 ODE 子步：外部伴随只注入最后一个子步，
                    ' 其余子步仅由 LiquidLayer 内部维护的跨步 carry 驱动，从而完成完整 BPTT。
                    Dim zero As Tensor = Nothing

                    For k = n To 1 Step -1
                        If k = n Then
                            Call liquid.BackwardLiquid(adjH)
                        Else
                            If zero Is Nothing Then
                                zero = New Tensor(m)
                            End If
                            Call liquid.BackwardLiquid(zero)
                        End If
                    Next
                End If
            End If
        Next
    End Sub

    ''' <summary>
    ''' 全局梯度裁剪 → Adam 更新 LNN 与通量头 → 清零梯度 → 重新施加结构化掩码
    ''' </summary>
    Private Sub ApplyGradients(epoch As Integer, loss As EpochLoss)
        Dim allPairs = GetAllParameterPairs()

        If AdamOptimizer.HasNonFinite(allPairs) Then
            ' 数值故障：丢弃本轮梯度，避免把参数推到不可恢复的区域
            If Config.Verbose Then
                Console.WriteLine($"epoch {epoch}: 检测到非有限梯度，跳过本轮更新")
            End If

            Call Model.Liquid.ZeroGradients()
            Call Model.ZeroFluxGradients()

            Exit Sub
        End If

        Call AdamOptimizer.ClipGlobal(allPairs, Config.GradientClip)

        ' 学习率预热
        Dim warmup = std.Min(1.0, epoch / std.Max(1.0, Config.WarmupEpochs))

        _lnnTrainer.LearningRate = Config.LearningRate * warmup
        Call _lnnTrainer.Step()

        _adam.LearningRate = Config.LearningRate
        Call _adam.Step(Model.GetFluxHeadPairs(), warmup)

        Call Model.ZeroFluxGradients()
        Call Model.ApplyStructuralMasks()
    End Sub

#End Region

#Region "推理"

    ''' <summary>
    ''' 用训练好的模型做自由运行模拟（不做 teacher forcing，不更新参数）
    ''' </summary>
    Public Function Predict(h0 As Tensor, times As Double(), enzymeSeries As Tensor,
                            boundarySeries As Tensor) As MetabolicTrajectory
        Return Model.Simulate(h0, enzymeSeries, boundarySeries, times)
    End Function

#End Region

    Private Function Row(mat As Tensor, rowIndex As Integer) As Tensor
        Dim width = mat.Shape(1)
        Dim v = New Tensor(width)

        For j = 0 To width - 1
            v(j) = mat(rowIndex, j)
        Next

        Return v
    End Function

End Class
