Namespace Synthesis

    ''' <summary>
    ''' CPU 后端：批内<b>按基因并行</b>（每线程一个 <see cref="Workspace"/>），
    ''' 调 <see cref="QuantileBuilder"/> + <see cref="BlockSolver.SolveShiftInto"/>。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 批内每个基因互相独立，且只写自己那一项结果，因此并行是安全的；
    ''' 逐基因内部（平移二分、稀疏回退）仍然是串行求解，与控制流一一对应。
    ''' </para>
    ''' <para>
    ''' 并行规模低于阈值（默认 8 个基因）时直接在调用线程上跑，避免线程池调度开销。
    ''' </para>
    ''' </remarks>
    Public NotInheritable Class CpuShiftSolver
        Implements IShiftSolver

        ''' <summary>触发并行的最小基因数。</summary>
        Public Const ParallelThreshold As Integer = 8

        Public ReadOnly Property Name As String Implements IShiftSolver.Name
            Get
                Return "cpu"
            End Get
        End Property

        Public ReadOnly Property IsAccelerated As Boolean Implements IShiftSolver.IsAccelerated
            Get
                Return False
            End Get
        End Property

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
            Dim counts(indices.Length - 1)() As Double
            Dim zs(indices.Length - 1) As Double
            Dim cpms(indices.Length - 1) As Double
            Dim correlation As Double = request.Correlation

            Dim body As Action(Of Integer, Integer) =
                Sub(start, ends)
                    Dim ws As New Workspace

                    For k As Integer = start To ends - 1
                        Dim j As Integer = indices(k)
                        Dim spectrum As Single() = request.Spectra(j)

                        Call ws.Ensure(n, spectrum.Length)

                        Call QuantileBuilder.QuantilesInto(ws, request.Noise(j), request.LibraryRank,
                                                           correlation, ws.Quantiles, ws.Ordering)

                        Dim countsJ(n - 1) As Double

                        zs(k) = BlockSolver.SolveShiftInto(ws, ws.Quantiles, ws.Ordering, spectrum,
                                                           request.TieSums(j), request.Libraries,
                                                           request.Totals(j), request.Targets(j),
                                                           request.Kernel, countsJ)

                        counts(k) = countsJ
                        cpms(k) = QuantileBuilder.MeanCpm(countsJ, request.Libraries)
                    Next
                End Sub

            If request.MaxDegreeOfParallelism = 1 OrElse indices.Length < ParallelThreshold Then
                Call body(0, indices.Length)
            Else
                Dim options As New System.Threading.Tasks.ParallelOptions()

                If request.MaxDegreeOfParallelism > 1 Then
                    options.MaxDegreeOfParallelism = request.MaxDegreeOfParallelism
                End If

                ' 分块下发：块大小取"每线程 4 块"，块内串行复用同一个工作区
                Dim workers As Integer = If(request.MaxDegreeOfParallelism > 1,
                                            request.MaxDegreeOfParallelism,
                                            Environment.ProcessorCount)
                Dim chunk As Integer = System.Math.Max(ParallelThreshold,
                                                       indices.Length \ System.Math.Max(workers * 4, 1))
                Dim chunks As Integer = (indices.Length + chunk - 1) \ chunk

                Call System.Threading.Tasks.Parallel.For(0, chunks, options,
                    Sub(c)
                        Dim start As Integer = c * chunk
                        Dim ends As Integer = System.Math.Min(start + chunk, indices.Length)

                        Call body(start, ends)
                    End Sub)
            End If

            Return New ShiftBatchResult With {
                .Counts = counts,
                .Z = zs,
                .Cpm = cpms,
                .Backend = Name
            }
        End Function

    End Class
End Namespace
