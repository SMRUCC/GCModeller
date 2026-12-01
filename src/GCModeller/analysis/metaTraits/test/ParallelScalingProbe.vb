' ============================================================================
' ParallelScalingProbe.vb
'
' 并行扩展性探针：把「训练一个表型」拆成各个基学习器，分别测量
'
'   1. 单个学习器串行重复 N 次的耗时（= 理论上可并行的总工作量）；
'   2. 同样 N 个任务用 Parallel.For 并行的耗时；
'   3. 每个学习器的单次 Fit 耗时（定位热点）。
'
' 这样可以判断阻碍扩展的到底是「哪个算法内核」，而不是靠猜。
' 运行：test.exe --only=scaling
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules

Friend Module ParallelScalingProbe

    Private Const GENOMES As Integer = 120
    Private Const DIMS As Integer = 1200
    Private Const TASKS As Integer = 16

    Public Sub Run()
        Dim before As Integer = Assert.Failures
        Dim report As New List(Of String)()

        Call Record(report, "cpu", $"{Environment.ProcessorCount} logical processors")

        Dim random As New Random(20261201)
        Dim names As String() = Enumerable.Range(1, DIMS).Select(Function(i) $"PF{i:00000}").ToArray()
        Dim x As Double()() = New Double(GENOMES - 1)() {}
        Dim y As Integer() = New Integer(GENOMES - 1) {}

        For i As Integer = 0 To GENOMES - 1
            Dim row As Double() = New Double(DIMS - 1) {}

            For j As Integer = 0 To DIMS - 1
                row(j) = If(random.NextDouble() < 0.25, Math.Round(random.NextDouble(), 3), 0.0R)
            Next

            y(i) = i Mod 2

            For j As Integer = 0 To 5
                row(j) = If(y(i) = 1, 1.0R, 0.0R)
            Next

            x(i) = row
        Next

        Dim classes As Double() = {0.0R, 1.0R}
        Dim specs As EnsembleLearnerSpec() = EnsembleLearnerFactory.CreateClassifiers(2, DIMS, compact:=True)

        Call Record(report, "learners", String.Join(", ", specs.Select(Function(s) s.Name)))

        ' ---- 单次 Fit 耗时 ----
        For Each spec As EnsembleLearnerSpec In specs
            Dim watch As Stopwatch = Stopwatch.StartNew()

            Try
                Call spec.Classifier.Fit(x, y, classes)
            Catch ex As Exception
                Call Record(report, $"fit-{spec.Name}", $"FAILED: {ex.Message}")
                Continue For
            End Try

            Call watch.Stop()
            Call Record(report, $"fit-{spec.Name}", $"{watch.ElapsedMilliseconds}ms")
        Next

        ' ---- 串行 vs 并行（每个学习器各跑 TASKS 次）----
        For Each spec As EnsembleLearnerSpec In specs
            Dim serialWatch As Stopwatch = Stopwatch.StartNew()

            For i As Integer = 0 To TASKS - 1
                Try
                    Call spec.Classifier.Fit(x, y, classes)
                Catch ex As Exception
                End Try
            Next

            Call serialWatch.Stop()

            Dim parallelWatch As Stopwatch = Stopwatch.StartNew()

            Call System.Threading.Tasks.Parallel.For(0, TASKS,
                Sub(i)
                    Try
                        Call spec.Classifier.Fit(x, y, classes)
                    Catch ex As Exception
                    End Try
                End Sub)

            Call parallelWatch.Stop()

            Dim speedup As Double = serialWatch.ElapsedMilliseconds / Math.Max(1.0R, parallelWatch.ElapsedMilliseconds)

            Call Record(report, $"scale-{spec.Name}",
                        $"serial={serialWatch.ElapsedMilliseconds}ms, parallel={parallelWatch.ElapsedMilliseconds}ms, " &
                        $"speedup={speedup:F2}x over {TASKS} tasks")
        Next

        ' ---- XGBoost：关闭其内部分块并行之后再看扩展性 ----
        ' SplitFinderBase 会用 minLength:=1 对每一个分裂点发起全核并行，
        ' 如果外层已经并行，内层就会造成线程超订
        Dim xgbSpec As EnsembleLearnerSpec = specs.First(Function(s) s.Name = "xgboost")
        Dim previousEnable As Boolean = Microsoft.VisualBasic.Math.SIMD.SimdParallel.Enable

        Try
            Microsoft.VisualBasic.Math.SIMD.SimdParallel.Enable = False

            Dim serial2 As Stopwatch = Stopwatch.StartNew()

            For i As Integer = 0 To TASKS - 1
                Call xgbSpec.Classifier.Fit(x, y, classes)
            Next

            Call serial2.Stop()

            Dim parallel2 As Stopwatch = Stopwatch.StartNew()

            Call System.Threading.Tasks.Parallel.For(0, TASKS,
                Sub(i)
                    Call xgbSpec.Classifier.Fit(x, y, classes)
                End Sub)

            Call parallel2.Stop()

            Call Record(report, "scale-xgboost(inner-off)",
                        $"serial={serial2.ElapsedMilliseconds}ms, parallel={parallel2.ElapsedMilliseconds}ms, " &
                        $"speedup={serial2.ElapsedMilliseconds / Math.Max(1.0R, parallel2.ElapsedMilliseconds):F2}x")
        Finally
            Microsoft.VisualBasic.Math.SIMD.SimdParallel.Enable = previousEnable
        End Try

        ' ---- 交叉验证加权（表型内最重的一环）----
        Dim learners As IClassifierLearner() = specs.Select(Function(s) s.Classifier).ToArray()
        Dim serialCv As Stopwatch = Stopwatch.StartNew()

        For i As Integer = 0 To 3
            Call EnsembleWeighting.EstimateClassifierWeights(learners, x, y, classes, 5, 42, degree:=1)
        Next

        Call serialCv.Stop()

        Dim parallelCv As Stopwatch = Stopwatch.StartNew()

        For i As Integer = 0 To 3
            Call EnsembleWeighting.EstimateClassifierWeights(learners, x, y, classes, 5, 42, degree:=4)
        Next

        Call parallelCv.Stop()

        Call Record(report, "cv-weighting",
                    $"serial={serialCv.ElapsedMilliseconds}ms, parallel(degree=4)={parallelCv.ElapsedMilliseconds}ms, " &
                    $"speedup={serialCv.ElapsedMilliseconds / Math.Max(1.0R, parallelCv.ElapsedMilliseconds):F2}x")

        ' ---- 特征展开（每表型一次）----
        Dim vectors As SupportVector() = BuildVectors(names, x, y)
        Dim expandSerial As Stopwatch = Stopwatch.StartNew()

        For i As Integer = 0 To 9
            Call EnsembleFeatureMatrix.ToMatrix(vectors, names)
        Next

        Call expandSerial.Stop()
        Call Record(report, "expand-rows", $"{expandSerial.ElapsedMilliseconds / 10}ms per ToMatrix({GENOMES}x{DIMS})")

        Call WriteReport(report)

        Call DebugAudit.Mark("case:parallel-scaling", If(Assert.Failures = before, "PASS", "records only"))
    End Sub

    Private Function BuildVectors(names As String(), x As Double()(), y As Integer()) As SupportVector()
        Dim vectors As New List(Of SupportVector)()

        For i As Integer = 0 To x.Length - 1
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To names.Length - 1
                If x(i)(j) <> 0 Then
                    profile(names(j)) = x(i)(j)
                End If
            Next

            vectors.Add(New SupportVector With {
                .id = $"g{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {{"probe", If(y(i) = 1, "true", "false")}}
            })
        Next

        Return vectors.ToArray()
    End Function

    Private Sub Record(report As List(Of String), name As String, value As String)
        Call report.Add($"{name}: {value}")
        Call Console.WriteLine($"[scaling] {name}: {value}")
        Call DebugAudit.Mark($"scaling:{name}", value)
    End Sub

    Private Sub WriteReport(report As List(Of String))
        Try
            Dim target As String = System.IO.Path.Combine(AppContext.BaseDirectory, "metaTraits_scaling_report.txt")

            Call System.IO.File.WriteAllLines(target, report)
            Call Console.WriteLine($"[scaling] report: {target}")
        Catch ex As Exception
            Call Console.WriteLine($"[scaling] can not write report: {ex.Message}")
        End Try
    End Sub

End Module
