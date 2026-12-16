Imports Microsoft.VisualBasic.Computing.ILCuda.Math
Imports Microsoft.VisualBasic.Computing.ILCuda.Runtime
Imports Microsoft.VisualBasic.Computing.ILCuda.Runtime.CudaEngine
Imports Microsoft.VisualBasic.Math.SIMD
Imports std = System.Math

Namespace ProteinStructure

    ''' <summary>
    ''' Optional CUDA acceleration for the O(N^2) C-alpha distance matrix.
    ''' The matrix is computed as G = X * X^T followed by
    ''' d2(i,j) = G(i,i) + G(j,j) - 2 G(i,j). If no CUDA device is present
    ''' the same routine falls back to the SIMD + parallel CPU implementation.
    ''' </summary>
    Public Module GpuDistanceEngine

        Private device As CudaEngine
        Private initialised As Boolean
        Private lastError As String

        Public ReadOnly Property IsAvailable As Boolean
            Get
                Call EnsureDevice()

                Return device IsNot Nothing
            End Get
        End Property

        Public ReadOnly Property ErrorMessage As String
            Get
                Call EnsureDevice()

                Return lastError
            End Get
        End Property

        Private Sub EnsureDevice()
            If initialised Then
                Return
            End If

            initialised = True

            Try
                Dim options As New EngineOptions()
                device = CudaEngine.TryCreate(options)

                If device Is Nothing Then
                    lastError = If(options.ErrorMessage, "no CUDA device was detected")
                End If
            Catch ex As Exception
                device = Nothing
                lastError = ex.Message
            End Try
        End Sub

        ''' <summary>
        ''' Compute the row-major squared distance matrix on the GPU.
        ''' Returns Nothing when CUDA is unavailable or the kernel fails.
        ''' </summary>
        Public Function TrySquaredDistanceMatrix(coordinates As Double(), n As Integer) As Double()
            If Not IsAvailable Then
                Return Nothing
            End If

            Try
                Dim xyz(n * 3 - 1) As Double
                Dim transposed(3 * n - 1) As Double

                For i As Integer = 0 To n - 1
                    xyz(i * 3) = coordinates(i * 3)
                    xyz(i * 3 + 1) = coordinates(i * 3 + 1)
                    xyz(i * 3 + 2) = coordinates(i * 3 + 2)
                    transposed(i) = xyz(i * 3)
                    transposed(n + i) = xyz(i * 3 + 1)
                    transposed(2 * n + i) = xyz(i * 3 + 2)
                Next

                Dim gram As Double() = GpuBlas.Gemm(device, xyz, transposed, n, n, 3)
                Dim matrix(n * n - 1) As Double

                For i As Integer = 0 To n - 1
                    Dim diagonalI As Double = gram(i * n + i)

                    For j As Integer = 0 To n - 1
                        matrix(i * n + j) = std.Max(0.0,
                            diagonalI + gram(j * n + j) - 2.0 * gram(i * n + j))
                    Next
                Next

                Return matrix
            Catch ex As Exception
                lastError = ex.Message
                Return Nothing
            End Try
        End Function

        ''' <summary>
        ''' CPU fallback using the SIMD parallel framework of sciBASIC#.
        ''' </summary>
        Public Function CpuSquaredDistanceMatrix(coordinates As Double(), n As Integer) As Double()
            Dim matrix(n * n - 1) As Double

            Call SimdParallel.ForEachRow(n,
                Sub(i)
                    Dim a As Integer = i * 3
                    Dim xi As Double = coordinates(a)
                    Dim yi As Double = coordinates(a + 1)
                    Dim zi As Double = coordinates(a + 2)

                    For j As Integer = 0 To n - 1
                        Dim b As Integer = j * 3
                        Dim dx As Double = xi - coordinates(b)
                        Dim dy As Double = yi - coordinates(b + 1)
                        Dim dz As Double = zi - coordinates(b + 2)
                        matrix(i * n + j) = dx * dx + dy * dy + dz * dz
                    Next
                End Sub, minLength:=32)

            Return matrix
        End Function

        ''' <summary>
        ''' Squared distance matrix, GPU when possible and CPU otherwise.
        ''' </summary>
        Public Function SquaredDistanceMatrix(coordinates As Double(), n As Integer) As Double()
            Dim gpu As Double() = TrySquaredDistanceMatrix(coordinates, n)

            Return If(gpu, CpuSquaredDistanceMatrix(coordinates, n))
        End Function
    End Module
End Namespace
