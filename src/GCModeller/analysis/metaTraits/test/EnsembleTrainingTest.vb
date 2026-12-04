' ============================================================================
' EnsembleTrainingTest.vb
'
' 合成数据自测：二分类 / 三分类 / 回归三个表型，覆盖集成训练、加权、
' 预测字段语义、持久化往返、并行/串行一致性与 SVM 兼容视图；
' 另外验证权重估计的训练量（留出法 vs 交叉验证）、基学习器规模自适应、
' IPC 并行度规划与模型诊断拷贝的裁剪。
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules

Friend Module EnsembleTrainingTest

    Private Const DIMS As Integer = 20

    Public Sub Run()
        Dim dataset As TraitTrainingSet = BuildSyntheticDataset()

        Call DebugAudit.Mark("synthetic-data",
                             $"{dataset.problems.vectors.Length} samples, {dataset.embedding.GetDimensionCount()} dims, {dataset.traits.Length} traits")

        Dim before As Integer = Assert.Failures

        Call RunSafe("training", Sub() TestTraining(dataset))
        Call RunSafe("prediction", Sub() TestPrediction(dataset))
        Call RunSafe("persistence", Sub() TestPersistence(dataset))
        Call RunSafe("svm", Sub() TestSvmCompat(dataset))
        Call RunSafe("species-name", Sub() TestSpeciesNameMatching())
        Call RunSafe("strain-sampling", Sub() TestStrainSampling())
        Call RunSafe("weighting-mode", Sub() TestWeightingMode())
        Call RunSafe("learner-scaling", Sub() TestLearnerScaling())
        Call RunSafe("ipc-planner", Sub() TestIpcPlanner())
        Call RunSafe("diagnostics-trim", Sub() TestDiagnosticsTrim())

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:ensemble-synthetic", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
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

    ''' <summary>训练流程：基学习器数量、权重归一化与集成器创建</summary>
    Private Sub TestTraining(dataset As TraitTrainingSet)
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .Parallel = True,
            .ParallelLearners = False,
            .Folds = 3,
            .MinSamples = 8,
            .AutoWeight = True,
            .Verbose = False,
            .Compact = True
        }
        Dim models As Dictionary(Of String, PhenotypeModel) = trainer.TrainAll(dataset)

        Call Assert.AreEqual(3, models.Count, "训练产出 3 个表型模型")

        Dim binary As PhenotypeModel = models("demo_binary")
        Dim multi As PhenotypeModel = models("demo_multi")
        Dim numeric As PhenotypeModel = models("demo_numeric")

        Call Assert.AreEqual("trained", binary.Status, "二分类模型训练成功")
        Call Assert.AreEqual("trained", multi.Status, "多分类模型训练成功")
        Call Assert.AreEqual("trained", numeric.Status, "回归模型训练成功")

        Call Assert.AreEqual(4, binary.Ensemble.BaseModelCount, "二分类使用 4 个基学习器")
        Call Assert.AreEqual(2, multi.Ensemble.BaseModelCount, "多分类使用 2 个基学习器")
        Call Assert.AreEqual(6, numeric.Ensemble.BaseModelCount, "回归使用 6 个基学习器")

        Call Assert.Test(binary.Ensemble.Classifier IsNot Nothing, "分类集成器已创建")
        Call Assert.Test(numeric.Ensemble.Regressor IsNot Nothing, "回归集成器已创建")
        Call Assert.Test(Math.Abs(binary.Ensemble.Weights.Sum() - 1.0) < 0.000001, "分类权重已归一化")
        Call Assert.Test(Math.Abs(numeric.Ensemble.Weights.Sum() - 1.0) < 0.000001, "回归权重已归一化")
        Call Assert.Test(binary.Ensemble.Members.All(Function(m) m.Weight >= 0), "权重非负")
        Call Assert.Test(binary.Ensemble.Members.All(Function(m) m.CVScore >= 0), "记录交叉验证指标")
        Call Assert.Test(binary.Ensemble.ClassLabels.Length = 2, "二分类类别文本完整")
        Call Assert.Test(multi.Ensemble.ClassLabels.Length = 3, "多分类类别文本完整")
    End Sub

    ''' <summary>预测字段语义与训练集拟合质量</summary>
    Private Sub TestPrediction(dataset As TraitTrainingSet)
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .Parallel = True,
            .Folds = 3,
            .MinSamples = 8,
            .Verbose = False,
            .Compact = True
        }
        Dim models As Dictionary(Of String, PhenotypeModel) = trainer.TrainAll(dataset)

        Call Assert.AreEqual(3, models.Count, $"模型数量，实际键：{String.Join(",", models.Keys)}")
        Call Assert.Test(models.ContainsKey("demo_binary"), $"缺少 demo_binary，实际键：{String.Join(",", models.Keys)}")

        Dim binary As PhenotypeModel = models("demo_binary")
        Dim correct As Integer = 0
        Dim labeled As SupportVector() = dataset.problems.vectors _
            .Where(Function(v) v.labels.ContainsKey("demo_binary")) _
            .ToArray()

        For Each row As SupportVector In labeled
            Dim pred As TraitPrediction = binary.Predict(row.Properties, dataset.embedding)

            If String.Equals(pred.predict, row.labels("demo_binary"), StringComparison.OrdinalIgnoreCase) Then
                correct += 1
            End If
        Next

        Dim accuracy As Double = correct / Math.Max(1, labeled.Length)

        Call Assert.Test(accuracy >= 0.8, $"二分类训练集准确率 {accuracy:F3} >= 0.8")

        Dim sample As SupportVector = dataset.problems.vectors(0)
        Dim prediction As TraitPrediction = binary.Predict(sample.Properties, dataset.embedding)

        Call Assert.Test(prediction.votes IsNot Nothing AndAlso
                             prediction.votes.Length = binary.Ensemble.Classes.Length,
                             "分类输出与类别对齐的概率向量")
        Call Assert.Test(Math.Abs(prediction.votes.Sum() - 1.0) < 0.001, "概率向量已归一化")
        Call Assert.Test(prediction.confidence > 0 AndAlso prediction.confidence <= 1.0, "置信度落在 (0,1]")
        Call Assert.Test(Not String.IsNullOrEmpty(prediction.predict), "预测输出类别标签文本")

        Dim numeric As PhenotypeModel = models("demo_numeric")
        Dim expected As New List(Of Double)()
        Dim predicted As New List(Of Double)()

        For Each row As SupportVector In dataset.problems.vectors.Where(Function(v) v.labels.ContainsKey("demo_numeric"))
            Dim value As Double = 0

            If Double.TryParse(row.labels("demo_numeric"), NumberStyles.Float, CultureInfo.InvariantCulture, value) Then
                expected.Add(value)
                predicted.Add(numeric.Predict(row.Properties, dataset.embedding).value)
            End If
        Next

        Dim mean As Double = expected.Average()
        Dim sst As Double = expected.Sum(Function(v) (v - mean) ^ 2)
        Dim sse As Double = expected.Select(Function(v, i) (v - predicted(i)) ^ 2).Sum()
        Dim r2 As Double = If(sst > 0, 1.0 - sse / sst, 0.0)

        Call Assert.Test(r2 > 0.5, $"回归训练集 R² {r2:F3} > 0.5")
        Call Assert.Test(numeric.Predict(sample.Properties, dataset.embedding).confidence = 1.0,
                             "回归预测置信度固定为 1.0")
    End Sub

    ''' <summary>持久化往返与并行/串行预测一致性</summary>
    Private Sub TestPersistence(dataset As TraitTrainingSet)
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .Parallel = True,
            .Folds = 3,
            .MinSamples = 8,
            .Verbose = False,
            .Compact = True
        }
        Dim models As Dictionary(Of String, PhenotypeModel) = trainer.TrainAll(dataset)
        Dim dir As String = Path.Combine(AppContext.BaseDirectory, "synthetic_ensemble")

        If Directory.Exists(dir) Then
            Call Directory.Delete(dir, True)
        End If

        Call ModelLoader.SaveDirectory(models, dataset.embedding, dir, dataset.SampleCount(), verbose:=False)

        Dim loader As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False)

        Call Assert.AreEqual(3, loader.Models.Count, "往返之后仍有 3 个表型模型")
        Call Assert.Test(loader.GetModel("demo_binary").Ensemble IsNot Nothing, "集成模型已从 DTO 恢复")
        Call Assert.Test(loader.GetModel("demo_binary").Model Is Nothing, "集成模型不写入 SVM 兼容视图")

        Dim sample As SupportVector = dataset.problems.vectors(0)
        Dim expectedBinary As TraitPrediction = models("demo_binary").Predict(sample.Properties, dataset.embedding)
        Dim actualBinary As TraitPrediction = loader.GetModel("demo_binary").Predict(sample.Properties, dataset.embedding)

        Call Assert.AreEqual(expectedBinary.predict, actualBinary.predict, "分类预测往返一致")

        Dim expectedNumeric As TraitPrediction = models("demo_numeric").Predict(sample.Properties, dataset.embedding)
        Dim actualNumeric As TraitPrediction = loader.GetModel("demo_numeric").Predict(sample.Properties, dataset.embedding)

        Call Assert.Test(Math.Abs(expectedNumeric.value - actualNumeric.value) < 0.001, "回归预测往返一致")

        Dim predictor As New PhenotypePredictor(loader)
        Dim serial As TraitPrediction() = predictor.PredictAll(sample.Properties, parallel:=False)
        Dim parallel As TraitPrediction() = predictor.PredictAll(sample.Properties, parallel:=True)

        Call Assert.AreEqual(serial.Length, parallel.Length, "并行预测结果数量一致")

        For i As Integer = 0 To serial.Length - 1
            Call Assert.AreEqual(serial(i).predict, parallel(i).predict,
                                     $"表型 {serial(i).trait_name} 并行/串行一致")
        Next
    End Sub

    ''' <summary>SVM 单模型兼容路径</summary>
    Private Sub TestSvmCompat(dataset As TraitTrainingSet)
        Dim trainer As New PhenotypeSVMTrainer With {
            .verbose = False,
            .nrfold = 2,
            .autoTune = TuneMode.None
        }
        Dim models As Dictionary(Of String, PhenotypeModel) = trainer.TrainAll(dataset)
        Dim model As PhenotypeModel = models("demo_binary")

        Call Assert.Test(model.Model IsNot Nothing, "SVM 兼容模型已训练")
        Call Assert.Test(model.Ensemble Is Nothing, "SVM 模型不包含集成模型")

        Dim sample As SupportVector = dataset.problems.vectors(0)
        Dim prediction As TraitPrediction = model.Predict(sample.Properties, dataset.embedding)

        Call Assert.Test(prediction IsNot Nothing, "SVM 兼容路径可以预测")
        Call Assert.Test(Not String.IsNullOrEmpty(prediction.predict), "SVM 预测输出类别标签")
    End Sub

    ''' <summary>构造二分类 / 三分类 / 回归三个表型的合成训练集</summary>
    ''' <summary>
    ''' 上游会在 Pfam 注释结果目录名前加数字流水号
    ''' （``0920_Lactobacillus_jensenii``），训练集的物种匹配必须兼容这种写法，
    ''' 同时样本 ID 仍然保留原始目录名
    ''' </summary>
    Private Sub TestSpeciesNameMatching()
        ' --- 1. 前缀剥离规则 ---
        Call Assert.AreEqual("Lactobacillus_jensenii",
                             PfamEmbedding.StripNumericPrefix("0920_Lactobacillus_jensenii"),
                             "下划线分隔的数字前缀")
        Call Assert.AreEqual("Lactobacillus_jensenii",
                             PfamEmbedding.StripNumericPrefix("0920-Lactobacillus_jensenii"),
                             "连字符分隔的数字前缀")
        Call Assert.AreEqual("Lactobacillus jensenii",
                             PfamEmbedding.StripNumericPrefix("0920 Lactobacillus jensenii"),
                             "空格分隔的数字前缀")
        Call Assert.AreEqual("Lactobacillus_jensenii",
                             PfamEmbedding.StripNumericPrefix("0920Lactobacillus_jensenii"),
                             "数字紧贴大写字母的前缀")
        Call Assert.AreEqual("Lactobacillus_jensenii",
                             PfamEmbedding.StripNumericPrefix("Lactobacillus_jensenii"),
                             "没有前缀的名字保持原样")
        Call Assert.AreEqual("2fold",
                             PfamEmbedding.StripNumericPrefix("2fold"),
                             "数字紧贴小写字母的普通标识不应被改动")
        Call Assert.AreEqual("2024",
                             PfamEmbedding.StripNumericPrefix("2024"),
                             "纯数字目录名保持原样")
        Call Assert.AreEqual("0920_",
                             PfamEmbedding.StripNumericPrefix("0920_"),
                             "只有数字与分隔符时保持原样")

        ' --- 2. 匹配键等价性 ---
        Dim speciesKey As String = PfamEmbedding.NormalizeSpeciesName("Lactobacillus jensenii")

        Call Assert.AreEqual(speciesKey,
                             PfamEmbedding.NormalizeGenomeName("0920_Lactobacillus_jensenii"),
                             "带前缀的目录名与标注表物种名规范化之后相等")
        Call Assert.AreEqual(speciesKey,
                             PfamEmbedding.NormalizeGenomeName("Lactobacillus_jensenii"),
                             "不带前缀的目录名仍然等价")
        Call Assert.Test(PfamEmbedding.NormalizeSpeciesName("0920_Lactobacillus_jensenii") <> speciesKey,
                         "标注侧使用的 NormalizeSpeciesName 不剥离前缀（因此需要单独的 NormalizeGenomeName）")

        ' --- 3. 训练集装配：counts 的键是带前缀的目录名 ---
        Dim folders As String() = {
            "0920_Lactobacillus_jensenii",
            "0921_Lactobacillus_johnsonii",
            "0922_Lactococcus_lactis"
        }
        Dim names As String() = {
            "Lactobacillus jensenii",
            "Lactobacillus johnsonii",
            "Lactococcus lactis"
        }
        Dim pfs As String() = {"PF00001", "PF00002", "PF00003"}
        Dim counts As New ProfileMatrix()

        For i As Integer = 0 To folders.Length - 1
            Dim hits As New Dictionary(Of String, Integer)()

            For Each pf As String In pfs
                hits(pf) = i + 1
            Next

            Call counts.Add(folders(i), hits)
        Next

        Dim embedding As New PfamEmbedding With {
            .dimensionNames = pfs,
            .encoding = PfamEncoding.NormalizedCount,
            .minGenomes = 1
        }
        Dim traits As PhenotypeTrait() = {
            New PhenotypeTrait With {
                .trait_name = "prefix_demo", .data_type = "boolean", .unit = "boolean",
                .group_1_category = "Demo", .group_2_subcategory = "Prefix"
            }
        }
        Dim annotations As New List(Of TraitAnnotation)()

        For i As Integer = 0 To names.Length - 1
            annotations.Add(New TraitAnnotation With {
                .taxon_name = names(i),
                .trait_name = "prefix_demo",
                .consensus_value = If(i Mod 2 = 0, "true", "false"),
                .total_observations = 1
            })
        Next

        Dim dataset As TraitTrainingSet = TraitProblemBuilder.Build(annotations, counts, traits, embedding)

        Call DebugAudit.Mark("species-name:samples", dataset.SampleCount())
        Call Assert.AreEqual(3, dataset.SampleCount(),
                             $"带数字前缀的目录名应全部匹配上（实际 {dataset.SampleCount()} 个样本）")

        For Each row As SupportVector In dataset.problems.vectors
            Call Assert.Test(Array.IndexOf(folders, row.id) >= 0,
                             $"样本 ID 必须保留原始目录名，实际：'{row.id}'")
            Call Assert.Test(row.labels.ContainsKey("prefix_demo"),
                             $"样本 '{row.id}' 带有表型标签")
        Next

        Call TestStrainLevelSamples()
    End Sub

    ''' <summary>
    ''' 菌株级样本：一个菌株一个样本，通过最长前缀继承所属物种的表型标注
    ''' </summary>
    ''' <remarks>
    ''' 上游的 ``bacterial_strains`` 目录下每个 csv 的文件名都是菌株名
    ''' （``Acetilactobacillus jinshanensis BJ01``），而表型标注表只有物种名
    ''' （``Acetilactobacillus jinshanensis``）。
    ''' </remarks>
    Private Sub TestStrainLevelSamples()
        ' 两个同物种的不同菌株 + 一个其它物种的菌株 + 一个无法归属的样本
        Dim strains As String() = {
            "Acetilactobacillus jinshanensis BJ01",
            "Acetilactobacillus jinshanensis HSLZ-75",
            "Acetivibrio thermocellus M3",
            "Unknown organism XYZ"
        }
        Dim species As String() = {
            "Acetilactobacillus jinshanensis",
            "Acetivibrio thermocellus"
        }
        Dim pfs As String() = {"PF00001", "PF00002", "PF00003"}
        Dim counts As New ProfileMatrix()

        For i As Integer = 0 To strains.Length - 1
            Dim hits As New Dictionary(Of String, Integer)()

            For Each pf As String In pfs
                hits(pf) = i + 1
            Next

            Call counts.Add(strains(i), hits)
        Next

        Dim embedding As New PfamEmbedding With {
            .dimensionNames = pfs,
            .encoding = PfamEncoding.NormalizedCount,
            .minGenomes = 1
        }
        Dim traits As PhenotypeTrait() = {
            New PhenotypeTrait With {
                .trait_name = "strain_demo", .data_type = "boolean", .unit = "boolean",
                .group_1_category = "Demo", .group_2_subcategory = "Strain"
            }
        }
        Dim annotations As New List(Of TraitAnnotation)()

        For i As Integer = 0 To species.Length - 1
            annotations.Add(New TraitAnnotation With {
                .taxon_name = species(i),
                .trait_name = "strain_demo",
                .consensus_value = If(i Mod 2 = 0, "true", "false"),
                .total_observations = 1
            })
        Next

        Dim dataset As TraitTrainingSet = TraitProblemBuilder.Build(annotations, counts, traits, embedding)

        Call DebugAudit.Mark("strain-level:samples", dataset.SampleCount())
        ' 3 个可归属的菌株各算一个独立样本；Unknown organism XYZ 无法归属被丢弃
        Call Assert.AreEqual(3, dataset.SampleCount(),
                             $"菌株级样本应逐个保留（实际 {dataset.SampleCount()} 个），不可归属的样本被丢弃")

        Dim ids As String() = dataset.problems.vectors.Select(Function(v) v.id).ToArray()

        For Each strain As String In strains
            If strain.StartsWith("Unknown", StringComparison.Ordinal) Then
                Call Assert.Test(Array.IndexOf(ids, strain) < 0, $"无法归属的样本 '{strain}' 不应进入训练集")
            Else
                Call Assert.Test(Array.IndexOf(ids, strain) >= 0, $"菌株 '{strain}' 应作为独立样本保留")
            End If
        Next

        ' 同物种的两个菌株没有被合并
        Call Assert.AreEqual(2, ids.Where(Function(id) id.StartsWith("Acetilactobacillus jinshanensis", StringComparison.Ordinal)).Count(),
                             "同一物种的两个菌株必须保留为两个样本")

        ' 每个样本都继承到了物种级的标签
        For Each row As SupportVector In dataset.problems.vectors
            Call Assert.Test(row.labels.ContainsKey("strain_demo"), $"菌株 '{row.id}' 继承了物种级标签")
        Next

        ' 精确匹配的路径不受影响（物种名直接作为行名）
        Dim exact As New ProfileMatrix()

        Call exact.Add("Acetilactobacillus jinshanensis", New Dictionary(Of String, Integer) From {
            {"PF00001", 1}, {"PF00002", 2}, {"PF00003", 3}
        })

        Dim exactSet As TraitTrainingSet = TraitProblemBuilder.Build(annotations, exact, traits, embedding)

        Call Assert.AreEqual(1, exactSet.SampleCount(), "物种级（精确匹配）行为保持不变")
    End Sub

    ''' <summary>
    ''' 物种级别的样本抽样：每个物种保留固定数量的菌株，结果可复现
    ''' </summary>
    ''' <remarks>
    ''' 菌株级数据里同一个物种常有几十上百个菌株，全量训练既慢又吃内存；
    ''' 按「属名 + 种加词」分组后每个物种只留几个代表样本。
    ''' </remarks>
    Private Sub TestStrainSampling()
        ' 物种键：只取前两段，数字流水号前缀先被剥离
        Call Assert.AreEqual("Acetilactobacillus jinshanensis",
                             PfamEmbedding.SpeciesKey("Acetilactobacillus jinshanensis BJ01"),
                             "菌株名 -> 属名 + 种加词")
        Call Assert.AreEqual("Lactobacillus jensenii",
                             PfamEmbedding.SpeciesKey("0920_Lactobacillus_jensenii"),
                             "带流水号下划线的目录名")
        Call Assert.AreEqual("Lactobacillus jensenii",
                             PfamEmbedding.SpeciesKey("Lactobacillus_jensenii"),
                             "不带流水号的目录名")
        Call Assert.AreEqual("Singleton",
                             PfamEmbedding.SpeciesKey("Singleton"),
                             "只有一段的名字原样作为物种键")

        ' 三个物种：前两个各 7 个菌株（超过 5），第三个只有 2 个（不足 5）
        Dim names As New List(Of String)()

        For i As Integer = 1 To 7
            Call names.Add($"Acetilactobacillus jinshanensis S{i:D2}")
            Call names.Add($"Lactococcus lactis X{i:D2}")
        Next

        Call names.Add("Bacillus subtilis A")
        Call names.Add("Bacillus subtilis B")

        Dim picked As HashSet(Of String) = PfamEmbedding.SamplePerSpecies(names, 5, 1234)

        Call Assert.AreEqual(12, picked.Count, $"5 + 5 + 2 = 12 个样本（实际 {picked.Count}）")

        Dim perSpecies As New Dictionary(Of String, Integer)()

        For Each name As String In picked
            Dim key As String = PfamEmbedding.SpeciesKey(name)
            Dim n As Integer = 0

            Call perSpecies.TryGetValue(key, n)
            perSpecies(key) = n + 1
        Next

        Call Assert.AreEqual(5, If(perSpecies.ContainsKey("Acetilactobacillus jinshanensis"), perSpecies("Acetilactobacillus jinshanensis"), 0),
                             "第一个物种抽到 5 个")
        Call Assert.AreEqual(5, If(perSpecies.ContainsKey("Lactococcus lactis"), perSpecies("Lactococcus lactis"), 0),
                             "第二个物种抽到 5 个")
        Call Assert.AreEqual(2, If(perSpecies.ContainsKey("Bacillus subtilis"), perSpecies("Bacillus subtilis"), 0),
                             "样本不足 5 个的物种全取")

        ' 同一个种子必须抽到同一批样本（与输入顺序无关）
        Dim reversed As New List(Of String)(names)

        Call reversed.Reverse()

        Dim again As HashSet(Of String) = PfamEmbedding.SamplePerSpecies(reversed, 5, 1234)

        Call Assert.Test(picked.SetEquals(again), "同一随机种子下抽样结果与输入顺序无关，且完全可复现")

        ' 不抽样（perSpecies <= 0）时返回空集合，调用方据此跳过过滤
        Call Assert.AreEqual(0, PfamEmbedding.SamplePerSpecies(names, 0, 1234).Count, "perSpecies = 0 表示不抽样")
    End Sub

    ''' <summary>
    ''' 权重估计的训练量：留出法每个学习器只训练一次，交叉验证是「学习器 × 折」，
    ''' 小样本则无条件退回交叉验证。
    ''' </summary>
    Private Sub TestWeightingMode()
        Call Assert.AreEqual(EnsembleWeightMode.CrossValidation,
                             EnsembleWeighting.ResolveMode(100, EnsembleWeightMode.HoldOut),
                             "样本不足 200 时退回交叉验证")
        Call Assert.AreEqual(EnsembleWeightMode.HoldOut,
                             EnsembleWeighting.ResolveMode(200, EnsembleWeightMode.HoldOut),
                             "样本达到 200 时使用留出法")
        Call Assert.AreEqual(EnsembleWeightMode.CrossValidation,
                             EnsembleWeighting.ResolveMode(1000, EnsembleWeightMode.CrossValidation),
                             "显式指定交叉验证时不被改写")

        Dim random As New Random(20261205)
        Dim n As Integer = 300
        Dim d As Integer = 5
        Dim x As Double()() = New Double(n - 1)() {}
        Dim y As Integer() = New Integer(n - 1) {}

        For i As Integer = 0 To n - 1
            Dim row As Double() = New Double(d - 1) {}

            For j As Integer = 0 To d - 1
                row(j) = random.NextDouble()
            Next

            y(i) = i Mod 2

            If y(i) = 1 Then
                row(0) += 2.0R
            End If

            x(i) = row
        Next

        Dim classes As Double() = {0.0R, 1.0R}
        Dim learners As IClassifierLearner() = {New CountingClassifierLearner(), New CountingClassifierLearner()}

        Call CountingClassifierLearner.Reset()
        Call EnsembleWeighting.EstimateClassifierWeights(learners, x, y, classes, 5, 42, 1, EnsembleWeightMode.HoldOut)
        Call DebugAudit.Mark("weighting:holdout-fits", CountingClassifierLearner.Fits.ToString())
        Call Assert.AreEqual(2, CountingClassifierLearner.Fits,
                             $"留出法下每个基学习器只训练一次（2 个学习器 → 2 次，实际 {CountingClassifierLearner.Fits}）")

        Call CountingClassifierLearner.Reset()
        Call EnsembleWeighting.EstimateClassifierWeights(learners, x, y, classes, 3, 42, 1, EnsembleWeightMode.CrossValidation)
        Call DebugAudit.Mark("weighting:cv-fits", CountingClassifierLearner.Fits.ToString())
        Call Assert.AreEqual(6, CountingClassifierLearner.Fits,
                             $"3 折交叉验证下 2 个学习器训练 6 次（实际 {CountingClassifierLearner.Fits}）")

        ' 100 行 < MinHoldOutSamples：即使要求留出法也只训练「学习器 × 折」
        Call CountingClassifierLearner.Reset()
        Call EnsembleWeighting.EstimateClassifierWeights(
            New IClassifierLearner() {New CountingClassifierLearner()},
            x.Take(100).ToArray(), y.Take(100).ToArray(), classes, 3, 42, 1, EnsembleWeightMode.HoldOut)
        Call Assert.AreEqual(3, CountingClassifierLearner.Fits,
                             $"小样本自动退回 3 折交叉验证（实际 {CountingClassifierLearner.Fits}）")

        ' 回归路径同样只训练 M 次，且 R² 只在测试子集上计算
        Dim yValue As Double() = x.Select(Function(row) row(0) * 2.0R + row(1)).ToArray()
        Dim regressors As IRegressorLearner() = {New CountingRegressorLearner(), New CountingRegressorLearner()}

        Call CountingRegressorLearner.Reset()
        Call EnsembleWeighting.EstimateRegressorWeights(regressors, x, yValue, 5, 42, 1, EnsembleWeightMode.HoldOut)
        Call DebugAudit.Mark("weighting:holdout-regressor-fits", CountingRegressorLearner.Fits.ToString())
        Call Assert.AreEqual(2, CountingRegressorLearner.Fits,
                             $"回归留出法下每个基学习器只训练一次（实际 {CountingRegressorLearner.Fits}）")
    End Sub

    ''' <summary>随机森林树数与 XGBoost 轮数随样本数自适应收缩</summary>
    Private Sub TestLearnerScaling()
        Dim rfLarge As RandomForestRegressorLearner = Nothing
        Dim xgbLarge As XGBoostRegressorLearner = Nothing

        For Each spec As EnsembleLearnerSpec In EnsembleLearnerFactory.CreateRegressors(6000, False, 26089)
            Select Case spec.Algorithm
                Case EnsembleAlgorithm.RandomForest
                    rfLarge = DirectCast(DirectCast(spec.Regressor, ThrottledRegressorLearner).Inner,
                                         RandomForestRegressorLearner)
                Case EnsembleAlgorithm.XGBoost
                    xgbLarge = DirectCast(DirectCast(spec.Regressor, ThrottledRegressorLearner).Inner,
                                          XGBoostRegressorLearner)
            End Select
        Next

        Call Assert.Test(rfLarge IsNot Nothing, "回归基学习器包含随机森林")
        Call Assert.Test(xgbLarge IsNot Nothing, "回归基学习器包含 XGBoost")
        Call Assert.AreEqual(50, rfLarge.TreeCount, "2.6 万样本时随机森林收缩到 50 棵树")
        Call Assert.AreEqual(15, xgbLarge.Rounds, "2.6 万样本时 XGBoost 收缩到 15 轮")

        Dim rfSmall As RandomForestRegressorLearner = Nothing
        Dim xgbSmall As XGBoostRegressorLearner = Nothing

        For Each spec As EnsembleLearnerSpec In EnsembleLearnerFactory.CreateRegressors(6000, False, 2000)
            Select Case spec.Algorithm
                Case EnsembleAlgorithm.RandomForest
                    rfSmall = DirectCast(DirectCast(spec.Regressor, ThrottledRegressorLearner).Inner,
                                         RandomForestRegressorLearner)
                Case EnsembleAlgorithm.XGBoost
                    xgbSmall = DirectCast(DirectCast(spec.Regressor, ThrottledRegressorLearner).Inner,
                                          XGBoostRegressorLearner)
            End Select
        Next

        Call Assert.AreEqual(100, rfSmall.TreeCount, "2000 样本以内保持 100 棵树")
        Call Assert.AreEqual(30, xgbSmall.Rounds, "2000 样本以内保持 30 轮")
        Call DebugAudit.Mark("scaling:26089", $"trees={rfLarge.TreeCount}, rounds={xgbLarge.Rounds}")
        Call DebugAudit.Mark("scaling:2000", $"trees={rfSmall.TreeCount}, rounds={xgbSmall.Rounds}")

        ' 分类侧的 XGBoost 同样按样本数收缩
        Dim classRounds As Integer = 0

        For Each spec As EnsembleLearnerSpec In EnsembleLearnerFactory.CreateClassifiers(2, 6000, False, 26089)
            If spec.Algorithm = EnsembleAlgorithm.XGBoost Then
                classRounds = DirectCast(DirectCast(spec.Classifier, ThrottledClassifierLearner).Inner,
                                         XGBoostClassifierLearner).Rounds
            End If
        Next

        Call Assert.AreEqual(15, classRounds, "分类侧的 XGBoost 在 2.6 万样本时同样收缩到 15 轮")
    End Sub

    ''' <summary>IPC 并行度规划：进程数 × inner 必须落在核数与内存预算之内</summary>
    Private Sub TestIpcPlanner()
        Dim processes As Integer = 0
        Dim inner As Integer = 0

        Call TrainingParallelism.PlanIpc(32, 1024.0R * 1024.0R, 2000, 500, 8, 1000, processes, inner)
        Call DebugAudit.Mark("ipc:plan-default", $"processes={processes}, inner={inner}")
        Call Assert.AreEqual(8, processes, "进程数取调用方指定的值")
        Call Assert.AreEqual(4, inner, $"inner = 核数 \ 进程数 = 32 \ 8（实际 {inner}）")
        Call Assert.Test(processes * inner <= 32, "总并发不超过核数")

        ' 预算只够一个串行进程
        Dim perTrait As Double = TrainingParallelism.EstimatePerTraitMB(2000, 500, 1)

        Call TrainingParallelism.PlanIpc(32, perTrait * 1.05R, 2000, 500, 8, 1000, processes, inner)
        Call Assert.AreEqual(1, processes, "预算只够一个进程时进程数降为 1")
        Call Assert.AreEqual(1, inner, "预算只够一个串行进程时 inner = 1")

        ' 表型数少于核数：剩余槽位变成 inner
        Call TrainingParallelism.PlanIpc(32, 1024.0R * 1024.0R, 2000, 500, 8, 4, processes, inner)
        Call Assert.AreEqual(4, processes, "表型数限制进程数")
        Call Assert.AreEqual(8, inner, $"剩余槽位变成 inner（32 \ 4，实际 {inner}）")

        ' 超大表型的 inner 有硬上限
        Call TrainingParallelism.PlanIpc(64, 4096.0R * 1024.0R, 26089, 5630, 8, 1000, processes, inner)
        Call Assert.AreEqual(2, inner, $"超大表型（>4000 万格）的 inner 上限为 2（实际 {inner}）")
        Call Assert.AreEqual(8, processes, "超大表型仍保留调用方指定的进程数")
    End Sub

    ''' <summary>训练后裁剪 Logistic / MLR 模型里的逐样本误差拷贝，且预测结果不变</summary>
    Private Sub TestDiagnosticsTrim()
        Dim random As New Random(20261205)
        Dim n As Integer = 60
        Dim d As Integer = 8
        Dim x As Double()() = New Double(n - 1)() {}
        Dim y As Integer() = New Integer(n - 1) {}
        Dim yValue As Double() = New Double(n - 1) {}

        For i As Integer = 0 To n - 1
            Dim row As Double() = New Double(d - 1) {}

            For j As Integer = 0 To d - 1
                row(j) = random.NextDouble()
            Next

            y(i) = i Mod 2
            yValue(i) = row(0) * 2.0R + If(y(i) = 1, 1.0R, 0.0R)

            If y(i) = 1 Then
                row(0) += 1.0R
            End If

            x(i) = row
        Next

        Dim logistic As LogisticClassifier = DirectCast(
            New LogisticClassifierLearner With {.Iterations = 200}.Fit(x, y, {0.0R, 1.0R}),
            LogisticClassifier)

        Call Assert.Test(logistic.FittedModel.ErrorTest IsNot Nothing, "训练后先保留逐样本误差记录")

        Dim before As Double() = logistic.PredictProbability(x(0))

        Call ModelCompaction.DetachDiagnostics(logistic)

        Call Assert.Test(logistic.FittedModel.ErrorTest Is Nothing, "裁剪之后不再持有逐样本误差记录")

        Dim after As Double() = logistic.PredictProbability(x(0))

        Call Assert.AreEqual(before.Length, after.Length, "裁剪前后概率维度一致")

        For i As Integer = 0 To after.Length - 1
            Call Assert.Test(Math.Abs(before(i) - after(i)) < 0.000000001R,
                             $"裁剪前后概率 [{i}] 不变（{before(i)} vs {after(i)}）")
        Next

        ' MLR 适配器同样处理（这里样本数大于特征数，不会触发秩亏）
        Dim mlr As MlrRegressor = DirectCast(New MlrRegressorLearner().Fit(x, yValue), MlrRegressor)
        Dim mlrBefore As Double = mlr.Predict(x(0))

        Call ModelCompaction.DetachDiagnostics(mlr)

        Call Assert.Test(mlr.FittedModel.ErrorTest Is Nothing, "MLR 裁剪之后不再持有逐样本误差记录")
        Call Assert.Test(Math.Abs(mlr.Predict(x(0)) - mlrBefore) < 0.000000001R, "裁剪之后 MLR 预测不变")
    End Sub

    ''' <summary>只统计 Fit 次数、预测恒定概率的分类学习器</summary>
    Friend NotInheritable Class CountingClassifierLearner : Implements IClassifierLearner

        ''' <summary>累计的 Fit 调用次数</summary>
        Public Shared Fits As Integer

        Public Shared Sub Reset()
            Fits = 0
        End Sub

        Public ReadOnly Property Name As String Implements IClassifierLearner.Name
            Get
                Return "counting"
            End Get
        End Property

        Public Function Fit(x As Double()(), yIndex As Integer(), classes As Double()) As IClassifier Implements IClassifierLearner.Fit
            Fits += 1
            Return New ConstantClassifier(classes)
        End Function

    End Class

    ''' <summary>对所有样本返回同一组概率的分类器</summary>
    Friend NotInheritable Class ConstantClassifier : Implements IClassifier

        Private ReadOnly labels As Double()

        Public Sub New(classes As Double())
            labels = classes
        End Sub

        Public ReadOnly Property Classes As Double() Implements IClassifier.Classes
            Get
                Return labels
            End Get
        End Property

        Public Function PredictProbability(x As Double()) As Double() Implements IClassifier.PredictProbability
            Dim probability As Double() = New Double(labels.Length - 1) {}

            For i As Integer = 0 To probability.Length - 1
                probability(i) = 1.0R / labels.Length
            Next

            Return probability
        End Function

    End Class

    ''' <summary>只统计 Fit 次数、预测恒为 0 的回归学习器</summary>
    Friend NotInheritable Class CountingRegressorLearner : Implements IRegressorLearner

        Public Shared Fits As Integer

        Public Shared Sub Reset()
            Fits = 0
        End Sub

        Public ReadOnly Property Name As String Implements IRegressorLearner.Name
            Get
                Return "counting"
            End Get
        End Property

        Public Function Fit(x As Double()(), y As Double()) As IRegressor Implements IRegressorLearner.Fit
            Fits += 1
            Return New ConstantRegressor()
        End Function

    End Class

    ''' <summary>恒定返回 0 的回归器</summary>
    Friend NotInheritable Class ConstantRegressor : Implements IRegressor

        Public Function Predict(x As Double()) As Double Implements IRegressor.Predict
            Return 0.0R
        End Function

    End Class

    Private Function BuildSyntheticDataset() As TraitTrainingSet
        Dim random As New Random(2026)
        Dim names As String() = Enumerable.Range(1, DIMS).Select(Function(i) $"PF{i:00000}").ToArray()
        Dim vectors As New List(Of SupportVector)()

        ' 二分类
        For i As Integer = 0 To 39
            Dim label As String = If(i Mod 2 = 0, "true", "false")
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                Dim value As Double = random.NextDouble()

                If label = "true" AndAlso j < 4 Then value += 1.5
                If label = "false" AndAlso j >= 4 AndAlso j < 8 Then value += 1.5

                profile(names(j)) = value
            Next

            vectors.Add(New SupportVector With {
                .id = $"binary_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {{"demo_binary", label}}
            })
        Next

        ' 三分类
        For i As Integer = 0 To 59
            Dim cls As Integer = i Mod 3
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                Dim value As Double = random.NextDouble()

                If cls = 0 AndAlso j < 4 Then value += 2.0
                If cls = 1 AndAlso j >= 4 AndAlso j < 8 Then value += 2.0
                If cls = 2 AndAlso j >= 8 AndAlso j < 12 Then value += 2.0

                profile(names(j)) = value
            Next

            vectors.Add(New SupportVector With {
                .id = $"multi_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {{"demo_multi", $"class{cls}"}}
            })
        Next

        ' 回归
        For i As Integer = 0 To 39
            Dim profile As New Dictionary(Of String, Double)()
            Dim y As Double = 0

            For j As Integer = 0 To DIMS - 1
                Dim value As Double = random.NextDouble()

                profile(names(j)) = value

                If j < 5 Then y += value * (j + 1)
            Next

            vectors.Add(New SupportVector With {
                .id = $"numeric_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {
                    {"demo_numeric", y.ToString("F6", CultureInfo.InvariantCulture)}
                }
            })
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
        Dim traits As PhenotypeTrait() = {
            New PhenotypeTrait With {
                .trait_name = "demo_binary", .data_type = "boolean", .unit = "boolean",
                .group_1_category = "Demo", .group_2_subcategory = "Binary"
            },
            New PhenotypeTrait With {
                .trait_name = "demo_multi", .data_type = "categorical", .unit = "class",
                .group_1_category = "Demo", .group_2_subcategory = "Multi"
            },
            New PhenotypeTrait With {
                .trait_name = "demo_numeric", .data_type = "numeric (continuous)", .unit = "value",
                .group_1_category = "Demo", .group_2_subcategory = "Regression"
            }
        }

        Return New TraitTrainingSet With {
            .embedding = embedding,
            .problems = table,
            .traits = traits
        }
    End Function

End Module
