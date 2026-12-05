' ============================================================================
' PhenotypeIpcTrainer.vb
'
' 表型级 IPC 多进程训练编排器。
'
' 与原有的 Parallel.For 多线程实现相比，这里把「一个表型的训练」整体搬到
' 一个独立的 batch 子进程里执行：
'
'   主进程                                       batch 子进程
'   ------                                       ------------
'   按表型抽取样本行 -> 稠密矩阵                  （仅一次，可复用）
'   SocketRef 写临时文件  ─────── 载荷 ─────────>  TraitTrainingTasks.TrainTraitModel
'                                                  -> PhenotypeEnsembleTrainer.TrainMatrix
'                                                  -> ModelLoader.SaveOne 落盘
'   索引 JSON           <─────── 结果 ──────────  PhenotypeModelIndex.GetJson
'   ModelStoreWriter.SetIndex（按序号汇总）
'
' 关键点：
'   1. 模型对象（IClassifier/IRegressor）无法跨进程序列化，因此由子进程
'      直接写进模型仓库，主进程只拿轻量索引；
'   2. 文件名序号由主进程按表型顺序预定，保证不同并发度下产物一致；
'   3. SocketRef 创建的临时文件框架不会自动回收，必须自己删除；
'   4. 探针失败（连续若干个表型在子进程里直接崩掉，且没有任何一个成功）
'      说明 IPC 环境不可用（batch.dll 缺失 / dotnet 不可用 / 子进程找不到
'      metaTraits 程序集），此时抛 IpcUnavailableException，由调用方整体
'      回退到多线程实现。
' ============================================================================

Imports System.IO
Imports System.Threading
Imports batch
Imports Darwinism.HPC.Parallel
Imports Darwinism.HPC.Parallel.IpcStream
Imports Darwinism.HPC.Parallel.ThreadTask
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Traitar.Modules.Ipc

    ''' <summary>
    ''' IPC 多进程训练环境不可用（batch 运行时缺失、子进程启动失败等）
    ''' </summary>
    Public Class IpcUnavailableException
        Inherits Exception

        Public Sub New(message As String)
            MyBase.New(message)
        End Sub

        Public Sub New(message As String, inner As Exception)
            MyBase.New(message, inner)
        End Sub

    End Class

    ''' <summary>
    ''' 以「一表型一子进程」的方式并行训练全部生物表型
    ''' </summary>
    Public Class PhenotypeIpcTrainer

        ''' <summary>batch 运行时文件名（由 <c>batch.vbproj</c> 产出）</summary>
        Public Const BATCH_ASSEMBLY As String = "batch.dll"
        ''' <summary>子进程启动所必需的运行时配置文件</summary>
        Public Const BATCH_RUNTIME_CONFIG As String = "batch.runtimeconfig.json"

        ReadOnly trainer As PhenotypeEnsembleTrainer

        Public Sub New(trainer As PhenotypeEnsembleTrainer)
            If trainer Is Nothing Then
                Throw New ArgumentNullException(NameOf(trainer))
            End If

            Me.trainer = trainer
        End Sub

        ''' <summary>
        ''' 探测一个可用的 batch 运行时目录（同时包含 <c>batch.dll</c> 与
        ''' <c>batch.runtimeconfig.json</c>）。
        ''' </summary>
        ''' <param name="explicit">调用方显式指定的目录（优先）</param>
        ''' <returns>可用目录；找不到时返回 <c>Nothing</c></returns>
        Public Shared Function ResolveBatchPath(Optional explicit As String = Nothing) As String
            ' 调用方显式指定时必须严格命中：静默改用其它目录会让「强制回退」这类
            ' 诊断场景失效
            If Not String.IsNullOrWhiteSpace(explicit) Then
                Dim normalize As String = explicit.TrimEnd("\"c, "/"c)

                If File.Exists(Path.Combine(normalize, BATCH_ASSEMBLY)) AndAlso
                   File.Exists(Path.Combine(normalize, BATCH_RUNTIME_CONFIG)) Then

                    Return normalize
                End If

                Return Nothing
            End If

            Dim candidates As New List(Of String)()

            ' R# / GCModeller 的运行目录（batch.dll 与运行时的其它程序集一起发布在这里）
            Call candidates.Add(AppDomain.CurrentDomain.BaseDirectory)
            ' 本程序集自身所在目录（常规命令行宿主）
            Call candidates.Add(GetType(PhenotypeIpcTrainer).Assembly.Location.ParentPath())
            ' batch 程序集已加载时的实际位置
            Call candidates.Add(GetType(Host).Assembly.Location.ParentPath())

            For Each dir As String In candidates
                If String.IsNullOrWhiteSpace(dir) Then
                    Continue For
                End If

                Dim normalize As String = dir.TrimEnd("\"c, "/"c)

                If File.Exists(Path.Combine(normalize, BATCH_ASSEMBLY)) AndAlso
                   File.Exists(Path.Combine(normalize, BATCH_RUNTIME_CONFIG)) Then

                    Return normalize
                End If
            Next

            Return Nothing
        End Function

        ''' <summary>当前环境是否具备 IPC 多进程训练能力</summary>
        Public Shared Function IsAvailable(Optional explicit As String = Nothing) As Boolean
            Return Not String.IsNullOrEmpty(ResolveBatchPath(explicit))
        End Function

        ''' <summary>
        ''' 计算本次训练使用的并发子进程数量。
        ''' </summary>
        ''' <remarks>
        ''' 同时受三方面约束：调用方指定的进程数 / CPU 逻辑核数 / 内存预算
        ''' （单表型峰值内存 × 进程数）。表型数量少时也不需要多开进程。
        ''' </remarks>
        Public Shared Function ResolveProcessCount(dataset As TraitTrainingSet,
                                                   traitCount As Integer,
                                                   requested As Integer,
                                                   Optional memoryBudgetMB As Double = 0) As Integer

            Dim cores As Integer = Math.Max(1, Environment.ProcessorCount)
            Dim want As Integer = If(requested > 0, requested, cores)
            Dim dims As Integer = If(dataset Is Nothing OrElse dataset.embedding Is Nothing,
                                     0, dataset.embedding.GetDimensionCount())
            Dim samples As Integer = If(dataset Is Nothing, 0, dataset.SampleCount())
            Dim perTraitMB As Double = TrainingParallelism.EstimatePerTraitMB(samples, dims)
            Dim budget As Integer = TrainingParallelism.Resolve(want, perTraitMB, memoryBudgetMB)

            If traitCount > 0 Then
                budget = Math.Min(budget, traitCount)
            End If

            Return Math.Max(1, budget)
        End Function

        ''' <summary>
        ''' 并行训练全部表型：每个表型一个子进程，训练完成后由子进程直接落盘，
        ''' 主进程通过 <paramref name="onIndex"/> 按序号回收索引记录。
        ''' </summary>
        ''' <param name="dataset">训练数据集</param>
        ''' <param name="traits">已经过滤/排序好的表型序列</param>
        ''' <param name="repository">模型仓库目录（子进程直接写入）</param>
        ''' <param name="onIndex">每完成一个表型时被回调（绝对序号, 索引记录）</param>
        ''' <param name="indexOffset">
        ''' 文件序号的起始偏移（断点续训时接在仓库既有记录之后）。
        ''' 回调里给出的序号同样是「偏移 + 本轮位置」的绝对序号。
        ''' </param>
        Public Sub TrainEach(dataset As TraitTrainingSet,
                             traits As PhenotypeTrait(),
                             repository As String,
                             onIndex As Action(Of Integer, PhenotypeModelIndex),
                             Optional indexOffset As Integer = 0)

            If dataset Is Nothing Then
                Throw New ArgumentNullException(NameOf(dataset))
            End If
            If traits Is Nothing OrElse traits.Length = 0 Then
                Return
            End If
            If String.IsNullOrWhiteSpace(repository) Then
                Throw New ArgumentException("the model repository directory can not be empty!", NameOf(repository))
            End If
            If onIndex Is Nothing Then
                Throw New ArgumentNullException(NameOf(onIndex))
            End If

            Dim batchPath As String = ResolveBatchPath(trainer.IpcBatchPath)

            If batchPath Is Nothing Then
                Throw New IpcUnavailableException(
                    $"unable to locate the batch runtime for the ipc parallel training: ''{BATCH_ASSEMBLY}'' and " &
                    $"''{BATCH_RUNTIME_CONFIG}'' are required in the same directory. " &
                    $"current probe candidates: batch_path='{trainer.IpcBatchPath}', " &
                    $"app_home='{AppDomain.CurrentDomain.BaseDirectory}', " &
                    $"module='{GetType(PhenotypeIpcTrainer).Assembly.Location.ParentPath()}'")
            End If

            If Not Directory.Exists(repository) Then
                Call Directory.CreateDirectory(repository)
            End If

            Dim cores As Integer = Math.Max(1, Environment.ProcessorCount)
            Dim samples As Integer = dataset.SampleCount()
            Dim dims As Integer = dataset.embedding.GetDimensionCount()
            Dim processCount As Integer = 0
            Dim innerDegree As Integer = 1

            ' 进程数与单进程内部并行度必须一起规划：每个并发 Fit 都会自带一份
            ' 中间副本（XGBoost 约 16B/格、Ridge 的 d×d），先定进程数再取
            ' 「核数 \ 进程数」会把峰值悄悄乘以核数
            Call TrainingParallelism.PlanIpc(cores, trainer.MemoryBudgetMB, samples, dims,
                                             trainer.IpcProcessCount, traits.Length,
                                             processCount, innerDegree)

            If traits.Length > 0 Then
                processCount = Math.Min(processCount, traits.Length)
            End If

            processCount = Math.Max(1, processCount)

            If trainer.Verbose Then
                Call Console.WriteLine($"[phenotype/ipc] {traits.Length} traits, processes={processCount} " &
                                      $"(inner={innerDegree}, cpu={cores}), " &
                                      $"{samples} samples, {dims} dims, " &
                                      $"per-trait={TrainingParallelism.EstimatePerTraitMB(samples, dims, innerDegree):F0}MB")
                Call Console.WriteLine($"[phenotype/ipc] batch runtime: '{batchPath}', repository: '{repository}'")
            End If

            ' 子进程的逐条日志会经 stderr pump 回传，全量训练时过于嘈杂，默认关闭
            Dim env As New Argument(processCount) With {
                .Transport = TransportKind.Auto,
                .verbose = False,
                .libpath = batchPath,
                .ignoreError = False,
                .MaxAttempts = Math.Max(1, trainer.IpcMaxAttempts)
            }
            Dim task As New Func(Of TraitTrainingProblem, String)(AddressOf TraitTrainingTasks.TrainTraitModel)
            Dim locker As New Object()
            Dim watch As Stopwatch = Stopwatch.StartNew()
            Dim completed As Integer = 0
            Dim succeeded As Integer = 0
            Dim hardFailures As Integer = 0
            Dim payloadFailures As Integer = 0
            Dim aborted As New AbortFlag()
            Dim unavailableMessage As String = Nothing
            Dim progressStep As Integer = Math.Max(1, traits.Length \ 10)
            Dim startInterval As Integer = Math.Max(0, trainer.IpcTaskStartInterval)

            ' 探针阈值：连续这么多个表型「子进程直接崩掉」且一个都没成功，
            ' 判定为 IPC 环境不可用，立即中止并让调用方回退
            Dim probeLimit As Integer = Math.Min(3, traits.Length)

            ' 单个表型的索引回收必须在锁内进行：ModelStoreWriter / 调用方的
            ' 进度统计都不是线程安全的，而且顺序要保证可复现
            Dim publish As Action(Of Integer, PhenotypeModelIndex) =
                Sub(order As Integer, record As PhenotypeModelIndex)
                    Dim done As Integer

                    SyncLock locker
                        Try
                            Call onIndex(order, record)
                        Catch ex As Exception
                            ' 索引回填失败不应该中断整轮训练
                            Call Console.WriteLine($"[phenotype/ipc] persist index '{record.trait_name}' failed: " &
                                                   $"{ex.GetType.Name}: {ex.Message}")
                        End Try

                        completed += 1
                        done = completed

                        If trainer.Verbose AndAlso done Mod progressStep = 0 Then
                            Call Console.WriteLine($"[phenotype/ipc] {done}/{traits.Length} traits done " &
                                                   $"({watch.ElapsedMilliseconds}ms)")
                        End If
                    End SyncLock
                End Sub

            ' 每个表型一个任务委托。任务体必须「绝不抛异常、绝不返回 Nothing」：
            ' AsyncHandle 的后台线程没有任何异常捕获，抛异常会终止进程且槽位永不释放；
            ' 返回 Nothing 会让 GetValue 在调用线程上把任务重跑一次（重复拉起子进程）。
            Dim ipcTasks As New List(Of Func(Of TraitTaskOutcome))(traits.Length)

            ' 全部样本的稀疏特征行只计算一次。SupportVector.Properties 是**稠密**字典
            ' （PfamEmbedding.Embed 对每个维度都写值，缺失写 0），如果每个表型现场
            ' 展开，就是「表型数 × 样本数 × 维度数」次查表；预计算之后每个表型只需
            ' 按行号取用，而且 IPC 载荷从稠密矩阵（2.6 万样本 × 1.3 万维 ≈ 2.7 GB，
            ' 超过框架 2 GB 的流上限）降到几百 MB
            Dim sparseRows As SparseFeatureRow() = precomputeSparseRows(dataset, trainer.Verbose)

            For i As Integer = 0 To traits.Length - 1
                ' VB 的 For 循环变量在闭包中是共享的，必须每轮新建局部变量再捕获；
                ' 序号用绝对序号，子进程写出的文件名前缀因此能与续训的旧记录接上
                Dim index As Integer = indexOffset + i
                Dim trait As PhenotypeTrait = traits(i)
                Dim ipctask As Func(Of TraitTaskOutcome) =
                    Function()
                        Return runTrait(dataset, trait, index, innerDegree, repository, env, task, aborted, sparseRows)
                    End Function

                Call ipcTasks.Add(ipctask)
            Next

            ' 使用 Darwinism 的 ThreadTask 线程池驱动任务：只要有一个槽位空闲就立刻
            ' 补位启动下一个表型，不存在 Parallel.For 那种「批次末尾等待最长任务」
            ' 的屏障，长时间运行的表型不会拖住其它空闲的计算资源。
            ' 注意 WithDegreeOfParallelism 必须在 RunParallel 之前调用（它负责初始化
            ' 槽位数组），且 verbose 必须为 False（ThreadTask 每个任务完成都会打印）。
            Dim pool As New ThreadTask(Of TraitTaskOutcome)(
                ipcTasks,
                debugMode:=False,
                verbose:=False,
                taskInterval:=startInterval)

            Try
                For Each item As TraitTaskOutcome In pool.WithDegreeOfParallelism(processCount).RunParallel()
                    Dim outcome As TraitTaskOutcome = item

                    If outcome Is Nothing Then
                        Continue For
                    End If

                    If outcome.Dispatched Then
                        Call Interlocked.Increment(succeeded)
                    End If

                    Call publish(outcome.Order, outcome.Record)

                    If outcome.Failed Then
                        Dim hard As Integer = Interlocked.Increment(hardFailures)

                        If outcome.PayloadTooLarge Then
                            Call Interlocked.Increment(payloadFailures)
                        End If

                        If hard >= probeLimit AndAlso Volatile.Read(succeeded) = 0 Then
                            ' 提前退出惰性迭代器：尚未启动的排队任务直接作废（不再无谓
                            ' 拉起子进程），已经在运行的任务会自然跑完并由各自的
                            ' Finally 清理载荷临时文件
                            Call aborted.Abort()
                            unavailableMessage = outcome.Message
                            Exit For
                        End If
                    End If
                Next
            Catch ex As Exception
                ' 任务体已经吞掉全部业务异常，这里只可能是编排层面的错误
                Throw New IpcUnavailableException($"the ipc parallel training was aborted: {ex.Message}", ex)
            End Try

            Call watch.Stop()

            If aborted.IsAborted Then
                ' 载荷过大是**数据规模**问题，不是 IPC 环境不可用：绝不能降级到进程内
                ' 多线程（那里同样装不下这么多数据，只会 OOM），所以用专用异常把真实
                ' 原因和处置建议直接报给调用方
                If Volatile.Read(payloadFailures) > 0 Then
                    Throw New TraitPayloadTooLargeException(
                        $"the ipc parallel training was aborted: {Volatile.Read(payloadFailures)} of the first " &
                        $"{probeLimit} trait task(s) failed because the payload exceeded the ipc stream limit " &
                        $"({TraitPayloadTooLargeException.humanSize(TraitTrainingProblemFile.MAX_PAYLOAD_BYTES)}). " &
                        $"last error: {unavailableMessage}")
                End If

                Throw New IpcUnavailableException(
                    $"the ipc parallel training was aborted because none of the first {probeLimit} " &
                    $"trait task(s) could be solved by the batch slave process: {unavailableMessage}")
            End If

            If trainer.Verbose Then
                Call Console.WriteLine($"[phenotype/ipc] done: {succeeded}/{traits.Length} traits solved by " &
                                      $"{processCount} slave process(es) in {watch.ElapsedMilliseconds}ms")
                Call Console.WriteLine($"[phenotype/ipc] scheduler: tasks={traits.Length}, slots={processCount}, " &
                                      $"startInterval={startInterval}ms, elapsed={watch.ElapsedMilliseconds}ms")
            End If
        End Sub

        ''' <summary>
        ''' 单个表型任务的执行结果载体（由驱动线程消费，顺序由其自带的序号还原）。
        ''' </summary>
        ''' <remarks>
        ''' 任务委托必须永远返回一个实例：<c>AsyncHandle</c> 在结果为空时会重跑任务。
        ''' </remarks>
        Private NotInheritable Class TraitTaskOutcome
            ''' <summary>该表型在本次训练序列中的序号</summary>
            Public Property Order As Integer
            ''' <summary>索引记录；失败时为 skipped 记录，永不为 Nothing</summary>
            Public Property Record As PhenotypeModelIndex
            ''' <summary>是否成功派发到子进程并拿到了回传结果</summary>
            Public Property Dispatched As Boolean
            ''' <summary>是否为子进程/传输层失败（数据不满足条件导致的 skipped 不算失败）</summary>
            Public Property Failed As Boolean
            ''' <summary>
            ''' 失败原因是「载荷体积超限」（数据规模问题，不是 IPC 环境不可用）
            ''' </summary>
            Public Property PayloadTooLarge As Boolean
            ''' <summary>失败原因</summary>
            Public Property Message As String
        End Class

        ''' <summary>跨任务共享的中止标志（探针判定 IPC 环境不可用时置位）</summary>
        Private NotInheritable Class AbortFlag
            Private flag As Integer

            Public ReadOnly Property IsAborted As Boolean
                Get
                    Return Volatile.Read(flag) <> 0
                End Get
            End Property

            Public Sub Abort()
                Call Volatile.Write(flag, 1)
            End Sub
        End Class

        ''' <summary>
        ''' 训练单个表型：装配载荷 → 拉起一个 <c>batch</c> 子进程 → 收集索引记录。
        ''' </summary>
        ''' <remarks>
        ''' 本方法运行在 <c>ThreadTask</c> 的后台线程（<c>AsyncHandle</c> 里裸跑一个
        ''' <c>New Thread</c>，没有任何异常捕获），因此**必须**吞掉全部异常并返回
        ''' 一个 <c>Failed = True</c> 的结果：未捕获的异常会终止整个进程，并且让
        ''' <c>IsCompleted</c> 永远为 False，使调度器的收尾循环死锁。
        ''' </remarks>
        Private Function runTrait(dataset As TraitTrainingSet,
                                  trait As PhenotypeTrait,
                                  index As Integer,
                                  innerDegree As Integer,
                                  repository As String,
                                  env As Argument,
                                  task As Func(Of TraitTrainingProblem, String),
                                  aborted As AbortFlag,
                                  sparseRows As SparseFeatureRow()) As TraitTaskOutcome

            Dim sampleCount As Integer = 0

            If aborted.IsAborted Then
                ' 已经判定环境不可用，排队中的任务直接作废，不再拉子进程
                Return New TraitTaskOutcome With {
                    .Order = index,
                    .Record = skippedRecord(trait, "the ipc training was aborted", 0),
                    .Dispatched = False,
                    .Failed = False
                }
            End If

            Try
                Dim skipReason As String = Nothing
                Dim problem As TraitTrainingProblem = buildProblem(
                    dataset, trait, index, innerDegree, repository, sparseRows, skipReason, sampleCount)

                If problem Is Nothing Then
                    ' 注定 skipped 的表型不必再开进程
                    Return New TraitTaskOutcome With {
                        .Order = index,
                        .Record = skippedRecord(trait, skipReason, sampleCount),
                        .Dispatched = False,
                        .Failed = False
                    }
                End If

                Dim payload As SocketRef = Nothing

                Try
                    payload = SocketRef.WriteBuffer(
                        problem, StreamEmit.Custom(Of TraitTrainingProblem)(New TraitTrainingProblemFile()))
                    ' 一表型一进程：框架没有进程池复用，每个任务都新建一个 batch 子进程
                    Dim slave As SlaveTask = env.CreateHost()
                    Dim json As String = slave.RunTask(Of String)(task, payload)

                    If String.IsNullOrWhiteSpace(json) Then
                        Throw New InvalidDataException("the slave node returned an empty model index!")
                    End If

                    Dim record As PhenotypeModelIndex = json.LoadJSON(Of PhenotypeModelIndex)()

                    If record Is Nothing Then
                        Throw New InvalidDataException("the slave node returned a NULL model index!")
                    End If

                    Return New TraitTaskOutcome With {
                        .Order = index,
                        .Record = record,
                        .Dispatched = True,
                        .Failed = False
                    }
                Finally
                    Call deletePayload(payload)
                End Try
            Catch ex As Exception
                ' 载荷过大是数据规模问题：要单独标记出来，驱动线程在 abort 时才能给出
                ' 「提高 minGenomes / 减少样本」这种可执行的建议，而不是笼统的「环境不可用」
                Dim tooLarge As Boolean = TypeOf ex Is TraitPayloadTooLargeException

                Return New TraitTaskOutcome With {
                    .Order = index,
                    .Record = skippedRecord(trait, $"{ex.GetType.Name}: {ex.Message}", sampleCount),
                    .Dispatched = False,
                    .Failed = True,
                    .PayloadTooLarge = tooLarge,
                    .Message = $"{ex.GetType.Name}: {ex.Message}"
                }
            End Try
        End Function

        ''' <summary>
        ''' 把全部样本一次性折叠成稀疏特征行（列号对齐 <c>PfamEmbedding.dimensionNames</c>）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 每个表型都用同一批样本的不同子集，因此只算一次并缓存：缓存量约为
        ''' 「样本数 × nnz × 8 字节」（本例 2.6 万 × 2000 × 8 ≈ 400 MB），
        ''' 远小于「每表型一份稠密矩阵 × 并发进程数」（24 × 2.7 GB）。
        ''' </para>
        ''' <para>
        ''' 不在这里做 Linq 链式处理：26089 个样本各含上万维，函数式写法会产生
        ''' 大量中间迭代器与装箱。
        ''' </para>
        ''' </remarks>
        Private Function precomputeSparseRows(dataset As TraitTrainingSet, verbose As Boolean) As SparseFeatureRow()
            Dim vectors As SupportVector() = If(dataset.problems Is Nothing, Nothing, dataset.problems.vectors)

            If vectors Is Nothing OrElse vectors.Length = 0 Then
                Return New SparseFeatureRow() {}
            End If

            Dim dimensionNames As String() = dataset.embedding.dimensionNames
            Dim index As Dictionary(Of String, Integer) = EnsembleFeatureMatrix.CreateDimensionIndex(dimensionNames)
            Dim rows As SparseFeatureRow() = New SparseFeatureRow(vectors.Length - 1) {}
            Dim watch As Stopwatch = Stopwatch.StartNew()
            Dim degree As Integer = Math.Max(1, Math.Min(Environment.ProcessorCount, 8))

            If vectors.Length > 1024 AndAlso degree > 1 Then
                Dim options As New System.Threading.Tasks.ParallelOptions With {.MaxDegreeOfParallelism = degree}

                Call System.Threading.Tasks.Parallel.For(0, vectors.Length, options,
                    Sub(i As Integer)
                        rows(i) = EnsembleFeatureMatrix.ToSparseRow(vectors(i).Properties, index)
                    End Sub)
            Else
                For i As Integer = 0 To vectors.Length - 1
                    rows(i) = EnsembleFeatureMatrix.ToSparseRow(vectors(i).Properties, index)
                Next
            End If

            If verbose Then
                Dim nnz As Long = 0
                Dim peak As Integer = 0

                For i As Integer = 0 To rows.Length - 1
                    Dim n As Integer = rows(i).Count

                    nnz += n

                    If n > peak Then
                        peak = n
                    End If
                Next

                Call Console.WriteLine($"[phenotype/ipc] sparse rows precomputed: {rows.Length} samples, " &
                                      $"{nnz} non-zero feature(s) (avg={nnz \ Math.Max(1, rows.Length)}, peak={peak}), " &
                                      $"full-trait payload ~{TraitPayloadTooLargeException.humanSize(peak * 8L * Math.Max(1, rows.Length))}, " &
                                      $"{watch.ElapsedMilliseconds}ms")
            End If

            Return rows
        End Function

        ''' <summary>
        ''' 把「表型 + 数据集」装配成跨进程训练载荷；不满足训练条件时返回
        ''' <c>Nothing</c> 并给出跳过原因。
        ''' </summary>
        Private Function buildProblem(dataset As TraitTrainingSet,
                                      trait As PhenotypeTrait,
                                      index As Integer,
                                      innerDegree As Integer,
                                      repository As String,
                                      sparseRows As SparseFeatureRow(),
                                      ByRef skipReason As String,
                                      ByRef sampleCount As Integer) As TraitTrainingProblem

            skipReason = Nothing
            sampleCount = 0

            If trait Is Nothing OrElse String.IsNullOrWhiteSpace(trait.trait_name) Then
                skipReason = "empty trait definition"
                Return Nothing
            End If

            Dim topic As String = trait.trait_name
            Dim all As SupportVector() = If(dataset.problems Is Nothing, Nothing, dataset.problems.vectors)
            ' 只记录行号与标签，特征行从预先算好的稀疏缓存里取（不再物化稠密矩阵）
            Dim picked As New List(Of Integer)()
            Dim labels As New List(Of String)()

            If all IsNot Nothing Then
                For i As Integer = 0 To all.Length - 1
                    Dim row As SupportVector = all(i)

                    If row Is Nothing OrElse row.labels Is Nothing OrElse Not row.labels.ContainsKey(topic) Then
                        Continue For
                    End If

                    Call picked.Add(i)
                    Call labels.Add(row.labels(topic))
                Next
            End If

            sampleCount = picked.Count

            If trait.GetDataType() = TraitDataType.Unknown Then
                skipReason = "unknown trait data type"
                Return Nothing
            End If

            Dim required As Integer = Math.Max(2, trainer.MinSamples)

            If picked.Count < required Then
                skipReason = $"insufficient samples ({picked.Count} < {required})"
                Return Nothing
            End If

            Dim dims As Integer = dataset.embedding.GetDimensionCount()
            Dim sparse As SparseFeatureRow() = New SparseFeatureRow(picked.Count - 1) {}

            For k As Integer = 0 To picked.Count - 1
                Dim row As Integer = picked(k)

                sparse(k) = If(sparseRows IsNot Nothing AndAlso row < sparseRows.Length,
                               sparseRows(row),
                               SparseFeatureRow.Empty)
            Next

            Return New TraitTrainingProblem With {
                .Repository = repository,
                .Index = index,
                .TraitName = trait.trait_name,
                .DataType = trait.data_type,
                .Unit = trait.unit,
                .Group1 = trait.group_1_category,
                .Group2 = trait.group_2_subcategory,
                .Dims = dims,
                .Sparse = sparse,
                .X = Nothing,
                .Labels = labels.ToArray,
                .Folds = trainer.Folds,
                .Seed = trainer.Seed,
                .AutoWeight = trainer.AutoWeight,
                .ManualWeights = trainer.ManualWeights,
                .MinSamples = trainer.MinSamples,
                .Compact = trainer.Compact,
                .Verbose = False,
                .InnerDegree = innerDegree
            }
        End Function

        ''' <summary>单表型训练中被跳过（样本不足 / 类型未知 / 子进程失败）时的索引记录</summary>
        Private Shared Function skippedRecord(trait As PhenotypeTrait,
                                              errorMessage As String,
                                              Optional sampleCount As Integer = 0) As PhenotypeModelIndex
            Return New PhenotypeModelIndex With {
                .trait_name = If(trait Is Nothing OrElse String.IsNullOrWhiteSpace(trait.trait_name),
                                 "unknown", trait.trait_name),
                .data_type = If(trait Is Nothing, Nothing, trait.data_type),
                .unit = If(trait Is Nothing, Nothing, trait.unit),
                .group_1_category = If(trait Is Nothing, Nothing, trait.group_1_category),
                .group_2_subcategory = If(trait Is Nothing, Nothing, trait.group_2_subcategory),
                .status = "skipped",
                .sampleCount = sampleCount,
                .cvScore = 0.0R,
                .errorMessage = errorMessage,
                .modelFile = "",
                .ensembleFile = "",
                .model_family = "ensemble"
            }
        End Function

        ''' <summary>
        ''' 回收 SocketRef 创建的载荷临时文件。
        ''' </summary>
        ''' <remarks>
        ''' Darwinism 的 SocketRef 只负责创建临时文件，从不主动删除；2652 个表型
        ''' 每个几十 MB，如果不清理会留下上百 GB 的垃圾文件。
        ''' </remarks>
        Private Shared Sub deletePayload(payload As SocketRef)
            If payload Is Nothing Then
                Return
            End If
            If payload.inline OrElse String.IsNullOrWhiteSpace(payload.address) Then
                Return
            End If

            Try
                If File.Exists(payload.address) Then
                    Call File.Delete(payload.address)
                End If
            Catch ex As Exception
                ' 清理失败不影响训练结果
            End Try
        End Sub

    End Class

End Namespace
