Imports Microsoft.VisualBasic.Computing.ILCuda.GPUTensor
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow

Namespace Runtime

    ''' <summary>
    ''' Process-wide CUDA backend bridge for the FP32 AF3 reference path.
    ''' Registers <see cref="CudaTensorF"/> as the TensorF compute kernel when a CUDA device is available.
    ''' </summary>
    Public Module Af3CudaRuntime

        Private m_initialized As Boolean
        Private m_enabled As Boolean
        Private m_lastError As String

        Public ReadOnly Property IsInitialized As Boolean
            Get
                Return m_initialized
            End Get
        End Property

        Public ReadOnly Property IsEnabled As Boolean
            Get
                Return m_enabled
            End Get
        End Property

        Public ReadOnly Property LastError As String
            Get
                Return m_lastError
            End Get
        End Property

        ''' <summary>
        ''' Attempts to enable the CUDA FP32 TensorF backend. Returns False with <see cref="LastError"/>
        ''' populated when CUDA is unavailable; the CPU SIMD backend stays active in that case.
        ''' </summary>
        Public Function TryEnable() As Boolean
            If m_initialized Then Return m_enabled

            Try
                m_enabled = CudaTensorF.Register()
                If Not m_enabled Then
                    m_lastError = If(String.IsNullOrEmpty(CudaTensorF.LastError),
                        "CUDA device or compatible driver is unavailable", CudaTensorF.LastError)
                End If
            Catch ex As Exception
                m_enabled = False
                m_lastError = ex.Message
            End Try
            m_initialized = True
            Return m_enabled
        End Function

        Public Sub Disable()
            If Not m_initialized Then Return
            If m_enabled Then
                Try
                    CudaTensorF.Unregister()
                Catch
                End Try
            End If
            m_initialized = False
            m_enabled = False
        End Sub

    End Module

End Namespace
