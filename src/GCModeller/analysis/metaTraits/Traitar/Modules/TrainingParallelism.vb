' ============================================================================
' TrainingParallelism.vb
'
' 训练期的线程预算。
'
' 表型模型训练是「大量互相独立的小任务」（2600 个表型 × 4~6 个基学习器 ×
' 交叉验证折），单任务的并行度很低（libsvm / 逻辑回归 / 随机森林基本都是
' 单线程内核），因此唯一的加速手段是任务级并行：同时跑多个表型、多个基学习器。
'
' 但并发度不能无脑取 CPU 核数：每个表型的训练会产生 10~100MB 级大数组
' （稠密特征矩阵、稀疏节点 problem、libsvm 100MB 核缓存），并发度直接乘以
' 峰值内存。因此这里按「内存预算」再夹一次，避免在小内存机器上直接 OOM。
' ============================================================================

Imports System

Namespace Traitar.Modules

    ''' <summary>训练任务的线程预算解析</summary>
    Public Module TrainingParallelism

        ''' <summary>用于估算的默认内存预算占物理内存的比例</summary>
        Public Const DEFAULT_MEMORY_RATIO As Double = 0.6R

        ''' <summary>libsvm 核缓存（<c>Parameter.cacheSize</c>，单位 MB）</summary>
        Public Const SVM_CACHE_MB As Double = 100.0R

        ''' <summary>
        ''' 单个表型训练除数据本身之外的固定开销估算（节点复制、缩放、模型等），单位 MB
        ''' </summary>
        Public Const TRAIT_OVERHEAD_MB As Double = 40.0R

        ''' <summary>
        ''' SVM 每个非零维的实际成本。libsvm 的 <c>Node</c> 是**引用类型对象**
        ''' （<c>MachineLearning\SVM\Node.vb</c>），每个非零维一个堆对象，
        ''' 除索引与数值外还要付对象头与对齐开销。
        ''' </summary>
        Public Const SVM_NODE_BYTES As Double = 32.0R

        ''' <summary>Pfam 丰度中非零维的比例，用于把稠密矩阵折算成稀疏节点数</summary>
        Public Const SPARSE_RATIO As Double = 0.25R

        ''' <summary>
        ''' XGBoost 每个矩阵单元的总开销：逐行 <c>ToSingle</c> 一份 4B、
        ''' <c>ToTrainingSet</c> 的 <c>origin_feature</c> 再一份 4B、
        ''' <c>ColumnBlock</c> 的 Values/RowIds 约 8B。
        ''' </summary>
        Public Const XGB_BYTES_PER_CELL As Double = 16.0R

        ''' <summary>
        ''' 大对象堆碎片系数。大数组（&gt;85KB）只在 Full GC 时压缩，长时间训练时
        ''' 实际工作集会明显高于存活量。
        ''' </summary>
        Public Const LOH_FRAGMENTATION As Double = 1.5R

        ''' <summary>超过这个「样本 × 维度」规模时，单进程内部并行度限制在 2 以内</summary>
        Public Const LargeTraitCells As Long = 40000000L

        ''' <summary>大表型允许的最大单进程内部并行度</summary>
        Public Const MaxInnerDegreeLargeTrait As Integer = 2

        ''' <summary>
        ''' 解析实际可用的并行度。
        ''' </summary>
        ''' <param name="requested">调用方指定的并行度；小于等于 0 表示自动</param>
        ''' <param name="perTraitMB">单个表型训练的峰值内存估算（MB）</param>
        ''' <param name="budgetMB">内存预算（MB）；小于等于 0 表示按物理内存的比例估算</param>
        ''' <returns>夹在 <c>[1, CPU 核数]</c> 之间的并行度</returns>
        Public Function Resolve(requested As Integer, Optional perTraitMB As Double = 0, Optional budgetMB As Double = 0) As Integer
            Dim cpu As Integer = Math.Max(1, Environment.ProcessorCount)
            Dim limit As Integer = If(requested > 0, Math.Min(requested, cpu), cpu)

            If perTraitMB <= 0 Then
                Return limit
            End If

            Dim budget As Double = If(budgetMB > 0, budgetMB, TotalMemoryMB() * DEFAULT_MEMORY_RATIO)

            If budget <= 0 Then
                Return limit
            End If

            Dim byMemory As Integer = CInt(Math.Floor(budget / perTraitMB))

            ' 至少留一个线程，否则训练无法推进
            Return Math.Max(1, Math.Min(limit, byMemory))
        End Function

        ''' <summary>
        ''' 估算训练单个表型的峰值内存（MB）。
        ''' </summary>
        ''' <param name="samples">该表型的样本数量</param>
        ''' <param name="dims">特征维度数量</param>
        ''' <param name="inner">
        ''' 表型内部的并行度（并发的基学习器 / 测试集任务数）。每一项都会自带
        ''' 一份自己的中间副本，因此峰值随它线性增长。
        ''' </param>
        ''' <remarks>
        ''' 构成（每一项都对应实际的实现位置）：
        ''' <list type="bullet">
        ''' <item>稠密特征矩阵 x：8B/格，全流程共享；</item>
        ''' <item>SVM/SVR：稀疏 Node 数组（引用类型，约 32B/非零）+ 100MB 核缓存；</item>
        ''' <item>XGBoost：16B/格（ToSingle 行 + origin_feature + ColumnBlock）；</item>
        ''' <item>Ridge：一份 n×d 的标准化副本 + 求解期约 4 份 d×d 矩阵；</item>
        ''' <item>Logistic / MLR：模型里的 ErrorTest 诊断拷贝，8B/格。</item>
        ''' </list>
        ''' 并发项取最大值而不是求和：它们分属不同的基学习器，同一时刻只有一个在跑。
        ''' </remarks>
        Public Function EstimatePerTraitMB(samples As Integer, dims As Integer,
                                           Optional inner As Integer = 1) As Double
            If samples <= 0 OrElse dims <= 0 Then
                Return Math.Max(1.0R, TRAIT_OVERHEAD_MB)
            End If

            Dim cellMB As Double = 1024.0R * 1024.0R
            Dim cells As Double = samples * CDbl(dims)
            Dim denseMB As Double = cells * 8.0R / cellMB
            Dim svmMB As Double = cells * SPARSE_RATIO * SVM_NODE_BYTES / cellMB + SVM_CACHE_MB
            Dim xgbMB As Double = cells * XGB_BYTES_PER_CELL / cellMB
            Dim ridgeMB As Double = denseMB + 4.0R * CDbl(dims) * dims * 8.0R / cellMB
            Dim diagnosticMB As Double = denseMB
            Dim perLane As Double = Math.Max(Math.Max(svmMB, xgbMB), ridgeMB) + diagnosticMB

            inner = Math.Max(1, inner)

            Return Math.Max(1.0R, denseMB + inner * perLane * LOH_FRAGMENTATION + TRAIT_OVERHEAD_MB)
        End Function

        ''' <summary>
        ''' 联合规划 IPC 的「进程数 × 单进程内部并行度」。
        ''' </summary>
        ''' <param name="cores">可用 CPU 逻辑核数</param>
        ''' <param name="budgetMB">训练可用的内存预算（MB）；小于等于 0 时按物理内存比例估算</param>
        ''' <param name="samples">样本数量</param>
        ''' <param name="dims">特征维度数量</param>
        ''' <param name="want">调用方期望的进程数；小于等于 0 表示按核数</param>
        ''' <param name="traitCount">本次参与训练的表型数量；小于等于 0 表示不限制</param>
        ''' <param name="processes">输出的并发进程数</param>
        ''' <param name="inner">输出的单进程内部并行度</param>
        ''' <remarks>
        ''' <para>
        ''' 顺序是「先定进程数、再按内存夹 inner」，而不是先按 <c>核数 \ 进程数</c> 取 inner
        ''' 再乘进峰值：后者会让单进程峰值悄悄乘以核数，正是全量训练时单进程吃掉
        ''' 几十 GB 的来源。
        ''' </para>
        ''' <para>
        ''' 进程数取 <c>min(want, 核数, 表型数)</c>（表型数少于核数时剩余槽位留给 inner）；
        ''' 只有当连 inner=1 都超出内存预算时才减少进程。inner 从 1 开始递增，
        ''' 取「进程数 × 峰值估算」仍落在预算内的最大值，因此单进程峰值随 inner 单调可控。
        ''' </para>
        ''' </remarks>
        Public Sub PlanIpc(cores As Integer, budgetMB As Double,
                           samples As Integer, dims As Integer, want As Integer, traitCount As Integer,
                           ByRef processes As Integer, ByRef inner As Integer)

            cores = Math.Max(1, cores)

            Dim wanted As Integer = If(want > 0, Math.Min(want, cores), cores)

            If traitCount > 0 Then
                wanted = Math.Min(wanted, Math.Max(1, traitCount))
            End If

            Dim budget As Double = If(budgetMB > 0, budgetMB, TotalMemoryMB() * DEFAULT_MEMORY_RATIO)
            Dim count As Integer = Math.Max(1, wanted)

            ' 连「单进程串行」都放不下时才减少进程数
            If budget > 0 Then
                While count > 1 AndAlso count * EstimatePerTraitMB(samples, dims, 1) > budget
                    count -= 1
                End While
            End If

            Dim maxInner As Integer = Math.Max(1, cores \ count)
            Dim lanes As Integer = 1

            For candidate As Integer = 1 To maxInner
                If budget > 0 AndAlso count * EstimatePerTraitMB(samples, dims, candidate) > budget Then
                    Exit For
                End If

                lanes = candidate
            Next

            ' 超大表型（例如 2.6 万样本 × 1.3 万维）即使内存允许也不放开内层并行，
            ' 把单进程峰值钉在可预测的范围内
            If samples * CDbl(dims) >= LargeTraitCells Then
                lanes = Math.Min(lanes, MaxInnerDegreeLargeTrait)
            End If

            processes = Math.Max(1, count)
            inner = Math.Max(1, lanes)
        End Sub

        ''' <summary>进程可见的物理内存（MB）</summary>
        Public Function TotalMemoryMB() As Double
            Try
                Dim info As GCMemoryInfo = GC.GetGCMemoryInfo()
                Dim total As Long = info.TotalAvailableMemoryBytes

                If total <= 0 Then
                    Return 0
                End If

                Return total / 1024.0R / 1024.0R
            Catch ex As Exception
                Return 0
            End Try
        End Function

        ''' <summary>
        ''' 计算单个表型内部的并行度：外层已经占用了 <paramref name="activeTraits"/> 个
        ''' 并发槽位，剩下的槽位才可以给表型内部的基学习器 / 交叉验证折使用。
        ''' </summary>
        ''' <param name="parallelism">总并行度</param>
        ''' <param name="activeTraits">同时训练的表型数量</param>
        Public Function InnerDegree(parallelism As Integer, activeTraits As Integer) As Integer
            Return Math.Max(1, parallelism \ Math.Max(1, activeTraits))
        End Function

        ''' <summary>
        ''' 规划两级并行：<paramref name="outer"/> = 同时训练的表型数，
        ''' <paramref name="inner"/> = 表型内部（基学习器 × 交叉验证折）的并行度。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 默认策略是「外层优先」：同时训练 min(表型数, 核数) 个表型，表型内部串行。
        ''' 表型数量远大于核数（全量 2600+ 个）时这种调度最均衡，实测也最快。
        ''' </para>
        ''' <para>
        ''' 当表型数量少于核数（例如按 filter/topN 只训练 4 个表型）时，剩余槽位
        ''' 会自动变成内层并行度，让「学习器 × 折」这些独立任务把核吃满。
        ''' 也可以通过 <paramref name="desiredInner"/> 强制要求较大的内层并行度，
        ''' 此时外层让位，总并发仍然等于 <paramref name="total"/>。
        ''' </para>
        ''' </remarks>
        ''' <param name="total">总并行度（CPU / 内存预算约束之后）</param>
        ''' <param name="traitCount">待训练的表型数量</param>
        ''' <param name="desiredInner">期望的内层并行度；小于等于 0 时取 <c>min(8, total)</c></param>
        Public Sub Plan(total As Integer, traitCount As Integer, ByRef outer As Integer, ByRef inner As Integer,
                        Optional desiredInner As Integer = 0)

            total = Math.Max(1, total)
            traitCount = Math.Max(1, traitCount)

            If desiredInner > 0 Then
                ' 显式要求内层并行：外层让位，保证 外层 × 内层 ≈ 总并行度
                Dim target As Integer = Math.Min(desiredInner, total)

                outer = Math.Max(1, Math.Min(traitCount, total \ target))
                inner = Math.Max(1, total \ outer)

                Return
            End If

            ' 默认：表型级并行铺满（表型数量远大于核数时最省事、负载也最均衡），
            ' 表型数量少于核数时才把剩余槽位交给内层
            outer = Math.Max(1, Math.Min(traitCount, total))
            inner = Math.Max(1, total \ outer)
        End Sub

        ''' <summary>
        ''' 提前抬高线程池的最小工作线程数。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 训练用的是 <c>Parallel.For</c> + 阻塞式信号量限流（见
        ''' <see cref="LearnerLanes"/>）。线程池默认按「每秒注入 1 个线程」的速度
        ''' 扩容，一旦有若干线程被信号量阻塞，后续任务就只能排队等待新线程，
        ''' 表现为「CPU 明明有空闲核，训练却几乎串行」。
        ''' </para>
        ''' <para>
        ''' 这里一次性把最小线程数抬到「并行度 + 限流车道 + 余量」，让线程池立即
        ''' 拥有足够的线程，避免扩容延迟。
        ''' </para>
        ''' </remarks>
        ''' <param name="desired">期望的最小工作线程数</param>
        Public Sub EnsureThreadPool(desired As Integer)
            If desired <= 0 Then
                Return
            End If

            Try
                Dim worker As Integer = 0
                Dim completion As Integer = 0

                Call System.Threading.ThreadPool.GetMinThreads(worker, completion)

                If desired > worker Then
                    Call System.Threading.ThreadPool.SetMinThreads(desired, Math.Max(completion, desired))
                End If
            Catch ex As Exception
                ' 宿主不允许修改线程池配置时忽略
            End Try
        End Sub

    End Module
End Namespace
