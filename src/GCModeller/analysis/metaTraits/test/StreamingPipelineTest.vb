' ============================================================================
' StreamingPipelineTest.vb
'
' 流式训练 / 流式预测的回归用例：
'
'   1. TrainEach + ModelStoreWriter：每训练完一个表型立即落盘并释放，
'      因此「训练后常驻内存」不随表型数量线性增长（全量 2652 个表型的场景）。
'   2. LoadDirectory(lazy:=True) + PhenotypePredictor.PredictMany：
'      预测时「模型外层、基因组内层」，同一时刻只有一个模型驻留内存。
'   3. 懒加载与全量加载的预测结果必须逐条一致（模型格式与索引没有歧义）。
'
' 数据规模刻意做小（60 基因组 × 2000 维 × 24 表型），只验证内存与语义，
' 不对精度做严格断言。
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules

Friend Module StreamingPipelineTest

    Private Const N_GENOMES As Integer = 60
    Private Const DIMS As Integer = 2000
    Private Const N_TRAITS As Integer = 24
    Private Const FOLDS As Integer = 2
    ''' <summary>流式训练的常驻内存上限（不含数据集本身）</summary>
    Private Const STREAM_BUDGET As Long = 80L * 1024 * 1024

    Public Sub Run()
        Dim before As Integer = Assert.Failures
        Dim report As New List(Of String)()

        Call RunSafe("streaming-train", Sub() TestStreamingTraining(report))
        Call RunSafe("streaming-predict", Sub() TestStreamingPrediction(report))

        Call WriteReport(report)

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:streaming-pipeline", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
    End Sub

    Private Sub RunSafe(name As String, test As System.Action)
        Try
            Call test()
        Catch ex As Exception
            Dim trace As String = If(ex.StackTrace, "")
            Dim brief As String = trace.Substring(0, Math.Min(600, trace.Length))

            Call Assert.Test(False, $"{name}: {ex.GetType.Name}: {ex.Message} @ {brief}")
        End Try
    End Sub

    ''' <summary>
    ''' 流式训练：内存不随表型数量线性增长 + index.json 覆盖全部表型。
    ''' </summary>
    Private Sub TestStreamingTraining(report As List(Of String))
        Dim dataset As TraitTrainingSet = BuildDataset()
        Dim dims As Integer = dataset.embedding.GetDimensionCount()

        Call Record(report, "streaming-dataset",
                    $"{dataset.SampleCount()} samples, {dims} dims, {dataset.traits.Length} traits")

        Dim dir As String = Path.Combine(AppContext.BaseDirectory, "streaming_models")

        If Directory.Exists(dir) Then
            Call Directory.Delete(dir, True)
        End If

        Dim baseline As Long = GcBytes()
        Dim datasetBytes As Long = GcBytes() - baseline
        Dim writer As New ModelStoreWriter(dir, dataset.embedding, dataset.SampleCount(), verbose:=False)
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .Verbose = False,
            .Folds = FOLDS,
            .MinSamples = 8,
            .Compact = True,
            .Parallel = True,
            .MaxDegreeOfParallelism = 2,
            .LargeObjectHeapCompactionInterval = 8
        }
        Dim peaks As New List(Of Long)()

        ' 每 8 个表型采样一次堆内存：如果模型被累积，采样值会持续上升
        Call trainer.TrainEach(dataset, Sub(name, model)
                                                Call writer.Write(name, model)

                                                If writer.Count Mod 8 = 0 Then
                                                    Call peaks.Add(GcBytes())
                                                End If
                                            End Sub)

        Dim loader As ModelLoader = writer.Complete()
        Dim retained As Long = GcBytes() - baseline
        Dim growth As Long = If(peaks.Count > 1, peaks.Max() - peaks.Min(), 0)

        Call Record(report, "streaming-written", $"{writer.Count} models -> {dir}")
        Call Record(report, "streaming-retained", FormatBytes(retained))
        Call Record(report, "streaming-growth", FormatBytes(growth))
        Call Record(report, "streaming-store", FormatBytes(DirectoryBytes(dir)))

        Call Assert.AreEqual(N_TRAITS, writer.Count, "流式训练写入了全部表型")
        Call Assert.AreEqual(N_TRAITS, loader.Index.Length, "index.json 覆盖全部表型")

        ' 模型累积的话 24 个表型会多出上百 MB；流式写入之后堆增量应当很小
        Call Assert.Test(growth <= STREAM_BUDGET,
                         $"流式训练期间堆增量 {FormatBytes(growth)} <= {FormatBytes(STREAM_BUDGET)}")
        Call Assert.Test(retained - datasetBytes <= STREAM_BUDGET,
                         $"流式训练之后常驻 {FormatBytes(retained - datasetBytes)} <= {FormatBytes(STREAM_BUDGET)}")
    End Sub

    ''' <summary>
    ''' 懒加载 + PredictMany：结果与全量加载逐条一致。
    ''' </summary>
    Private Sub TestStreamingPrediction(report As List(Of String))
        Dim dir As String = Path.Combine(AppContext.BaseDirectory, "streaming_models")

        If Not File.Exists(Path.Combine(dir, ModelLoader.INDEX_FILE)) Then
            Call Assert.Test(False, "缺少上一次流式训练产出的模型仓库")
            Return
        End If

        Dim lazy As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False, lazy:=True)
        Dim eager As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False, lazy:=False)

        Call Assert.Test(lazy.Models.Count = 0, "懒加载模式不把模型读入内存")
        Call Assert.AreEqual(eager.Models.Count, lazy.ModelNames().Length, "懒加载索引与全量加载的模型数量一致")

        ' 用回归数据构造几个待预测基因组
        Dim profiles As New Dictionary(Of String, IDictionary(Of String, Double))()
        Dim random As New Random(20261201)

        For i As Integer = 0 To 9
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                profile($"PF{j + 1:00000}") = If(random.NextDouble() < 0.25, Math.Round(random.NextDouble(), 3), 0.0R)
            Next

            profiles($"probe_{i}") = profile
        Next

        Dim predictor As New PhenotypePredictor(lazy)
        Dim streamed As Dictionary(Of String, TraitPrediction()) = predictor.PredictMany(profiles)
        Dim reference As Dictionary(Of String, TraitPrediction()) = New PhenotypePredictor(eager).PredictMany(profiles)

        Call Assert.AreEqual(profiles.Count, streamed.Count, "批量预测覆盖全部基因组")
        Call Assert.AreEqual(eager.Models.Count, streamed("probe_0").Length, "每个基因组的预测结果覆盖全部表型")

        Dim compared As Integer = 0
        Dim mismatched As Integer = 0

        For Each name As String In profiles.Keys
            For i As Integer = 0 To streamed(name).Length - 1
                Dim a As TraitPrediction = streamed(name)(i)
                Dim b As TraitPrediction = reference(name)(i)

                If a Is Nothing OrElse b Is Nothing Then
                    Continue For
                End If

                compared += 1

                If Not String.Equals(a.predict, b.predict, StringComparison.OrdinalIgnoreCase) OrElse
                   Math.Abs(a.score - b.score) > 0.000001R Then

                    mismatched += 1
                End If
            Next
        Next

        Call Record(report, "streaming-compared", $"{compared} predictions compared, {mismatched} mismatched")
        Call Assert.Test(compared > 0, "确实比较了预测结果")
        Call Assert.AreEqual(0, mismatched, "懒加载与全量加载的预测结果完全一致")

        ' 单基因组路径也必须兼容懒加载
        Dim oneGenome As TraitPrediction() = New PhenotypePredictor(lazy).PredictAll(profiles("probe_0"))
        Dim blanks As Integer = oneGenome.Count(Function(p) p Is Nothing)

        Call Record(report, "streaming-single", $"{oneGenome.Length} predictions, {blanks} missing")
        Call Assert.AreEqual(eager.Models.Count, oneGenome.Length - blanks, "单基因组懒加载预测覆盖全部表型")
    End Sub

    ''' <summary>构造 24 个可分离二分类表型的合成数据集</summary>
    Private Function BuildDataset() As TraitTrainingSet
        Dim random As New Random(20261201)
        Dim names As String() = Enumerable.Range(1, DIMS).Select(Function(i) $"PF{i:00000}").ToArray()
        Dim traits As New List(Of PhenotypeTrait)()
        Dim signatures As New List(Of Integer())()

        For t As Integer = 0 To N_TRAITS - 1
            Dim offset As Integer = (t * 53) Mod (DIMS - 16)

            signatures.Add(Enumerable.Range(offset, 10).ToArray())
            traits.Add(New PhenotypeTrait With {
                .trait_name = $"stream_trait_{t}",
                .data_type = "boolean",
                .unit = "boolean",
                .group_1_category = "Streaming",
                .group_2_subcategory = "Pipeline"
            })
        Next

        Dim vectors As New List(Of SupportVector)()
        Dim energies As New List(Of Double())()

        For t As Integer = 0 To N_TRAITS - 1
            energies.Add(New Double(N_GENOMES - 1) {})
        Next

        For i As Integer = 0 To N_GENOMES - 1
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                profile(names(j)) = If(random.NextDouble() < 0.25, Math.Round(random.NextDouble(), 3), 0.0R)
            Next

            For t As Integer = 0 To N_TRAITS - 1
                energies(t)(i) = signatures(t).Sum(Function(j) profile(names(j)))
            Next

            vectors.Add(New SupportVector With {
                .id = $"genome_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String)()
            })
        Next

        For t As Integer = 0 To N_TRAITS - 1
            Dim sorted As Double() = energies(t).OrderBy(Function(x) x).ToArray()
            Dim median As Double = sorted(sorted.Length \ 2)
            Dim name As String = $"stream_trait_{t}"

            For i As Integer = 0 To N_GENOMES - 1
                vectors(i).labels(name) = If(energies(t)(i) > median, "true", "false")
            Next
        Next

        Dim embedding As New PfamEmbedding With {
            .dimensionNames = names,
            .encoding = PfamEncoding.NormalizedCount,
            .minGenomes = 1
        }
        Dim table As New ProblemTable With {
            .dimensionNames = names,
            .vectors = vectors.ToArray()
        }

        Return New TraitTrainingSet With {
            .embedding = embedding,
            .problems = table,
            .traits = traits.ToArray()
        }
    End Function

    Private Function GcBytes() As Long
        Call GC.Collect()
        Call GC.WaitForPendingFinalizers()
        Call GC.Collect()

        Return GC.GetTotalMemory(forceFullCollection:=False)
    End Function

    Private Function DirectoryBytes(dir As String) As Long
        If Not Directory.Exists(dir) Then
            Return 0
        End If

        Return Directory _
            .EnumerateFiles(dir, "*", SearchOption.AllDirectories) _
            .Sum(Function(f) New FileInfo(f).Length)
    End Function

    Private Function FormatBytes(bytes As Long) As String
        If bytes >= 1024L * 1024 Then
            Return $"{bytes / 1024.0R / 1024.0R:F2}MB"
        ElseIf bytes >= 1024 Then
            Return $"{bytes / 1024.0R:F2}KB"
        Else
            Return $"{bytes}B"
        End If
    End Function

    Private Sub Record(report As List(Of String), name As String, value As String)
        Call report.Add($"{name}: {value}")
        Call Console.WriteLine($"[streaming] {name}: {value}")
        Call DebugAudit.Mark($"streaming:{name}", value)
    End Sub

    Private Sub WriteReport(report As List(Of String))
        Try
            Dim target As String = Path.Combine(AppContext.BaseDirectory, "metaTraits_streaming_report.txt")

            Call System.IO.File.WriteAllLines(target, report)
            Call Console.WriteLine($"[streaming] report: {target}")
        Catch ex As Exception
            Call Console.WriteLine($"[streaming] can not write report: {ex.Message}")
        End Try
    End Sub

End Module
