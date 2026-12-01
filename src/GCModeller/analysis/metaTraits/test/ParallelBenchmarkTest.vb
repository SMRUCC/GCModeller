' ============================================================================
' ParallelBenchmarkTest.vb
'
' 多核利用率基准：
'
'   场景 A（表型多、表型小）：16 个表型 —— 并行度 = 表型数，走「表型级并行」
'   场景 B（表型少、需要内层并行）：4 个表型 —— 并行度被表型数限制，
'          此时应自动把剩余槽位交给「基学习器 / 交叉验证折」的内层并行
'
' 每个场景都比较 serial（MaxDegreeOfParallelism = 1）与 auto（= CPU 核数）：
'   1. 记录耗时、加速比、峰值工作集；
'   2. 断言两种模式产出的集成成员与预测类别一致（并行不改变语义）。
'
' 注意：libsvm 的概率标定（probA/probB）内部使用随机数，并行会改变随机数
' 的消费顺序，因此概率值允许存在差异；这里比较的是「成员结构」与「预测类别」。
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules

Friend Module ParallelBenchmarkTest

    ''' <summary>场景 A：表型数量 &gt; CPU 核数时的规模</summary>
    Private Const A_TRAITS As Integer = 16
    Private Const A_GENOMES As Integer = 120
    Private Const A_DIMS As Integer = 1200

    ''' <summary>场景 B：表型数量远小于 CPU 核数（触发内层并行）</summary>
    Private Const B_TRAITS As Integer = 4
    Private Const B_GENOMES As Integer = 100
    Private Const B_DIMS As Integer = 800

    Public Sub Run()
        Dim before As Integer = Assert.Failures
        Dim report As New List(Of String)()

        Call Record(report, "cpu", $"{Environment.ProcessorCount} logical processors")

        Call RunSafe("parallel-outer", Sub() Benchmark("A", A_TRAITS, A_GENOMES, A_DIMS, True, report))
        Call RunSafe("parallel-inner", Sub() Benchmark("B", B_TRAITS, B_GENOMES, B_DIMS, False, report))

        Call WriteReport(report)

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:parallel-benchmark", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
    End Sub

    Private Sub RunSafe(name As String, test As System.Action)
        Try
            Call test()
        Catch ex As Exception
            Dim trace As String = If(ex.StackTrace, "")
            Dim brief As String = trace.Substring(0, Math.Min(500, trace.Length))

            Call Assert.Test(False, $"{name}: {ex.GetType.Name}: {ex.Message} @ {brief}")
        End Try
    End Sub

    ''' <summary>
    ''' 同一数据集分别用 serial / auto 训练，比较耗时与结果一致性。
    ''' </summary>
    ''' <param name="expectSpeedup">是否对加速比做硬性断言</param>
    Private Sub Benchmark(tag As String, traitCount As Integer, genomes As Integer, dims As Integer,
                          expectSpeedup As Boolean, report As List(Of String))

        Dim dataset As TraitTrainingSet = BuildDataset(traitCount, genomes, dims, tag, seed:=20261201 + traitCount)
        Dim prepare As Stopwatch = Stopwatch.StartNew()
        Dim probe As Double()() = EnsembleFeatureMatrix.ToMatrix(
            dataset.problems.vectors, dataset.embedding.dimensionNames)

        Call prepare.Stop()

        ' 预热：让 JIT、类型初始化、线程池等一次性开销落在计时之外，
        ' 否则第一次（串行）测量总是偏慢，加速比会失真
        Call Warmup(dataset)

        Call Record(report, $"{tag}-dataset",
                    $"{traitCount} traits x {genomes} genomes x {dims} dims, " &
                    $"feature-matrix {prepare.ElapsedMilliseconds}ms")

        ' ---- serial ----
        Dim serialTrainer As New PhenotypeEnsembleTrainer With {
            .Verbose = False,
            .Folds = 2,
            .Compact = True,
            .Parallel = False,
            .MaxDegreeOfParallelism = 1
        }
        Dim gc0 As Integer = GC.CollectionCount(0)
        Dim gc2 As Integer = GC.CollectionCount(2)
        Dim serialWatch As Stopwatch = Stopwatch.StartNew()
        Dim serialModels As Dictionary(Of String, PhenotypeModel) = serialTrainer.TrainAll(dataset)

        Call serialWatch.Stop()

        Dim serialGc As String = $"gc0={GC.CollectionCount(0) - gc0}, gc2={GC.CollectionCount(2) - gc2}"

        ' ---- auto（CPU 核数）----
        Dim autoTrainer As New PhenotypeEnsembleTrainer With {
            .Verbose = False,
            .Folds = 2,
            .Compact = True,
            .Parallel = True,
            .MaxDegreeOfParallelism = 0
        }
        Dim total As Integer = autoTrainer.TotalParallelism(dataset)
        Dim effective As Integer = Nothing
        Dim innerDegree As Integer = Nothing

        Call TrainingParallelism.Plan(total, traitCount, effective, innerDegree, autoTrainer.TargetInnerDegree)
        Dim gc0b As Integer = GC.CollectionCount(0)
        Dim gc2b As Integer = GC.CollectionCount(2)
        Dim parallelWatch As Stopwatch = Stopwatch.StartNew()
        Dim parallelModels As Dictionary(Of String, PhenotypeModel) = autoTrainer.TrainAll(dataset)

        Call parallelWatch.Stop()

        Dim parallelGc As String = $"gc0={GC.CollectionCount(0) - gc0b}, gc2={GC.CollectionCount(2) - gc2b}"
        Dim speedup As Double = serialWatch.ElapsedMilliseconds / Math.Max(1.0R, parallelWatch.ElapsedMilliseconds)

        Call Record(report, $"{tag}-timing",
                    $"serial={serialWatch.ElapsedMilliseconds}ms ({serialGc}), " &
                    $"parallel={parallelWatch.ElapsedMilliseconds}ms ({parallelGc}), " &
                    $"speedup={speedup:F2}x (threads={total}, outer={effective}, inner={innerDegree})")

        ' ---- 语义一致性 ----
        Call Assert.AreEqual(serialModels.Count, parallelModels.Count, $"[{tag}] 表型数量一致")

        Dim memberMismatch As Integer = 0
        Dim classMismatch As Integer = 0

        For Each name As String In serialModels.Keys
            Dim a As PhenotypeModel = serialModels(name)
            Dim b As PhenotypeModel = Nothing

            If Not parallelModels.TryGetValue(name, b) Then
                memberMismatch += 1
                Continue For
            End If

            If Not SameStructure(a, b) Then
                memberMismatch += 1
            End If

            If Not SameClassLabels(a, b) Then
                classMismatch += 1
            End If
        Next

        Call Assert.AreEqual(0, memberMismatch, $"[{tag}] 集成成员结构一致（含失败成员）")
        Call Assert.AreEqual(0, classMismatch, $"[{tag}] 类别标签一致")

        ' ---- 预测一致性（类别层面）----
        Dim agreement As Double = PredictionAgreement(dataset, serialModels, parallelModels, probe)

        Call Record(report, $"{tag}-agreement", $"{agreement:P2}")
        Call Assert.Test(agreement >= 0.95R, $"[{tag}] 串行与并行的预测类别一致率 {agreement:P2} >= 95%")

        ' ---- 加速比 ----
        If expectSpeedup AndAlso Environment.ProcessorCount >= 4 Then
            Call Assert.Test(speedup >= 1.8R, $"[{tag}] 多核加速比 {speedup:F2}x >= 1.8x")
        End If

        ' ---- 逐表型内部并行也必须有确定性 ----
        If Not expectSpeedup Then
            Call Assert.Test(innerDegree > 1,
                             $"[{tag}] 表型数少于并行度时应当开启内层并行（inner={innerDegree}）")
        End If
    End Sub

    ''' <summary>
    ''' 预热：用同一个数据集的前两个表型各训练一次（串行 + 并行各一遍），
    ''' 把 JIT / 类型初始化 / 线程池扩容的一次性开销排除在计时之外。
    ''' </summary>
    Private Sub Warmup(dataset As TraitTrainingSet)
        Dim subset As New TraitTrainingSet With {
            .embedding = dataset.embedding,
            .problems = dataset.problems,
            .traits = dataset.traits.Take(2).ToArray()
        }

        If subset.traits.Length = 0 Then
            Return
        End If

        Call New PhenotypeEnsembleTrainer With {
            .Verbose = False,
            .Folds = 2,
            .Compact = True,
            .Parallel = False,
            .MaxDegreeOfParallelism = 1
        }.TrainAll(subset)

        Call New PhenotypeEnsembleTrainer With {
            .Verbose = False,
            .Folds = 2,
            .Compact = True,
            .Parallel = True,
            .MaxDegreeOfParallelism = 0
        }.TrainAll(subset)
    End Sub

    ''' <summary>比较两个模型的集成成员结构（算法名、顺序、成员数量）</summary>
    Private Function SameStructure(a As PhenotypeModel, b As PhenotypeModel) As Boolean
        If a Is Nothing OrElse b Is Nothing Then
            Return a Is b
        End If
        If a.IsTrained() <> b.IsTrained() Then
            Return False
        End If
        If Not a.IsTrained() Then
            Return True
        End If

        Dim ea As PhenotypeEnsemble = a.Ensemble
        Dim eb As PhenotypeEnsemble = b.Ensemble

        If ea Is Nothing OrElse eb Is Nothing Then
            Return ea Is eb
        End If

        Dim ma As EnsembleMember() = If(ea.Members, New EnsembleMember() {})
        Dim mb As EnsembleMember() = If(eb.Members, New EnsembleMember() {})

        If ma.Length <> mb.Length Then
            Return False
        End If

        For i As Integer = 0 To ma.Length - 1
            If Not String.Equals(ma(i).Algorithm, mb(i).Algorithm, StringComparison.Ordinal) Then
                Return False
            End If
        Next

        Return True
    End Function

    Private Function SameClassLabels(a As PhenotypeModel, b As PhenotypeModel) As Boolean
        If a Is Nothing OrElse b Is Nothing Then
            Return a Is b
        End If
        If a.Ensemble Is Nothing OrElse b.Ensemble Is Nothing Then
            Return a.Ensemble Is b.Ensemble
        End If

        Dim la As String() = a.Ensemble.ClassLabels
        Dim lb As String() = b.Ensemble.ClassLabels

        If la Is Nothing OrElse lb Is Nothing Then
            Return la Is lb
        End If

        Return la.SequenceEqual(lb)
    End Function

    ''' <summary>在同一批样本上比较两套模型的预测类别一致率</summary>
    Private Function PredictionAgreement(dataset As TraitTrainingSet,
                                         left As Dictionary(Of String, PhenotypeModel),
                                         right As Dictionary(Of String, PhenotypeModel),
                                         probe As Double()()) As Double

        Dim compared As Integer = 0
        Dim same As Integer = 0
        Dim embedding As PfamEmbedding = dataset.embedding

        For Each name As String In left.Keys
            Dim a As PhenotypeModel = left(name)
            Dim b As PhenotypeModel = Nothing

            If a Is Nothing OrElse Not a.IsTrained() Then
                Continue For
            End If
            If Not right.TryGetValue(name, b) OrElse b Is Nothing OrElse Not b.IsTrained() Then
                Continue For
            End If

            For i As Integer = 0 To probe.Length - 1
                Dim nodes As Microsoft.VisualBasic.MachineLearning.SVM.Node() = EnsembleFeatureMatrix.ToNodes(probe(i), 1)
                Dim pa As TraitPrediction = a.Predict(nodes)
                Dim pb As TraitPrediction = b.Predict(nodes)

                compared += 1

                If String.Equals(pa.predict, pb.predict, StringComparison.Ordinal) Then
                    same += 1
                End If
            Next
        Next

        If compared = 0 Then
            Return 0
        End If

        Return same / CDbl(compared)
    End Function

    ''' <summary>构造可分离的二分类合成数据集</summary>
    Private Function BuildDataset(traitCount As Integer, genomes As Integer, dims As Integer,
                                  tag As String, seed As Integer) As TraitTrainingSet
        Dim random As New Random(seed)
        Dim names As String() = Enumerable.Range(1, dims).Select(Function(i) $"PF{i:00000}").ToArray()
        Dim traits As New List(Of PhenotypeTrait)()
        Dim signatures As New List(Of Integer())()

        For t As Integer = 0 To traitCount - 1
            Dim offset As Integer = (t * 37) Mod (dims - 24)

            signatures.Add(Enumerable.Range(offset, 12).ToArray())
            traits.Add(New PhenotypeTrait With {
                .trait_name = $"bench_trait_{t}",
                .data_type = "boolean",
                .unit = "boolean",
                .group_1_category = "Benchmark",
                .group_2_subcategory = tag
            })
        Next

        Dim vectors As New List(Of SupportVector)()
        Dim energies As New List(Of Double())()

        For t As Integer = 0 To traitCount - 1
            energies.Add(New Double(genomes - 1) {})
        Next

        For i As Integer = 0 To genomes - 1
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To dims - 1
                profile(names(j)) = If(random.NextDouble() < 0.25, Math.Round(random.NextDouble(), 3), 0.0R)
            Next

            For t As Integer = 0 To traitCount - 1
                energies(t)(i) = signatures(t).Sum(Function(j) profile(names(j)))
            Next

            vectors.Add(New SupportVector With {
                .id = $"genome_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String)()
            })
        Next

        For t As Integer = 0 To traitCount - 1
            Dim sorted As Double() = energies(t).OrderBy(Function(x) x).ToArray()
            Dim median As Double = sorted(sorted.Length \ 2)
            Dim name As String = $"bench_trait_{t}"

            For i As Integer = 0 To genomes - 1
                vectors(i).labels(name) = If(energies(t)(i) > median, "true", "false")
            Next
        Next

        Return New TraitTrainingSet With {
            .embedding = New PfamEmbedding With {
                .dimensionNames = names,
                .encoding = PfamEncoding.NormalizedCount,
                .minGenomes = 1
            },
            .problems = New ProblemTable With {
                .dimensionNames = names,
                .vectors = vectors.ToArray()
            },
            .traits = traits.ToArray()
        }
    End Function

    Private Sub Record(report As List(Of String), name As String, value As String)
        Call report.Add($"{name}: {value}")
        Call Console.WriteLine($"[parallel] {name}: {value}")
        Call DebugAudit.Mark($"parallel:{name}", value)
    End Sub

    Private Sub WriteReport(report As List(Of String))
        Try
            Dim target As String = System.IO.Path.Combine(AppContext.BaseDirectory, "metaTraits_parallel_report.txt")

            Call System.IO.File.WriteAllLines(target, report)
            Call Console.WriteLine($"[parallel] report: {target}")
        Catch ex As Exception
            Call Console.WriteLine($"[parallel] can not write report: {ex.Message}")
        End Try
    End Sub

End Module
