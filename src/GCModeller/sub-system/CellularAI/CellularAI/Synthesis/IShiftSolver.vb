Namespace Synthesis

    ''' <summary>
    ''' 一批基因在<b>同一个</b> copula 相关系数下的求解请求。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 之所以按"同一相关系数"成批：内层最有价值的一次批量化就是
    ''' "给定 r，对全部基因做 <c>copula 分位 → 平移二分</c>"。
    ''' r 的二分会把基因分成若干组（初始只有 ±rmax 两组，逐轮对半分裂），
    ''' 每一组恰好就是一个批次，因此<b>每个基因经历的求解序列与串行实现逐一相同</b>。
    ''' </para>
    ''' <para>
    ''' <see cref="Spectra"/> 与 <see cref="TieSums"/> 按"局部下标"索引（长度 = 基因数），
    ''' <see cref="Noise"/> 也是按局部下标给出的独立噪声流。
    ''' </para>
    ''' </remarks>
    Public Class ShiftBatchRequest

        ''' <summary>本批次涉及的局部下标（每次求解只用这些项）。</summary>
        Public Property Indices As Integer()

        ''' <summary>本批次的 copula 相关系数。</summary>
        Public Property Correlation As Double

        ''' <summary>逐基因的目标总量。</summary>
        Public Property Totals As Double()

        ''' <summary>逐基因的目标 z。</summary>
        Public Property Targets As Double()

        ''' <summary>逐基因的独立标准正态噪声（长度 = 细胞数）。</summary>
        Public Property Noise As Double()()

        ''' <summary>细胞数。</summary>
        Public Property CellCount As Integer

        ''' <summary>文库大小的正态得分（长度 = 细胞数）。</summary>
        Public Property LibraryRank As Double()

        ''' <summary>每个细胞的文库大小。</summary>
        Public Property Libraries As Double()

        ''' <summary>逐基因的对照 CPM 升序谱（float32 栅格）。</summary>
        Public Property Spectra As Single()()

        ''' <summary>逐基因的对照并列和。</summary>
        Public Property TieSums As Double()

        ''' <summary>平移二分参数。</summary>
        Public Property Kernel As ShiftKernel

        ''' <summary>
        ''' 批内并行度：<c>0</c> = 由后端决定（默认用满所有核心），<c>1</c> = 完全串行。
        ''' </summary>
        ''' <remarks>
        ''' 上层并行（多个扰动同时跑）时应把这里设成 1，避免嵌套并行把线程池打满。
        ''' </remarks>
        Public Property MaxDegreeOfParallelism As Integer = 0

    End Class

    ''' <summary>一批基因的求解结果（顺序与 <see cref="ShiftBatchRequest.Indices"/> 一致）。</summary>
    Public Class ShiftBatchResult

        ''' <summary>逐基因的计数（长度 = 细胞数）。</summary>
        Public Property Counts As Double()()

        ''' <summary>逐基因实现到的 z。</summary>
        Public Property Z As Double()

        ''' <summary>逐基因实现的平均 CPM。</summary>
        Public Property Cpm As Double()

        ''' <summary>实际执行该批次的后端名（诊断用）。</summary>
        Public Property Backend As String

    End Class

    ''' <summary>逐基因计数的求解后端：CPU 默认实现，GPU 为可选实现。</summary>
    Public Interface IShiftSolver

        ''' <summary>后端名（写入诊断）。</summary>
        ReadOnly Property Name As String

        ''' <summary>是否走了加速设备。</summary>
        ReadOnly Property IsAccelerated As Boolean

        ''' <summary>求解一个批次。</summary>
        Function Solve(request As ShiftBatchRequest) As ShiftBatchResult

    End Interface

    ''' <summary>
    ''' 后端注册表：默认是 <see cref="CpuShiftSolver"/>；GPU 后端由宿主（<c>VirtualCellular::gpu.enable</c>）注册。
    ''' </summary>
    ''' <remarks>
    ''' 注册发生在程序启动阶段、求解开始之前，因此读取侧不需要加锁；
    ''' 这里仍然用 <see cref="SyncLock"/> 保护写入，避免 R# 会话里并发注册。
    ''' </remarks>
    Public Module SynthesisBackend

        Private ReadOnly Gate As New Object
        Private m_current As IShiftSolver = New CpuShiftSolver()

        ''' <summary>当前后端。</summary>
        Public ReadOnly Property Current As IShiftSolver
            Get
                SyncLock Gate
                    Return m_current
                End SyncLock
            End Get
        End Property

        ''' <summary>注册一个后端（<c>Nothing</c> 等价于复位到 CPU）。</summary>
        Public Sub Register(solver As IShiftSolver)
            SyncLock Gate
                m_current = If(solver, New CpuShiftSolver())
            End SyncLock
        End Sub

        ''' <summary>复位到 CPU 后端。</summary>
        Public Sub Reset()
            Call Register(Nothing)
        End Sub

    End Module
End Namespace
