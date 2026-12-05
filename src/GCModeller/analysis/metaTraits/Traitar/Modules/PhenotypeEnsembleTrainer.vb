' ============================================================================
' PhenotypeEnsembleTrainer.vb
'
' 每个表型训练一个 Voting 集成模型：
'   1. 按数据类型与类别数量选择基学习器（见 EnsembleLearnerFactory）；
'   2. 估计各基学习器的指标并归一化为投票权重（默认单次 80/20 留出法，
'      小样本自动退回 K 折交叉验证，见 EnsembleWeighting）；
'   3. 表型之间可并行、单表型内基学习器也可并行（默认只开表型维，避免线程超订）；
'   4. 单个基学习器失败只记录状态，不中断整个集成模型的训练。
' ============================================================================

Imports System.Runtime
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports Microsoft.VisualBasic.Math.SIMD
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models

Namespace Traitar.Modules

    ''' <summary>
    ''' 基于 Ensemble/Voting 的表型集成学习训练器
    ''' </summary>
    Public Class PhenotypeEnsembleTrainer

        ''' <summary>是否并行训练不同表型（默认开启）</summary>
        Public Property Parallel As Boolean = True
        ''' <summary>
        ''' 并行度上限。小于等于 0 时自动取 CPU 逻辑核数，
        ''' 再按内存预算（见 <see cref="MemoryBudgetMB"/>）夹一次上限。
        ''' </summary>
        ''' <remarks>
        ''' 每个表型的训练会产生若干 10~100MB 级的大数组（全部落在 LOH），
        ''' 并发度直接乘以峰值内存，因此自动值会同时受 <see cref="MemoryBudgetMB"/>
        ''' 约束，避免在小内存机器上把内存打爆。
        ''' </remarks>
        Public Property MaxDegreeOfParallelism As Integer = 0
        ''' <summary>
        ''' 训练可用的内存预算（MB）。小于等于 0 时按物理内存的 60% 估算。
        ''' </summary>
        Public Property MemoryBudgetMB As Double = 0
        ''' <summary>
        ''' 是否在表型级并行时关闭底层库（XGBoost / Ridge / 逻辑回归）的内部并行。
        ''' </summary>
        ''' <remarks>
        ''' 这些库内部使用 <see cref="Microsoft.VisualBasic.Math.SIMD.SimdParallel"/> 与
        ''' <c>Parallel.For</c> 做分块并行；如果外层已经有几十个并发任务，
        ''' 内层再并行只会造成线程超订与缓存抖动，反而变慢。
        ''' </remarks>
        Public Property DisableNestedParallelism As Boolean = True
        ''' <summary>
        ''' 强制指定表型内部的并行度（基学习器 × 交叉验证折）。
        ''' </summary>
        ''' <remarks>
        ''' 默认 0 = 自动：外层优先（同时训练 min(表型数, 核数) 个表型），
        ''' 表型数少于核数时剩余槽位自动变成内层并行。
        ''' 设为正数时外层让位，保证 外层 × 内层 ≈ 总并行度。
        ''' </remarks>
        Public Property TargetInnerDegree As Integer = 0
        ''' <summary>
        ''' 每完成多少个表型触发一次 LOH 压缩；小于等于 0 表示不压缩。
        ''' </summary>
        ''' <remarks>
        ''' 每个表型的稠密特征矩阵、problem 节点数组都大于 85KB，属于大对象堆。
        ''' LOH 默认只在 Full GC 时才会压缩，长时间训练会产生严重碎片化，
        ''' 表现为「可达内存不大但工作集持续上涨」。
        ''' </remarks>
        Public Property LargeObjectHeapCompactionInterval As Integer = 20
        ''' <summary>
        ''' 是否并行训练同一个表型内的基学习器。
        ''' 默认关闭：外层已经按表型并行，内层再并行会造成线程超订；
        ''' 只训练单个表型时可以手动打开。
        ''' </summary>
        Public Property ParallelLearners As Boolean = False
        ''' <summary>交叉验证折数（内部会按样本数自适应）</summary>
        ''' <remarks>
        ''' 留出法（<see cref="Weighting"/> 为 <c>HoldOut</c>）下这个值不再参与，
        ''' 测试集固定为 <see cref="EnsembleWeighting.HoldOutPartitions"/> 等分中的一份。
        ''' </remarks>
        Public Property Folds As Integer = 5
        ''' <summary>
        ''' 权重估计方式。默认 <see cref="EnsembleWeightMode.HoldOut"/>：
        ''' 每个基学习器只训练一次（总训练量 M），而交叉验证是 M×F。
        ''' </summary>
        ''' <remarks>
        ''' 全量训练时这项决定了 5/6 的训练量：交叉验证要为「学习器 × 折」各训练一次，
        ''' XGBoost / 随机森林这类 O(轮数 × 样本 × 维度) 的学习器会因此变成瓶颈。
        ''' 样本数少于 <see cref="EnsembleWeighting.MinHoldOutSamples"/> 时自动退回交叉验证。
        ''' </remarks>
        Public Property Weighting As EnsembleWeightMode = EnsembleWeightMode.HoldOut
        ''' <summary>交叉验证随机种子</summary>
        Public Property Seed As Integer = 42
        ''' <summary>是否按交叉验证指标自动加权</summary>
        Public Property AutoWeight As Boolean = True
        ''' <summary>手动权重；长度与基学习器数量一致时优先使用</summary>
        Public Property ManualWeights As Double()
        ''' <summary>是否输出训练日志</summary>
        Public Property Verbose As Boolean = True
        ''' <summary>单个表型进入训练所需的最小样本数</summary>
        Public Property MinSamples As Integer = 8
        ''' <summary>只训练前 N 个表型；小于等于 0 表示不限制</summary>
        Public Property TopN As Integer = 0
        ''' <summary>表型名过滤器（区分大小写的子串匹配，不区分大小写）</summary>
        Public Property TraitFilter As String
        ''' <summary>精简模式：减少随机森林树数与 XGBoost 轮数，便于小样本快速评估</summary>
        Public Property Compact As Boolean = False
        ''' <summary>
        ''' 断点续训：为 <c>True</c>（默认）时，仓库里已经训练完成的表型会被跳过，
        ''' 只训练剩余的；为 <c>False</c> 时忽略已有索引、从头重训并重建索引。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 已完成 = <c>status = trained</c> 且模型文件 / 集成模型包确实存在；
        ''' <c>skipped</c>（样本不足或单表型训练失败）会在下一次续训时重试。
        ''' </para>
        ''' <para>
        ''' 续训要求数据集使用仓库里已经落盘的词表（R 侧用
        ''' <c>load.pfam_vocabulary(repo)</c> 取词表再装配训练集），
        ''' 否则会在开始训练之前直接报错，避免新旧特征空间混用。
        ''' </para>
        ''' </remarks>
        Public Property ResumeTraining As Boolean = True
        ''' <summary>
        ''' 是否使用 IPC 多进程（一表型一 <c>batch</c> 子进程）方式训练。
        ''' </summary>
        ''' <remarks>
        ''' 默认开启。仅对「流式落盘」路径（<see cref="TrainEachPersist"/>）生效，
        ''' 因为模型对象无法跨进程传输，必须由子进程直接写进模型仓库。
        ''' 当 batch 运行时缺失或子进程无法启动时会自动回退到多线程实现。
        ''' </remarks>
        Public Property UseIpc As Boolean = True
        ''' <summary>
        ''' IPC 模式下的并发子进程数量；小于等于 0 时自动取 CPU 逻辑核数
        ''' （再按内存预算与表型数量收敛）。
        ''' </summary>
        Public Property IpcProcessCount As Integer = 0
        ''' <summary>
        ''' batch 运行时所在目录（需同时包含 <c>batch.dll</c> 与
        ''' <c>batch.runtimeconfig.json</c>）；为 <c>Nothing</c> 时自动探测。
        ''' </summary>
        Public Property IpcBatchPath As String
        ''' <summary>IPC 单个任务的传输层重试次数</summary>
        Public Property IpcMaxAttempts As Integer = 2
        ''' <summary>
        ''' IPC 调度器中每启动一个子进程任务后的间隔（毫秒）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 任务本身由 <c>Darwinism.HPC.Parallel.ThreadTask</c> 的线程池驱动：
        ''' 只要有一个槽位空闲就会立刻补位启动下一个表型，不存在批次屏障。
        ''' 这个间隔只是用来避免瞬时把全部子进程一起拉起来（进程创建、程序集
        ''' 加载、xgboost 原生库加载在启动瞬间会有明显的 IO 与内存尖峰）。
        ''' </para>
        ''' <para>
        ''' 设为 0 表示不额外等待，追求最大吞吐；默认 100ms。
        ''' 注意 <c>ThreadTask</c> 的循环体本身还有固定的 100ms 退让，因此实际
        ''' 调度粒度约 100ms，对单个表型分钟级的训练耗时可以忽略。
        ''' </para>
        ''' </remarks>
        Public Property IpcTaskStartInterval As Integer = 100

        ''' <summary>实际生效的并行度（不含内存预算约束，用于日志）</summary>
        Public ReadOnly Property Parallelism As Integer
            Get
                Return TrainingParallelism.Resolve(MaxDegreeOfParallelism)
            End Get
        End Property

        ''' <summary>
        ''' 本次训练可用的**总**并行度：不超过 CPU 核数，并且受内存预算约束。
        ''' </summary>
        ''' <remarks>
        ''' 注意这里**不**按表型数量截断：表型只有 4 个时，剩余的槽位要留给
        ''' 表型内部的基学习器 / 交叉验证折，否则 20 多个核会全部闲置。
        ''' </remarks>
        ''' <param name="dataset">训练数据集</param>
        Public Function TotalParallelism(dataset As TraitTrainingSet) As Integer
            Dim dims As Integer = If(dataset Is Nothing OrElse dataset.embedding Is Nothing,
                                     0, dataset.embedding.GetDimensionCount())
            Dim samples As Integer = If(dataset Is Nothing, 0, dataset.SampleCount())
            Dim perTraitMB As Double = TrainingParallelism.EstimatePerTraitMB(samples, dims)

            Return Math.Max(1, TrainingParallelism.Resolve(MaxDegreeOfParallelism, perTraitMB, MemoryBudgetMB))
        End Function

        ''' <summary>
        ''' 表型级（外层）并行度 = min(总并行度, 待训练表型数量)。
        ''' </summary>
        ''' <param name="dataset">训练数据集</param>
        ''' <param name="traitCount">本次参与训练的表型数量</param>
        Public Function ResolveParallelism(dataset As TraitTrainingSet, traitCount As Integer) As Integer
            Dim total As Integer = TotalParallelism(dataset)

            If traitCount > 0 Then
                total = Math.Min(total, traitCount)
            End If

            Return Math.Max(1, total)
        End Function

        ''' <summary>
        ''' 按真实峰值把「并发外层表型数 × 内层并行度」夹回内存预算之内。
        ''' </summary>
        ''' <remarks>
        ''' <see cref="TrainingParallelism.Plan"/> 只按 CPU 核数分配外层/内层，
        ''' 而峰值内存随内层并行度线性增长（每个并发 Fit 自带一份中间副本）。
        ''' 这里先尝试保留计划值，超预算时把内层降回 1，再按预算收敛外层。
        ''' </remarks>
        Private Sub ClampByMemory(dataset As TraitTrainingSet,
                                  ByRef outer As Integer, ByRef innerDegree As Integer)

            If dataset Is Nothing OrElse dataset.embedding Is Nothing Then
                Return
            End If

            Dim samples As Integer = dataset.SampleCount()
            Dim dims As Integer = dataset.embedding.GetDimensionCount()
            Dim budget As Double = If(MemoryBudgetMB > 0, MemoryBudgetMB,
                                      TrainingParallelism.TotalMemoryMB() * TrainingParallelism.DEFAULT_MEMORY_RATIO)

            If budget <= 0 OrElse samples <= 0 OrElse dims <= 0 Then
                Return
            End If

            Dim lanes As Integer = Math.Max(1, outer)
            Dim perTrait As Double = TrainingParallelism.EstimatePerTraitMB(samples, dims, Math.Max(1, innerDegree))

            If perTrait * lanes <= budget Then
                Return
            End If

            innerDegree = 1
            perTrait = TrainingParallelism.EstimatePerTraitMB(samples, dims, 1)
            outer = Math.Max(1, Math.Min(lanes, CInt(Math.Floor(budget / Math.Max(1.0R, perTrait)))))
        End Sub

        ''' <summary>
        ''' 训练全部表型，返回「表型名 -&gt; 模型」字典。
        ''' </summary>
        ''' <remarks>
        ''' 全部模型会同时留在内存里（每个约 8MB），只适合少量表型的场景；
        ''' 全量训练请使用 <see cref="TrainEach"/> 做流式训练 + 落盘。
        ''' </remarks>
        Public Function TrainAll(dataset As TraitTrainingSet) As Dictionary(Of String, Models.PhenotypeModel)
            If dataset Is Nothing Then
                Throw New ArgumentNullException(NameOf(dataset))
            End If

            Dim traits As PhenotypeTrait() = FilterTraits(dataset)
            Dim results As New Dictionary(Of String, Models.PhenotypeModel)()
            Dim models As Models.PhenotypeModel() = New Models.PhenotypeModel(traits.Length - 1) {}
            Dim total As Integer = TotalParallelism(dataset)
            Dim effective As Integer = Nothing
            Dim innerDegree As Integer = Nothing

            Call TrainingParallelism.Plan(total, traits.Length, effective, innerDegree, TargetInnerDegree)
            Call ClampByMemory(dataset, effective, innerDegree)

            If Parallel AndAlso traits.Length > 1 Then
                Dim options As New System.Threading.Tasks.ParallelOptions With {.MaxDegreeOfParallelism = effective}

                ' 阻塞式限流会让线程池饿死，先抬高最小线程数
                Call TrainingParallelism.EnsureThreadPool(total + LearnerLanes.NonScalingLanes + 4)

                Using scope As IDisposable = NestedParallelScope(enter:=DisableNestedParallelism)
                    Call System.Threading.Tasks.Parallel.For(0, traits.Length, options,
                        Sub(i)
                            models(i) = TrainOne(dataset, traits(i), innerDegree)
                        End Sub)
                End Using
            Else
                For i As Integer = 0 To traits.Length - 1
                    models(i) = TrainOne(dataset, traits(i), innerDegree)
                Next
            End If

            For i As Integer = 0 To traits.Length - 1
                results(traits(i).trait_name) = models(i)
            Next

            Return results
        End Function

        ''' <summary>
        ''' 流式训练：每训练完一个表型就立即把模型交给 <paramref name="sink"/>，
        ''' 随后不再持有该模型，因此峰值内存与表型总数无关。
        ''' </summary>
        ''' <param name="dataset">训练数据集</param>
        ''' <param name="sink">
        ''' 每训练完一个表型时被调用（表型名, 模型）。回调返回之后模型即被释放，
        ''' 调用方必须在这之前完成落盘。
        ''' </param>
        Public Sub TrainEach(dataset As TraitTrainingSet, sink As Action(Of String, Models.PhenotypeModel))
            If dataset Is Nothing Then
                Throw New ArgumentNullException(NameOf(dataset))
            End If
            If sink Is Nothing Then
                Throw New ArgumentNullException(NameOf(sink))
            End If

            Dim traits As PhenotypeTrait() = FilterTraits(dataset)
            Dim watch As Stopwatch = Stopwatch.StartNew()
            Dim locker As New Object()
            Dim completed As Integer = 0
            Dim total As Integer = TotalParallelism(dataset)
            Dim effective As Integer = Nothing
            Dim innerDegree As Integer = Nothing

            Call TrainingParallelism.Plan(total, traits.Length, effective, innerDegree, TargetInnerDegree)
            Call ClampByMemory(dataset, effective, innerDegree)

            If Verbose Then
                Console.WriteLine($"[phenotype] training {traits.Length} traits, threads={total} " &
                                  $"(outer={effective}, inner={innerDegree}, cpu={Environment.ProcessorCount}), " &
                                  $"{dataset.SampleCount()} samples, {dataset.embedding.GetDimensionCount()} dims")
            End If

            ' 单个表型 = 训练 + 落盘 + 立即释放；模型对象不会跨迭代存活
            Dim consume As Action(Of Integer) =
                Sub(i)
                    Dim trait As PhenotypeTrait = traits(i)
                    Dim model As Models.PhenotypeModel

                    Try
                        model = TrainOne(dataset, trait, innerDegree)
                    Catch ex As Exception
                        ' 单个表型失败不应该中断整个训练
                        model = New Models.PhenotypeModel With {
                            .Trait = trait,
                            .Status = "skipped",
                            .ErrorMessage = $"{ex.GetType.Name}: {ex.Message}"
                        }
                    End Try

                    SyncLock locker
                        Try
                            Call sink(trait.trait_name, model)
                        Catch ex As Exception
                            ' 落盘失败不应该让整轮训练崩掉（并行主体一旦抛出，
                            ' 异常会被包成 AggregateException 直接终止进程）
                            Call Console.WriteLine($"[phenotype] persist '{trait.trait_name}' failed: {ex.GetType.Name}: {ex.Message}")
                        End Try

                        completed += 1

                        If LargeObjectHeapCompactionInterval > 0 AndAlso
                           completed Mod LargeObjectHeapCompactionInterval = 0 Then

                            Call CompactLargeObjectHeap()

                            If Verbose Then
                                Console.WriteLine($"[phenotype] LOH compacted at {completed}/{traits.Length} " &
                                                  $"({watch.ElapsedMilliseconds}ms, heap={GC.GetTotalMemory(False) \ (1024 * 1024)}MB)")
                            End If
                        End If
                    End SyncLock
                End Sub

            If Parallel AndAlso traits.Length > 1 Then
                Dim options As New ParallelOptions With {.MaxDegreeOfParallelism = effective}

                ' 阻塞式限流会让线程池饿死，先抬高最小线程数
                Call TrainingParallelism.EnsureThreadPool(total + LearnerLanes.NonScalingLanes + 4)

                Using scope As IDisposable = NestedParallelScope(enter:=DisableNestedParallelism)
                    Call System.Threading.Tasks.Parallel.For(0, traits.Length, options, Sub(i) Call consume(i))
                End Using
            Else
                For i As Integer = 0 To traits.Length - 1
                    Call consume(i)
                Next
            End If

            Call watch.Stop()

            If Verbose Then
                Console.WriteLine($"[phenotype] done: {completed}/{traits.Length} traits in {watch.ElapsedMilliseconds}ms")
            End If
        End Sub

        ''' <summary>
        ''' 流式训练并直接落盘，优先使用 IPC 多进程（一表型一子进程）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 与 <see cref="TrainEach"/> 的区别：模型不再回到主进程，而是由执行
        ''' 训练的那一方（子进程或主进程）直接写入模型仓库，主进程只汇总索引。
        ''' 因此本方法没有 <c>sink(模型)</c> 回调，只有 <c>onIndex(索引)</c>。
        ''' </para>
        ''' <para>
        ''' 模型文件名的数字前缀固定为「表型在本次训练序列中的序号」，因此
        ''' 无论并发度是 1 还是 CPU 核数，产出的文件名与 index.json 顺序都一致。
        ''' </para>
        ''' </remarks>
        ''' <param name="dataset">训练数据集</param>
        ''' <param name="repository">模型仓库目录（必须指定）</param>
        ''' <param name="onIndex">每完成一个表型时的索引回调（可用于进度显示）</param>
        Public Function TrainEachPersist(dataset As TraitTrainingSet, repository As String,
                                         Optional onIndex As Action(Of PhenotypeModelIndex) = Nothing,
                                         Optional enableFallback As Boolean = False) As ModelLoader
            If dataset Is Nothing Then
                Throw New ArgumentNullException(NameOf(dataset))
            End If
            If String.IsNullOrWhiteSpace(repository) Then
                Throw New ArgumentException("the model repository directory can not be empty!", NameOf(repository))
            End If

            Dim watch As Stopwatch = Stopwatch.StartNew()

            ' 仓库写入器必须先建：构造时就会把词表与一份索引落盘，
            ' 并且把续训时要跳过的表型名单（模型文件确实存在的 trained 记录）读出来
            Dim writer As New ModelStoreWriter(repository, dataset.embedding, dataset.SampleCount(),
                                               Verbose, resumeTraining:=ResumeTraining)
            Dim traits As PhenotypeTrait() = FilterTraits(dataset)

            If ResumeTraining Then
                Dim completed As HashSet(Of String) = writer.CompletedTraits
                Dim before As Integer = traits.Length

                traits = traits.Where(Function(t) Not completed.Contains(t.trait_name)).ToArray()

                If Verbose Then
                    Console.WriteLine($"[phenotype] resume: {before - traits.Length} trait(s) already trained " &
                                      $"in '{repository}', {traits.Length} remaining")
                End If
            End If

            If traits.Length = 0 Then
                If Verbose Then
                    Console.WriteLine($"[phenotype] nothing to train: every requested trait is already in '{repository}'")
                End If

                Return writer.Complete()
            End If

            Dim total As Integer = TotalParallelism(dataset)
            Dim effective As Integer = Nothing
            Dim innerDegree As Integer = Nothing

            Call TrainingParallelism.Plan(total, traits.Length, effective, innerDegree, TargetInnerDegree)
            Call ClampByMemory(dataset, effective, innerDegree)

            If Verbose Then
                Console.WriteLine($"[phenotype] training {traits.Length} traits, threads={total} " &
                                  $"(outer={effective}, inner={innerDegree}, cpu={Environment.ProcessorCount}), " &
                                  $"{dataset.SampleCount()} samples, {dataset.embedding.GetDimensionCount()} dims")
            End If

            ' 注意：VB 不区分大小写，这里不能用 ``useIpc`` 作为局部变量名，
            ' 否则会遮蔽同名属性 UseIpc 并使初始化表达式恒为 False
            Dim ipcMode As Boolean = Me.UseIpc
            Dim fallbackReason As String = Nothing

            If ipcMode Then
                If traits.Length <= 1 Then
                    fallbackReason = $"only {traits.Length} trait(s) to train"
                Else
                    Dim batchPath As String = Ipc.PhenotypeIpcTrainer.ResolveBatchPath(IpcBatchPath)

                    If batchPath Is Nothing Then
                        fallbackReason = $"the batch runtime ('{Ipc.PhenotypeIpcTrainer.BATCH_ASSEMBLY}' + " &
                                         $"'{Ipc.PhenotypeIpcTrainer.BATCH_RUNTIME_CONFIG}') was not found"
                    End If
                End If

                ' 只有在「IPC 确实不可用」（fallbackReason 非空）时才需要决策：
                ' enableFallback = True  -> 静默降级到进程内多线程
                ' enableFallback = False -> 直接抛出，避免误以为跑的是多进程
                If Not String.IsNullOrEmpty(fallbackReason) Then
                    If enableFallback Then
                        ipcMode = False
                    Else
                        Throw New InvalidProgramException("Run training task error: " & fallbackReason)
                    End If
                End If
            End If

            If ipcMode Then
                Dim ipc As New Ipc.PhenotypeIpcTrainer(Me)

                Call ipc.TrainEach(dataset, traits, repository,
                    Sub(order As Integer, record As PhenotypeModelIndex)
                        ' order 已经是仓库内的绝对序号（已包含续训偏移）
                        Call writer.SetIndex(order, record)

                        If onIndex IsNot Nothing Then
                            Call onIndex(record)
                        End If
                    End Sub,
                    indexOffset:=writer.NextIndex)

                Call watch.Stop()

                If Verbose Then
                    Console.WriteLine($"[phenotype] done (ipc): {traits.Length} traits in {watch.ElapsedMilliseconds}ms")
                End If

                Return writer.Complete()
            Else
                If Verbose AndAlso Not String.IsNullOrEmpty(fallbackReason) Then
                    Console.WriteLine($"[phenotype] ipc training is unavailable, fallback to the multi-thread implementation: {fallbackReason}")
                End If

                Return trainEachPersistThreads(dataset, traits, writer, innerDegree, watch, onIndex)
            End If
        End Function

        ''' <summary>
        ''' <see cref="TrainEachPersist"/> 的多线程回退实现：训练在主进程内并行完成，
        ''' 但模型同样立即落盘（序号与 IPC 路径一致）。
        ''' </summary>
        Private Function trainEachPersistThreads(dataset As TraitTrainingSet,
                                                 traits As PhenotypeTrait(),
                                                 writer As ModelStoreWriter,
                                                 innerDegree As Integer,
                                                 watch As Stopwatch,
                                                 onIndex As Action(Of PhenotypeModelIndex)) As ModelLoader

            Dim effective As Integer = ResolveParallelism(dataset, traits.Length)
            Dim locker As New Object()
            Dim completed As Integer = 0
            Dim total As Integer = TotalParallelism(dataset)
            Dim offset As Integer = writer.NextIndex

            Dim consume As Action(Of Integer) =
                Sub(i)
                    Dim trait As PhenotypeTrait = traits(i)
                    Dim model As Models.PhenotypeModel

                    Try
                        model = TrainOne(dataset, trait, innerDegree)
                    Catch ex As Exception
                        ' 单个表型失败不应该中断整个训练
                        model = New Models.PhenotypeModel With {
                            .Trait = trait,
                            .Status = "skipped",
                            .ErrorMessage = $"{ex.GetType.Name}: {ex.Message}"
                        }
                    End Try

                    SyncLock locker
                        Dim record As PhenotypeModelIndex

                        Try
                            record = ModelLoader.SaveOne(writer.Directory, trait.trait_name, offset + i, model)
                        Catch ex As Exception
                            record = New PhenotypeModelIndex With {
                                .trait_name = trait.trait_name,
                                .data_type = trait.data_type,
                                .unit = trait.unit,
                                .group_1_category = trait.group_1_category,
                                .group_2_subcategory = trait.group_2_subcategory,
                                .status = "skipped",
                                .sampleCount = model.SampleCount,
                                .errorMessage = $"{ex.GetType.Name}: {ex.Message}",
                                .modelFile = "",
                                .ensembleFile = "",
                                .model_family = "ensemble"
                            }
                        End Try

                        Call writer.SetIndex(offset + i, record)

                        If onIndex IsNot Nothing Then
                            Call onIndex(record)
                        End If

                        completed += 1

                        If LargeObjectHeapCompactionInterval > 0 AndAlso
                           completed Mod LargeObjectHeapCompactionInterval = 0 Then

                            Call CompactLargeObjectHeap()

                            If Verbose Then
                                Console.WriteLine($"[phenotype] LOH compacted at {completed}/{traits.Length} " &
                                                  $"({watch.ElapsedMilliseconds}ms, heap={GC.GetTotalMemory(False) \ (1024 * 1024)}MB)")
                            End If
                        End If
                    End SyncLock
                End Sub

            If Parallel AndAlso traits.Length > 1 Then
                Dim options As New ParallelOptions With {.MaxDegreeOfParallelism = effective}

                ' 阻塞式限流会让线程池饿死，先抬高最小线程数
                Call TrainingParallelism.EnsureThreadPool(total + LearnerLanes.NonScalingLanes + 4)

                Using scope As IDisposable = NestedParallelScope(enter:=DisableNestedParallelism)
                    Call System.Threading.Tasks.Parallel.For(0, traits.Length, options, Sub(i) Call consume(i))
                End Using
            Else
                For i As Integer = 0 To traits.Length - 1
                    Call consume(i)
                Next
            End If

            Call watch.Stop()

            If Verbose Then
                Console.WriteLine($"[phenotype] done: {completed}/{traits.Length} traits in {watch.ElapsedMilliseconds}ms")
            End If

            Return writer.Complete()
        End Function

        ''' <summary>
        ''' 训练期间临时关闭底层数值库的内部分块并行，避免与表型级并行叠加造成线程超订。
        ''' </summary>
        ''' <param name="enter">为 <c>True</c> 时进入作用域（关闭内层并行）</param>
        Friend Shared Function NestedParallelScope(enter As Boolean) As IDisposable
            If Not enter Then
                Return New NoOpScope()
            End If

            Return New SimdParallelScope()
        End Function

        Private NotInheritable Class NoOpScope
            Implements IDisposable

            Public Sub Dispose() Implements IDisposable.Dispose
            End Sub
        End Class

        ''' <summary>在作用域内关闭 <c>SimdParallel</c>，退出时恢复原值</summary>
        Private NotInheritable Class SimdParallelScope
            Implements IDisposable

            Private ReadOnly previous As Boolean

            Public Sub New()
                Me.previous = SimdParallel.Enable
                SimdParallel.Enable = False
            End Sub

            Public Sub Dispose() Implements IDisposable.Dispose
                SimdParallel.Enable = previous
            End Sub
        End Class

        ''' <summary>触发一次 LOH 压缩，抑制长时间训练带来的内存碎片</summary>
        Public Shared Sub CompactLargeObjectHeap()
            Try
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce
                Call GC.Collect(2, GCCollectionMode.Forced, blocking:=True, compacting:=True)
            Catch ex As Exception
                ' 某些宿主环境不允许修改 GC 设置，这里静默忽略
            End Try
        End Sub

        ''' <summary>
        ''' 训练单个表型。样本不足、类型未知或标签异常时返回 <c>skipped</c> 模型，
        ''' 不抛出异常。
        ''' </summary>
        ''' <param name="innerDegree">
        ''' 表型内部（基学习器 / 交叉验证折）的并行度。由
        ''' <see cref="TrainingParallelism.InnerDegree"/> 依据「总并行度 ÷ 并发表型数」算出：
        ''' 表型数量远大于核数时为 1（纯表型级并行），表型数量较少时才开启内层并行。
        ''' </param>
        Public Function TrainOne(dataset As TraitTrainingSet, trait As PhenotypeTrait,
                                 Optional innerDegree As Integer = 1) As Models.PhenotypeModel
            Dim result As New Models.PhenotypeModel With {.Trait = trait}

            If trait Is Nothing OrElse String.IsNullOrWhiteSpace(trait.trait_name) Then
                result.Status = "skipped"
                result.ErrorMessage = "empty trait definition"
                Return result
            End If

            Dim topic As String = trait.trait_name
            Dim rows As SupportVector() = dataset.problems.vectors _
                .Where(Function(v) v IsNot Nothing AndAlso
                                   v.labels IsNot Nothing AndAlso
                                   v.labels.ContainsKey(topic)) _
                .ToArray()

            result.SampleCount = rows.Length

            If trait.GetDataType() = TraitDataType.Unknown Then
                result.Status = "skipped"
                result.ErrorMessage = "unknown trait data type"
                Return result
            End If

            Dim required As Integer = Math.Max(2, MinSamples)

            If rows.Length < required Then
                result.Status = "skipped"
                result.ErrorMessage = $"insufficient samples ({rows.Length} < {required})"
                Return result
            End If

            Dim dims As Integer = dataset.embedding.GetDimensionCount()
            Dim x As Double()() = EnsembleFeatureMatrix.ToMatrix(rows, dataset.embedding.dimensionNames)
            Dim labels As String() = rows.Select(Function(v) v.labels(topic)).ToArray()

            Return TrainMatrix(trait, x, labels, dims, innerDegree, result)
        End Function

        ''' <summary>
        ''' 使用「已经展开好的特征矩阵」训练单个表型。
        ''' </summary>
        ''' <remarks>
        ''' 这是 IPC 多进程路径与进程内多线程路径共用的训练内核：子进程拿到的
        ''' 只是矩阵与标签，不需要重建 <see cref="TraitTrainingSet"/>。
        ''' </remarks>
        ''' <param name="trait">表型元数据</param>
        ''' <param name="x">行对齐 <c>PfamEmbedding.dimensionNames</c> 的稠密矩阵</param>
        ''' <param name="labels">与 <paramref name="x"/> 行对齐的标签文本</param>
        ''' <param name="dims">特征维度数量</param>
        ''' <param name="innerDegree">表型内部（基学习器 / 交叉验证折）的并行度</param>
        ''' <param name="result">
        ''' 可选的、已经预置了 <see cref="Models.PhenotypeModel.Trait"/> 与
        ''' <see cref="Models.PhenotypeModel.SampleCount"/> 的结果对象
        ''' </param>
        Public Function TrainMatrix(trait As PhenotypeTrait,
                                    x As Double()(),
                                    labels As String(),
                                    dims As Integer,
                                    Optional innerDegree As Integer = 1,
                                    Optional result As Models.PhenotypeModel = Nothing) As Models.PhenotypeModel

            Dim model As Models.PhenotypeModel = If(result, New Models.PhenotypeModel())

            model.Trait = trait
            model.SampleCount = If(labels Is Nothing, 0, labels.Length)

            If trait Is Nothing OrElse String.IsNullOrWhiteSpace(trait.trait_name) Then
                model.Status = "skipped"
                model.ErrorMessage = "empty trait definition"
                Return model
            End If

            If trait.GetDataType() = TraitDataType.Unknown Then
                model.Status = "skipped"
                model.ErrorMessage = "unknown trait data type"
                Return model
            End If

            Dim required As Integer = Math.Max(2, MinSamples)

            If model.SampleCount < required Then
                model.Status = "skipped"
                model.ErrorMessage = $"insufficient samples ({model.SampleCount} < {required})"
                Return model
            End If

            If x Is Nothing Then
                model.Status = "skipped"
                model.ErrorMessage = "the feature matrix is NULL"
                Return model
            End If

            If trait.IsRegression() Then
                model = TrainRegression(model, x, labels, dims, innerDegree)
            Else
                model = TrainClassification(model, x, labels, dims, innerDegree)
            End If

            If Verbose Then
                Console.WriteLine($"  {trait.trait_name}: {model}")
            End If

            Return model
        End Function

        Private Function TrainClassification(result As Models.PhenotypeModel,
                                             x As Double()(),
                                             labels As String(),
                                             dims As Integer,
                                             Optional innerDegree As Integer = 1) As Models.PhenotypeModel

            Dim classLabels As String() = labels _
                .Distinct(StringComparer.Ordinal) _
                .OrderBy(Function(s) s, StringComparer.Ordinal) _
                .ToArray()

            If classLabels.Length < 2 Then
                result.Status = "skipped"
                result.ErrorMessage = "only one class label"
                Return result
            End If

            Dim yIndex As Integer() = labels _
                .Select(Function(s) Array.IndexOf(classLabels, s)) _
                .ToArray()
            Dim classes As Double() = Enumerable _
                .Range(0, classLabels.Length) _
                .Select(Function(i) CDbl(i)) _
                .ToArray()
            Dim specs As EnsembleLearnerSpec() = EnsembleLearnerFactory.CreateClassifiers(classLabels.Length, dims, Compact, x.Length)
            Dim learners As IClassifierLearner() = specs.Select(Function(s) s.Classifier).ToArray()

            If Verbose Then
                Call LogWeighting(learners.Length, x.Length)
            End If

            Dim weight As EnsembleWeightResult = ResolveWeights(
                learners.Length,
                Function() EnsembleWeighting.EstimateClassifierWeights(learners, x, yIndex, classes, Folds, Seed, innerDegree, Weighting))
            Dim trained As New List(Of IClassifier)()
            Dim used As New List(Of EnsembleLearnerSpec)()
            Dim scores As New List(Of Double)()

            ' 在成员维隔离失败（例如 MLR 在秩亏矩阵上会抛异常）；
            ' 成员之间互相独立，innerDegree > 1 时并行训练
            Dim fittedModels As IClassifier() = FitMembers(learners, x, yIndex, classes, innerDegree)

            For i As Integer = 0 To learners.Length - 1
                If fittedModels(i) Is Nothing Then
                    Continue For
                End If

                Call ModelCompaction.DetachDiagnostics(fittedModels(i))

                trained.Add(fittedModels(i))
                used.Add(specs(i))
                scores.Add(If(i < weight.Scores.Length, weight.Scores(i), 0.0R))
            Next

            If trained.Count = 0 Then
                result.Status = "skipped"
                result.ErrorMessage = "all base classifiers failed"
                Return result
            End If

            Dim finalWeights As Double() = EnsembleWeighting.CreateResult(scores.ToArray()).Weights
            Dim voting As New VotingClassifier(trained.ToArray(), classes, finalWeights, VotingMode.Soft)
            Dim y As Double() = yIndex.Select(Function(v) CDbl(v)).ToArray()
            Dim members As EnsembleMember() = BuildMembers(used, scores.ToArray(), finalWeights, x, y, EnsembleMemberKind.Classifier)

            result.Ensemble = New PhenotypeEnsemble With {
                .Mode = "voting",
                .Voting = VotingMode.Soft,
                .Classes = voting.Classes,
                .ClassLabels = classLabels,
                .Members = members,
                .Weights = voting.Weights,
                .FeatureCount = dims,
                .Classifier = voting
            }
            result.Status = "trained"
            result.CVScore = AverageCVScore(members)

            Return result
        End Function

        Private Function TrainRegression(result As Models.PhenotypeModel,
                                         x As Double()(),
                                         labels As String(),
                                         dims As Integer,
                                         Optional innerDegree As Integer = 1) As Models.PhenotypeModel

            Dim y As Double() = New Double(labels.Length - 1) {}

            For i As Integer = 0 To labels.Length - 1
                Dim value As Double = 0

                If Not Double.TryParse(labels(i), value) Then
                    result.Status = "skipped"
                    result.ErrorMessage = $"invalid numeric label '{labels(i)}'"
                    Return result
                End If

                y(i) = value
            Next

            Dim specs As EnsembleLearnerSpec() = EnsembleLearnerFactory.CreateRegressors(dims, Compact, labels.Length)
            Dim learners As IRegressorLearner() = specs.Select(Function(s) s.Regressor).ToArray()

            If Verbose Then
                Call LogWeighting(learners.Length, x.Length)
            End If

            Dim weight As EnsembleWeightResult = ResolveWeights(learners.Length, Function() EnsembleWeighting.EstimateRegressorWeights(learners, x, y, Folds, Seed, innerDegree, Weighting))
            Dim trained As New List(Of IRegressor)()
            Dim used As New List(Of EnsembleLearnerSpec)()
            Dim scores As New List(Of Double)()
            Dim fittedModels As IRegressor() = FitMembers(learners, x, y, innerDegree)

            For i As Integer = 0 To learners.Length - 1
                If fittedModels(i) Is Nothing Then
                    ' 单个基学习器失败（例如 MLR 秩亏）只剔除该成员
                    Continue For
                End If

                Call ModelCompaction.DetachDiagnostics(fittedModels(i))

                trained.Add(fittedModels(i))
                used.Add(specs(i))
                scores.Add(If(i < weight.Scores.Length, weight.Scores(i), 0.0R))
            Next

            If trained.Count = 0 Then
                result.Status = "skipped"
                result.ErrorMessage = "all base regressors failed"
                Return result
            End If

            Dim finalWeights As Double() = EnsembleWeighting.CreateResult(scores.ToArray()).Weights
            Dim voting As New VotingRegressor(trained.ToArray(), finalWeights)
            Dim members As EnsembleMember() = BuildMembers(used, scores.ToArray(), finalWeights, x, y, EnsembleMemberKind.Regressor)

            result.Ensemble = New PhenotypeEnsemble With {
                .Mode = "voting",
                .Voting = VotingMode.Soft,
                .Classes = Nothing,
                .ClassLabels = Nothing,
                .Members = members,
                .Weights = voting.Weights,
                .FeatureCount = dims,
                .Regressor = voting
            }
            result.Status = "trained"
            result.CVScore = AverageCVScore(members)

            Return result
        End Function

        ''' <summary>
        ''' 训练全部基分类器；单个成员失败返回 <c>Nothing</c>（由调用方剔除），
        ''' 不中断整个集成模型。
        ''' </summary>
        ''' <param name="degree">
        ''' 成员并行度，小于等于 1 时串行。成员之间完全独立，但每个成员都会
        ''' 复制一份训练数据到自己的 problem 结构里，并行度直接乘以峰值内存。
        ''' </param>
        Private Function FitMembers(learners As IClassifierLearner(),
                                    x As Double()(), yIndex As Integer(), classes As Double(),
                                    degree As Integer) As IClassifier()
            Dim fitted As IClassifier() = New IClassifier(learners.Length - 1) {}

            If degree <= 1 OrElse learners.Length = 1 Then
                For i As Integer = 0 To learners.Length - 1
                    Try
                        fitted(i) = learners(i).Fit(x, yIndex, classes)
                    Catch ex As Exception
                        ' 单个基学习器失败只剔除该成员
                        fitted(i) = Nothing
                    End Try
                Next

                Return fitted
            End If

            Dim options As New ParallelOptions With {
                .MaxDegreeOfParallelism = Math.Min(degree, learners.Length)
            }

            Call System.Threading.Tasks.Parallel.For(0, learners.Length, options,
                Sub(i)
                    Try
                        fitted(i) = learners(i).Fit(x, yIndex, classes)
                    Catch ex As Exception
                        fitted(i) = Nothing
                    End Try
                End Sub)

            Return fitted
        End Function

        Private Function FitMembers(learners As IRegressorLearner(),
                                    x As Double()(), y As Double(),
                                    degree As Integer) As IRegressor()
            Dim fitted As IRegressor() = New IRegressor(learners.Length - 1) {}

            If degree <= 1 OrElse learners.Length = 1 Then
                For i As Integer = 0 To learners.Length - 1
                    Try
                        fitted(i) = learners(i).Fit(x, y)
                    Catch ex As Exception
                        fitted(i) = Nothing
                    End Try
                Next

                Return fitted
            End If

            Dim options As New ParallelOptions With {
                .MaxDegreeOfParallelism = Math.Min(degree, learners.Length)
            }

            Call System.Threading.Tasks.Parallel.For(0, learners.Length, options,
                Sub(i)
                    Try
                        fitted(i) = learners(i).Fit(x, y)
                    Catch ex As Exception
                        fitted(i) = Nothing
                    End Try
                End Sub)

            Return fitted
        End Function

        ''' <summary>
        ''' 输出本次表型实际使用的权重估计方式（小样本会自动退回交叉验证）。
        ''' </summary>
        Private Sub LogWeighting(learners As Integer, samples As Integer)
            Dim effective As EnsembleWeightMode = EnsembleWeighting.ResolveMode(samples, Weighting)
            Dim label As String = If(effective = EnsembleWeightMode.HoldOut,
                                     $"{100 \ EnsembleWeighting.HoldOutPartitions}% hold-out",
                                     $"cv ({Folds}-fold)")

            Call Console.WriteLine($"  [ensemble] weighting={label}, learners={learners}, n={samples}")
        End Sub

        ''' <summary>
        ''' 手动权重优先；否则按自动加权；两者都关闭时退回等权。
        ''' </summary>
        Private Function ResolveWeights(count As Integer,
                                        estimate As Func(Of EnsembleWeightResult)) As EnsembleWeightResult

            If ManualWeights IsNot Nothing AndAlso ManualWeights.Length = count Then
                Return EnsembleWeighting.CreateResult(ManualWeights)
            End If

            If AutoWeight Then
                Return estimate()
            End If

            Return EnsembleWeighting.CreateResult(Enumerable.Repeat(0.0R, count).ToArray())
        End Function

        Private Function BuildMembers(specs As IList(Of EnsembleLearnerSpec),
                                      scores As Double(),
                                      weights As Double(),
                                      x As Double()(),
                                      y As Double(),
                                      kind As EnsembleMemberKind) As EnsembleMember()

            Dim members As EnsembleMember() = New EnsembleMember(specs.Count - 1) {}

            For i As Integer = 0 To specs.Count - 1
                Dim member As New EnsembleMember With {
                    .Algorithm = specs(i).Name,
                    .Kind = kind,
                    .Weight = If(i < weights.Length, weights(i), 0.0R),
                    .CVScore = If(i < scores.Length, scores(i), 0.0R),
                    .Parameters = specs(i).Parameters,
                    .Status = "trained"
                }

                members(i) = member
            Next

            Return members
        End Function

        Private Function AverageCVScore(members As EnsembleMember()) As Double
            If members Is Nothing OrElse members.Length = 0 Then
                Return 0.0R
            End If

            Return members.Average(Function(m) m.CVScore)
        End Function

        ''' <summary>按 TraitFilter 过滤本次需要训练的表型</summary>
        Public Function FilterTraits(traits As PhenotypeTrait()) As PhenotypeTrait()
            Dim query As IEnumerable(Of PhenotypeTrait) = If(traits, New PhenotypeTrait() {})

            If Not String.IsNullOrEmpty(TraitFilter) Then
                query = query.Where(
                    Function(t)
                        Return t.trait_name IsNot Nothing AndAlso
                               t.trait_name.IndexOf(TraitFilter, StringComparison.OrdinalIgnoreCase) >= 0
                    End Function)
            End If

            Return query.ToArray()
        End Function

        ''' <summary>
        ''' 过滤表型并按样本数降序排列（样本充足的优先训练），再应用 TopN。
        ''' </summary>
        Public Function FilterTraits(dataset As TraitTrainingSet) As PhenotypeTrait()
            Dim traits As PhenotypeTrait() = FilterTraits(dataset.traits)
            Dim counts As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For Each trait As PhenotypeTrait In traits
                counts(trait.trait_name) = dataset.problems.vectors _
                    .Count(Function(v)
                               Return v.labels IsNot Nothing AndAlso v.labels.ContainsKey(trait.trait_name)
                           End Function)
            Next

            Dim ordered As IEnumerable(Of PhenotypeTrait) = traits _
                .OrderByDescending(Function(t)
                                       Return If(counts.ContainsKey(t.trait_name), counts(t.trait_name), 0)
                                   End Function) _
                .ThenBy(Function(t) t.trait_name, StringComparer.Ordinal)

            If TopN > 0 Then
                ordered = ordered.Take(TopN)
            End If

            Return ordered.ToArray()
        End Function

    End Class
End Namespace
