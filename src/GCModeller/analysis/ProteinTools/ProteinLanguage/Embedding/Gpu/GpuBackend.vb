Imports ILCudaRuntime = Microsoft.VisualBasic.Computing.ILCuda.Runtime
Imports GpuTensor = Microsoft.VisualBasic.Computing.ILCuda.GPUTensor
Imports tf = Microsoft.VisualBasic.MachineLearning.TensorFlow

''' <summary>
''' 把 TensorFlow 的计算后端切换到 ILCuda 的 CudaTensor；不可用时保持 SIMD 并返回失败原因。
''' </summary>
Public Module GpuBackend

    Private _enabled As Boolean

    Public ReadOnly Property IsEnabled As Boolean
        Get
            Return _enabled
        End Get
    End Property

    Public ReadOnly Property BackendName As String
        Get
            Return tf.Tensor.computeKernel.GetType().Name
        End Get
    End Property

    Public ReadOnly Property LastError As String
        Get
            Return _lastError
        End Get
    End Property

    Private _lastError As String

    ''' <summary>尝试启用 CUDA 后端；失败时保持 SIMD，不抛异常。</summary>
    Public Function TryEnable(Optional device As Integer = 0, Optional cacheBytes As Long = 0) As Boolean
        If _enabled Then Return True

        Dim options As New ILCudaRuntime.EngineOptions With {.DeviceOrdinal = device}
        Dim ok As Boolean = GpuTensor.CudaTensor.Register(options, cacheBytes, useFp32Gemm:=True, registerFloat:=True)

        _lastError = GpuTensor.CudaTensor.LastError
        _enabled = ok

        Return ok
    End Function

    ''' <summary>
    ''' 把 CUDA 激活逻辑注册到 TensorFlow 程序集的 <c>tf.MixedPrecisionGemm</c>，
    ''' 使热点 FP32 GEMM 在首次调用时自动尝试启用 CUDA 后端。
    ''' </summary>
    Public Sub RegisterMixedPrecisionHook()
        tf.MixedPrecisionGemm.GpuBackendInitializer = Function() TryEnable()
    End Sub

    ''' <summary>还原 SIMD CPU 后端。</summary>
    Public Sub Disable()
        If Not _enabled Then Return

        Call GpuTensor.CudaTensor.Unregister()
        _enabled = False
    End Sub

End Module

