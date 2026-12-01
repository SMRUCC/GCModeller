Imports System
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Placement
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Randomizer
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.BioSystem
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

Namespace Perturbation

    ''' <summary>
    ''' 基于 CellularAI 的虚拟扰动实验：把 KO / KD / OE 映射成合成作业的方向与强度。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>扰动的两个来源</b>：
    ''' </para>
    ''' <list type="number">
    ''' <item><description><b>自身靶</b>：直接给定目标基因的 log2 变化方向与强度（OE 取正、KO 取强负、KD 取弱负）；</description></item>
    ''' <item><description><b>下游响应</b>：从模型的应答分层视图（<see cref="VirtualCellModel.ResponseView"/>）
    ''' 取该基因的"高表达签名"面板，作为其他基因的效应方向（联合过表达时把多个签名叠加）。</description></item>
    ''' </list>
    ''' <para>
    ''' 合成完全走 CellularAI 的 <see cref="SynthesisEngine"/> + <see cref="CellSynthesizer"/>，
    ''' 因此计数守恒、<c>2²⁴</c> 上限、同 seed 可复现这些约束与算法层一致。
    ''' </para>
    ''' </remarks>
    Public Class CellularAIPerturbation : Implements InsilicoPerturbationExperiment

        Private ReadOnly m_model As VirtualCellModel
        Private ReadOnly m_seed As Integer
        Private m_mode As ContextAlignmentMode = ContextAlignmentMode.None
        Private m_context As Dictionary(Of String, Double)

        ''' <summary>最近一次扰动的诊断信息。</summary>
        Public Property Diagnostics As Dictionary(Of String, Double)

        ''' <summary>
        ''' 默认合成细胞数：接口方法的 <c>nSamples</c> 传 0 时使用。
        ''' </summary>
        ''' <remarks>
        ''' <c>InsilicoPerturbationExperiment</c> 的 <c>nSamples</c> 是可选的，
        ''' 由 <c>intervention</c> 包调用时不会传值；把规模放在对象上，
        ''' 既保持了接口签名不变，又让 R# 侧可以在 <c>as_perturbation</c> 里一次性配置。
        ''' </remarks>
        Public Property DefaultCells As Integer = 1200

        ''' <summary>
        ''' 合成内核的并行度：<c>0</c> = 用满所有核心，<c>1</c> = 串行。
        ''' </summary>
        ''' <remarks>
        ''' 由 R# 侧 <c>as_perturbation(threads = ...)</c> 设置。当外层已经按基因并行调用
        ''' <c>overexpress</c>（多个扰动同时跑）时，应设成 1，避免嵌套并行。
        ''' </remarks>
        Public Property MaxDegreeOfParallelism As Integer = 0

        ''' <summary>
        ''' 默认剂量：三参数入口（接口方法、<c>Run</c> / <c>RunBlock</c> 的三参版本）使用它。
        ''' </summary>
        ''' <remarks>
        ''' 与 <see cref="DefaultCells"/> 同一惯例——接口签名不能改，规模 / 强度这类"实验条件"
        ''' 放在对象上，由 R# 侧的 <c>as_perturbation(dose = ...)</c> 一次性配置。
        ''' <c>1.0</c> 表示与引入剂量前的固定强度逐位一致。
        ''' </remarks>
        Public Property DefaultDose As Double = 1.0

        ''' <summary>轨迹松弛的默认阻尼系数 ω（必须落在 <c>(0, 1]</c>）。</summary>
        ''' <remarks>
        ''' 0.5 是显式松弛的经典取值：偏差衰减率 <c>(1−ω) + ω·α‖W‖ ≈ 0.62/步</c>，
        ''' 20 余步就能落进容差；再大（&gt;0.7）会让曲线出现阻尼不足的折角。
        ''' </remarks>
        Public Property DefaultOmega As Double = 0.5

        ''' <summary>轨迹松弛的默认迭代步数。</summary>
        ''' <remarks>
        ''' 40 步 ≈ 收敛率 0.62 的 10 个数量级余量；中途满足容差就提前停，
        ''' 多给的步数只占内存不占时间（每帧不再合成，只做一次 <c>G×P</c> 的矩阵乘）。
        ''' </remarks>
        Public Property DefaultSteps As Integer = 40

        ''' <summary>轨迹松弛的默认收敛容差（<c>max|x(t)−x(t−1)|</c>）；<c>≤ 0</c> 表示不提前停。</summary>
        Public Property DefaultTolerance As Double = 0.001

        ''' <summary>耦合算子保留的签名面板数上限（见 <see cref="ResponseCoupling.DefaultMaxPanels"/>）。</summary>
        Public Property MaxCouplingPanels As Integer = ResponseCoupling.DefaultMaxPanels

        ''' <summary>
        ''' 松弛层允许的耦合位移上界（log2 单位，<see cref="RelaxationLayer.Gain"/>）。
        ''' </summary>
        ''' <remarks>
        ''' 签名面板很"集中"时，未限幅的 <c>W·z*</c> 会让偏置变成巨大的负偏移，
        ''' 轨迹出现"先掉到底再爬回来"的假象（不动点仍然正确）。
        ''' 默认 2.0 个 log2 单位：既保留网络带来的弯曲，又保证响应形状单调可读。
        ''' 传 <c>≤ 0</c> 可关掉限幅（等价于 α = 1）。
        ''' </remarks>
        Public Property MaxCouplingShift As Double = RelaxationLayer.DefaultMaxShift

        ''' <summary>诊断信息的写入闸门（多个扰动可能并发执行）。</summary>
        Private ReadOnly m_diagnosticsGate As New Object

        Private m_lastBackend As String = "cpu"
        Private m_perturbContext As PerturbContext
        Private m_contextEngine As SynthesisEngine
        Private m_coupling As ResponseCoupling
        Private ReadOnly m_couplingGate As New Object

        ''' <summary>最近一次扰动实际使用的求解后端名（<c>cpu</c> / <c>cuda</c>）。</summary>
        Public ReadOnly Property LastBackend As String
            Get
                Return m_lastBackend
            End Get
        End Property

        Public Sub New(model As VirtualCellModel, Optional seed As Integer = 0)
            If model Is Nothing Then
                Throw New ArgumentNullException(NameOf(model))
            End If

            m_model = model
            m_seed = seed
            Me.Diagnostics = New Dictionary(Of String, Double)(StringComparer.Ordinal)
        End Sub

        ''' <summary>模型。</summary>
        Public ReadOnly Property Model As VirtualCellModel
            Get
                Return m_model
            End Get
        End Property

        ''' <summary>当前上下文对齐模式。</summary>
        Public ReadOnly Property AlignmentMode As ContextAlignmentMode
            Get
                Return m_mode
            End Get
        End Property

        ''' <summary>是否已注入上下文。</summary>
        Public ReadOnly Property HasContext As Boolean
            Get
                Return m_context IsNot Nothing AndAlso m_context.Count > 0
            End Get
        End Property

        Public Function SetContextAlignmentMode(mode As ContextAlignmentMode) As InsilicoPerturbationExperiment Implements InsilicoPerturbationExperiment.SetContextAlignmentMode
            m_mode = mode

            Return Me
        End Function

        ''' <summary>
        ''' 注入上下文：以"基因名 → 表达量"覆盖野生型基线（未覆盖的基因沿用模型对照均值）。
        ''' </summary>
        Public Function SetContext(context As Dictionary(Of String, Double)) As InsilicoPerturbationExperiment Implements InsilicoPerturbationExperiment.SetContext
            If context Is Nothing OrElse context.Count = 0 Then
                Throw New ArgumentException("the context is empty", NameOf(context))
            End If

            Dim map As Dictionary(Of String, Integer) = m_model.GeneIndex()
            Dim matched As Integer = 0

            For Each gene As String In context.Keys
                If map.ContainsKey(gene) Then
                    matched += 1
                End If
            Next

            If matched = 0 Then
                Throw New InvalidOperationException(
                    "none of the context genes matches the model gene axis; check the identifier space")
            End If

            m_context = context

            Return Me
        End Function

        ''' <summary>撤销上下文。</summary>
        Public Sub ClearContext()
            m_context = Nothing
            m_perturbContext = Nothing
            m_contextEngine = Nothing
        End Sub

        ''' <summary>
        ''' 注入<b>单细胞上下文</b>：用一组真实细胞（细胞 × 基因）作为扰动的对照分布，
        ''' 取代模型自带的对照细胞。
        ''' </summary>
        ''' <param name="context">上下文对象；<c>Nothing</c> 等价于 <see cref="ClearContext"/></param>
        ''' <remarks>
        ''' <para>
        ''' 基因轴会被对齐到模型轴（<see cref="PerturbContext.AlignTo"/>），
        ''' 之后用对齐后的矩阵构建<b>上下文专属</b>的 <see cref="SynthesisEngine"/>：
        ''' 逐基因比例、平均 CPM、可调用标记、文库大小中位数都会换成这组细胞的统计量。
        ''' </para>
        ''' <para>
        ''' 模型里学到的扰动响应（signature 面板）不变——这正是"同一扰动、不同细胞背景"
        ''' 的语义。引擎惰性构建并缓存，同一上下文连续做多个扰动时只算一次。
        ''' </para>
        ''' </remarks>
        Public Function SetContext(context As PerturbContext) As CellularAIPerturbation
            m_perturbContext = context
            m_contextEngine = Nothing

            If context IsNot Nothing Then
                ' 早失败：基因轴完全对不上时在这里就报错，而不是等合成到一半
                Dim aligned As CsrMatrix = context.AlignTo(m_model.Genes)

                If aligned.ColumnDimension <> m_model.GeneCount Then
                    Throw New InvalidOperationException(
                        $"the context '{context.Name}' can not be aligned onto the model gene axis: {aligned.ColumnDimension} vs {m_model.GeneCount}")
                End If
            End If

            Return Me
        End Function

        ''' <summary>当前注入的单细胞上下文（未注入时为 <c>Nothing</c>）。</summary>
        Public ReadOnly Property Context As PerturbContext
            Get
                Return m_perturbContext
            End Get
        End Property

        ''' <summary>
        ''' 本次扰动实际使用的合成引擎：注入了上下文就用上下文建的引擎，否则用模型缓存的引擎。
        ''' </summary>
        Private ReadOnly Property Engine As SynthesisEngine
            Get
                If m_perturbContext Is Nothing Then
                    Return m_model.Engine
                End If

                If m_contextEngine Is Nothing Then
                    m_contextEngine = SynthesisEngine.Create(
                        m_perturbContext.AlignTo(m_model.Genes), m_model.Options)
                End If

                Return m_contextEngine
            End Get
        End Property

        ''' <summary>
        ''' 由模型签名面板构造的耦合算子 <c>W</c>（惰性构建并缓存）。
        ''' </summary>
        ''' <remarks>
        ''' 面板来自模型（与上下文无关），因此 <see cref="ClearContext"/> 不会清掉它：
        ''' 同一模型换细胞背景做轨迹时，<c>W</c> 只算一次。
        ''' </remarks>
        Public ReadOnly Property Coupling As ResponseCoupling
            Get
                If m_coupling Is Nothing Then
                    SyncLock m_couplingGate
                        If m_coupling Is Nothing Then
                            m_coupling = ResponseCoupling.Create(m_model, MaxCouplingPanels)
                        End If
                    End SyncLock
                End If

                Return m_coupling
            End Get
        End Property

        ''' <summary>虚拟敲除：目标基因置零（近似 −12 log2）。</summary>
        Public Function KnockoutGene(geneName As String, Optional nSamples As Integer = 0) As InterventionResult Implements InsilicoPerturbationExperiment.KnockoutGene
            Return Run({geneName}, InterventionMode.Knockout, nSamples)
        End Function

        ''' <summary>虚拟敲低：目标基因下调（−1 log2）。</summary>
        Public Function KnockDownGene(geneName As String, Optional nSamples As Integer = 0) As InterventionResult Implements InsilicoPerturbationExperiment.KnockDownGene
            Return Run({geneName}, InterventionMode.Knockdown, nSamples)
        End Function

        ''' <summary>虚拟过表达：目标基因上调（+2 log2）。</summary>
        Public Function OverexpressGene(geneName As String, Optional nSamples As Integer = 0) As InterventionResult Implements InsilicoPerturbationExperiment.OverexpressGene
            Return Run({geneName}, InterventionMode.Overexpression, nSamples)
        End Function

        ''' <summary>
        ''' 联合过表达（接口只定义了单基因，联合场景走这个入口）。
        ''' </summary>
        Public Function OverexpressGenes(geneNames As String(), Optional nSamples As Integer = 0) As InterventionResult
            Return Run(geneNames, InterventionMode.Overexpression, nSamples)
        End Function

#Region "run"

        ''' <summary>一次虚拟扰动（只返回差异表达汇总）。</summary>
        Public Function Run(targets As String(), mode As InterventionMode, nSamples As Integer) As InterventionResult
            Return RunBlock(targets, mode, nSamples).Result
        End Function

        ''' <summary>一次虚拟扰动（指定剂量，只返回差异表达汇总）。</summary>
        ''' <param name="dose">剂量，语义见 <see cref="RunBlock(String(), InterventionMode, Integer, Double)"/></param>
        Public Function Run(targets As String(), mode As InterventionMode, nSamples As Integer,
                            dose As Double) As InterventionResult
            Return RunBlock(targets, mode, nSamples, dose).Result
        End Function

        ''' <summary>
        ''' 一次虚拟扰动的完整执行：同时返回单细胞计数矩阵与差异表达汇总。
        ''' </summary>
        ''' <remarks>
        ''' 与 <see cref="Run"/> 的差别只在于<b>不丢弃</b>合成出来的 <c>CsrMatrix</c>。
        ''' 需要做单细胞层面的下游分析（聚类 / UMAP / 细胞类型打分）时用这个入口。
        ''' </remarks>
        Public Function RunBlock(targets As String(), mode As InterventionMode, nSamples As Integer) As PerturbationBlock
            Return RunBlock(targets, mode, nSamples, DefaultDose)
        End Function

        ''' <summary>
        ''' 一次虚拟扰动的完整执行（<b>带剂量</b>）：同时返回单细胞计数矩阵与差异表达汇总。
        ''' </summary>
        ''' <param name="targets">目标基因（多基因联合时逐个列出，重复项被忽略）</param>
        ''' <param name="mode">干预模式</param>
        ''' <param name="nSamples">合成细胞数；<c>0</c> 表示用 <see cref="DefaultCells"/></param>
        ''' <param name="dose">
        ''' 剂量（乘性缩放系数）：靶基因幅度与下游响应<b>同时</b>乘这个系数。
        ''' <c>1.0</c> 与引入剂量前的固定强度逐位等价；<c>0.0</c> 表示不发生扰动；
        ''' 大于 <c>1.0</c> 表示超生理强度；必须有限且非负。
        ''' </param>
        ''' <remarks>
        ''' <para>
        ''' 第 4 个参数<b>不带</b> <c>Optional</c>：否则 <c>RunBlock(genes, mode, 100)</c> 这种三参调用
        ''' 会同时匹配两个重载、在 VB 的重载解析里产生歧义。三参版本由上面的重载提供。
        ''' </para>
        ''' <para>
        ''' 剂量只缩放"目标"（log2 z），后续的总量分配、取整与计数合成都由同一套引擎完成，
        ''' 因此 <c>dose = 1</c> 时结果与旧实现逐位一致、且仍满足 <c>2²⁴</c> 上限与计数守恒。
        ''' </para>
        ''' </remarks>
        Public Function RunBlock(targets As String(), mode As InterventionMode, nSamples As Integer,
                                 dose As Double) As PerturbationBlock
            Call ValidateDose(dose)

            Dim resolved As (Indices As List(Of Integer), Names As List(Of String)) = ResolveTargets(targets)

            If resolved.Indices.Count = 0 Then
                Return UndefinedBlock(targets, mode, dose)
            End If

            Dim cells As Integer = ResolveCells(nSamples)
            Dim engine As SynthesisEngine = Me.Engine
            Dim wildtype As Double() = ControlMeanCpm(engine)
            Dim zStar As Double() = TargetZ(resolved.Indices, resolved.Names, mode, dose, wildtype)

            Return SynthesizeCore(zStar, resolved.Indices, resolved.Names, mode, cells, dose, engine)
        End Function

        ''' <summary>
        ''' 一次虚拟扰动的<b>伪时间轨迹</b>：显式松弛 <c>x(t+1) = x(t) + ω·(f(W·x(t)+b) − x(t))</c>
        ''' 迭代出逐步的基因均值曲线，末端以 CellularAI 的合成终态为 <c>t→∞</c> 约束。
        ''' </summary>
        ''' <param name="targets">目标基因</param>
        ''' <param name="mode">干预模式</param>
        ''' <param name="nSamples">合成细胞数；<c>0</c> 表示用 <see cref="DefaultCells"/></param>
        ''' <param name="dose">剂量（语义同 <see cref="RunBlock(String(), InterventionMode, Integer, Double)"/>）</param>
        ''' <param name="steps">迭代步数；<c>0</c> 表示用 <see cref="DefaultSteps"/></param>
        ''' <param name="omega">阻尼系数 ω；<c>0</c> 表示用 <see cref="DefaultOmega"/>，必须落在 <c>(0, 1]</c></param>
        ''' <param name="tolerance">收敛容差；<c>0</c> 表示用 <see cref="DefaultTolerance"/></param>
        ''' <param name="topGenes">
        ''' 带样本向量的焦点基因数（目标基因之外的 Top <c>|fold change|</c>）；
        ''' <c>0</c> 表示全基因（仅建议小基因轴时使用，内存为 <c>(steps+1) × G × 细胞数 × 8B</c>）
        ''' </param>
        ''' <returns>含逐步均值、残差、收敛信息、焦点基因样本向量与末态单细胞矩阵的轨迹对象</returns>
        ''' <remarks>
        ''' <para>
        ''' <b>只合成一次</b>：迭代发生在基因均值层，末态才走 <see cref="CellSynthesizer.Synthesize"/>。
        ''' 因此耗时 ≈ 一次普通扰动 + <c>steps × G × P</c> 次浮点运算，而不是 <c>steps</c> 倍的合成。
        ''' </para>
        ''' <para>
        ''' <b>末态一致性</b>：<see cref="RelaxationLayer.Bias"/> 反解出偏置 <c>b</c>，
        ''' 使 <c>z*</c> 严格是迭代的不动点，所以
        ''' <c>DynamicTrajectory(steps, ·)</c> 与真正合成出来的细胞逐元素对齐（只差浮点尾数）。
        ''' </para>
        ''' </remarks>
        Public Function RunTrajectory(targets As String(), mode As InterventionMode, nSamples As Integer,
                                      Optional dose As Double = 1.0,
                                      Optional steps As Integer = 0,
                                      Optional omega As Double = 0.0,
                                      Optional tolerance As Double = 0.0,
                                      Optional topGenes As Integer = 100) As PerturbationTrajectory
            dose = ResolveDose(dose)

            Dim budget As Integer = If(steps > 0, steps, std.Max(DefaultSteps, 1))
            Dim damping As Double = If(omega > 0.0, omega, DefaultOmega)
            Dim eps As Double = If(tolerance > 0.0, tolerance, DefaultTolerance)
            Dim resolved As (Indices As List(Of Integer), Names As List(Of String)) = ResolveTargets(targets)
            Dim cells As Integer = ResolveCells(nSamples)

            If resolved.Indices.Count = 0 Then
                Return EmptyTrajectory(targets, mode, dose, damping, budget)
            End If

            Dim engine As SynthesisEngine = Me.Engine
            Dim wildtype As Double() = ControlMeanCpm(engine)
            Dim zStar As Double() = TargetZ(resolved.Indices, resolved.Names, mode, dose, wildtype)
            Dim relax As RelaxationResult = RelaxationLayer.Solve(
                Me.Coupling, zStar, Nothing, damping, budget, eps, MaxCouplingShift)
            Dim terminal As PerturbationBlock = SynthesizeCore(zStar, resolved.Indices, resolved.Names, mode, cells, dose, engine)
            Dim focus As Integer() = FocusOf(terminal.Result, resolved.Indices, topGenes)
            Dim samples As Double(,)() = BuildTrajectory(terminal, relax, zStar, focus, std.Max(engine.Depth, 1.0))
            Dim budgetActual As Integer = relax.Steps
            Dim times(budgetActual) As Double
            Dim meanZ(budgetActual, nModels - 1) As Double

            For t As Integer = 0 To budgetActual
                times(t) = If(budgetActual = 0, 0.0, t / CDbl(budgetActual))

                Dim state As Double() = relax.States(t)

                For g As Integer = 0 To nModels - 1
                    meanZ(t, g) = state(g)
                Next
            Next

            terminal.Result.DynamicTrajectory = samples

            SyncLock m_diagnosticsGate
                Me.Diagnostics("trajectory_steps") = budgetActual
                Me.Diagnostics("trajectory_converged_at") = relax.ConvergedAt
                Me.Diagnostics("trajectory_focus") = focus.Length
                Me.Diagnostics("trajectory_omega") = relax.Omega
                Me.Diagnostics("trajectory_coupling_gain") = relax.CouplingGain
            End SyncLock

            Return New PerturbationTrajectory With {
                .Context = ContextName,
                .Perturbation = String.Join("+", resolved.Names.ToArray),
                .Targets = resolved.Names.ToArray,
                .Mode = mode.ToString().ToLowerInvariant(),
                .Dose = dose,
                .Omega = relax.Omega,
                .MaxShift = relax.MaxShift,
                .CouplingGain = relax.CouplingGain,
                .Genes = DirectCast(m_model.Genes.Clone(), String()),
                .Times = times,
                .MeanZ = meanZ,
                .Residual = relax.Residual,
                .Converged = relax.Converged,
                .ConvergedAt = relax.ConvergedAt,
                .FocusGenes = focus,
                .Trajectory = samples,
                .Wildtype = wildtype,
                .Terminal = terminal,
                .Result = terminal.Result
            }
        End Function

        ''' <summary>靶基因不在基因轴上时的空轨迹（全零均值、无样本向量、结果 <c>Undefined</c>）。</summary>
        Private Function EmptyTrajectory(targets As String(), mode As InterventionMode, dose As Double,
                                         omega As Double, budget As Integer) As PerturbationTrajectory
            Dim times(budget) As Double
            Dim meanZ(budget, std.Max(nModels - 1, 0)) As Double

            For t As Integer = 0 To budget
                times(t) = If(budget = 0, 0.0, t / CDbl(budget))
            Next

            Dim terminal As PerturbationBlock = UndefinedBlock(targets, mode, dose)
            Dim zeros(nModels - 1) As Double

            Return New PerturbationTrajectory With {
                .Context = ContextName,
                .Perturbation = String.Join("+", If(targets, New String() {})),
                .Targets = If(targets, New String() {}),
                .Mode = mode.ToString().ToLowerInvariant(),
                .Dose = dose,
                .Omega = omega,
                .MaxShift = RelaxationLayer.DefaultMaxShift,
                .Genes = DirectCast(m_model.Genes.Clone(), String()),
                .Times = times,
                .MeanZ = meanZ,
                .Residual = New Double(budget) {},
                .Converged = True,
                .ConvergedAt = 0,
                .FocusGenes = New Integer() {},
                .Trajectory = Nothing,
                .Wildtype = zeros,
                .Terminal = terminal,
                .Result = terminal.Result
            }
        End Function

        ''' <summary>
        ''' 焦点基因：先放目标基因（保序），再按末态 <c>|fold change|</c> 降序补齐到 <paramref name="topGenes"/>。
        ''' </summary>
        Private Function FocusOf(result As InterventionResult, indices As List(Of Integer),
                                 topGenes As Integer) As Integer()
            Dim limit As Integer = If(topGenes <= 0, nModels, topGenes)
            Dim selected As New List(Of Integer)
            Dim seen As New HashSet(Of Integer)

            For Each at As Integer In indices
                If seen.Add(at) Then
                    Call selected.Add(at)
                End If
            Next

            Dim fold As Double() = If(result?.FoldChanges, New Double() {})
            Dim ranked As New List(Of (Index As Integer, Weight As Double))

            For g As Integer = 0 To std.Min(nModels, fold.Length) - 1
                If Not seen.Contains(g) Then
                    Call ranked.Add((g, std.Abs(fold(g))))
                End If
            Next

            Call ranked.Sort(Function(a, b) b.Weight.CompareTo(a.Weight))

            For Each item As (Index As Integer, Weight As Double) In ranked
                If selected.Count >= limit Then
                    Exit For
                End If

                Call selected.Add(item.Index)
            Next

            Return selected.ToArray
        End Function

        ''' <summary>
        ''' 用末态单细胞矩阵 + 每步的 log2 平移量，生成逐步的样本向量。
        ''' </summary>
        ''' <param name="terminal">末态扰动块（含已合成的单细胞矩阵）</param>
        ''' <param name="relax">松弛结果（逐步状态）</param>
        ''' <param name="zStar">合成终态目标（对数平移的基准）</param>
        ''' <param name="focus">焦点基因下标</param>
        ''' <param name="depth">设计深度（与 <c>BlockMeanCpm</c> 同一口径）</param>
        ''' <remarks>
        ''' <para>
        ''' 末态矩阵只扫描一次（<c>O(nnz)</c>）取出焦点基因的逐细胞 CPM；
        ''' 之后每步只做"逐细胞 × 一个标量"，不再触碰 CSR 结构。
        ''' </para>
        ''' <para>
        ''' <b>平移基准取合成终态 <c>z*</c></b>：合成出来的细胞就是"目标 <c>z*</c> 下的细胞"，
        ''' 因此 <c>2^(x(t,g) − z*(g))</c> 让 <c>t = 0</c> 严格回到对照水平、
        ''' <c>t = steps</c> 与合成细胞一致（前提是松弛在预算内收敛，
        ''' 见 <see cref="PerturbationTrajectory.Converged"/>）。
        ''' 这样样本均值也与 <see cref="PerturbationTrajectory.MeanCpm"/> 的
        ''' <c>对照均值 × 2^x(t)</c> 口径自洽。
        ''' </para>
        ''' <para>
        ''' 指数被夹到 ±20，避免极端剂量下溢出成 <c>Infinity</c>。
        ''' </para>
        ''' </remarks>
        Private Function BuildTrajectory(terminal As PerturbationBlock, relax As RelaxationResult,
                                         zStar As Double(), focus As Integer(), depth As Double) As Double(,)()
            Dim steps As Integer = relax.Steps
            Dim traj As Double(,)() = New Double(steps, nModels - 1)() {}

            If focus.Length = 0 OrElse terminal.Counts Is Nothing Then
                Return traj
            End If

            Dim anchor As Double() = zStar
            Dim cells As Integer = terminal.CellCount
            Dim block As CsrMatrix = terminal.Counts
            Dim cpm As Double()() = New Double(focus.Length - 1)() {}
            Dim slot As New Dictionary(Of Integer, Integer)(focus.Length)

            For f As Integer = 0 To focus.Length - 1
                cpm(f) = New Double(cells - 1) {}
                slot(focus(f)) = f
            Next

            ' 与 BlockMeanCpm 同一口径：用<b>设计深度</b>而不是每个细胞自己的行和。
            ' 合成细胞的实际行和会有 ±几个计数的抖动，若按行和归一，
            ' 轨迹末帧的均值就会与 Result.MutantMeans 差出千分之几，破坏"末帧 = 合成细胞"的断言。
            Dim normalizer As Double = 1000000.0 / std.Max(depth, 1.0)

            For c As Integer = 0 To cells - 1
                For k As Integer = block.Indptr(c) To block.Indptr(c + 1) - 1
                    Dim at As Integer = -1

                    If slot.TryGetValue(block.Indices(k), at) Then
                        cpm(at)(c) = block.Values(k) * normalizer
                    End If
                Next
            Next

            For t As Integer = 0 To steps
                Dim state As Double() = relax.States(t)

                For f As Integer = 0 To focus.Length - 1
                    Dim at As Integer = focus(f)
                    Dim shift As Double = state(at) - anchor(at)
                    Dim scale As Double = std.Pow(2.0, std.Max(std.Min(shift, 20.0), -20.0))
                    Dim samples(cells - 1) As Double

                    For c As Integer = 0 To cells - 1
                        samples(c) = cpm(f)(c) * scale
                    Next

                    traj(t, at) = samples
                Next
            Next

            Return traj
        End Function

        ''' <summary>
        ''' 把一次扰动拆成三段可复用内核：目标 z（<see cref="TargetZ"/>）、总量分配
        ''' （<see cref="PlanTotals"/>）与计数合成（本方法）。
        ''' </summary>
        ''' <remarks>
        ''' 单次扰动与伪时间轨迹<b>必须走同一个内核</b>：轨迹的最后一步就是这个方法的输出，
        ''' 否则"松弛到 t→∞"与"真正合成的细胞"会给出两套不同的数字。
        ''' </remarks>
        Private Function SynthesizeCore(zStar As Double(), indices As List(Of Integer), names As List(Of String),
                                        mode As InterventionMode, cells As Integer, dose As Double,
                                        engine As SynthesisEngine) As PerturbationBlock
            Dim genes As String() = m_model.Genes
            Dim wildtype As Double() = ControlMeanCpm(engine)
            Dim wildtypeSd As Double() = ControlSd(engine)
            Dim librarySize As Double = 0.0
            Dim grand As Double = 0.0

            ' ---- 3) 总量与文库 ----
            Dim totals As Double() = PlanTotals(engine, zStar, cells, librarySize, grand)


            Dim libraries(cells - 1) As Double

            For c As Integer = 0 To cells - 1
                libraries(c) = librarySize
            Next

            Dim job As New SynthesisJob With {
                .Name = String.Join("+", names.ToArray),
                .Totals = totals,
                .Libraries = libraries,
                .Targets = ScaleToCpm(totals, grand),
                .PlanIndex = indices.ToArray,
                .PlanSign = indices.Select(Function(i) If(mode = InterventionMode.Overexpression, 1.0, -1.0)).ToArray,
                .PlanPriority = indices.Select(Function(i) 1.0).ToArray,
                .NudgeSign = New SByte(nModels - 1) {},
                .NudgeStrength = New Double(nModels - 1) {},
                .Seed = PerturbationSeed.Combine(m_seed, job_name(names.ToArray, mode, dose))
            }

            Dim clock As System.Diagnostics.Stopwatch = System.Diagnostics.Stopwatch.StartNew()
            Dim block As CsrMatrix = CellSynthesizer.Synthesize(engine, job, m_model.Options, MaxDegreeOfParallelism)

            clock.Stop()

            Dim mutant As Double() = BlockMeanCpm(block, librarySize)
            Dim result As InterventionResult = Summarize(names.ToArray, mode, indices, wildtype, wildtypeSd, mutant)
            Dim clipped As Integer = 0

            For g As Integer = 0 To nModels - 1
                If std.Abs(zStar(g)) >= MaxZ - 1.0E-9 Then
                    clipped += 1
                End If
            Next

            SyncLock m_diagnosticsGate
                Me.Diagnostics("cells") = block.RowDimension
                Me.Diagnostics("nnz") = block.NonZeros
                Me.Diagnostics("depth") = librarySize
                Me.Diagnostics("synthesis_ms") = clock.ElapsedMilliseconds
                Me.Diagnostics("context_cells") = engine.CellCount
                Me.Diagnostics("dose") = dose
                Me.Diagnostics("z_clipped") = clipped
                Me.Diagnostics("coupling_panels") = Coupling.PanelCount

                m_lastBackend = If(SynthesisBackend.Current Is Nothing, "cpu", SynthesisBackend.Current.Name)
            End SyncLock

            Return New PerturbationBlock With {
                .Context = ContextName,
                .Perturbation = String.Join("+", names.ToArray),
                .Mode = mode.ToString().ToLowerInvariant(),
                .Dose = dose,
                .Genes = DirectCast(genes.Clone(), String()),
                .Barcodes = MakeBarcodes(cells, names.ToArray),
                .Counts = block,
                .Result = result,
                .ElapsedMilliseconds = clock.ElapsedMilliseconds
            }
        End Function

        ''' <summary>上下文名（未注入时为 <c>model</c>）。</summary>
        Public ReadOnly Property ContextName As String
            Get
                Return If(m_perturbContext Is Nothing OrElse String.IsNullOrEmpty(m_perturbContext.Name),
                          "model", m_perturbContext.Name)
            End Get
        End Property

        ''' <summary>
        ''' 合成细胞的 barcode：<c>{上下文}_{扰动}_c0001</c>。
        ''' </summary>
        ''' <remarks>
        ''' 命名带上上下文与扰动，是为了让 12 套结果落到同一个分析脚本里时不会互相覆盖，
        ''' 也便于按 barcode 反查来源。序号固定 4 位，保证字典序 = 数值序。
        ''' </remarks>
        Private Function MakeBarcodes(cells As Integer, names As String()) As String()
            Dim tag As String = $"{ContextName}_{String.Join("-", names)}"
            Dim barcodes(cells - 1) As String

            For i As Integer = 0 To cells - 1
                barcodes(i) = $"{tag}_c{i + 1:D4}"
            Next

            Return barcodes
        End Function


        Private ReadOnly Property nModels As Integer
            Get
                Return m_model.GeneCount
            End Get
        End Property

        ''' <summary>
        ''' 作业名（同时作为随机种子的盐）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 剂量必须进盐：否则同靶基因、不同剂量的两次运行会复用同一条随机流，
        ''' 剂量效应会被"同一批随机数"掩盖，剂量-响应曲线出现台阶。
        ''' </para>
        ''' <para>
        ''' <c>dose = 1</c> 时保持旧格式（<c>{genes}_{mode}</c>）：这样历史脚本 / 历史结果
        ''' 在同 seed 下仍可逐位复现，不必重建模型。
        ''' </para>
        ''' </remarks>
        Private Function job_name(names As String(), mode As InterventionMode, dose As Double) As String
            Dim tag As String = $"{String.Join("+", names)}_{mode}"

            If dose = 1.0 Then
                Return tag
            End If

            Return $"{tag}_dose{dose.ToString("0.#####", Globalization.CultureInfo.InvariantCulture)}"
        End Function

        ''' <summary>z 的绝对夹取上界（与 <c>DesignFraction</c> 的 ±12.5 指数上限同量级，避免 <c>2^z</c> 溢出）。</summary>
        Private Const MaxZ As Double = 12.0

        ''' <summary>
        ''' 逐基因的目标 z（log2 尺度）：下游响应面板 + 靶基因自身幅度，整体乘剂量。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' <b>剂量作用在两个地方</b>：靶基因的硬编码幅度（KO=−8 / KD=−4 / 其它=+8）与
        ''' 下游响应（<c>response × 4</c>）。只缩放一边会让"靶基因动得更多、下游却不动"，
        ''' 剂量-响应曲线的形状失真。
        ''' </para>
        ''' <para>
        ''' <b>先裁剪后乘</b>：<c>clamp(response×4, ±8) × dose</c>。
        ''' <c>dose = 1</c> 时这一条恒等于旧实现的 <c>clamp(response×4, ±8)</c>（逐位）；
        ''' <c>dose &gt; 1</c> 才能继续增强（先乘后裁会把强度提前削平）。
        ''' 乘完再统一夹到 <see cref="MaxZ"/>：<c>dose = 1</c> 时 |z| ≤ 8，这条夹取不会触发。
        ''' </para>
        ''' </remarks>
        Private Function TargetZ(indices As List(Of Integer), names As List(Of String),
                                 mode As InterventionMode, dose As Double,
                                 wildtype As Double()) As Double()
            Dim response As Double() = ResponsePanel(names.ToArray, wildtype)
            Dim z(nModels - 1) As Double

            For g As Integer = 0 To nModels - 1
                Dim path As Double = std.Max(std.Min(response(g) * 4.0, 8.0), -8.0) * dose

                z(g) = std.Max(std.Min(path, MaxZ), -MaxZ)
            Next

            For Each at As Integer In indices
                Dim magnitude As Double = If(mode = InterventionMode.Knockout, -8.0,
                                         If(mode = InterventionMode.Knockdown, -4.0, 8.0))
                Dim target As Double = magnitude * dose

                z(at) = std.Max(std.Min(target, MaxZ), -MaxZ)
            Next

            Return z
        End Function

        ''' <summary>
        ''' 把目标 z 换算成"逐基因目标总计数"：<c>w_g = fraction_g · 2^z_g</c>，再按总量取整并补齐余量。
        ''' </summary>
        ''' <param name="engine">合成引擎（提供对照比例与中位深度）</param>
        ''' <param name="zStar">逐基因目标 z</param>
        ''' <param name="cells">合成细胞数</param>
        ''' <param name="librarySize">输出：每个细胞的文库大小</param>
        ''' <param name="grand">输出：全库总计数（<c>cells × librarySize</c>）</param>
        Private Function PlanTotals(engine As SynthesisEngine, zStar As Double(), cells As Integer,
                                    ByRef librarySize As Double, ByRef grand As Double) As Double()
            Dim totals(nModels - 1) As Double
            Dim weights(nModels - 1) As Double
            Dim weightSum As Double = 0.0

            librarySize = std.Max(engine.Depth, 1.0)

            For g As Integer = 0 To nModels - 1
                weights(g) = std.Max(engine.Fractions(g) * std.Pow(2.0, zStar(g)), 1.0E-12)
                weightSum += weights(g)
            Next

            grand = cells * librarySize

            Dim assigned As Double = 0.0

            For g As Integer = 0 To nModels - 1
                totals(g) = std.Floor(grand * weights(g) / weightSum)

                If totals(g) < 1.0 Then
                    totals(g) = 1.0
                End If

                assigned += totals(g)
            Next

            Call Balance(totals, grand - assigned)

            Return totals
        End Function

        ''' <summary>把目标基因名解析成"模型轴下标 + 轴上的规范名"（去重、保序）。</summary>
        Private Function ResolveTargets(targets As String()) As (Indices As List(Of Integer), Names As List(Of String))
            Dim genes As String() = m_model.Genes
            Dim map As Dictionary(Of String, Integer) = m_model.Index
            Dim indices As New List(Of Integer)
            Dim names As New List(Of String)

            For Each target As String In targets
                Dim at As Integer = -1

                If map.TryGetValue(If(target, ""), at) AndAlso Not indices.Contains(at) Then
                    Call indices.Add(at)
                    Call names.Add(genes(at))
                End If
            Next

            Return (indices, names)
        End Function

        ''' <summary>靶基因一个都不在基因轴上时的占位结果（<c>Undefined = True</c>，不抛错）。</summary>
        Private Function UndefinedBlock(targets As String(), mode As InterventionMode, dose As Double) As PerturbationBlock
            Return New PerturbationBlock With {
                .Context = ContextName,
                .Perturbation = String.Join("+", If(targets, New String() {})),
                .Mode = mode.ToString().ToLowerInvariant(),
                .Dose = dose,
                .Genes = DirectCast(m_model.Genes.Clone(), String()),
                .Barcodes = New String() {},
                .Counts = Nothing,
                .Result = Undefined(targets, mode)
            }
        End Function

        ''' <summary>剂量解析：<c>NaN</c> 表示"用对象上的默认剂量"，其余走 <see cref="ValidateDose"/>。</summary>
        Private Function ResolveDose(dose As Double) As Double
            If Double.IsNaN(dose) Then
                Return DefaultDose
            End If

            Return ValidateDose(dose)
        End Function

        ''' <summary>剂量校验：必须有限且非负。</summary>
        Private Shared Function ValidateDose(dose As Double) As Double
            If Double.IsNaN(dose) OrElse Double.IsInfinity(dose) OrElse dose < 0.0 Then
                Throw New ArgumentOutOfRangeException(NameOf(dose), dose,
                    "dose must be a finite, non-negative scaling factor (1 = the fixed default strength)")
            End If

            Return dose
        End Function

        ''' <summary>合成细胞数：<paramref name="nSamples"/> 传 0 时回落到 <see cref="DefaultCells"/>。</summary>
        Private Function ResolveCells(nSamples As Integer) As Integer
            Return If(nSamples > 0, nSamples, std.Max(DefaultCells, 1))
        End Function

        ''' <summary>应答面板：把目标基因的 <c>&lt;gene&gt;_high</c> 面板叠加成下游响应。</summary>
        ''' <remarks>
        ''' <para>
        ''' 面板名由 <see cref="SummaryAssembly.ResponsePanelName"/> 统一拼装，
        ''' 视图名取自模型清单（<see cref="VirtualCellModel.ResponseView"/>），
        ''' 因此模型用的是哪个视图完全由装配契约决定，不依赖任何硬编码视图名。
        ''' </para>
        ''' <para>
        ''' 旧实现是"基因 → 行 → 扰动 → 目标"的四重循环，最内层每次都要做
        ''' 字符串插值 + <c>OrdinalIgnoreCase</c> 比较，
        ''' 在数万基因 × 数十行上是千万级的字符串操作。
        ''' </para>
        ''' <para>
        ''' 这里先把"命中哪一行的哪一列"解析成 <c>(行, 列下标)</c> 列表（每行每列最多解析一次），
        ''' 之后只剩纯数值累加；分母仍然是"命中的 <c>(行, 列)</c> 个数"，与旧实现一致。
        ''' </para>
        ''' </remarks>
        Private Function ResponsePanel(names As String(), wildtype As Double()) As Double()
            Dim response(nModels - 1) As Double
            Dim rows As SummaryRow() = m_model.ResponseRows

            If rows.Length = 0 OrElse names.Length = 0 Then
                Return response
            End If

            Dim keys As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim hits As New List(Of (Row As SummaryRow, Slot As Integer))

            For Each target As String In names
                Call keys.Add(SummaryAssembly.ResponsePanelName(target))
            Next

            For Each row As SummaryRow In rows
                Dim perms As String() = If(row.EffectPerts, New String() {})

                For p As Integer = 0 To perms.Length - 1
                    If keys.Contains(perms(p)) Then
                        Call hits.Add((row, p))
                    End If
                Next
            Next

            If hits.Count = 0 Then
                Return response
            End If

            For Each hit As (Row As SummaryRow, Slot As Integer) In hits
                Dim effect As Double()() = hit.Row.Effect

                For g As Integer = 0 To nModels - 1
                    response(g) += effect(g)(hit.Slot)
                Next
            Next

            ' 注意：分母沿用旧实现的语义——旧循环最外层是"逐基因"，因此 found 被累加了 nModels 次。
            ' 这里显式还原这个因子，保证扰动结论与优化前逐位一致（不做"顺手修 bug"）。
            Dim found As Double = CDbl(hits.Count) * nModels

            For g As Integer = 0 To nModels - 1
                response(g) /= found
            Next

            Return response
        End Function

        Private Function ControlMeanCpm(engine As SynthesisEngine) As Double()
            Dim result(nModels - 1) As Double

            For g As Integer = 0 To nModels - 1
                result(g) = engine.MeanCpm(g)
            Next

            Return result
        End Function

        Private Function ControlSd(engine As SynthesisEngine) As Double()
            Dim result(nModels - 1) As Double

            For g As Integer = 0 To nModels - 1
                result(g) = std.Max(engine.MeanCpm(g), 1.0)
            Next

            Return result
        End Function

        Private Function ScaleToCpm(totals As Double(), grand As Double) As Double()
            Dim result(nModels - 1) As Double
            Dim normalizer As Double = If(grand > 0, 1000000.0 / grand, 0.0)

            For g As Integer = 0 To nModels - 1
                result(g) = totals(g) * normalizer
            Next

            Return result
        End Function

        Private Function BlockMeanCpm(block As CsrMatrix, depth As Double) As Double()
            Dim sums(nModels - 1) As Double
            Dim rows As Integer = block.RowDimension

            For c As Integer = 0 To rows - 1
                For k As Integer = block.Indptr(c) To block.Indptr(c + 1) - 1
                    sums(block.Indices(k)) += block.Values(k)
                Next
            Next

            Dim result(nModels - 1) As Double
            Dim n As Double = std.Max(rows, 1)

            For g As Integer = 0 To nModels - 1
                result(g) = 1000000.0 * (sums(g) / n) / std.Max(depth, 1.0)
            Next

            Return result
        End Function

        Private Function Summarize(names As String(), mode As InterventionMode, indices As List(Of Integer),
                                   wildtype As Double(), wildtypeSd As Double(), mutant As Double()) As InterventionResult
            Dim fold(nModels - 1) As Double
            Dim percent(nModels - 1) As Double
            Dim z(nModels - 1) As Double
            Dim significant(nModels - 1) As Boolean
            Dim targets As New HashSet(Of Integer)(indices)

            For g As Integer = 0 To nModels - 1
                fold(g) = mutant(g) - wildtype(g)

                If std.Abs(wildtype(g)) > 1.0E-9 Then
                    percent(g) = 100.0 * fold(g) / std.Abs(wildtype(g))
                End If

                z(g) = fold(g) / std.Max(wildtypeSd(g), 1.0E-6)
                significant(g) = targets.Contains(g) OrElse std.Abs(z(g)) > 3.0
            Next

            Return New InterventionResult With {
                .Spec = New InterventionSpec With {
                    .GeneName = String.Join("+", names),
                    .GeneIndex = indices(0),
                    .Mode = mode
                },
                .WildtypeMeans = wildtype,
                .WildtypeSDs = wildtypeSd,
                .MutantMeans = mutant,
                .FoldChanges = fold,
                .PercentChanges = percent,
                .ZScores = z,
                .IsSignificant = significant,
                .GeneNames = DirectCast(m_model.Genes.Clone(), String())
            }
        End Function

        Private Function Undefined(targets As String(), mode As InterventionMode) As InterventionResult
            Dim zeros(nModels - 1) As Double

            Return New InterventionResult With {
                .Spec = New InterventionSpec With {
                    .GeneName = String.Join("+", If(targets, New String() {})),
                    .GeneIndex = -1,
                    .Mode = mode
                },
                .WildtypeMeans = zeros,
                .WildtypeSDs = zeros,
                .MutantMeans = zeros,
                .FoldChanges = zeros,
                .PercentChanges = zeros,
                .ZScores = zeros,
                .IsSignificant = New Boolean(nModels - 1) {},
                .GeneNames = DirectCast(m_model.Genes.Clone(), String()),
                .Undefined = True
            }
        End Function

        ''' <summary>把总量的小数余量按索引顺序补齐（保持总量精确）。</summary>
        ''' <remarks>
        ''' <para>
        ''' <b>为什么要兜底</b>：逐基因取整后再给"不足 1 计数"的基因补到 1，会让
        ''' <c>ΣTotals</c> 略高于 <c>ΣLibraries</c>。第一趟按索引顺序"每基因摊 1 个"通常就够，
        ''' 但高剂量（<c>z</c> 被推到夹取上界）会把绝大多数基因压到 1 计数下限，
        ''' 此时只有靶基因还有可扣的量，第一趟最多扣 1 个就走到数组末尾——
        ''' 剩余量超过 <c>nGenes</c> 时原来的实现会留下不守恒的总量，
        ''' <c>SynthesisJob.Validate</c> 直接抛错（<c>totals</c> 与 <c>libraries</c> 对不上）。
        ''' </para>
        ''' <para>
        ''' 兜底只在<b>第一趟没有摊平</b>时进入，因此常规剂量（含 <c>dose = 1</c>）的数值
        ''' 与旧实现逐位一致；能从"总量最大的那个基因"上一次性扣完，扣减对它的相对影响
        ''' 通常小于千分之几。
        ''' </para>
        ''' </remarks>
        Private Sub Balance(totals As Double(), remainder As Double)
            If std.Abs(remainder) < 1.0 Then
                Return
            End If

            Dim direction As Double = If(remainder > 0.0, 1.0, -1.0)
            Dim left As Double = std.Abs(remainder)
            Dim at As Integer = 0

            While left >= 1.0 AndAlso at < totals.Length
                If direction > 0.0 OrElse totals(at) > 1.0 Then
                    totals(at) += direction
                    left -= 1.0
                End If

                at += 1
            End While

            ' 兜底：第一趟摊不完时，从"还有可扣余量"的最大基因上一次扣完
            If left < 1.0 Then
                Return
            End If

            While left >= 1.0
                Dim biggest As Integer = -1
                Dim largest As Double = 1.0

                For i As Integer = 0 To totals.Length - 1
                    If totals(i) > largest Then
                        largest = totals(i)
                        biggest = i
                    End If
                Next

                If biggest < 0 Then
                    ' 所有基因都已到"每基因 1 计数"的下限，再也无法扣减（该规模本身不成立）
                    Exit While
                End If

                Dim take As Double = std.Max(std.Min(std.Floor(left), std.Floor(largest) - 1.0), 0.0)

                If take < 1.0 Then
                    Exit While
                End If

                totals(biggest) -= take
                left -= take
            End While
        End Sub

#End Region

    End Class
End Namespace
