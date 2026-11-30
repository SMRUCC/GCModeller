Imports Microsoft.VisualBasic.Computing.ILCuda.Runtime
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports gpu = Microsoft.VisualBasic.Computing.ILCuda.GPUTensor
Imports std = System.Math

Namespace Cuda

    ''' <summary>
    ''' GPU 后端：把一个批次（同一 copula 相关系数）整体下发给
    ''' <c>cellsynth.cu</c> 的 <c>copula 分位</c> + <c>平移二分</c> 两个内核。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>批量化边界</b>：内核要求整批共享同一个相关系数。上层的 r 搜索正好是"分桶"的
    ''' （r=0 一批、过冲修复每个候选一批、二分每轮按 mid 分桶），因此每一桶就是一次下发，
    ''' 基因数从"上百个逐次调用"压缩到"每轮一次调用"。
    ''' </para>
    ''' <para>
    ''' <b>不收敛的基因回到 CPU</b>：CPU 路径在"平移打到区间上界仍达不到目标"时还有一层<b>稀疏化回退</b>
    ''' （把质量压到少数细胞上来继续抬 z），内核没有实现这一步。因此这里对
    ''' <c>|z − target|</c> 超过松弛容差的基因，用 <see cref="CpuShiftSolver"/> 单基因重解，
    ''' 保证"该收敛的一定收敛、该稀疏化的一定稀疏化"。
    ''' </para>
    ''' <para>
    ''' <b>显存边界</b>：对照谱表是 <c>G × m × 4</c> 字节，整批一次上传在有上万基因、
    ''' 上千对照细胞时会到 GB 级，因此按字节预算分块（默认 192 MB/块）。
    ''' </para>
    ''' </remarks>
    Public NotInheritable Class GpuShiftSolver
        Implements IShiftSolver

        ''' <summary>一次上传的对照谱字节预算。</summary>
        Public Const MaxChunkBytes As Long = 192L * 1024 * 1024

        ''' <summary>低于该元素数（基因数 × 细胞数）直接用 CPU，不值得付设备往返。</summary>
        Public Const MinGpuElements As Long = 262144

        ''' <summary>
        ''' 每个基因的合成细胞数低于该值时直接用 CPU。
        ''' </summary>
        ''' <remarks>
        ''' 内层工作量正比于"细胞数"，而每次下发的设备往返（对照谱上传 + 计数回拷）
        ''' 正比于"基因数 × 对照细胞数"。本机实测（4000 基因 / 300 对照细胞）：
        ''' 200 个合成细胞时 GPU 约 1000 ms、24 线程 CPU 约 530 ms；细胞数越大 GPU 越占优。
        ''' 因此默认 512 作为经验盈亏平衡点，可用 <c>gpu.enable(min_cells=...)</c> 覆盖。
        ''' </remarks>
        Public Const DefaultBreakEvenCells As Integer = 512

        ''' <summary>本次运行的盈亏平衡细胞数（低于它整批交回 CPU）。</summary>
        Public Property BreakEvenCells As Integer = DefaultBreakEvenCells

        ''' <summary>
        ''' 对照细胞数上限：超过它就整批交回 CPU。
        ''' </summary>
        ''' <remarks>
        ''' 注入外部上下文（例如 4 万多个细胞）时，每批都要把 <c>基因数 × 对照细胞数</c> 的
        ''' 对照谱上传到设备，单次可达 GB 级；而内层收益只与"合成细胞数"成正比。
        ''' 因此在对照侧过大时 GPU 必然亏，直接走 CPU。
        ''' </remarks>
        Public Property MaxControlCells As Integer = 4096

        ''' <summary>判断"平移已经贴到区间上界"的容差。</summary>
        Public Const UpperEpsilon As Double = 1.0E-9

        Private ReadOnly m_engine As CudaEngine
        Private ReadOnly m_cpu As New CpuShiftSolver
        Private m_batches As Integer
        Private m_fallbacks As Integer

        Public Sub New(engine As CudaEngine)
            If engine Is Nothing Then
                Throw New ArgumentNullException(NameOf(engine))
            End If

            m_engine = engine
        End Sub

        Public ReadOnly Property Name As String Implements IShiftSolver.Name
            Get
                Return "cuda"
            End Get
        End Property

        Public ReadOnly Property IsAccelerated As Boolean Implements IShiftSolver.IsAccelerated
            Get
                Return True
            End Get
        End Property

        ''' <summary>已下发的内核批次数。</summary>
        Public ReadOnly Property Batches As Integer
            Get
                Return m_batches
            End Get
        End Property

        ''' <summary>因不收敛而回落到 CPU 重解的基因数。</summary>
        Public ReadOnly Property Fallbacks As Integer
            Get
                Return m_fallbacks
            End Get
        End Property

        Public Function Describe() As String
            Return $"{Batches} kernel batch(es), {Fallbacks} cpu fallback gene(s)"
        End Function

        Public Function Solve(request As ShiftBatchRequest) As ShiftBatchResult Implements IShiftSolver.Solve
            If request Is Nothing Then
                Throw New ArgumentNullException(NameOf(request))
            End If

            Dim indices As Integer() = request.Indices

            If indices Is Nothing OrElse indices.Length = 0 Then
                Return New ShiftBatchResult With {
                    .Counts = New Double(-1)() {},
                    .Z = New Double(-1) {},
                    .Cpm = New Double(-1) {},
                    .Backend = Name
                }
            End If

            Dim n As Integer = request.CellCount
            Dim m As Integer = request.Spectra(indices(0)).Length

            If n = 0 OrElse m = 0 Then
                Return m_cpu.Solve(request)
            End If

            ' 小批次不值得付内核启动与传输的开销（r 二分后期会分裂出只有几个基因的桶）
            If CLng(indices.Length) * n < MinGpuElements Then
                Return m_cpu.Solve(request)
            End If

            ' 合成细胞数太少时，设备往返的开销盖过内层的计算收益（见 BreakEvenCells 的实测说明）
            If n < BreakEvenCells Then
                Return m_cpu.Solve(request)
            End If

            ' 对照侧太大时，每批上传的对照谱会到 GB 级
            If m > MaxControlCells Then
                Return m_cpu.Solve(request)
            End If

            Dim counts(indices.Length - 1)() As Double
            Dim zs(indices.Length - 1) As Double
            Dim cpms(indices.Length - 1) As Double
            Dim fallback As New List(Of Integer)

            Dim perChunk As Integer = std.Max(1, CInt(MaxChunkBytes \ std.Max(CLng(m) * 4L, 1L)))
            Dim start As Integer = 0

            While start < indices.Length
                Dim len As Integer = std.Min(perChunk, indices.Length - start)

                Call SolveChunk(request, indices, start, len, n, m, counts, zs, cpms, fallback)

                start += len
            End While

            For Each pos As Integer In fallback
                Dim one(0) As Integer

                one(0) = indices(pos)

                Dim retry As New ShiftBatchRequest With {
                    .Indices = one,
                    .Correlation = request.Correlation,
                    .Totals = request.Totals,
                    .Targets = request.Targets,
                    .Noise = request.Noise,
                    .CellCount = n,
                    .LibraryRank = request.LibraryRank,
                    .Libraries = request.Libraries,
                    .Spectra = request.Spectra,
                    .TieSums = request.TieSums,
                    .Kernel = request.Kernel,
                    .MaxDegreeOfParallelism = 1
                }

                Dim solved As ShiftBatchResult = m_cpu.Solve(retry)

                counts(pos) = solved.Counts(0)
                zs(pos) = solved.Z(0)
                cpms(pos) = solved.Cpm(0)
            Next

            m_fallbacks += fallback.Count

            Return New ShiftBatchResult With {
                .Counts = counts,
                .Z = zs,
                .Cpm = cpms,
                .Backend = Name
            }
        End Function

        ''' <summary>把 <c>[start, start+len)</c> 这一段基因整体下发给 GPU。</summary>
        Private Sub SolveChunk(request As ShiftBatchRequest, indices As Integer(), start As Integer, len As Integer,
                               n As Integer, m As Integer,
                               counts As Double()(), zs As Double(), cpms As Double(), fallback As List(Of Integer))
            Dim ctrl(len * m - 1) As Single
            Dim e0(len * n - 1) As Double
            Dim totals(len - 1) As Long
            Dim targets(len - 1) As Double
            Dim tie(len - 1) As Double

            For k As Integer = 0 To len - 1
                Dim j As Integer = indices(start + k)
                Dim spectrum As Single() = request.Spectra(j)

                Call Array.Copy(spectrum, 0, ctrl, k * m, m)

                Dim noise As Double() = request.Noise(j)

                Call Array.Copy(noise, 0, e0, k * n, n)

                totals(k) = CLng(std.Round(request.Totals(j), MidpointRounding.AwayFromZero))
                targets(k) = request.Targets(j)
                tie(k) = request.TieSums(j)
            Next

            Dim quantiles As gpu.CopulaResult = gpu.CellSynthesis.CopulaQuantiles(
                m_engine, e0, request.LibraryRank, request.Correlation, len, n)

            Dim bisect As gpu.BisectResult = gpu.CellSynthesis.ShiftBisect(
                m_engine, ctrl, tie, quantiles.Quantiles, quantiles.Ordering, request.Libraries,
                totals, targets, len, n, m, request.Kernel.NTop,
                request.Kernel.Iterations, request.Kernel.Tolerance,
                request.Kernel.Lower, request.Kernel.Upper)

            m_batches += 1

            For k As Integer = 0 To len - 1
                Dim pos As Integer = start + k
                Dim row(n - 1) As Double

                For c As Integer = 0 To n - 1
                    row(c) = bisect.Counts(k * n + c)
                Next

                counts(pos) = row
                zs(pos) = bisect.Z(k)
                cpms(pos) = QuantileBuilder.MeanCpm(row, request.Libraries)

                ' 只有"平移贴到上界仍达不到目标"的基因才需要 CPU 的稀疏化回退
                ' （这正是 CPU 路径进入 SparseFallback 的判据）
                If bisect.Shift(k) >= request.Kernel.Upper - UpperEpsilon AndAlso
                    bisect.Z(k) < targets(k) - request.Kernel.Tolerance Then

                    Call fallback.Add(pos)
                End If
            Next
        End Sub

    End Class
End Namespace
