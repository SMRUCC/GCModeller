Imports Microsoft.VisualBasic.DeepLearning.LiquidNeuralNetwork
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports SMRUCC.genomics.BioSystem
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

''' <summary>
''' 结构化液态神经网络代谢动力学模型
''' </summary>
''' <remarks>
''' 状态映射（与 readme 第四节"结构化 LTC"一致）：
''' <list type="number">
''' <item><description>隐藏状态 h ∈ R^m：内部代谢物浓度（log+z-score 归一化后）</description></item>
''' <item><description>外部输入 u ∈ R^(r+nB)：各反应的酶表达量 + 边界代谢物浓度</description></item>
''' <item><description>循环权重 W 用代谢物邻接掩码 A_adj 约束；输入权重 U 用参与掩码约束</description></item>
''' <item><description>反应通量由独立读取头给出：<c>v = e ⊙ σ(Wv·[h;u] + bv)</c></description></item>
''' <item><description>浓度读出：<c>ĉ = W_out·h + b_out</c>（W_out 被约束为对角，即逐代谢物仿射校准）</description></item>
''' </list>
''' 底层 ODE 与反向模式 AD 全部复用 <see cref="LiquidNeuralNetwork"/>（LTC / CfC 模式）。
''' </remarks>
Public Class MetabolicLiquidNetwork : Implements InsilicoPerturbationExperiment

#Region "属性"

    ''' <summary>代谢网络拓扑</summary>
    Public ReadOnly Property Graph As MetabolicNetworkGraph

    ''' <summary>底层的液态神经网络内核</summary>
    Public ReadOnly Property Liquid As LiquidNeuralNetwork

    ''' <summary>通量读取头权重 Wv，形状 (m + 输入维度 × r)</summary>
    Public Property FluxWeight As Tensor

    ''' <summary>通量读取头偏置 bv，形状 (r)</summary>
    Public Property FluxBias As Tensor

    ''' <summary>通量读取头权重梯度</summary>
    Public Property FluxWeightGradient As Tensor

    ''' <summary>通量读取头偏置梯度</summary>
    Public Property FluxBiasGradient As Tensor

    ''' <summary>输出层掩码（对角：逐代谢物仿射读出）</summary>
    Public ReadOnly Property OutputMask As Tensor

    ''' <summary>状态维度（内部代谢物数）</summary>
    Public ReadOnly Property MetaboliteCount As Integer

    ''' <summary>反应维度</summary>
    Public ReadOnly Property ReactionCount As Integer

    ''' <summary>输入维度 = 酶通道 + 边界通道</summary>
    Public ReadOnly Property InputSize As Integer

    ''' <summary>动力学模式</summary>
    Public ReadOnly Property Mode As LiquidMode

    ''' <summary>
    ''' ODE 积分的最大子步长。
    ''' </summary>
    ''' <remarks>
    ''' 代谢组学的时间采样往往很不规则（相邻间隔可能相差几十倍），
    ''' 而显式 RK4 的稳定域要求 decay·dt ≲ 2.8（decay = 1/τ + f）。
    ''' 因此在每个观测间隔内部再细分为若干子步，保证最快的时间尺度也被解析到；
    ''' 这是对 LNN"支持不规则采样"能力的正确实现方式。
    ''' </remarks>
    Public Property MaxSubStep As Double = 0.5

#End Region

#Region "扰动状态"

    ''' <summary>逐反应的酶水平系数，1 = 野生型，0 = 完全敲除</summary>
    Private ReadOnly _enzymeLevel As Double()

    ''' <summary>边界代谢物被固定覆盖时的取值</summary>
    Private ReadOnly _boundaryOverride As Double()

    ''' <summary>该边界代谢物是否被固定覆盖</summary>
    Private ReadOnly _boundaryFixed As Boolean()

    ' ==================== 混合机理通量/状态耦合 ====================

    Public Property Kinetics As ReactionKineticsContext
    Public Property KineticsMode As KineticsHybridMode
    Public Property KineticsCoupling As Double

    ''' <summary>每个反应一个可学习混合门控 logit；无动力学反应固定为 +20（α ≈ 1）</summary>
    Private _kineticsMixLogit As Tensor
    Private _kineticsMixGradient As Tensor
    Private ReadOnly _kineticsActive As Boolean()
    Private ReadOnly _kineticsInternalToAll As Integer()
    Private ReadOnly _kineticsBoundaryToAll As Integer()
    Private ReadOnly _kineticsAllToInternal As Integer()
    Private _kineticsStoich As List(Of StoichEntry)
    Private ReadOnly _driftRecords As New List(Of HybridDriftRecord)

    Private Const KineticMixAlphaInit As Double = 0.05
    Private Const KineticClip As Double = 8.0

    Private Shared Function SigmoidKinetic(x As Double) As Double
        If x > 30.0 Then Return 1.0
        If x < -30.0 Then Return 0.0
        Return 1.0 / (1.0 + System.Math.Exp(-x))
    End Function

    Private Shared Function LogitKinetic(alpha As Double) As Double
        Dim a As Double = System.Math.Min(0.999999, System.Math.Max(0.000001, alpha))
        Return System.Math.Log(a / (1.0 - a))
    End Function

#End Region

#Region "构造函数"

    ''' <summary>
    ''' 由代谢网络拓扑构建结构化 LTC 模型
    ''' </summary>
    ''' <param name="graph">代谢网络拓扑</param>
    ''' <param name="mode">液态神经元动力学模式（LTC 或 CFC）</param>
    ''' <param name="solver">ODE 求解器（CfC 模式下被忽略）</param>
    ''' <param name="seed">随机种子</param>
    ''' <param name="lightweight">
    ''' 为 <c>True</c> 时**不初始化通量读取头**：仅供"克隆"使用
    ''' （调用方随后必须用 <see cref="MetabolicNetwork.ShareWeights"/> 共享模板的只读常量）。
    ''' 
    ''' 通量头的权重与梯度各约 <c>(m+nIn)×r</c>（本项目的 GEM 上约 1.8 GB/份），
    ''' 而克隆在构造后立刻被共享版本替换，随机初始化纯属浪费；
    ''' 并行评估时每条 worker 都要克隆一次，这份浪费会被并行度放大约 3.5 GB × N。
    ''' </param>
    Public Sub New(graph As MetabolicNetworkGraph,
                   Optional mode As LiquidMode = LiquidMode.LTC,
                   Optional solver As String = "rk4",
                   Optional seed As Integer? = 42,
                   Optional lightweight As Boolean = False,
                   Optional kinetics As ReactionKineticsContext = Nothing,
                   Optional kineticsMode As KineticsHybridMode = KineticsHybridMode.Off,
                   Optional kineticsCoupling As Double = 1.0)

        Me.Graph = graph
        Me.MetaboliteCount = graph.MetaboliteCount
        Me.ReactionCount = graph.ReactionCount
        Me.InputSize = graph.InputSize
        Me.Mode = mode
        Me.Kinetics = kinetics
        Me.KineticsCoupling = If(kineticsCoupling > 0.0, kineticsCoupling, 1.0)

        If kinetics IsNot Nothing AndAlso kineticsMode <> KineticsHybridMode.Off AndAlso kinetics.HasActiveSpecs Then
            Me.KineticsMode = kineticsMode
        Else
            Me.KineticsMode = KineticsHybridMode.Off
        End If

        Dim m = MetaboliteCount
        Dim nIn = InputSize
        Dim r = ReactionCount

        ' 隐藏状态 = 代谢物浓度，输出也是代谢物浓度
        _Liquid = New LiquidNeuralNetwork(nIn, m, m, 1, "tanh", "none", seed, mode, lightweight)
        Liquid.SolverType = solver

        ' 注入结构化稀疏掩码：推理阶段 W/U 只按掩码非零项做稀疏矩阵乘
        _Liquid.ConfigureSparseMasks(graph.AdjacencyMask, graph.InputMask)

        If lightweight Then
            ' 克隆路径：输出权重/掩码由 ShareWeights 共享模板的只读常量
            Liquid.OutputWeight = Nothing
            Liquid.OutputBias = Nothing
            _OutputMask = Nothing
        Else
            ' 输出层初始化为单位矩阵：让 ĉ 在训练开始时就等于 h（状态本身即浓度）
            Dim identity = Tensor.Identity(m)

            Liquid.OutputWeight = CType(identity.Clone(), Tensor)
            Liquid.OutputBias = Tensor.Zeros({m})
            _OutputMask = CType(identity.Clone(), Tensor)
        End If

        ' 通量读取头：v = e ⊙ σ(Wv·[h;u] + bv)
        If lightweight Then
            ' 克隆路径：这些马上由 ShareConstantsFrom 换成模板的只读常量
            _FluxWeight = Nothing
            _FluxBias = Nothing
            _FluxWeightGradient = Nothing
            _FluxBiasGradient = Nothing
        Else
            _FluxWeight = Tensor.XavierInit(m + nIn, r, If(seed.HasValue, seed.Value + 11, Nothing))
            _FluxBias = Tensor.Zeros({r})
            _FluxWeightGradient = Tensor.Zeros({m + nIn, r})
            _FluxBiasGradient = Tensor.Zeros({r})
        End If

        _enzymeLevel = New Double(r - 1) {}
        _boundaryOverride = New Double(graph.BoundaryCount - 1) {}
        _boundaryFixed = New Boolean(graph.BoundaryCount - 1) {}

        For j = 0 To r - 1
            _enzymeLevel(j) = 1.0
        Next

        ' ---- 混合动力学门控与坐标映射 ----
        _kineticsActive = New Boolean(r - 1) {}

        If Me.KineticsMode <> KineticsHybridMode.Off AndAlso kinetics IsNot Nothing Then
            _kineticsMixLogit = Tensor.Zeros({r})
            _kineticsMixGradient = Tensor.Zeros({r})

            Dim initLogit As Double = LogitKinetic(KineticMixAlphaInit)

            For j = 0 To r - 1
                If kinetics.IsActive(j) Then
                    _kineticsActive(j) = True
                    _kineticsMixLogit(j) = initLogit
                Else
                    _kineticsMixLogit(j) = 20.0
                End If
            Next
        End If

        _kineticsInternalToAll = New Integer(m - 1) {}
        For i As Integer = 0 To m - 1
            _kineticsInternalToAll(i) = graph.ToMetaboliteIndex(i)
        Next

        _kineticsBoundaryToAll = New Integer(graph.BoundaryCount - 1) {}
        For k As Integer = 0 To graph.BoundaryCount - 1
            _kineticsBoundaryToAll(k) = graph.IndexOfMetabolite(graph.BoundaryIds(k))
        Next

        _kineticsAllToInternal = New Integer(graph.MetaboliteIds.Length - 1) {}
        For i As Integer = 0 To _kineticsAllToInternal.Length - 1
            _kineticsAllToInternal(i) = -1
        Next
        For i As Integer = 0 To m - 1
            If _kineticsInternalToAll(i) >= 0 AndAlso _kineticsInternalToAll(i) < _kineticsAllToInternal.Length Then
                _kineticsAllToInternal(_kineticsInternalToAll(i)) = i
            End If
        Next

        _kineticsStoich = If(lightweight, Nothing, BuildKineticsStoich(graph))

        If Not lightweight Then
            Call ApplyStructuralMasks()
        End If
    End Sub

    Private Shared Function BuildKineticsStoich(graph As MetabolicNetworkGraph) As List(Of StoichEntry)
        Dim list As New List(Of StoichEntry)
        Dim r As Integer = graph.ReactionCount

        If r = 0 Then Return list

        Dim internalMap As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)

        For i As Integer = 0 To graph.InternalIds.Length - 1
            internalMap(graph.InternalIds(i)) = i
        Next

        For j As Integer = 0 To r - 1
            Dim reaction = graph.Reactions(j)

            If reaction Is Nothing Then Continue For

            For Each item In If(reaction.left, New SMRUCC.genomics.ComponentModel.EquaionModel.DefaultTypes.CompoundSpecieReference() {})
                If item Is Nothing Then Continue For
                Dim idx As Integer

                If internalMap.TryGetValue(item.ID, idx) Then
                    Dim coeff As Double = item.Stoichiometry
                    If coeff = 0.0 Then coeff = 1.0
                    Call list.Add(New StoichEntry(idx, j, -coeff))
                End If
            Next

            For Each item In If(reaction.right, New SMRUCC.genomics.ComponentModel.EquaionModel.DefaultTypes.CompoundSpecieReference() {})
                If item Is Nothing Then Continue For
                Dim idx As Integer

                If internalMap.TryGetValue(item.ID, idx) Then
                    Dim coeff As Double = item.Stoichiometry
                    If coeff = 0.0 Then coeff = 1.0
                    Call list.Add(New StoichEntry(idx, j, coeff))
                End If
            Next
        Next

        Return list
    End Function

    ''' <summary>清空 StateCoupled 前向记录（MetabolicTrainer 每次 ForwardPass 前调用）</summary>
    Public Sub ResetHybridHistory()
        _driftRecords.Clear()
    End Sub

    ''' <summary>从模板复制混合门控参数（供细胞独立训练/克隆副本）</summary>
    Public Sub CopyHybridParametersFrom(source As MetabolicLiquidNetwork)
        If source Is Nothing Then Return

        If source.Kinetics IsNot Nothing AndAlso Me.Kinetics Is Nothing Then
            Me.Kinetics = source.Kinetics
            Me.KineticsMode = source.KineticsMode
            Me.KineticsCoupling = source.KineticsCoupling
        End If

        If source._kineticsMixLogit IsNot Nothing Then
            If _kineticsMixLogit Is Nothing OrElse _kineticsMixLogit.Length <> source._kineticsMixLogit.Length Then
                _kineticsMixLogit = Tensor.Zeros({source._kineticsMixLogit.Length})
                _kineticsMixGradient = Tensor.Zeros({source._kineticsMixLogit.Length})
            End If

            Call Array.Copy(source._kineticsMixLogit.Data, _kineticsMixLogit.Data,
                            source._kineticsMixLogit.Length)
            Call _kineticsMixLogit.MarkHostModified()

            If _kineticsMixGradient Is Nothing OrElse _kineticsMixGradient.Length <> _kineticsMixLogit.Length Then
                _kineticsMixGradient = Tensor.Zeros({_kineticsMixLogit.Length})
            End If
        End If
    End Sub

    ''' <summary>
    ''' 设置液态时间常数的取值范围（代谢系统往往是 stiff 系统，跨度较大）
    ''' </summary>
    Public Sub SetTauBounds(tauMin As Double, tauMax As Double)
        For Each cell In Liquid.LiquidLayer.Cells
            cell.TauMin = tauMin
            cell.TauMax = tauMax
        Next
    End Sub

#End Region

#Region "结构化掩码"

    ''' <summary>
    ''' 把生化拓扑约束重新施加到权重与梯度上。
    ''' 必须在每一次优化器 step 之后调用，否则梯度会把被掩码的元素"推回"非零。
    ''' </summary>
    Public Sub ApplyStructuralMasks()
        Dim cell = Liquid.LiquidLayer.Cells(0)

        Call Mask(cell.WeightRecurrent, cell.WeightRecurrentGradient, Graph.AdjacencyMask)
        Call Mask(cell.WeightInput, cell.WeightInputGradient, Graph.InputMask)

        If cell.HasGate Then
            Call Mask(cell.WeightGate, cell.WeightGateGradient, Graph.AdjacencyMask)
            Call Mask(cell.WeightGateInput, cell.WeightGateInputGradient, Graph.InputMask)
        End If

        Call Mask(Liquid.OutputWeight, Liquid.OutputWeightGradient, OutputMask)
    End Sub

    Private Shared Sub Mask(param As Tensor, gradient As Tensor, mask As Tensor)
        Dim rows = param.Shape(0)
        Dim cols = param.Shape(1)
        Dim pd As Double() = param.Data
        Dim md As Double() = mask.Data
        Dim gd As Double() = If(gradient Is Nothing, Nothing, gradient.Data)

        ' 直接写底层数组：Tensor 索引器写入每个元素都会触发一次原子版本号自增，
        ' 对上亿元素的掩码清零会退化成原子操作风暴；统一在循环结束后标记一次。
        If rows >= 64 AndAlso CLng(rows) * cols >= 262144L Then
            Call System.Threading.Tasks.Parallel.For(0, rows,
                Sub(i As Integer)
                    Dim off As Integer = i * cols

                    For j As Integer = 0 To cols - 1
                        If md(off + j) = 0.0 Then
                            pd(off + j) = 0.0
                            If gd IsNot Nothing Then
                                gd(off + j) = 0.0
                            End If
                        End If
                    Next
                End Sub)
        Else
            For i = 0 To rows - 1
                Dim off As Integer = i * cols

                For j = 0 To cols - 1
                    If md(off + j) = 0.0 Then
                        pd(off + j) = 0.0
                        If gd IsNot Nothing Then
                            gd(off + j) = 0.0
                        End If
                    End If
                Next
            Next
        End If

        Call param.MarkHostModified()
        If gradient IsNot Nothing Then
            Call gradient.MarkHostModified()
        End If
    End Sub

    ''' <summary>统计当前被掩码掉的连接比例（用于验证结构化约束是否生效）</summary>
    Public Function MaskedRatio() As Double
        Dim cell = Liquid.LiquidLayer.Cells(0)
        Dim total As Integer = 0
        Dim masked As Integer = 0
        Dim m = MetaboliteCount

        For i = 0 To m - 1
            For j = 0 To m - 1
                total += 1
                If Graph.AdjacencyMask(i, j) = 0.0 Then masked += 1
            Next
        Next

        Return masked / std.Max(1, total)
    End Function

#End Region

#Region "输入构建与扰动"

    ''' <summary>
    ''' 组装网络输入 u = [酶表达量(含敲除系数) | 边界代谢物浓度]
    ''' </summary>
    ''' <param name="enzymes">酶表达量，长度 = 反应数</param>
    ''' <param name="boundary">边界代谢物浓度，长度 = 边界代谢物数</param>
    Public Function BuildInput(enzymes As Tensor, boundary As Tensor) As Tensor
        Dim nIn = InputSize
        Dim r = ReactionCount
        Dim nB = Graph.BoundaryCount
        Dim u = New Tensor(nIn)

        For j = 0 To r - 1
            u(j) = enzymes(j) * _enzymeLevel(j)
        Next

        For k = 0 To nB - 1
            If _boundaryFixed(k) Then
                u(r + k) = _boundaryOverride(k)
            Else
                u(r + k) = boundary(k)
            End If
        Next

        Return u
    End Function

    ''' <summary>把某条反应的酶水平设为 level（0 = 完全敲除，1 = 野生型）</summary>
    Public Sub SetEnzymeLevel(reactionId As String, level As Double)
        Dim j = Graph.IndexOfReaction(reactionId)

        If j < 0 Then
            Throw New ArgumentException($"未知反应：{reactionId}")
        End If

        _enzymeLevel(j) = level
    End Sub

    ''' <summary>敲除某条反应（等价把该酶水平置 0）</summary>
    Public Sub KnockOut(reactionId As String)
        Call SetEnzymeLevel(reactionId, 0.0)
    End Sub

    ''' <summary>
    ''' 逐反应酶水平系数的只读视图（长度 = 反应数，1 = 野生型，0 = 完全敲除）。
    ''' </summary>
    ''' <remarks>
    ''' 这里刻意返回内部数组而不是副本：批量调度器每个时间步都要把整批细胞的
    ''' 酶水平搬运进一个 <c>[B, r]</c> 缓冲，逐细胞分配一个新数组会带来与细胞数
    ''' 成正比的 GC 压力。调用方只允许读取；批量写入请使用
    ''' <see cref="ApplyEnzymeLevels(Double())"/>。
    ''' </remarks>
    Public ReadOnly Property EnzymeLevels As Double()
        Get
            Return _enzymeLevel
        End Get
    End Property

    ''' <summary>
    ''' 批量写入逐反应酶水平系数：长度不足的部分保持不变，NaN / Infinity 一律视为野生型 1.0。
    ''' </summary>
    ''' <remarks>
    ''' 供批量管线（把扰动传播到 <c>StepIntervalBatch</c>）与「子代继承亲代基因型」
    ''' 使用：二者都需要在不逐条解析反应 id 的前提下一次性同步整份基因型。
    ''' </remarks>
    Public Sub ApplyEnzymeLevels(levels As Double())
        If levels Is Nothing Then
            Return
        End If

        Dim count As Integer = std.Min(levels.Length, _enzymeLevel.Length)

        For j As Integer = 0 To count - 1
            Dim value As Double = levels(j)

            If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then
                value = 1.0
            End If

            _enzymeLevel(j) = value
        Next
    End Sub

    ''' <summary>
    ''' 固定某个边界代谢物的浓度（例如把 o2_e 设为 0 来模拟厌氧条件）。
    ''' 覆盖会一直生效，直到调用 <see cref="ResetPerturbation"/>。
    ''' </summary>
    Public Sub SetBoundary(metaboliteId As String, value As Double)
        Dim k = Graph.IndexOfBoundary(metaboliteId)

        If k < 0 Then
            Throw New ArgumentException($"不是边界代谢物：{metaboliteId}")
        End If

        _boundaryOverride(k) = value
        _boundaryFixed(k) = True
    End Sub

    ''' <summary>清除全部酶敲除与边界覆盖，恢复野生型条件</summary>
    Public Sub ResetPerturbation()
        For j = 0 To _enzymeLevel.Length - 1
            _enzymeLevel(j) = 1.0
        Next

        For k = 0 To _boundaryFixed.Length - 1
            _boundaryFixed(k) = False
            _boundaryOverride(k) = 0.0
        Next
    End Sub

#End Region

#Region "上下文（酶表达量）"

    ''' <summary>
    ''' 上下文状态：默认 <see cref="ContextAlignmentMode.Affine"/>。
    ''' </summary>
    ''' <remarks>
    ''' 网络的酶输入在训练前被 MinMax 归一化到 <c>[0,1]</c>（见 <c>MetabolicDataIO.MinMaxNormalize</c>），
    ''' 因此把 <c>Means = 训练最小值</c>、<c>StandardDeviations = 极差</c> 交给公共组件的仿射换算，
    ''' 得到的正是训练时使用的同一变换。
    ''' </remarks>
    Private m_context As ContextAlignmentState
    Private m_contextEnzymes As Double()
    Private m_contextReference As ContextAlignmentReference

    Private ReadOnly Property ContextState As ContextAlignmentState
        Get
            If m_context Is Nothing Then
                m_context = New ContextAlignmentState(ContextAlignmentMode.Affine)
            End If

            Return m_context
        End Get
    End Property

    ''' <summary>当前生效的上下文对齐模式。</summary>
    Public ReadOnly Property ContextAlignmentMode As ContextAlignmentMode
        Get
            Return ContextState.Mode
        End Get
    End Property

    ''' <summary>最近一次上下文注入的诊断。</summary>
    Public ReadOnly Property ContextDiagnostics As ContextAlignmentDiagnostics
        Get
            Return ContextState.Diagnostics
        End Get
    End Property

    ''' <summary>是否已经注入了上下文。</summary>
    Public ReadOnly Property HasContext As Boolean
        Get
            Return m_contextEnzymes IsNot Nothing
        End Get
    End Property

    ''' <summary>
    ''' 注册训练期的酶表达统计量（供上下文对齐使用）。
    ''' </summary>
    ''' <param name="minimum">逐反应的训练最小值（模型输入空间）</param>
    ''' <param name="range">逐反应的训练极差（最大值 − 最小值，非正数按 1 处理）</param>
    ''' <param name="population">逐反应的训练取值序列（分布类对齐需要）</param>
    ''' <remarks>由 <see cref="MetabolicTrainer"/> 在训练完成之后自动调用。</remarks>
    Public Sub SetContextReference(minimum As Double(), range As Double(), population As Double()())
        Dim ranges(minimum.Length - 1) As Double

        For i As Integer = 0 To ranges.Length - 1
            ranges(i) = If(range(i) > 0.0, range(i), 1.0R)
        Next

        m_contextReference = New ContextAlignmentReference With {
            .GeneNames = Graph.ReactionIds,
            .Means = minimum,
            .StandardDeviations = ranges,
            .Population = population
        }

        Call ContextState.Clear()

        m_contextEnzymes = Nothing
    End Sub

    ''' <summary>
    ''' 把外部酶表达谱注入为模型的野生型背景。
    ''' </summary>
    ''' <param name="context">反应 ID → 原始酶表达量（大小写不敏感；可以只覆盖部分反应）</param>
    ''' <returns>当前对象（便于链式调用）</returns>
    ''' <remarks>
    ''' 注入之后可通过 <see cref="ContextEnzymes"/> 取得模型输入空间下的逐反应酶水平
    ''' （未覆盖的反应保持 1.0，即野生型容量），再配合 <see cref="SetEnzymeLevel"/>、
    ''' <see cref="KnockOut"/> 与 <see cref="Simulate"/> 做通量级的扰动分析。
    ''' </remarks>
    ''' <exception cref="InvalidOperationException">
    ''' 模型尚未注册训练统计量（请先训练），或者上下文没有任何反应命中
    ''' </exception>
    Public Function SetContext(context As Dictionary(Of String, Double)) As InsilicoPerturbationExperiment Implements InsilicoPerturbationExperiment.SetContext
        Call ContextState.SetContext(context, m_contextReference)

        If ContextState.Diagnostics Is Nothing OrElse ContextState.Diagnostics.Matched = 0 Then
            Throw New InvalidOperationException(
                "上下文中没有任何反应能够映射到代谢网络的反应集合上")
        End If

        Call applyContext(ContextState.Result)

        Return Me
    End Function

    ''' <summary>切换上下文对齐模式；已注入上下文时会立即重新对齐。</summary>
    ''' <param name="mode">新的对齐模式</param>
    ''' <returns>当前对象（便于链式调用）</returns>
    Public Function SetContextAlignmentMode(mode As ContextAlignmentMode) As InsilicoPerturbationExperiment Implements InsilicoPerturbationExperiment.SetContextAlignmentMode
        Call ContextState.SetMode(mode)

        If ContextState.HasContext Then
            Call applyContext(ContextState.Result)
        End If

        Return Me
    End Function

    ''' <summary>撤销上下文，回到野生型酶容量。</summary>
    Public Sub ClearContext()
        Call ContextState.Clear()

        m_contextEnzymes = Nothing
    End Sub

    ''' <summary>模型输入空间下的逐反应酶水平（未注入时为 Nothing）。</summary>
    Public ReadOnly Property ContextEnzymes As Double()
        Get
            Return m_contextEnzymes
        End Get
    End Property

    ''' <summary>
    ''' 通量级扰动不通过本接口返回。
    ''' </summary>
    ''' <remarks>
    ''' 代谢模型的“表型”是浓度/通量轨迹，必须由调用方给出初始状态、酶序列、边界序列与时间网格
    ''' （<see cref="Simulate"/> / <see cref="MetabolicTrainer.Predict"/>）。接口签名没有这些输入，
    ''' 因此这里显式拒绝，避免返回一个看似合理、实则没有意义的差异结果。
    ''' 常用的做法是 <see cref="KnockOut"/> 之后重新 <see cref="Simulate"/>，再与对照轨迹相减。
    ''' </remarks>
    Public Function KnockoutGene(geneName As String, Optional nSamples As Integer = 0) As InterventionResult Implements InsilicoPerturbationExperiment.KnockoutGene
        Throw New NotSupportedException(fluxLevelMessage(geneName))
    End Function

    ''' <summary>见 <see cref="KnockoutGene"/>（通量级扰动需要完整的仿真条件）。</summary>
    Public Function OverexpressGene(geneName As String, Optional nSamples As Integer = 0) As InterventionResult Implements InsilicoPerturbationExperiment.OverexpressGene
        Throw New NotSupportedException(fluxLevelMessage(geneName))
    End Function

    ''' <summary>见 <see cref="KnockoutGene"/>（通量级扰动需要完整的仿真条件）。</summary>
    Public Function KnockDownGene(geneName As String, Optional nSamples As Integer = 0) As InterventionResult Implements InsilicoPerturbationExperiment.KnockDownGene
        Throw New NotSupportedException(fluxLevelMessage(geneName))
    End Function

    Private Function fluxLevelMessage(geneName As String) As String
        Return $"代谢模型的扰动响应是浓度/通量轨迹，接口没有提供初始状态、酶序列、边界序列与时间网格；" &
               $"请改用 KnockOut(""{geneName}"") + Simulate(...) 与对照轨迹比较"
    End Function

    Private Sub applyContext(aligned As ContextAlignmentResult)
        Dim n As Integer = ReactionCount
        Dim values(n - 1) As Double

        ' 未覆盖的反应保持 1.0（野生型容量），而不是被映射成 0（= 敲除）
        For i As Integer = 0 To n - 1
            values(i) = 1.0R
        Next

        For Each item As KeyValuePair(Of String, Double) In aligned.Values
            Dim idx As Integer = Graph.IndexOfReaction(item.Key)

            If idx >= 0 Then
                values(idx) = item.Value
            End If
        Next

        m_contextEnzymes = values
    End Sub

#End Region

#Region "前向计算"

    ''' <summary>
    ''' 通量读取头：<c>v = e ⊙ σ(Wv·[h;u] + bv)</c>
    ''' </summary>
    ''' <remarks>
    ''' 不可逆反应的饱和因子取 σ(·) ∈ (0,1)，通量恒为非负；
    ''' 可逆反应取 2σ(·)−1 ∈ (−1,1)，允许通量为负（表示逆向流动）。
    ''' </remarks>
    ''' <param name="h">隐藏状态（代谢物浓度）</param>
    ''' <param name="u">网络输入（酶表达量 + 边界浓度）</param>
    ''' <returns>各反应的通量，长度 = 反应数</returns>
    ''' <summary>
    ''' 原始神经网络通量读取头：<c>v = e ⊙ σ(Wv·[h;u] + bv)</c>
    ''' </summary>
    Private Function ComputeNeuralFlux(h As Tensor, u As Tensor) As Tensor
        Dim r = ReactionCount
        Dim x = ConcatStateInput(h, u)
        Dim z = x.MatMul(_FluxWeight)
        Dim v = New Tensor(r)

        For j = 0 To r - 1
            Dim sat = 1.0 / (1.0 + std.Exp(-Clamp(z(0, j) + _FluxBias(j))))

            If Graph.Reversible(j) Then
                v(j) = u(j) * (2.0 * sat - 1.0)
            Else
                v(j) = u(j) * sat
            End If
        Next

        Return v
    End Function

    ''' <summary>
    ''' 兼容旧签名的通量读取入口；混合模式启用时由内部计算 outNorm/boundaryNorm。
    ''' </summary>
    Public Function ComputeFlux(h As Tensor, u As Tensor) As Tensor
        If KineticsMode = KineticsHybridMode.Off OrElse Kinetics Is Nothing OrElse Not Kinetics.HasActiveSpecs Then
            Return ComputeNeuralFlux(h, u)
        End If

        Dim outNorm As Tensor = ComputeConcentrationFrom(h)

        Dim boundaryNorm As Tensor = BoundaryOfInput(u)

        Return EvaluateHybridFlux(h, u, outNorm, boundaryNorm, needBackward:=False).Flux
    End Function

    ''' <summary>混合通量读取入口（调用方已有 outNorm 时使用，避免重复 ComputeOutputFrom）</summary>
    Public Function ComputeFlux(h As Tensor, u As Tensor, outNorm As Tensor, boundaryNorm As Tensor) As Tensor
        If KineticsMode = KineticsHybridMode.Off OrElse Kinetics Is Nothing OrElse Not Kinetics.HasActiveSpecs Then
            Return ComputeNeuralFlux(h, u)
        End If

        Return EvaluateHybridFlux(h, u, outNorm, boundaryNorm, needBackward:=False).Flux
    End Function

    Private Function BoundaryOfInput(u As Tensor) As Tensor
        Dim nB As Integer = Graph.BoundaryCount
        Dim r As Integer = ReactionCount
        Dim buffer As New Tensor(nB)

        For k As Integer = 0 To nB - 1
            Dim idx As Integer = r + k
            buffer(k) = If(u IsNot Nothing AndAlso idx < u.Length, u(idx), 0.0)
        Next

        Return buffer
    End Function

    ''' <summary>
    ''' 混合机理通量求值：机理公式 + 神经网络通量按可学习门控混合。
    ''' </summary>
    Public Function EvaluateHybridFlux(h As Tensor,
                                       u As Tensor,
                                       outNorm As Tensor,
                                       boundaryNorm As Tensor,
                                       Optional needBackward As Boolean = False) As HybridFluxStep

        Dim r As Integer = ReactionCount
        Dim m As Integer = MetaboliteCount
        Dim neural As Tensor = ComputeNeuralFlux(h, u)

        If KineticsMode = KineticsHybridMode.Off OrElse Kinetics Is Nothing OrElse Not Kinetics.HasActiveSpecs Then
            Return New HybridFluxStep With {
                .Flux = neural,
                .NeuralFlux = neural,
                .MechanisticFlux = Nothing,
                .HasKinetics = False
            }
        End If

        Dim physical As Double() = Kinetics.ToPhysicalConcentrations(
            TensorToArray(outNorm), TensorToArray(boundaryNorm),
            m, Graph.BoundaryCount, _kineticsInternalToAll, _kineticsBoundaryToAll)

        Dim flux As New Tensor(r)
        Dim mechNorm As New Tensor(r)
        Dim alpha(r - 1) As Double
        Dim active(r - 1) As Boolean
        Dim boundIdx(r - 1)() As Integer
        Dim derivatives(r - 1)() As Double

        For j As Integer = 0 To r - 1
            Dim nn As Double = SafeDouble(neural(j))

            If Not _kineticsActive(j) Then
                flux(j) = nn
                alpha(j) = 1.0
                Continue For
            End If

            Dim spec As CompiledKineticSpec = Kinetics.GetSpec(j)

            If spec Is Nothing Then
                flux(j) = nn
                alpha(j) = 1.0
                Continue For
            End If

            Dim enzyme As Double = If(u IsNot Nothing AndAlso j < u.Length, SafeDouble(u(j)), 0.0)
            Dim raw As Double = spec.Evaluate(physical, enzyme)

            If Double.IsNaN(raw) OrElse Double.IsInfinity(raw) Then
                flux(j) = nn
                alpha(j) = 1.0
                Continue For
            End If

            Dim vmc As Double = raw / System.Math.Max(1.0E-12, spec.ReferenceFlux)

            ' 公式未显式包含 E 时（例如 Vmax*S/(Km+S)），用酶容量系数（u_j）缩放机理通量，
            ' 保证敲除 / 过表达 / kcat 编辑对所有动力学反应都生效。
            If Not spec.HasEnzymeBinding Then
                vmc *= enzyme
            End If

            vmc = ClipKinetic(vmc)

            If Not Graph.Reversible(j) AndAlso vmc < 0.0 Then
                vmc = 0.0
            End If

            Dim a As Double = SigmoidKinetic(If(_kineticsMixLogit IsNot Nothing, _kineticsMixLogit(j), 20.0))
            Dim v As Double = (1.0 - a) * vmc + a * nn

            active(j) = True
            alpha(j) = a
            mechNorm(j) = vmc
            flux(j) = SafeDouble(v)

            If needBackward Then
                Dim idxs As Integer() = spec.BoundMetaboliteIndices
                Dim ders(idxs.Length - 1) As Double

                For b As Integer = 0 To idxs.Length - 1
                    Dim fullIdx As Integer = idxs(b)
                    Dim c0 As Double = If(fullIdx >= 0 AndAlso fullIdx < physical.Length, physical(fullIdx), 0.0)
                    Dim eps As Double = System.Math.Max(1.0E-6, System.Math.Abs(c0) * 1.0E-5)

                    If fullIdx >= 0 AndAlso fullIdx < physical.Length Then
                        Dim old As Double = physical(fullIdx)
                        physical(fullIdx) = old + eps
                        Dim rawPlus As Double = spec.Evaluate(physical, enzyme)
                        physical(fullIdx) = old

                        If Double.IsNaN(rawPlus) OrElse Double.IsInfinity(rawPlus) Then
                            ders(b) = 0.0
                        Else
                            Dim d As Double = (rawPlus - raw) / eps / System.Math.Max(1.0E-12, spec.ReferenceFlux)
                            ders(b) = SafeDouble(d)
                        End If
                    Else
                        ders(b) = 0.0
                    End If
                Next

                boundIdx(j) = idxs
                derivatives(j) = ders
            End If
        Next

        Return New HybridFluxStep With {
            .Flux = flux,
            .NeuralFlux = neural,
            .MechanisticFlux = mechNorm,
            .Alpha = alpha,
            .Active = active,
            .OutNorm = outNorm,
            .BoundaryNorm = boundaryNorm,
            .PhysicalConcentrations = If(needBackward, physical, Nothing),
            .BoundMetaboliteIndices = boundIdx,
            .Derivatives = derivatives,
            .HasKinetics = True
        }
    End Function

    ''' <summary>
    ''' 混合通量反向：返回对 outNorm 的梯度（并入 dOut）与需要传给 FluxBackward 的 nn 分支 adjoint；
    ''' 同时累加 mixLogit 梯度。
    ''' </summary>
    Public Function HybridFluxBackward(adjV As Tensor, fluxStep As HybridFluxStep) As HybridFluxAdjoint
        Dim r As Integer = ReactionCount
        Dim m As Integer = MetaboliteCount
        Dim dOut As New Tensor(m)
        Dim adjVNeural As New Tensor(r)

        If fluxStep Is Nothing OrElse Not fluxStep.HasKinetics OrElse fluxStep.Active Is Nothing Then
            For j As Integer = 0 To r - 1
                adjVNeural(j) = adjV(j)
            Next

            Return New HybridFluxAdjoint With {.DOut = dOut, .AdjVNeural = adjVNeural}
        End If

        For j As Integer = 0 To r - 1
            Dim av As Double = SafeDouble(adjV(j))

            If Not fluxStep.Active(j) Then
                adjVNeural(j) = av
                Continue For
            End If

            Dim a As Double = fluxStep.Alpha(j)
            Dim nn As Double = SafeDouble(fluxStep.NeuralFlux(j))
            Dim vmc As Double = SafeDouble(fluxStep.MechanisticFlux(j))

            If _kineticsMixGradient IsNot Nothing Then
                _kineticsMixGradient(j) += av * a * (1.0 - a) * (nn - vmc)
            End If

            adjVNeural(j) = av * a

            Dim factor As Double = av * (1.0 - a)

            If System.Math.Abs(factor) < 1.0E-18 Then Continue For

            Dim idxs As Integer() = If(fluxStep.BoundMetaboliteIndices IsNot Nothing, fluxStep.BoundMetaboliteIndices(j), Nothing)
            Dim ders As Double() = If(fluxStep.Derivatives IsNot Nothing, fluxStep.Derivatives(j), Nothing)

            If idxs Is Nothing OrElse ders Is Nothing Then Continue For

            For b As Integer = 0 To System.Math.Min(idxs.Length, ders.Length) - 1
                Dim fullIdx As Integer = idxs(b)

                If fullIdx < 0 OrElse fullIdx >= _kineticsAllToInternal.Length Then Continue For

                Dim internalIdx As Integer = _kineticsAllToInternal(fullIdx)

                If internalIdx < 0 Then Continue For

                Dim chain As Double = 1.0

                If fluxStep.OutNorm IsNot Nothing AndAlso internalIdx < fluxStep.OutNorm.Length Then
                    chain = Kinetics.DenormalizationChain(
                        Kinetics.InternalMeans, Kinetics.InternalStds, internalIdx, fluxStep.OutNorm(internalIdx))
                End If

                dOut(internalIdx) += factor * ders(b) * chain
            Next
        Next

        Return New HybridFluxAdjoint With {.DOut = dOut, .AdjVNeural = adjVNeural}
    End Function

    Private Shared Function TensorToArray(t As Tensor) As Double()
        If t Is Nothing Then Return Nothing

        Dim result(t.Length - 1) As Double

        For i As Integer = 0 To t.Length - 1
            result(i) = SafeDouble(t(i))
        Next

        Return result
    End Function

    Private Shared Function SafeDouble(value As Double) As Double
        If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then
            Return 0.0
        End If

        Return value
    End Function

    Private Shared Function ClipKinetic(value As Double) As Double
        If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then Return 0.0
        If value > KineticClip Then Return KineticClip
        If value < -KineticClip Then Return -KineticClip
        Return value
    End Function

    ''' <summary>
    ''' 浓度读出：ĉ = W_out · h + b_out。
    ''' 
    ''' <see cref="MetabolicLiquidNetwork"/> 的 OutputWeight 被 Identity 掩码约束为对角矩阵，
    ''' 推理时直接走逐元素仿射（O(m)），避免把 m×m 的稠密矩阵乘一遍（其中 99.9% 是 0）。
    ''' </summary>
    Public Function ComputeConcentrationFrom(h As Tensor) As Tensor
        If h Is Nothing Then Return Nothing
        If Not String.Equals(Liquid.OutputActivation, "none", StringComparison.OrdinalIgnoreCase) Then
            Return Liquid.ComputeOutputFrom(h)
        End If

        Dim m As Integer = MetaboliteCount
        Dim hd As Double() = h.Data
        Dim w As Tensor = Liquid.OutputWeight
        Dim b As Tensor = Liquid.OutputBias
        Dim result As New Tensor(m)

        If w Is Nothing OrElse w.Shape Is Nothing OrElse w.Shape.Length < 2 Then
            Return Liquid.ComputeOutputFrom(h)
        End If

        Dim wd As Double() = w.Data
        Dim bd As Double() = b.Data
        Dim od As Double() = result.Data
        Dim count As Integer = System.Math.Min(m, hd.Length)

        For i As Integer = 0 To count - 1
            od(i) = hd(i) * wd(i * m + i) + bd(i)
        Next

        Call result.MarkHostModified()
        Return result
    End Function

    ''' <summary>
    ''' 通量读取头的反向传播：累加 Wv / bv 梯度，并返回对隐藏状态 h 的伴随向量
    ''' </summary>
    ''' <param name="adjV">对通量的梯度 dL/dv</param>
    ''' <param name="h">前向时的隐藏状态</param>
    ''' <param name="u">前向时的网络输入</param>
    ''' <returns>对隐藏状态 h 的梯度 dL/dh</returns>
    Public Function FluxBackward(adjV As Tensor, h As Tensor, u As Tensor) As Tensor
        Dim r = ReactionCount
        Dim m = MetaboliteCount
        Dim nIn = InputSize
        Dim x = ConcatStateInput(h, u)
        Dim z = x.MatMul(_FluxWeight)
        Dim dz = New Double(r - 1) {}

        For j = 0 To r - 1
            Dim sat = 1.0 / (1.0 + std.Exp(-Clamp(z(0, j) + _FluxBias(j))))
            ' 可逆反应用 2σ−1，其导数为 2σ(1−σ)
            Dim dSat = If(Graph.Reversible(j), 2.0 * sat * (1.0 - sat), sat * (1.0 - sat))

            ' v_j = e_j · gsat(g_j)
            dz(j) = adjV(j) * u(j) * dSat
            _FluxBiasGradient(j) += dz(j)
        Next

        For j = 0 To r - 1
            For i = 0 To m - 1
                _FluxWeightGradient(i, j) += h(i) * dz(j)
            Next
            For i = 0 To nIn - 1
                _FluxWeightGradient(m + i, j) += u(i) * dz(j)
            Next
        Next

        Dim adjH = New Tensor(m)

        For i = 0 To m - 1
            Dim acc As Double = 0.0

            For j = 0 To r - 1
                acc += _FluxWeight(i, j) * dz(j)
            Next

            adjH(i) = acc
        Next

        Return adjH
    End Function

    Private Function ConcatStateInput(h As Tensor, u As Tensor) As Tensor
        Dim x = New Tensor(1, MetaboliteCount + InputSize)

        For i = 0 To MetaboliteCount - 1
            x(0, i) = h(i)
        Next
        For i = 0 To InputSize - 1
            x(0, MetaboliteCount + i) = u(i)
        Next

        Return x
    End Function

    Private Shared Function Clamp(v As Double) As Double
        If v > 30.0 Then Return 30.0
        If v < -30.0 Then Return -30.0
        Return v
    End Function

#End Region

#Region "模拟"

    ''' <summary>
    ''' 在给定初始状态、酶程序与边界条件下自由运行模拟
    ''' </summary>
    ''' <param name="h0">初始代谢物浓度（长度 m）</param>
    ''' <param name="enzymeSeries">酶表达序列，形状 (T × r)</param>
    ''' <param name="boundarySeries">边界代谢物浓度序列，形状 (T × nB)</param>
    ''' <param name="times">时间网格（可不规则，需严格单调递增）</param>
    ''' <returns>浓度 / 通量 / τ^sys 三条轨迹</returns>
    Public Function Simulate(h0 As Tensor, enzymeSeries As Tensor, boundarySeries As Tensor,
                             times As Double()) As MetabolicTrajectory
        ' 注意：VB 不区分大小写，标量不要命名为 T 以免与循环变量 t 冲突
        Dim steps = times.Length
        Dim m = MetaboliteCount
        Dim r = ReactionCount

        If h0.Length <> m Then
            Throw New ArgumentException($"初始状态维度不匹配：期望 {m}，实际 {h0.Length}")
        End If
        If enzymeSeries.Shape(0) <> steps Then
            Throw New ArgumentException($"酶序列长度 {enzymeSeries.Shape(0)} 与时间网格 {steps} 不一致")
        End If

        Dim conc = New Tensor(steps, m)
        Dim flux = New Tensor(steps, r)
        Dim tau = New Tensor(steps, m)

        Dim cell = Liquid.LiquidLayer.Cells(0)

        Liquid.ResetState()
        cell.SetState(h0)

        For t As Integer = 0 To steps - 1
            If t > 0 Then
                Dim dt = times(t) - times(t - 1)

                If dt <= 0 Then
                    Throw New ArgumentException($"时间网格必须严格单调递增，索引 {t} 处出现 dt={dt}")
                End If
            End If

            Dim u As Tensor = Nothing
            Dim h As Tensor = Nothing
            Dim out As Tensor = Nothing
            Dim v As Tensor = Nothing
            Dim sysTau As Tensor = Nothing
            Dim ti = t

            Call MetabolicTelemetry.Timed("ltc.build-input",
                                          Sub()
                                              u = BuildInput(RowOf(enzymeSeries, ti), RowOf(boundarySeries, ti))
                                              h = CType(cell.State.Clone(), Tensor)
                                          End Sub)

            ' 浓度必须经输出读出层 ĉ = W_out·h + b_out 才是"浓度空间"的量；
            ' 直接把隐藏状态当作浓度会与训练时的监督目标不一致
            Call MetabolicTelemetry.Timed("ltc.output", Sub()
                                                            out = ComputeConcentrationFrom(h)
                                                        End Sub)

            Call MetabolicTelemetry.Timed("ltc.flux", Sub()
                                                          v = ComputeFlux(h, u, out, RowOf(boundarySeries, ti))
                                                      End Sub)

            Call MetabolicTelemetry.Timed("ltc.tau", Sub()
                                                         sysTau = cell.GetSystemTau(h, u)
                                                     End Sub)

            For i = 0 To m - 1
                conc(t, i) = out(i)
                tau(t, i) = sysTau(i)
            Next
            For j = 0 To r - 1
                flux(t, j) = v(j)
            Next

            ' 用当前时刻的驱动外推下一时刻（区间内部会按 MaxSubStep 细分积分）
            If t < steps - 1 Then
                Call MetabolicTelemetry.Timed("ltc.step-interval",
                                              Sub()
                                                  Call StepInterval(u, times(ti + 1) - times(ti))
                                              End Sub)
            End If
        Next

        Return New MetabolicTrajectory With {
            .Times = times,
            .MetaboliteIds = Graph.InternalIds,
            .ReactionIds = Graph.ReactionIds,
            .Concentrations = conc,
            .Fluxes = flux,
            .Tau = tau
        }
    End Function

    ''' <summary>
    ''' 把状态从 t 推进到 t+span（区间内部按 <see cref="MaxSubStep"/> 细分）
    ''' </summary>
    ''' <param name="u">该区间内保持恒定的驱动输入</param>
    ''' <param name="span">区间长度</param>
    ''' <returns>实际执行的 ODE 步数（反向传播时需要对同样多步做逆序回传）</returns>
    Public Function StepInterval(u As Tensor, span As Double) As Integer
        If span <= 0 Then
            Throw New ArgumentException($"时间区间长度必须为正，当前为 {span}")
        End If

        Dim n As Integer = CInt(std.Ceiling(span / std.Max(0.0000001, MaxSubStep)))

        If n < 1 Then n = 1
        If n > MaxSubStepsPerInterval Then n = MaxSubStepsPerInterval

        Dim dt = span / n

        If KineticsMode = KineticsHybridMode.StateCoupled AndAlso Kinetics IsNot Nothing AndAlso Kinetics.HasActiveSpecs Then
            For k = 1 To n
                Call StepHybridState(u, dt)
            Next
        Else
            For k = 1 To n
                Call Liquid.Forward(u, dt)
            Next
        End If

        Return n
    End Function

    Private Sub StepHybridState(u As Tensor, dt As Double)
        Call Liquid.Forward(u, dt)

        Dim cell As LiquidCell = Liquid.LiquidLayer.Cells(0)
        Dim hLtc As Tensor = CType(cell.State.Clone(), Tensor)
        Dim outNorm As Tensor = ComputeConcentrationFrom(hLtc)
        Dim boundaryNorm As Tensor = BoundaryOfInput(u)
        Dim fluxStep As HybridFluxStep = EvaluateHybridFlux(
            hLtc, u, outNorm, boundaryNorm, needBackward:=Liquid.Training)
        Dim drift As Tensor = ComputeStateDrift(fluxStep.Flux)
        Dim m As Integer = MetaboliteCount
        Dim nextState As New Tensor(m)

        For i As Integer = 0 To m - 1
            nextState(i) = SafeDouble(SafeDouble(hLtc(i)) + dt * SafeDouble(drift(i)))
        Next

        Call cell.SetState(nextState)

        If Liquid.Training Then
            Call _driftRecords.Add(New HybridDriftRecord With {
                .StateBeforeDrift = CType(hLtc.Clone(), Tensor),
                .U = CType(u.Clone(), Tensor),
                .Dt = dt,
                .FluxStep = fluxStep
            })
        End If
    End Sub

    Private Function ComputeStateDrift(flux As Tensor) As Tensor
        Dim m As Integer = MetaboliteCount
        Dim r As Integer = ReactionCount
        Dim driftOut(m - 1) As Double
        Dim stoich As List(Of StoichEntry) = _kineticsStoich

        If stoich Is Nothing Then
            stoich = BuildKineticsStoich(Graph)
            _kineticsStoich = stoich
        End If

        For Each entry As StoichEntry In stoich
            If entry.ReactionIndex >= 0 AndAlso entry.ReactionIndex < r Then
                driftOut(entry.MetaboliteIndex) += entry.Coefficient * SafeDouble(flux(entry.ReactionIndex))
            End If
        Next

        Dim result As New Tensor(m)

        For i As Integer = 0 To m - 1
            Dim scale As Double = OutputWeightDiag(i)
            result(i) = KineticsCoupling * driftOut(i) / scale
        Next

        Return result
    End Function

    Private Function OutputWeightDiag(i As Integer) As Double
        Dim w As Tensor = Liquid.OutputWeight

        If w Is Nothing OrElse w.Shape Is Nothing OrElse w.Shape.Length < 2 Then
            Return 1.0
        End If

        If i < w.Shape(0) AndAlso i < w.Shape(1) Then
            Dim value As Double = SafeDouble(w(i, i))
            If System.Math.Abs(value) > 0.00000001 Then
                Return value
            End If
        End If

        Return 1.0
    End Function

    ''' <summary>
    ''' StateCoupled 反向：按逆序回放 n 个（LTC 步 + 外部漂移步）。
    ''' 与 Liquid.BackwardLiquid 的内部记录一一对应。
    ''' </summary>
    Public Function BackwardStateCoupledInterval(adjH As Tensor, substeps As Integer) As Tensor
        If KineticsMode <> KineticsHybridMode.StateCoupled OrElse _driftRecords.Count < substeps Then
            Dim fallback As Tensor = adjH

            For k As Integer = 1 To substeps
                fallback = Liquid.BackwardLiquid(fallback)
            Next

            Return fallback
        End If

        Dim m As Integer = MetaboliteCount
        Dim gAfter As Tensor = CType(adjH.Clone(), Tensor)
        Dim carry As Tensor = Liquid.GetBackwardCarry()

        If carry IsNot Nothing AndAlso carry.Length = gAfter.Length Then
            For i As Integer = 0 To m - 1
                gAfter(i) = SafeDouble(gAfter(i)) + SafeDouble(carry(i))
            Next
        End If

        Dim finalCarry As Tensor = Nothing

        For k As Integer = 1 To substeps
            Dim idx As Integer = _driftRecords.Count - 1
            Dim rec As HybridDriftRecord = _driftRecords(idx)
            Call _driftRecords.RemoveAt(idx)

            Call Liquid.ClearBackwardCarry()
            Dim gBefore As Tensor = BackwardDriftRecord(gAfter, rec)
            Call Liquid.BackwardLiquid(gBefore)
            finalCarry = Liquid.GetBackwardCarry()

            If finalCarry Is Nothing Then
                finalCarry = New Tensor(m)
            End If

            gAfter = finalCarry
        Next

        Call Liquid.SetBackwardCarry(finalCarry)
        Return finalCarry
    End Function

    Private Function BackwardDriftRecord(adjAfter As Tensor, rec As HybridDriftRecord) As Tensor
        Dim m As Integer = MetaboliteCount
        Dim r As Integer = ReactionCount
        Dim adjV As New Tensor(r)
        Dim adjS(m - 1) As Double

        For i As Integer = 0 To m - 1
            adjS(i) = SafeDouble(adjAfter(i)) * rec.Dt / OutputWeightDiag(i)
        Next

        For Each entry As StoichEntry In _kineticsStoich
            If entry.ReactionIndex >= 0 AndAlso entry.ReactionIndex < r Then
                adjV(entry.ReactionIndex) += adjS(entry.MetaboliteIndex) * entry.Coefficient
            End If
        Next

        Dim before As New Tensor(m)
        Dim adjVNeural As Tensor = adjV

        For i As Integer = 0 To m - 1
            before(i) = SafeDouble(adjAfter(i))
        Next

        If rec.FluxStep IsNot Nothing AndAlso rec.FluxStep.HasKinetics Then
            Dim adj As HybridFluxAdjoint = HybridFluxBackward(adjV, rec.FluxStep)

            adjVNeural = adj.AdjVNeural

            If adj.DOut IsNot Nothing Then
                For i As Integer = 0 To m - 1
                    before(i) += SafeDouble(adj.DOut(i)) * OutputWeightDiag(i)
                Next
            End If
        End If

        Dim adjHNeural As Tensor = FluxBackward(adjVNeural, rec.StateBeforeDrift, rec.U)

        For i As Integer = 0 To m - 1
            before(i) = SafeDouble(before(i)) + SafeDouble(adjHNeural(i))
        Next

        Return before
    End Function

#End Region

#Region "批量细胞管线（同一步的全部细胞一起推进）"

        ' ------------------------------------------------------------------
        ' 为什么需要批量接口：
        '   类器官仿真里每个细胞每步都要跑一次 StepInterval + ComputeFlux。
        '   逐细胞调用时矩阵只有 1×122，低于 GPU 后端的小算子阈值，会整体回退 CPU；
        '   即使强行上 GPU，逐算子写法也会为每细胞每子步产生十几次显存往返。
        '   把「同一步的全部存活细胞」当作 batch 维（峰值数千）之后，
        '   单次算子规模提升百倍、内核启动摊薄，并且状态可以常驻显存零往返。
        '
        ' 语义约定与逐样本 API 完全一致（同样的子步划分、同样的通量读取头、
        '   同样的 ±30 夹断与可逆开关），因此调用方无需为两个路径写两套逻辑。
        ' ------------------------------------------------------------------

        Private _reversibleMask As Tensor

        ''' <summary>
        ''' 逐反应可逆标记的 <c>[r]</c> 张量（非 0 = 可逆），供融合内核选择 σ 或 2σ−1。
        ''' </summary>
        ''' <remarks>只依赖网络拓扑，构造后缓存复用；拓扑不可变，因此无需版本管理。</remarks>
        Public ReadOnly Property ReversibleMask As Tensor
            Get
                If _reversibleMask Is Nothing Then
                    Dim mask As Tensor = Tensor.Zeros({ReactionCount})

                    For j As Integer = 0 To ReactionCount - 1
                        If Graph.Reversible(j) Then
                            mask(j) = 1.0
                        End If
                    Next

                    _reversibleMask = mask
                End If

                Return _reversibleMask
            End Get
        End Property

        ''' <summary>
        ''' 按**更大的**拓扑扩展模板：旧权重块按语义搬到新下标，新维度一律置零。
        ''' </summary>
        ''' <remarks>
        ''' 用途：异源反应（给代谢网络插入一条新反应 + 一个新基因）会改变反应维度 r，
        ''' 而预训练模板的权重形状与 r 绑定，无法原地扩容。这里重建一个同构实例，
        ''' 把旧参数按块搬过去：
        ''' <list type="bullet">
        ''' <item><description>
        ''' 循环权重 / 偏置 / τ（m 不变）整块复制 —— 因此新反应不改变已有代谢物的动力学。
        ''' </description></item>
        ''' <item><description>
        ''' 输入权重 U 的行是<b>输入通道</b>，布局为 <c>[酶通道(r) | 边界通道(nB)]</c>。
        ''' r 变大后边界通道整体右移 Δr，因此不能做"左上角块拷贝"，
        ''' 必须把旧边界行搬到 <c>r_new + k</c>。
        ''' </description></item>
        ''' <item><description>
        ''' 通量头 Wv 的形状是 <c>(m + nIn) × r</c>：行同样按 <c>[h(m) | 酶(r) | 边界(nB)]</c>
        ''' 排布，需要同时处理"边界行右移"与"新反应列置零"。
        ''' </description></item>
        ''' </list>
        ''' 结果是：**变体基线与原基线逐位一致**（新反应的通量与输入恒为 0），
        ''' 只有优化器显式开启新反应（提高其基因表达 / kcat）才会产生差异。
        ''' </remarks>
        ''' <param name="template">原模板（不会被修改）</param>
        ''' <param name="graph">新拓扑；代谢物与边界集合必须与原模板一致</param>
        ''' <param name="mode">动力学模式</param>
        ''' <param name="solver">ODE 求解器</param>
        ''' <exception cref="InvalidOperationException">
        ''' 代谢物数或边界数发生变化时抛出：新增反应只允许使用模型中已存在的代谢物，
        ''' 且不得引入新的边界代谢物（否则跨膜槽映射需要整体重建，超出本函数的能力范围）。
        ''' </exception>
        Public Shared Function GrowFrom(template As MetabolicLiquidNetwork,
                                        graph As MetabolicNetworkGraph,
                                        Optional mode As LiquidMode = LiquidMode.LTC,
                                        Optional solver As String = "rk4") As MetabolicLiquidNetwork
            If template Is Nothing Then Throw New ArgumentNullException(NameOf(template))
            If graph Is Nothing Then Throw New ArgumentNullException(NameOf(graph))

            Dim m As Integer = template.MetaboliteCount
            Dim rSrc As Integer = template.ReactionCount
            Dim rDst As Integer = graph.ReactionCount

            If graph.MetaboliteCount <> m OrElse graph.BoundaryCount <> template.Graph.BoundaryCount Then
                Throw New InvalidOperationException(
                    $"模板维度不可扩展：代谢物 {m}->{graph.MetaboliteCount}、" &
                    $"边界 {template.Graph.BoundaryCount}->{graph.BoundaryCount}。" &
                    "新增反应必须只用模型中已存在的代谢物，且不得改变边界集合。")
            End If

            If rDst < rSrc Then
                Throw New InvalidOperationException($"新拓扑的反应数 {rDst} 少于模板的 {rSrc}，无法扩展")
            End If

            Dim dst As New MetabolicLiquidNetwork(
                graph, mode, solver, Nothing, lightweight:=True,
                kinetics:=template.Kinetics,
                kineticsMode:=template.KineticsMode,
                kineticsCoupling:=template.KineticsCoupling)
            Dim sourceCell As LiquidCell = template.Liquid.LiquidLayer.Cells(0)

            Call dst.SetTauBounds(sourceCell.TauMin, sourceCell.TauMax)

            dst.MaxSubStep = template.MaxSubStep

            ' lightweight 构造只分配了状态向量；变体需要承载复制后的独立权重张量
            Dim targetCell As LiquidCell = dst.Liquid.LiquidLayer.Cells(0)

            If targetCell.WeightRecurrent Is Nothing Then
                targetCell.WeightRecurrent = Tensor.Zeros({m, m})
                targetCell.Bias = Tensor.Zeros({m})
                targetCell.Tau = Tensor.Zeros({m})
                targetCell.WeightInput = Tensor.Zeros({dst.InputSize, m})
                targetCell.WeightGate = Tensor.Zeros({m, m})
                targetCell.WeightGateInput = Tensor.Zeros({dst.InputSize, m})
                targetCell.BiasGate = Tensor.Zeros({m})
            End If

            If dst.Liquid.OutputWeight Is Nothing Then
                dst.Liquid.OutputWeight = Tensor.Zeros({m, m})
                dst.Liquid.OutputBias = Tensor.Zeros({m})
            End If

            If rDst = rSrc Then
                ' 拓扑不变：整块复制即可（Metaboliq 不能反向依赖 Cella 的 ShareWeights）
                Call CopyParameters(template, dst)

                Return dst
            End If

            Dim delta As Integer = rDst - rSrc
            Dim nInSrc As Integer = template.InputSize
            Dim nInDst As Integer = dst.InputSize
            Dim src As LiquidCell = sourceCell
            Dim target As LiquidCell = dst.Liquid.LiquidLayer.Cells(0)

            ' ---- 1. m 不变：状态侧参数整块复制 ----
            Call CopyWhole(src.WeightRecurrent, target.WeightRecurrent)
            Call CopyWhole(src.Bias, target.Bias)
            Call CopyWhole(src.Tau, target.Tau)

            If src.HasGate Then
                Call CopyWhole(src.WeightGate, target.WeightGate)
                Call CopyWhole(src.BiasGate, target.BiasGate)
                Call CopyWhole(src.WeightGateInput, target.WeightGateInput, rowShift:=delta, rowFence:=rSrc)
            End If

            ' ---- 2. 输入权重 U(nIn × m)：酶通道原位，边界通道右移 delta ----
            Call CopyInputRows(src.WeightInput, target.WeightInput, nInSrc, rSrc, delta, m)

            ' ---- 3. 输出读出层（m 不变） ----
            Call CopyWhole(template.Liquid.OutputWeight, dst.Liquid.OutputWeight)
            Call CopyWhole(template.Liquid.OutputBias, dst.Liquid.OutputBias)

            ' ---- 4. 通量头 Wv((m+nIn) × r) ----
            dst.FluxWeight = Tensor.Zeros({m + nInDst, rDst})
            dst.FluxBias = Tensor.Zeros({rDst})

            ' 源头通量头为空（lightweight 模板）时保持全零：新反应静默，语义仍然正确
            If template.FluxWeight IsNot Nothing AndAlso template.FluxWeight.Shape.Length > 1 Then
                ' 4.1/4.2 隐藏状态行与输入行的行搬运改为并行底层数组复制
                Dim srcFlux As Double() = template.FluxWeight.Data
                Dim dstFlux As Double() = dst.FluxWeight.Data
                Dim srcStride As Integer = template.FluxWeight.Shape(1)
                Dim dstStride As Integer = dst.FluxWeight.Shape(1)
                Dim copyRows As Integer = template.FluxWeight.Shape(0)

                Call System.Threading.Tasks.Parallel.For(0, copyRows,
                    Sub(k As Integer)
                        Dim destRow As Integer

                        If k < m Then
                            destRow = k
                        Else
                            Dim inputIdx As Integer = k - m
                            destRow = m + If(inputIdx < rSrc, inputIdx, inputIdx + delta)
                        End If

                        Call Array.Copy(srcFlux, k * srcStride, dstFlux, destRow * dstStride, rSrc)
                    End Sub)

                Call dst.FluxWeight.MarkHostModified()
            End If

            ' 4.3 偏置：旧列原位
            If template.FluxBias IsNot Nothing AndAlso template.FluxBias.Length >= rSrc Then
                Call Array.Copy(template.FluxBias.Data, dst.FluxBias.Data, rSrc)
                Call dst.FluxBias.MarkHostModified()
            End If

            ' 4.4 混合门控：旧反应原位复制，新反应保持默认 +20
            If dst._kineticsMixLogit IsNot Nothing AndAlso template._kineticsMixLogit IsNot Nothing Then
                For j As Integer = 0 To System.Math.Min(rSrc, dst._kineticsMixLogit.Length) - 1
                    If j < template._kineticsMixLogit.Length Then
                        dst._kineticsMixLogit(j) = template._kineticsMixLogit(j)
                    End If
                Next
            End If

            Return dst
        End Function

        ''' <summary>维度完全一致时的整块参数复制（含通量头）</summary>
        Private Shared Sub CopyParameters(source As MetabolicLiquidNetwork, target As MetabolicLiquidNetwork)
            If source Is Nothing OrElse target Is Nothing Then
                Return
            End If

            Dim src As LiquidCell = source.Liquid.LiquidLayer.Cells(0)
            Dim dst As LiquidCell = target.Liquid.LiquidLayer.Cells(0)

            Call CopyWhole(src.WeightRecurrent, dst.WeightRecurrent)
            Call CopyWhole(src.WeightInput, dst.WeightInput)
            Call CopyWhole(src.Bias, dst.Bias)
            Call CopyWhole(src.Tau, dst.Tau)

            If src.HasGate Then
                Call CopyWhole(src.WeightGate, dst.WeightGate)
                Call CopyWhole(src.WeightGateInput, dst.WeightGateInput)
                Call CopyWhole(src.BiasGate, dst.BiasGate)
            End If

            Call CopyWhole(source.Liquid.OutputWeight, target.Liquid.OutputWeight)
            Call CopyWhole(source.Liquid.OutputBias, target.Liquid.OutputBias)

            If source.FluxWeight IsNot Nothing Then
                target.FluxWeight = Tensor.Zeros(source.FluxWeight.Shape)
                Call Array.Copy(source.FluxWeight.Data, target.FluxWeight.Data, source.FluxWeight.Length)
                Call target.FluxWeight.MarkHostModified()
            End If

            If source.FluxBias IsNot Nothing Then
                target.FluxBias = Tensor.Zeros(source.FluxBias.Shape)
                Call Array.Copy(source.FluxBias.Data, target.FluxBias.Data, source.FluxBias.Length)
                Call target.FluxBias.MarkHostModified()
            End If

            If source._kineticsMixLogit IsNot Nothing Then
                If target._kineticsMixLogit Is Nothing OrElse
                   target._kineticsMixLogit.Length <> source._kineticsMixLogit.Length Then
                    target._kineticsMixLogit = Tensor.Zeros({source._kineticsMixLogit.Length})
                    target._kineticsMixGradient = Tensor.Zeros({source._kineticsMixLogit.Length})
                End If

                Call Array.Copy(source._kineticsMixLogit.Data, target._kineticsMixLogit.Data,
                                source._kineticsMixLogit.Length)
            End If
        End Sub

        ''' <summary>把源张量的数据整块复制到目标（取两者最小维度，目标其余位置保持原值）</summary>
        Private Shared Sub CopyWhole(source As Tensor, target As Tensor, Optional rowShift As Integer = 0,
                                     Optional rowFence As Integer = -1)
            If source Is Nothing OrElse target Is Nothing Then
                Return
            End If

            If source.Shape.Length <= 1 OrElse target.Shape.Length <= 1 Then
                Dim length As Integer = System.Math.Min(source.Length, target.Length)

                Call Array.Copy(source.Data, target.Data, length)
                Call target.MarkHostModified()

                Return
            End If

            Dim rows As Integer = System.Math.Min(source.Shape(0), target.Shape(0))
            Dim cols As Integer = System.Math.Min(source.Shape(1), target.Shape(1))
            Dim srcWidth As Integer = source.Shape(1)
            Dim dstWidth As Integer = target.Shape(1)

            If rowShift = 0 AndAlso rowFence < 0 AndAlso
               source.Shape(0) = target.Shape(0) AndAlso source.Shape(1) = target.Shape(1) Then

                Call Array.Copy(source.Data, target.Data, source.Length)
                Call target.MarkHostModified()

                Return
            End If

            If rows >= 32 AndAlso CLng(rows) * cols >= 262144L Then
                Call System.Threading.Tasks.Parallel.For(0, rows,
                    Sub(i As Integer)
                        Dim destRow As Integer = If(rowFence >= 0 AndAlso i >= rowFence, i + rowShift, i)

                        If destRow < 0 OrElse destRow >= target.Shape(0) Then
                            Return
                        End If

                        Call Array.Copy(source.Data, i * srcWidth, target.Data, destRow * dstWidth, cols)
                    End Sub)

                Call target.MarkHostModified()

                Return
            End If

            For i As Integer = 0 To rows - 1
                Dim destRow As Integer = If(rowFence >= 0 AndAlso i >= rowFence, i + rowShift, i)

                If destRow < 0 OrElse destRow >= target.Shape(0) Then
                    Continue For
                End If

                Call CopyRow(source, i, 0, target, destRow, 0, cols)
            Next
        End Sub

        ''' <summary>复制输入权重矩阵的行：前 <paramref name="fence"/> 行原位，其余行整体右移</summary>
        Private Shared Sub CopyInputRows(source As Tensor, target As Tensor,
                                         rows As Integer, fence As Integer,
                                         shift As Integer, cols As Integer)
            If source Is Nothing OrElse target Is Nothing Then
                Return
            End If

            Dim srcWidth As Integer = source.Shape(1)
            Dim dstWidth As Integer = target.Shape(1)
            Dim srcLimit As Integer = System.Math.Min(rows, System.Math.Min(source.Shape(0), target.Shape(0)))

            If srcLimit <= 0 Then
                Return
            End If

            If srcLimit >= 32 AndAlso CLng(srcLimit) * cols >= 262144L Then
                Call System.Threading.Tasks.Parallel.For(0, srcLimit,
                    Sub(k As Integer)
                        Dim destRow As Integer = If(k < fence, k, k + shift)

                        If destRow < 0 OrElse destRow >= target.Shape(0) Then
                            Return
                        End If

                        Call Array.Copy(source.Data, k * srcWidth, target.Data, destRow * dstWidth, cols)
                    End Sub)

                Call target.MarkHostModified()

                Return
            End If

            For k As Integer = 0 To srcLimit - 1
                Dim destRow As Integer = If(k < fence, k, k + shift)

                If destRow < 0 OrElse destRow >= target.Shape(0) Then
                    Continue For
                End If

                Call CopyRow(source, k, 0, target, destRow, 0, cols)
            Next
        End Sub

        ''' <summary>把源张量某一行的一段复制到目标张量的某一行（行主序）</summary>
        Private Shared Sub CopyRow(source As Tensor, sourceRow As Integer, sourceCol As Integer,
                                   target As Tensor, targetRow As Integer, targetCol As Integer,
                                   count As Integer)
            If count <= 0 Then
                Return
            End If

            Dim sourceWidth As Integer = source.Shape(1)
            Dim targetWidth As Integer = target.Shape(1)
            Dim offset As Integer = sourceRow * sourceWidth + sourceCol

            If offset < 0 OrElse offset + count > source.Data.Length Then
                Return
            End If
            If targetRow * targetWidth + targetCol + count > target.Data.Length Then
                Return
            End If

            Call Array.Copy(source.Data, offset, target.Data, targetRow * targetWidth + targetCol, count)
            Call target.MarkHostModified()
        End Sub

        ''' <summary>
        ''' 从模板共享只读的常量矩阵：通量读出头的权重、偏置以及可逆掩码。
        ''' </summary>
        ''' <remarks>
        ''' 这些矩阵只依赖网络拓扑与随机初始化，推理期间不会被就地修改。
        ''' 它们的大小为 <c>(m+n)×r</c>：m≈8130、n≈3401、r≈3270 时单个细胞就要约 300 MB，
        ''' 因此多细胞仿真必须共享，否则内存占用会随细胞数量线性膨胀。
        ''' 训练场景请改用 <c>CopyWeights</c> 取得独立副本。
        ''' </remarks>
        Public Sub ShareConstantsFrom(template As MetabolicLiquidNetwork)
            If template Is Nothing OrElse ReferenceEquals(template, Me) Then
                Return
            End If
            If template.ReactionCount <> ReactionCount OrElse template.MetaboliteCount <> MetaboliteCount Then
                Return
            End If

            Me._FluxWeight = template._FluxWeight
            Me._FluxBias = template._FluxBias
            Me._reversibleMask = template._reversibleMask
            Me._kineticsStoich = template._kineticsStoich

            If template._kineticsMixLogit IsNot Nothing Then
                If _kineticsMixLogit Is Nothing OrElse _kineticsMixLogit.Length <> template._kineticsMixLogit.Length Then
                    _kineticsMixLogit = Tensor.Zeros({template._kineticsMixLogit.Length})
                    _kineticsMixGradient = Tensor.Zeros({template._kineticsMixLogit.Length})
                End If

                _kineticsMixLogit = template._kineticsMixLogit
            End If

            If Me.Kinetics Is Nothing AndAlso template.Kinetics IsNot Nothing Then
                Me.Kinetics = template.Kinetics
                Me.KineticsMode = template.KineticsMode
                Me.KineticsCoupling = template.KineticsCoupling
            End If
        End Sub

        ''' <summary>创建批量状态矩阵 <c>[B, m]</c>（零初值）。</summary>
        Public Function NewBatchState(batchSize As Integer) As Tensor
            Return Tensor.Zeros({batchSize, MetaboliteCount})
        End Function

        ''' <summary>创建批量输入矩阵 <c>[B, r+nB]</c>（零初值）。</summary>
        Public Function NewBatchInput(batchSize As Integer) As Tensor
            Return Tensor.Zeros({batchSize, InputSize})
        End Function

        ''' <summary>创建批量输出矩阵 <c>[B, cols]</c>（零初值）。</summary>
        Public Function NewBatchBuffer(batchSize As Integer, cols As Integer) As Tensor
            Return Tensor.Zeros({batchSize, cols})
        End Function

        ''' <summary>
        ''' 批量步进：把 <c>[B, m]</c> 的状态矩阵就地推进 <paramref name="span"/>。
        ''' </summary>
        ''' <remarks>
        ''' 子步划分与逐样本 <see cref="StepInterval"/> 完全相同
        ''' （<c>n = ceil(span / MaxSubStep)</c>，并受 <see cref="MaxSubStepsPerInterval"/> 限制），
        ''' 且 n 只依赖 span 与 MaxSubStep，与细胞无关 —— 因此整个 batch 可以共用同一组子步，
        ''' 不存在"批次被最慢细胞拖长"的长尾问题。
        ''' </remarks>
        ''' <param name="batchState">批量状态 <c>[B, m]</c>，就地更新</param>
        ''' <param name="batchU">批量输入 <c>[B, r+nB]</c></param>
        ''' <param name="span">推进时长</param>
        ''' <returns>实际执行的子步数</returns>
        Public Function StepIntervalBatch(batchState As Tensor, batchU As Tensor, span As Double) As Integer
            If span <= 0 Then
                Throw New ArgumentException($"时间区间长度必须为正，当前为 {span}")
            End If

        Dim n As Integer = CInt(std.Ceiling(span / std.Max(0.0000001, MaxSubStep)))

        If n < 1 Then n = 1
        If n > MaxSubStepsPerInterval Then n = MaxSubStepsPerInterval

        If KineticsMode = KineticsHybridMode.StateCoupled AndAlso Kinetics IsNot Nothing AndAlso Kinetics.HasActiveSpecs Then
            Dim dt As Double = span / n
            Dim batchSize As Integer = batchState.Shape(0)
            Dim m As Integer = MetaboliteCount
            Dim nIn As Integer = InputSize

            For k As Integer = 1 To n
                Call Liquid.ForwardBatch(batchState, batchU, dt, 1)

                For b As Integer = 0 To batchSize - 1
                    Dim hRow As New Tensor(m)
                    Dim uRow As New Tensor(nIn)

                    For i As Integer = 0 To m - 1
                        hRow(i) = batchState(b, i)
                    Next
                    For i As Integer = 0 To nIn - 1
                        uRow(i) = batchU(b, i)
                    Next

                    Dim outRow As Tensor = ComputeConcentrationFrom(hRow)
                    Dim fluxStep As HybridFluxStep = EvaluateHybridFlux(
                        hRow, uRow, outRow, BoundaryOfInput(uRow), needBackward:=False)
                    Dim drift As Tensor = ComputeStateDrift(fluxStep.Flux)

                    For i As Integer = 0 To m - 1
                        batchState(b, i) = SafeDouble(batchState(b, i)) + dt * SafeDouble(drift(i))
                    Next
                Next
            Next

            Return n
        End If

        Return Liquid.ForwardBatch(batchState, batchU, span, n)
    End Function

        ''' <summary>
        ''' 批量浓度读出：<c>ĉ = h · OutputWeight + OutputBias</c>，就地写入 <paramref name="output"/>。
        ''' </summary>
        Public Sub ComputeOutputFromBatch(batchState As Tensor, output As Tensor)
            Call Liquid.ComputeOutputFromBatch(batchState, output)
        End Sub

        ''' <summary>
        ''' 批量通量读取头：<c>v = e ⊙ gsat([h ‖ u]·Wv + bv)</c>，就地写入 <paramref name="output"/>。
        ''' </summary>
        ''' <remarks>与 <see cref="ComputeFlux"/> 逐项对应（含可逆反应的 2σ−1 与预激活 ±30 夹断）。</remarks>
        Public Sub ComputeFluxBatch(batchState As Tensor, batchU As Tensor, output As Tensor)
            If KineticsMode = KineticsHybridMode.Off OrElse Kinetics Is Nothing OrElse Not Kinetics.HasActiveSpecs Then
                Call Tensor.computeKernel.FluxHeadBatch(batchState, batchU, _FluxWeight, _FluxBias,
                                                       ReversibleMask, output)
                Return
            End If

            Dim batchOutNorm As Tensor = Tensor.Zeros({batchState.Shape(0), MetaboliteCount})
            Call ComputeOutputFromBatch(batchState, batchOutNorm)
            Call ComputeFluxBatch(batchState, batchU, batchOutNorm, output)
        End Sub

        ''' <summary>批量混合通量读取（调用方已有批量浓度读出时使用）</summary>
        Public Sub ComputeFluxBatch(batchState As Tensor, batchU As Tensor,
                                    batchOutNorm As Tensor, output As Tensor)
            Call Tensor.computeKernel.FluxHeadBatch(batchState, batchU, _FluxWeight, _FluxBias,
                                                   ReversibleMask, output)

            If KineticsMode = KineticsHybridMode.Off OrElse Kinetics Is Nothing OrElse Not Kinetics.HasActiveSpecs Then
                Return
            End If

            Dim batchSize As Integer = batchState.Shape(0)
            Dim m As Integer = MetaboliteCount
            Dim nIn As Integer = InputSize
            Dim r As Integer = ReactionCount

            For b As Integer = 0 To batchSize - 1
                Dim hRow As New Tensor(m)
                Dim uRow As New Tensor(nIn)
                Dim outRow As New Tensor(m)

                For i As Integer = 0 To m - 1
                    hRow(i) = batchState(b, i)
                    outRow(i) = If(batchOutNorm IsNot Nothing AndAlso b < batchOutNorm.Shape(0) AndAlso i < batchOutNorm.Shape(1),
                                   batchOutNorm(b, i), 0.0)
                Next
                For i As Integer = 0 To nIn - 1
                    uRow(i) = batchU(b, i)
                Next

                Dim hybridStep As HybridFluxStep = EvaluateHybridFlux(
                    hRow, uRow, outRow, BoundaryOfInput(uRow), needBackward:=False)

                For j As Integer = 0 To r - 1
                    output(b, j) = hybridStep.Flux(j)
                Next
            Next
        End Sub

        ''' <summary>
        ''' 批量系统时间常数：<c>τ^sys = 1/(1/τ_eff + f)</c>，就地写入 <paramref name="output"/>。
        ''' </summary>
        Public Sub SystemTauBatch(batchState As Tensor, batchU As Tensor, output As Tensor)
            Dim unit As LiquidCell = Liquid.LiquidLayer.Cells(0)

            Call Tensor.computeKernel.SystemTauBatch(
                batchState, batchU,
                If(unit.HasGate, unit.WeightGate, Nothing),
                If(unit.HasGate, unit.WeightGateInput, Nothing),
                If(unit.HasGate, unit.BiasGate, Nothing),
                unit.EffectiveTauVector,
                output)
        End Sub

    ''' <summary>
    ''' 单个观测区间内允许的最大子步数（防御性上限，避免极端时间尺度拖垮训练）
    ''' </summary>
    Public Property MaxSubStepsPerInterval As Integer = 512

    Private Function RowOf(mat As Tensor, row As Integer) As Tensor
        Dim width = mat.Shape(1)
        Dim v = New Tensor(width)

        For j = 0 To width - 1
            v(j) = mat(row, j)
        Next

        Return v
    End Function

#End Region

#Region "参数与梯度管理"

    ''' <summary>通量读取头的 (参数名, 参数, 梯度) 配对（LNN 侧参数由 LNNTrainer 管理）</summary>
    Public Function GetFluxHeadPairs() As List(Of ParameterPair)
        Dim pairs As New List(Of ParameterPair) From {
            New ParameterPair("flux_weight", _FluxWeight, _FluxWeightGradient),
            New ParameterPair("flux_bias", _FluxBias, _FluxBiasGradient)
        }

        If _kineticsMixLogit IsNot Nothing AndAlso _kineticsMixGradient IsNot Nothing Then
            Call pairs.Add(New ParameterPair("kinetics_mix_logit", _kineticsMixLogit, _kineticsMixGradient))
        End If

        Return pairs
    End Function

    ''' <summary>清零通量读取头的梯度</summary>
    Public Sub ZeroFluxGradients()
        For Each pair In GetFluxHeadPairs()
            Dim g = pair.Gradient

            For i = 0 To g.Length - 1
                g(i) = 0.0
            Next
        Next
    End Sub

    ''' <summary>模型全部可训练参数的数量</summary>
    Public Function GetParameterCount() As Integer
        Dim count = Liquid.GetParameterCount()

        For Each pair In GetFluxHeadPairs()
            count += pair.Value.Length
        Next

        Return count
    End Function

#End Region

    Public Overrides Function ToString() As String
        Return $"MetabolicLiquidNetwork[{Mode}] {Graph}, 参数量={GetParameterCount()}"
    End Function

End Class
