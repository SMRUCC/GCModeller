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
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Data.Framework
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules
Imports SMRUCC.genomics.ProteinModel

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
        Call RunSafe("counts-ingest", Sub() TestCountsIngest(report))

        Call WriteReport(report)

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:streaming-pipeline", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
    End Sub

    ''' <summary>
    ''' Pfam 计数流式读取（<see cref="PfamEmbedding.LoadCounts"/>）与旧的
    ''' 「蛋白质组 -&gt; CountDomains」路径必须完全等价，且基于计数的
    ''' <see cref="TraitProblemBuilder.Build"/> 重载产出的特征向量必须逐位一致。
    ''' </summary>
    Private Sub TestCountsIngest(report As List(Of String))
        Dim source As String = "K:\cultral_medium\bacterials"

        If Not Directory.Exists(source) Then
            Call Record(report, "counts-ingest", $"SKIPPED (missing '{source}')")
            Return
        End If

        ' 只挑 3 个基因组做等价性校验（真实目录有 1000+ 个，不适合放进单元测试）
        Dim sample As String() = Directory.GetDirectories(source).OrderBy(Function(d) d).Take(3).ToArray()

        If sample.Length = 0 Then
            Call Record(report, "counts-ingest", "SKIPPED (no genome directory)")
            Return
        End If

        Dim workdir As String = Path.Combine(AppContext.BaseDirectory, "counts_ingest")

        If Directory.Exists(workdir) Then
            Call Directory.Delete(workdir, True)
        End If

        Dim legacy As New Dictionary(Of String, Dictionary(Of String, Integer))()
        Dim proteomes As New Dictionary(Of String, PfamString())()

        For Each genomeDir As String In sample
            Dim name As String = System.IO.Path.GetFileName(genomeDir)
            Dim sourceFile As String = Nothing

            For Each candidate As String In {"pfam_annotation.csv", "Pfam.csv"}
                Dim candidatePath As String = System.IO.Path.Combine(genomeDir, candidate)

                If System.IO.File.Exists(candidatePath) Then
                    sourceFile = candidatePath

                    Exit For
                End If
            Next

            If sourceFile Is Nothing Then
                Continue For
            End If

            Dim target As String = System.IO.Path.Combine(workdir, name)

            Call System.IO.Directory.CreateDirectory(target)
            Call System.IO.File.Copy(sourceFile, System.IO.Path.Combine(target, "pfam_annotation.csv"))

            ' 旧路径：整份蛋白质组载入内存之后统一计数
            Dim loaded As PfamString() = System.IO.Path _
                .Combine(target, "pfam_annotation.csv") _
                .LoadCsv(Of PfamString)(mute:=True) _
                .ToArray

            proteomes(name) = loaded
            legacy(name) = PfamEmbedding.CountDomains(loaded)
        Next

        Dim streamed As ProfileMatrix = PfamEmbedding.LoadCounts(workdir)

        Call Assert.AreEqual(legacy.Count, streamed.size, "流式读取覆盖全部基因组")

        Dim dims As Integer = 0

        For Each name As String In legacy.Keys
            Dim expected As Dictionary(Of String, Integer) = legacy(name)
            Dim actual As Dictionary(Of String, Integer) = Nothing

            Call Assert.Test(streamed.TryGetValue(name, actual), $"流式读取产出了基因组 {name} 的计数")

            If actual Is Nothing Then
                Continue For
            End If

            Call Assert.AreEqual(expected.Count, actual.Count, $"基因组 {name} 的 PF 种类数量一致")

            Dim mismatch As Integer = 0

            For Each item As KeyValuePair(Of String, Integer) In expected
                Dim value As Integer = 0

                If Not actual.TryGetValue(item.Key, value) OrElse value <> item.Value Then
                    mismatch += 1
                End If
            Next

            Call Assert.AreEqual(0, mismatch, $"基因组 {name} 的 PF 计数逐项一致")

            dims = Math.Max(dims, expected.Count)
        Next

        ' 词表：从计数构建与从蛋白质组构建必须一致
        Dim names As String() = legacy.Keys.ToArray
        Dim countsOnly As New ProfileMatrix()

        For Each name As String In names
            Call countsOnly.Add(name, legacy(name))
        Next

        Dim fromCounts As PfamEmbedding = PfamEmbedding.BuildVocabularyFromCounts(countsOnly, 1, PfamEncoding.NormalizedCount)
        Dim fromProteins As PfamEmbedding = PfamEmbedding.BuildVocabulary(proteomes, 1, PfamEncoding.NormalizedCount)

        Call Assert.Test(fromCounts.GetDimensionCount() > 0, "从计数构建的词表非空")
        Call Assert.AreEqual(fromProteins.GetDimensionCount(), fromCounts.GetDimensionCount(), "计数词表与蛋白质组词表维度一致")
        Call Assert.Test(fromCounts.dimensionNames.SequenceEqual(fromProteins.dimensionNames), "计数词表与蛋白质组词表内容一致")
        Call Record(report, "counts-ingest", $"{streamed.size} genomes, {fromCounts.GetDimensionCount()} pfam dims (max {dims}/genome)")

        ' 训练集装配：两个重载在同样的输入下必须产出完全相同的特征
        Dim traits As PhenotypeTrait() = {
            New PhenotypeTrait With {
                .trait_name = "counts_demo", .data_type = "boolean", .unit = "boolean",
                .group_1_category = "Counts", .group_2_subcategory = "Ingest"
            }
        }
        Dim annotations As New List(Of TraitAnnotation)()

        For i As Integer = 0 To names.Length - 1
            Call annotations.Add(New TraitAnnotation With {
                .taxon_name = names(i),
                .trait_name = "counts_demo",
                .consensus_value = If(i Mod 2 = 0, "true", "false"),
                .total_observations = 1
            })
        Next

        Dim byCounts As TraitTrainingSet = TraitProblemBuilder.Build(annotations, countsOnly, traits, fromCounts)
        Dim byProteins As TraitTrainingSet = TraitProblemBuilder.Build(annotations, proteomes, traits, fromCounts)

        Call Record(report, "counts-vectors",
                    $"counts-path={byCounts.SampleCount()} samples, proteins-path={byProteins.SampleCount()} samples")
        Call Assert.AreEqual(byProteins.SampleCount(), byCounts.SampleCount(), "两条装配路径的样本数量一致")

        ' 蛋白质组为空时旧路径会丢弃该基因组，这里只比较共同存在的样本
        For Each vector As SupportVector In byCounts.problems.vectors
            Dim other As SupportVector = byProteins.problems.vectors.FirstOrDefault(Function(v) v.id = vector.id)

            If other Is Nothing Then
                Continue For
            End If

            Dim delta As Double = fromCounts.dimensionNames _
                .Sum(Function(id) Math.Abs(If(vector.Properties.ContainsKey(id), vector.Properties(id), 0.0R) -
                                           If(other.Properties.ContainsKey(id), other.Properties(id), 0.0R)))

            Call Assert.Test(delta <= 0.000000001R, $"样本 {vector.id} 的特征向量一致（delta={delta:G6}）")
        Next

        Call Directory.Delete(workdir, True)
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

        ' 训练开始前词表与索引就必须已经落盘：中断之后仓库仍然可加载
        Call Assert.Test(File.Exists(Path.Combine(dir, ModelLoader.VOCABULARY_FILE)),
                         "写入器构造时就写出了 pfam_vocabulary.json")
        Call Assert.Test(File.Exists(Path.Combine(dir, ModelLoader.INDEX_FILE)),
                         "写入器构造时就写出了 index.json")
        Call Assert.AreEqual(0, ModelLoader.LoadIndex(dir).models.Length, "初始索引为空")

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
        Dim flushed As New List(Of Integer)()

        ' 每 8 个表型采样一次堆内存：如果模型被累积，采样值会持续上升；
        ' 同时逐个核对磁盘上的索引已经包含刚完成的表型
        Call trainer.TrainEach(dataset, Sub(name, model)
                                                Call writer.Write(name, model)

                                                Dim store As ModelStoreIndex = ModelLoader.LoadIndex(dir)

                                                Call flushed.Add(If(store Is Nothing, -1, store.models.Length))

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
        Call Assert.AreEqual(N_TRAITS, flushed.Count, "每个完成的表型都触发了一次索引刷新")
        Call Assert.Test(Enumerable.Range(0, N_TRAITS).All(Function(i) flushed(i) = i + 1),
                         $"磁盘索引逐条递增（实际 {String.Join(",", flushed.Take(5))}...）")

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
