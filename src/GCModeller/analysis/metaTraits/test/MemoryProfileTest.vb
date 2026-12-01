' ============================================================================
' MemoryProfileTest.vb
'
' 内存审计用例：用接近真实规模的合成数据（宽特征 / 多表型）跑一遍完整的
' 表型集成训练流程，测量并记录内存指标：
'
'   1. 数据集本身的常驻字节数（Pfam 稀疏字典 + 词表）
'   2. 训练结束之后「模型集合」的常驻字节数，以及平均每个模型的常驻字节数
'   3. 进程峰值工作集
'   4. 训练集拟合精度（确认内存优化没有破坏模型语义）
'
' 之所以需要这套用例：G:\GCModeller\test\demo\annotations\trait_svm.R 的全量
' 训练（1195 个基因组 × 2652 个表型 × ~8000 维）会直接耗尽 128GB 物理内存，
' 不允许在开发机上直接运行，因此只能用小规模但结构同构的数据做回归测量。
'
' 预算断言默认关闭（只记录数值），设置环境变量 METATRAITS_MEM_BUDGET_MB
' 之后才会按预算断言，便于先取基线、修复后再验证：
'
'   $env:METATRAITS_MEM_BUDGET_MB = "400"
'
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules

Friend Module MemoryProfileTest

    ''' <summary>合成数据集的基因组（样本）数量</summary>
    Private Const N_GENOMES As Integer = 100
    ''' <summary>Pfam 词表维度（真实数据集约 6000~8000）</summary>
    Private Const DIMS As Integer = 6000
    ''' <summary>参与训练的表型数量（真实数据集为 2652）</summary>
    Private Const N_TRAITS As Integer = 12
    ''' <summary>交叉验证折数（与默认的 5 相比只是缩小耗时，不影响内存结构）</summary>
    Private Const FOLDS As Integer = 2
    ''' <summary>预算环境变量名</summary>
    Private Const BUDGET_ENV As String = "METATRAITS_MEM_BUDGET_MB"

    ''' <summary>单个模型常驻内存的目标上限（字节），真实模型平均约 20MB</summary>
    Private Const PER_MODEL_BUDGET As Long = 8L * 1024 * 1024

    Public Sub Run()
        Dim before As Integer = Assert.Failures
        Dim report As New List(Of String)()

        Call RunSafe("memory-profile", Sub() Profile(report))

        Call WriteReport(report)

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:memory-profile", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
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
    ''' 压实型朴素贝叶斯与原始实现的等价性 + 训练矩阵引用确实被释放。
    ''' </summary>
    Private Sub VerifyNaiveBayesCompaction(report As List(Of String))
        Dim random As New Random(20261201)
        Dim n As Integer = 40
        Dim d As Integer = 50
        Dim x As Double()() = New Double(n - 1)() {}
        Dim y As Integer() = New Integer(n - 1) {}

        For i As Integer = 0 To n - 1
            x(i) = New Double(d - 1) {}

            For j As Integer = 0 To d - 1
                x(i)(j) = Math.Round(random.NextDouble(), 3)
            Next

            y(i) = i Mod 2

            If y(i) = 1 Then
                For j As Integer = 0 To 5
                    x(i)(j) = 1.0R
                Next
            End If
        Next

        Dim classes As Double() = {0.0R, 1.0R}
        Dim plain As IClassifier = New NaiveBayesClassifierLearner().Fit(x, y, classes)
        Dim compact As IClassifier = New CompactNaiveBayesLearner().Fit(x, y, classes)

        Dim plainRows As Integer = RetainedFeatureRows(plain)
        Dim compactRows As Integer = RetainedFeatureRows(compact)

        Call Record(report, "nb-retained-rows",
                    $"plain={plainRows}, compact={compactRows} (of {n} training rows)")

        ' 反射失败（框架内部改名）时跳过该断言，避免用例脆化
        If plainRows > 0 AndAlso compactRows >= 0 Then
            Call Assert.AreEqual(0, compactRows, "压实之后的朴素贝叶斯不再持有训练矩阵")
            Call Assert.Test(plainRows = n, $"原始朴素贝叶斯持有全部 {n} 行训练数据，实际 {plainRows}")
        End If

        Dim maxDelta As Double = 0.0R

        For i As Integer = 0 To n - 1
            Dim a As Double() = plain.PredictProbability(x(i))
            Dim b As Double() = compact.PredictProbability(x(i))

            Call Assert.AreEqual(a.Length, b.Length, "压实前后概率向量维度一致")

            For k As Integer = 0 To Math.Min(a.Length, b.Length) - 1
                maxDelta = Math.Max(maxDelta, Math.Abs(a(k) - b(k)))
            Next
        Next

        Call Record(report, "nb-max-delta", maxDelta.ToString("G6", CultureInfo.InvariantCulture))
        Call Assert.Test(maxDelta <= 0.000000001R, $"压实前后后验概率最大偏差 {maxDelta:G6} <= 1e-9")
    End Sub

    ''' <summary>
    ''' 验证 SVM 基学习器：默认不再做 RangeTransform、支持向量被压实成稀疏节点，
    ''' 并且稀疏训练 + 稠密预测的结果仍然可用。
    ''' </summary>
    Private Sub VerifySparseSvm(report As List(Of String))
        Dim random As New Random(20261201)
        Dim n As Integer = 60
        Dim d As Integer = 200
        Dim x As Double()() = New Double(n - 1)() {}
        Dim y As Integer() = New Integer(n - 1) {}

        For i As Integer = 0 To n - 1
            x(i) = New Double(d - 1) {}
            y(i) = i Mod 2

            For j As Integer = 0 To d - 1
                ' 约 30% 的维度非零，模拟真实的 Pfam 丰度稀疏度
                If random.NextDouble() < 0.3 Then
                    x(i)(j) = Math.Round(random.NextDouble(), 3)
                End If
            Next

            If y(i) = 1 Then
                For j As Integer = 0 To 5
                    x(i)(j) = 1.0R
                Next
            End If
        Next

        Dim learner As New ScaledSvmClassifierLearner With {.C = 1.0R, .FeatureOffset = 1}
        Dim classifier As ScaledSvmClassifier = DirectCast(learner.Fit(x, y, {0.0R, 1.0R}), ScaledSvmClassifier)

        Call Assert.Test(classifier.Fitted.transform Is Nothing, "默认训练路径不再使用 RangeTransform")
        Call Assert.AreEqual(d, classifier.FeatureWidth, "适配器携带训练期的特征维度")

        Dim sv As Microsoft.VisualBasic.MachineLearning.SVM.Node()() = classifier.Fitted.model.supportVectors
        Dim total As Long = 0

        For i As Integer = 0 To sv.Length - 1
            total += sv(i).Length
        Next

        Dim average As Double = If(sv.Length > 0, total / sv.Length, 0.0)

        Call Record(report, "svm-support-vectors",
                    $"{sv.Length} SVs, avg {average:F1}/{d} nodes per SV")

        Call Assert.Test(sv.Length > 0, "训练产出了支持向量")
        Call Assert.Test(average > 0 AndAlso average < d * 0.9,
                         $"支持向量已稀疏化（{average:F1} < {d * 0.9:F1} 节点）")

        ' 稀疏训练 + 稠密预测（EnsembleFeatureMatrix.ToNodes）必须仍然准确。
        ' 这里用决策值（vote/margin）而不是概率：libsvm 的概率标定依赖内部随机
        ' 5 折交叉验证，结果不稳定，不适合作为等价性断言。
        Dim correct As Integer = 0

        For i As Integer = 0 To n - 1
            Dim nodes As Microsoft.VisualBasic.MachineLearning.SVM.Node() =
                EnsembleFeatureMatrix.ToNodes(x(i), 1)
            Dim decision As Microsoft.VisualBasic.MachineLearning.SVM.SVMPrediction =
                Microsoft.VisualBasic.MachineLearning.SVM.Prediction.Predict(classifier.Fitted.model, nodes)

            ' 训练时 label = 类别索引 + FeatureOffset（1），所以 decision.class - 1 即 y
            If decision.class - 1 = y(i) Then
                correct += 1
            End If
        Next

        Dim accuracy As Double = correct / n

        Call Record(report, "svm-train-accuracy", accuracy.ToString("F4", CultureInfo.InvariantCulture))
        Call Assert.Test(accuracy >= 0.9, $"稀疏 SVM 训练集准确率 {accuracy:F3} >= 0.9")
    End Sub

    ''' <summary>通过反射读取朴素贝叶斯模型仍然持有的训练矩阵行数（-1 表示无法读取）</summary>
    Private Function RetainedFeatureRows(model As Object) As Integer
        Dim fitted As Object = ReadField(model, "fitted")

        If fitted Is Nothing Then
            Return -1
        End If

        Dim rows As Double()() = TryCast(ReadField(fitted, "_features"), Double()())

        Return If(rows Is Nothing, -1, rows.Length)
    End Function

    Private Function ReadField(source As Object, name As String) As Object
        If source Is Nothing Then
            Return Nothing
        End If

        Dim type As Type = source.GetType()

        While type IsNot Nothing
            Dim field As FieldInfo = type.GetField(name, BindingFlags.NonPublic Or BindingFlags.Instance)

            If field IsNot Nothing Then
                Return field.GetValue(source)
            End If

            type = type.BaseType
        End While

        Return Nothing
    End Function

    Private Sub Profile(report As List(Of String))
        ' ---------------------------------------------------------------
        ' 1. 数据集本身的常驻内存（基线必须在构造数据集之前采样）
        ' ---------------------------------------------------------------
        Dim baseline As Long = GcBytes()
        Dim dataset As TraitTrainingSet = BuildSyntheticDataset()
        Dim dims As Integer = dataset.embedding.GetDimensionCount()
        Dim samples As Integer = dataset.SampleCount()
        Dim datasetBytes As Long = Math.Max(0, GcBytes() - baseline)

        Call Record(report, "dataset",
                    $"{samples} samples, {dims} dims, {dataset.traits.Length} traits, folds={FOLDS}")

        ' 单元级验证：压实型朴素贝叶斯 / 稀疏 SVM 的语义没有改变
        Call VerifyNaiveBayesCompaction(report)
        Call VerifySparseSvm(report)

        Call Record(report, "dataset-retained", FormatBytes(datasetBytes))
        Call DebugAudit.Mark("memory:dataset", FormatBytes(datasetBytes))

        ' ---------------------------------------------------------------
        ' 2. 训练：串行训练以保证测量可复现
        ' ---------------------------------------------------------------
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .Parallel = False,
            .ParallelLearners = False,
            .Folds = FOLDS,
            .MinSamples = 8,
            .AutoWeight = True,
            .Verbose = False,
            .Compact = True
        }
        Dim watch As Stopwatch = Stopwatch.StartNew()
        Dim models As Dictionary(Of String, PhenotypeModel) = trainer.TrainAll(dataset)

        Call watch.Stop()

        Dim trained As Integer = models.Values.Where(Function(m) m.IsTrained()).Count()
        Dim retained As Long = Math.Max(0, GcBytes() - baseline)
        Dim modelBytes As Long = Math.Max(0, retained - datasetBytes)
        Dim perModel As Long = If(trained > 0, modelBytes \ trained, 0L)
        Dim peak As Long = Process.GetCurrentProcess().PeakWorkingSet64

        Call Record(report, "training",
                    $"{trained}/{models.Count} trained in {watch.ElapsedMilliseconds}ms")
        Call Record(report, "models-retained", FormatBytes(modelBytes))
        Call Record(report, "per-model-retained", FormatBytes(perModel))
        Call Record(report, "peak-workingset", FormatBytes(peak))

        Call DebugAudit.Mark("memory:models", FormatBytes(modelBytes))
        Call DebugAudit.Mark("memory:per-model", FormatBytes(perModel))
        Call DebugAudit.Mark("memory:peak-workingset", FormatBytes(peak))

        ' ---------------------------------------------------------------
        ' 3. 语义回归：内存结构优化不能改变预测结果
        ' ---------------------------------------------------------------
        Call Assert.Test(trained = N_TRAITS, $"全部 {N_TRAITS} 个表型训练成功，实际 {trained}")

        Dim accuracy As Double = MeasureAccuracy(models)
        Call Record(report, "train-accuracy", accuracy.ToString("F4", CultureInfo.InvariantCulture))
        Call Assert.Test(accuracy >= 0.8, $"训练集平均准确率 {accuracy:F3} >= 0.8")

        ' ---------------------------------------------------------------
        ' 4. 持久化往返（流式落盘之后仍然必须可恢复）
        ' ---------------------------------------------------------------
        Dim dir As String = Path.Combine(AppContext.BaseDirectory, "memory_profile_models")

        If Directory.Exists(dir) Then
            Call Directory.Delete(dir, True)
        End If

        Call ModelLoader.SaveDirectory(models, dataset.embedding, dir, samples, verbose:=False)

        Call Record(report, "model-store", FormatBytes(DirectoryBytes(dir)))

        Dim loader As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False)

        Call Assert.AreEqual(models.Count, loader.Models.Count, "模型仓库往返数量一致")

        Dim probe As SupportVector = dataset.problems.vectors(0)
        Dim expected As TraitPrediction = models("mem_trait_0").Predict(probe.Properties, dataset.embedding)
        Dim actual As TraitPrediction = loader.GetModel("mem_trait_0").Predict(probe.Properties, dataset.embedding)

        Call Assert.AreEqual(expected.predict, actual.predict, "内存模型与磁盘模型的预测一致")

        ' ---------------------------------------------------------------
        ' 5. 预算断言（仅在显式配置预算时启用）
        ' ---------------------------------------------------------------
        Dim budget As Long = ReadBudget()

        If budget > 0 Then
            Call Assert.Test(perModel <= PER_MODEL_BUDGET,
                             $"单模型常驻 {FormatBytes(perModel)} <= {FormatBytes(PER_MODEL_BUDGET)}")
            Call Assert.Test(retained <= budget,
                             $"训练后常驻 {FormatBytes(retained)} <= 预算 {FormatBytes(budget)}")
        Else
            Call Record(report, "budget", $"(disabled, set {BUDGET_ENV} to enforce)")
        End If

        ' 释放模型，让随后的用例不受影响
        Call models.Clear()
        Call loader.Models.Clear()
    End Sub

    ''' <summary>训练集上的平均准确率（所有分类表型）</summary>
    Private Function MeasureAccuracy(models As Dictionary(Of String, PhenotypeModel)) As Double
        Dim sum As Double = 0
        Dim count As Integer = 0

        For Each entry As KeyValuePair(Of String, PhenotypeModel) In models
            If entry.Value Is Nothing OrElse Not entry.Value.IsTrained() Then
                Continue For
            End If

            Dim correct As Integer = 0
            Dim total As Integer = 0

            For Each row As SupportVector In s_dataset.problems.vectors
                Dim label As String = Nothing

                If Not row.labels.TryGetValue(entry.Key, label) Then
                    Continue For
                End If

                Dim pred As TraitPrediction = entry.Value.Predict(row.Properties, s_dataset.embedding)

                If String.Equals(pred.predict, label, StringComparison.OrdinalIgnoreCase) Then
                    correct += 1
                End If

                total += 1
            Next

            If total > 0 Then
                sum += correct / total
                count += 1
            End If
        Next

        Return If(count > 0, sum / count, 0.0)
    End Function

    Private s_dataset As TraitTrainingSet

    ''' <summary>
    ''' 构造与真实数据同构的合成训练集：宽特征（DIMS 维稀疏化的 Pfam 丰度）
    ''' + 多表型（可线性分离的二分类标签）。
    ''' </summary>
    Private Function BuildSyntheticDataset() As TraitTrainingSet
        Dim random As New Random(20261201)
        Dim names As String() = Enumerable.Range(1, DIMS).Select(Function(i) $"PF{i:00000}").ToArray()
        Dim traits As New List(Of PhenotypeTrait)()
        Dim signatures As New List(Of Integer())()

        For t As Integer = 0 To N_TRAITS - 1
            Dim offset As Integer = (t * 37) Mod (DIMS - 16)
            Dim sig As Integer() = Enumerable.Range(offset, 12).ToArray()

            signatures.Add(sig)
            traits.Add(New PhenotypeTrait With {
                .trait_name = $"mem_trait_{t}",
                .data_type = "boolean",
                .unit = "boolean",
                .group_1_category = "Memory",
                .group_2_subcategory = "Profile"
            })
        Next

        ' 第一遍：构造各基因组的 Pfam 丰度谱（与真实嵌入一致：全维度都有键，
        ' 只有约 25% 的维度是非零值，即真实数据中的稀疏结构）
        Dim profiles As New List(Of Dictionary(Of String, Double))()

        For i As Integer = 0 To N_GENOMES - 1
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                profile(names(j)) = 0.0R
            Next
            For j As Integer = 0 To DIMS - 1
                If random.NextDouble() < 0.25 Then
                    profile(names(j)) = Math.Round(random.NextDouble(), 3)
                End If
            Next

            profiles.Add(profile)
        Next

        ' 第二遍：用「签名维度上的能量」的中位数作为阈值切分两类，
        ' 保证每个表型的两类样本数量都接近 50/50
        Dim thresholds As Double()
        ReDim thresholds(N_TRAITS - 1)

        For t As Integer = 0 To N_TRAITS - 1
            Dim sig As Integer() = signatures(t)
            Dim energy As Double() = profiles _
                .Select(Function(p) sig.Sum(Function(j) p(names(j)))) _
                .OrderBy(Function(x) x) _
                .ToArray()

            thresholds(t) = energy(energy.Length \ 2)
        Next

        Dim vectors As New List(Of SupportVector)()
        Dim positives As New Dictionary(Of String, Integer)()
        Dim negatives As New Dictionary(Of String, Integer)()

        For i As Integer = 0 To N_GENOMES - 1
            Dim profile As Dictionary(Of String, Double) = profiles(i)
            Dim labels As New Dictionary(Of String, String)()

            For t As Integer = 0 To N_TRAITS - 1
                Dim name As String = $"mem_trait_{t}"
                Dim energy As Double = signatures(t).Sum(Function(j) profile(names(j)))
                Dim label As String = If(energy > thresholds(t), "true", "false")

                labels(name) = label

                If label = "true" Then
                    positives(name) = GetCount(positives, name) + 1
                Else
                    negatives(name) = GetCount(negatives, name) + 1
                End If
            Next

            vectors.Add(New SupportVector With {
                .id = $"genome_{i}",
                .Properties = profile,
                .labels = labels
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

        s_dataset = New TraitTrainingSet With {
            .embedding = embedding,
            .problems = table,
            .traits = traits.ToArray()
        }

        ' 两类标签都必须出现，否则该表型会被跳过
        For t As Integer = 0 To N_TRAITS - 1
            Dim name As String = $"mem_trait_{t}"

            Call Assert.Test(GetCount(positives, name) >= 8 AndAlso GetCount(negatives, name) >= 8,
                             $"合成表型 {name} 的两类样本数量充足 ({GetCount(positives, name)}/{GetCount(negatives, name)})")
        Next

        Return s_dataset
    End Function

    Private Function GetCount(source As Dictionary(Of String, Integer), key As String) As Integer
        Dim n As Integer = 0

        Call source.TryGetValue(key, n)

        Return n
    End Function

    ''' <summary>强制一次完整 GC 之后的可达字节数</summary>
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

    Private Function ReadBudget() As Long
        Dim text As String = Environment.GetEnvironmentVariable(BUDGET_ENV)
        Dim mb As Long = 0

        If Long.TryParse(text, mb) AndAlso mb > 0 Then
            Return mb * 1024L * 1024L
        End If

        Return 0
    End Function

    Private Function FormatBytes(bytes As Long) As String
        If bytes >= 1024L * 1024 * 1024 Then
            Return $"{bytes / 1024.0R / 1024.0R / 1024.0R:F2}GB"
        ElseIf bytes >= 1024L * 1024 Then
            Return $"{bytes / 1024.0R / 1024.0R:F2}MB"
        ElseIf bytes >= 1024 Then
            Return $"{bytes / 1024.0R:F2}KB"
        Else
            Return $"{bytes}B"
        End If
    End Function

    Private Sub Record(report As List(Of String), name As String, value As String)
        Call report.Add($"{name}: {value}")
        Call Console.WriteLine($"[memory] {name}: {value}")
        Call DebugAudit.Mark($"profile:{name}", value)
    End Sub

    Private Sub WriteReport(report As List(Of String))
        Try
            Dim target As String = Path.Combine(AppContext.BaseDirectory, "metaTraits_memory_profile.txt")

            Call System.IO.File.WriteAllLines(target, report)
            Call Console.WriteLine($"[memory] report: {target}")
        Catch ex As Exception
            Call Console.WriteLine($"[memory] can not write report: {ex.Message}")
        End Try
    End Sub

End Module
