Imports Microsoft.VisualBasic.Computing.ILCuda.Runtime
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports gpu = Microsoft.VisualBasic.Computing.ILCuda.GPUTensor

Namespace Cuda

    ''' <summary>
    ''' CUDA 后端的生命周期：注册内核源码 → 创建引擎 → 把 <see cref="GpuShiftSolver"/>
    ''' 挂到 <see cref="SynthesisBackend"/> 上；任何一步失败都整体回退到 CPU。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>为什么要单独一个程序集</b>：核心包 <c>CellularAI</c> 的定位是"纯 CPU、进程内、零 IO"，
    ''' 把 CUDA 依赖塞进去会让所有使用方被动拖上原生驱动与 NVRTC。因此这里只做适配，
    ''' 由宿主（R# 的 <c>VirtualCellular::gpu.enable()</c>）显式开启。
    ''' </para>
    ''' <para>
    ''' <b>内核来源</b>：<c>cellsynth.cu</c> 以嵌入资源的形式随 <c>ILCudaTensor</c> 分发，
    ''' 必须在 <see cref="CudaEngine.TryCreate"/> <b>之前</b> 注册进 NVRTC 编译单元，
    ''' 否则引擎里根本不存在 <c>tcSynth*</c> 这几个 kernel。
    ''' </para>
    ''' </remarks>
    Public Module CudaSynthesis

        Private ReadOnly Gate As New Object
        Private m_solver As GpuShiftSolver
        Private m_engine As CudaEngine
        Private m_error As String
        Private m_diagnostics As String() = {}
        Private ReadOnly m_missing As New List(Of String)

        ''' <summary>合成流程用到的 5 个内核（与 ILCudaTensor 的 KernelNames 保持一致）。</summary>
        Private ReadOnly KernelNames As String() = {
            "tcSynthCopulaQuantileF64Kernel",
            "tcSynthQuantileMassF64Kernel",
            "tcSynthWilcoxonZF64Kernel",
            "tcSynthShiftBisectF64Kernel",
            "tcSynthBurstF64Kernel"
        }

        ''' <summary>探测每个内核是否真的存在于已编译的模块里（缺失的会静默回落 CPU）。</summary>
        Private Sub ProbeKernels(engine As CudaEngine, missing As List(Of String))
            For Each name As String In KernelNames
                Dim kernel As CudaKernel = Nothing

                If Not engine.TryGetKernel(name, kernel) Then
                    Call missing.Add(name)
                End If
            Next
        End Sub

        ''' <summary>本次编译单元里缺失的内核名（空数组表示五个都在）。</summary>
        Public ReadOnly Property MissingKernels As String()
            Get
                SyncLock Gate
                    Return m_missing.ToArray
                End SyncLock
            End Get
        End Property

        ''' <summary>是否已经成功启用 GPU 后端。</summary>
        Public ReadOnly Property IsEnabled As Boolean
            Get
                SyncLock Gate
                    Return m_solver IsNot Nothing
                End SyncLock
            End Get
        End Property

        ''' <summary>最近一次失败的原因（成功时为 <c>Nothing</c>）。</summary>
        Public ReadOnly Property ErrorMessage As String
            Get
                SyncLock Gate
                    Return m_error
                End SyncLock
            End Get
        End Property

        ''' <summary>引擎创建过程的诊断输出（NVRTC 编译日志等）。</summary>
        Public ReadOnly Property Diagnostics As String()
            Get
                SyncLock Gate
                    Return m_diagnostics
                End SyncLock
            End Get
        End Property

        ''' <summary>
        ''' 启用 GPU 后端。返回 <c>False</c> 时调用方应当继续使用 CPU（不会抛异常）。
        ''' </summary>
        ''' <param name="deviceOrdinal">设备序号，默认 0</param>
        ''' <param name="nvrtcPath">可选的 NVRTC 目录；<c>Nothing</c> 表示自动探测</param>
        ''' <param name="imagePath">可选的预编译镜像（.cubin）路径</param>
        ''' <param name="minCells">
        ''' 盈亏平衡的"每基因合成细胞数"：小于它则整批交回 CPU。
        ''' <c>0</c> 表示使用经验值 <see cref="GpuShiftSolver.DefaultBreakEvenCells"/>(512)；
        ''' 传 <c>1</c> 可以强制走设备（用于对比测试）。
        ''' </param>
        Public Function Enable(Optional deviceOrdinal As Integer = 0,
                               Optional nvrtcPath As String = Nothing,
                               Optional imagePath As String = Nothing,
                               Optional minCells As Integer = 0) As Boolean
            SyncLock Gate
                If m_solver IsNot Nothing Then
                    Call SynthesisBackend.Register(m_solver)

                    Return True
                End If

                m_error = Nothing
                m_diagnostics = {}

                Try
                    ' 必须先注入内核源码，再创建引擎
                    Call Microsoft.VisualBasic.Computing.ILCuda.Kernels.KernelSources.Register(GetType(gpu.CellSynthesis).Assembly)

                    Dim options As New EngineOptions With {
                        .DeviceOrdinal = deviceOrdinal,
                        .NvrtcPath = nvrtcPath,
                        .ImagePath = imagePath,
                        .ForceImage = Not String.IsNullOrEmpty(imagePath)
                    }

                    Dim engine As CudaEngine = CudaEngine.TryCreate(options)

                    If engine Is Nothing Then
                        m_error = If(String.IsNullOrWhiteSpace(options.ErrorMessage), "cuda engine creation failed", options.ErrorMessage)
                        m_diagnostics = options.Diagnostics.ToArray

                        Return False
                    End If

                    ' 名字与 ILCudaTensor\GPUTensor\TensorKernels.vb 中的
                    ' TensorKernelNames.CellSynth* 一致（该类型是 Friend，这里只能用字面量）
                    Call m_missing.Clear()
                    Call ProbeKernels(engine, m_missing)

                    If m_missing.Contains("tcSynthShiftBisectF64Kernel") Then
                        m_error = "the cellular synthesis kernels (cellsynth.cu) are missing from the compiled module"
                        m_diagnostics = options.Diagnostics.ToArray

                        Return False
                    End If

                    m_engine = engine
                    m_solver = New GpuShiftSolver(engine) With {
                        .BreakEvenCells = If(minCells > 0, minCells, GpuShiftSolver.DefaultBreakEvenCells)
                    }
                    m_diagnostics = options.Diagnostics.ToArray

                    Call SynthesisBackend.Register(m_solver)

                    Return True
                Catch ex As Exception
                    m_error = ex.Message
                    m_diagnostics = {ex.ToString()}
                    Call SynthesisBackend.Reset()

                    Return False
                End Try
            End SyncLock
        End Function

        ''' <summary>关闭 GPU 后端并回到 CPU 求解。</summary>
        Public Sub Disable()
            SyncLock Gate
                m_solver = Nothing
                m_engine = Nothing

                Call SynthesisBackend.Reset()
            End SyncLock
        End Sub

        ''' <summary>一行状态摘要（供 R# 的 <c>gpu.status()</c> 打印）。</summary>
        Public Function Describe() As String
            SyncLock Gate
                If m_solver Is Nothing Then
                    Return $"cuda backend: disabled{If(String.IsNullOrEmpty(m_error), "", $" ({m_error})")}"
                End If

                Dim missing As String = If(m_missing.Count = 0, "", $"; missing kernel(s): {String.Join(", ", m_missing)}")

                Return $"cuda backend: enabled (break-even {m_solver.BreakEvenCells} cell(s)), {m_solver.Describe()}{missing}"
            End SyncLock
        End Function

    End Module
End Namespace
