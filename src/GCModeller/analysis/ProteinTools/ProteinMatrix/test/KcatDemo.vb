Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat
Imports test.Kcat

''' <summary>
''' 酶催化反应预测模型的自测程序：用合成数据走通
''' 「三路编码 → 三路 CNN 训练 → Ensemble 集成融合 → 连续/方向/EC 评估 → 持久化往返」
''' 全流程，并通过 <see cref="DebugAudit"/> 记录断言与指标，最终落盘为测试报告。
''' </summary>
Module KcatDemo

    ''' <summary>
    ''' 运行酶催化反应预测模型的自测。
    ''' </summary>
    ''' <param name="outputDir">报告与模型的输出目录；为空时写入程序目录下的 <c>kcat_report</c>。</param>
    ''' <returns>进程退出码：0 表示全部断言通过，1 表示存在失败。</returns>
    Public Function Run(Optional outputDir As String = Nothing) As Integer
        Dim outDir As String = If(String.IsNullOrWhiteSpace(outputDir),
                                  IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "kcat_report"),
                                  outputDir)

        Call IO.Directory.CreateDirectory(outDir)

        DebugAudit.MaxEvents = 16384
        DebugAudit.Reset()

        Console.WriteLine("[kcat] output directory: " & outDir)

        Dim log As New StringBuilder()
        Dim trace As Action(Of String) =
            Sub(msg)
                Console.WriteLine("[kcat] " & msg)
                Call log.AppendLine(msg)
            End Sub

        ' ------------------------------------------------------------------
        ' 1. 目标布局与编解码自检
        ' ------------------------------------------------------------------
        Call trace("stage 1: target layout and encoder self test")

        Call DebugAudit.AreEqual(11, KcatTargetIndex.Count, "目标空间应当为 11 列")
        Call DebugAudit.AreEqual(3, KcatTargetIndex.ContinuousCount, "连续目标应当为 3 列")
        Call DebugAudit.AreEqual(7, KcatTargetIndex.EcCount, "EC 一级分类应当为 7 维")
        Call DebugAudit.AreEqual("direction", KcatTargetIndex.Names(KcatTargetIndex.Direction), "第 4 列应当是反应方向")
        Call DebugAudit.AreEqual("EC1", KcatTargetIndex.Names(KcatTargetIndex.EcBase), "第 5 列应当是 EC1")

        Call DebugAudit.AreEqual(1, KcatTargetEncoder.EcLevel1Of("1.1.1.1"), "EC 1.1.1.1 的一级分类应当是 1")
        Call DebugAudit.AreEqual(7, KcatTargetEncoder.EcLevel1Of("7.6.2.2"), "EC 7.6.2.2 的一级分类应当是 7")
        Call DebugAudit.AreEqual(3, KcatTargetEncoder.EcLevel1Of("EC:3.4.21.4"), "带前缀的 EC 号也应当被解析")
        Call DebugAudit.AreEqual(0, KcatTargetEncoder.EcLevel1Of(""), "空 EC 号应当解析为 0")
        Call DebugAudit.AreEqual(0, KcatTargetEncoder.EcLevel1Of("x.y.z"), "非法 EC 号应当解析为 0")
        Call DebugAudit.AreEqual(0, KcatTargetEncoder.EcLevel1Of("9.1.1.1"), "超出范围的 EC 一级号应当解析为 0")

        Dim ecHot As Double() = KcatTargetEncoder.EcOneHot(3)

        Call DebugAudit.AreEqual(7, ecHot.Length, "EC one-hot 应当为 7 维")
        Call DebugAudit.AreEqual(1.0, ecHot(2), "EC3 的 one-hot 应当命中第 3 位")
        Call DebugAudit.AreEqual(3, KcatTargetEncoder.EcLevelOfOneHot(ecHot), "one-hot 应当能反解回分类号")

        ' ------------------------------------------------------------------
        ' 2. 编码器自检
        ' ------------------------------------------------------------------
        Call trace("stage 2: encoder smoke test")

        Dim proteinGrid As Integer = 24
        Dim proteinEncoder As New ProteinGridEncoder(New ProteinMatrixOptions With {.GridSize = proteinGrid})
        Dim demoSequence As String = SyntheticKcatData.Generate(1, 1).First().Sequence
        Dim proteinImage As Double() = proteinEncoder.Encode(demoSequence)
        Dim proteinDistance As Double(,) = proteinEncoder.EncodeMatrix(demoSequence, 0)
        Dim proteinSimilarity As Double(,) = proteinEncoder.EncodeMatrix(demoSequence, 1)

        Call DebugAudit.Test(proteinImage.Length = proteinGrid * proteinGrid * 2,
                             "蛋白矩阵长度应当为 grid^2 * 2 通道")
        Call DebugAudit.Test(proteinImage.All(Function(v) Not Double.IsNaN(v) AndAlso v >= 0 AndAlso v <= 1),
                             "蛋白矩阵的全部取值应当落在 [0,1] 区间")
        Call DebugAudit.Test(isSymmetric(proteinDistance, 0.0001), "距离通道应当是对称矩阵")
        Call DebugAudit.Test(proteinDistance(0, 0) = 0, "距离通道对角线应当为 0")
        Call DebugAudit.Test(Math.Abs(proteinSimilarity(0, 0) - 1.0) < 0.0001, "相似度通道对角线应当为 1")

        Dim moleculeGrid As Integer = 24
        Dim moleculeEncoder As New MoleculeGridEncoder(New MoleculeMatrixOptions With {.GridSize = moleculeGrid})
        Dim moleculeImage As Double() = Nothing
        Dim encodeError As String = Nothing

        Call DebugAudit.Test(moleculeEncoder.TryEncode("c1ccccc1O", moleculeImage, encodeError),
                             "苯酚 SMILES 应当能够成功编码：" & If(encodeError, ""))
        Call DebugAudit.Test(moleculeImage IsNot Nothing AndAlso
                             moleculeImage.Length = moleculeGrid * moleculeGrid * MoleculeGridEncoder.ChannelCount,
                             "分子矩阵长度应当为 grid^2 * 通道数")
        Call DebugAudit.Test(moleculeImage.Where(Function(v) v > 0).Count() > 0, "分子图像应当包含非零像素")

        ' 产物缺失的降级路径：返回确定形状的全零图像，且不抛异常
        Dim missingParsed As Boolean = True
        Dim missingProduct As Double() = moleculeEncoder.EncodeOrZeros(Nothing, missingParsed)

        Call DebugAudit.Test(Not missingParsed, "缺失产物应当被标记为解析失败")
        Call DebugAudit.Test(missingProduct.Length = moleculeGrid * moleculeGrid * MoleculeGridEncoder.ChannelCount,
                             "缺失产物应当返回确定形状的矩阵")
        Call DebugAudit.Test(missingProduct.All(Function(v) v = 0), "缺失产物应当返回全零图像")

        ' SMILES 解析器对部分非法输入是宽容的（会把未知符号当作原子），
        ' 这里只要求「不抛异常且返回确定形状」，失败时的降级由上面的空输入覆盖
        Dim garbled As Double() = moleculeEncoder.EncodeOrZeros("这不是一个SMILES", missingParsed)

        Call DebugAudit.Test(garbled.Length = moleculeGrid * moleculeGrid * MoleculeGridEncoder.ChannelCount,
                             "非法 SMILES 也应当返回确定形状的矩阵而不抛异常")

        Dim validImage As Double() = moleculeEncoder.EncodeOrZeros("CCO", missingParsed)

        Call DebugAudit.Test(missingParsed, "合法产物 SMILES 应当解析成功")
        Call DebugAudit.Test(validImage.Where(Function(v) v > 0).Count() > 0, "合法产物图像应当包含非零像素")

        ' 编码缓存必须区分网格尺寸，否则不同 grid 的图像会互相污染
        Dim smallEncoder As New MoleculeGridEncoder(New MoleculeMatrixOptions With {.GridSize = 12})
        Dim smallImage As Double() = smallEncoder.Encode("CCO")

        Call DebugAudit.Test(smallImage.Length = 12 * 12 * MoleculeGridEncoder.ChannelCount,
                             "不同网格尺寸的编码缓存不应当互相污染")

        ' ------------------------------------------------------------------
        ' 3. 合成数据集
        ' ------------------------------------------------------------------
        Call trace("stage 3: synthetic dataset")

        Dim samples As List(Of KcatSample) = SyntheticKcatData.Generate(500, seed:=20261129)
        Dim split As KcatDataSplit = SyntheticKcatData.Split(samples, testRatio:=0.25, seed:=7)

        Call DebugAudit.AreEqual(500, samples.Count, "合成样本数量")
        Call DebugAudit.Test(split.Train.Count + split.Test.Count = samples.Count,
                             "训练集与测试集数量之和应当等于样本总数")
        Call DebugAudit.Test(samples.All(Function(s) s.Kcat > 0 AndAlso s.Vmax > 0 AndAlso s.Km > 0),
                             "合成标签应当全部为正数")
        Call DebugAudit.Test(samples.All(Function(s) Not String.IsNullOrWhiteSpace(s.ProductSmiles)),
                             "合成样本应当都带有产物 SMILES")
        Call DebugAudit.Test(samples.All(Function(s) s.Direction = 0 OrElse s.Direction = 1),
                             "合成样本的反应方向应当只有 0 与 1")

        Dim ecClasses As Integer() = samples.Select(Function(s) s.EcLevel1).Distinct().OrderBy(Function(v) v).ToArray()
        Dim directions As Integer() = samples.Select(Function(s) s.Direction).Distinct().OrderBy(Function(v) v).ToArray()

        Call trace("EC level-1 classes: " & String.Join(",", ecClasses))
        Call trace("directions: " & String.Join(",", directions))

        Call DebugAudit.AreEqual(7, ecClasses.Length, "合成样本应当覆盖全部 7 个 EC 一级分类")
        Call DebugAudit.AreEqual(2, directions.Length, "合成样本应当同时包含可逆与不可逆反应")

        Call DebugAudit.Capture("trainSamples", split.Train.Count)
        Call DebugAudit.Capture("testSamples", split.Test.Count)

        ' ------------------------------------------------------------------
        ' 4. 训练：三路分支只训练一次，融合层用 Ensemble
        ' ------------------------------------------------------------------
        Call trace("stage 4: train the triplet ensemble model")

        Dim options As New KcatOptions With {
            .Protein = New ProteinMatrixOptions With {
                .GridSize = proteinGrid
            },
            .Molecule = New MoleculeMatrixOptions With {
                .GridSize = moleculeGrid
            },
            .Product = New MoleculeMatrixOptions With {
                .GridSize = moleculeGrid
            },
            .ProteinBranch = New CnnBranchOptions With {
                .EmbeddingSize = 16,
                .ConvFilters = New Integer() {8, 16, 16},
                .KernelSize = 3,
                .Stride = 1,
                .Padding = 1,
                .PoolSize = 2,
                .Epochs = 30,
                .BatchSize = 16,
                .Solver = CnnSolver.SGD,
                .LearningRate = 0.01,
                .L2Decay = 0,
                .Dropout = 0.15
            },
            .MoleculeBranch = New CnnBranchOptions With {
                .EmbeddingSize = 12,
                .ConvFilters = New Integer() {8, 16, 16},
                .KernelSize = 3,
                .Stride = 1,
                .Padding = 1,
                .PoolSize = 2,
                .Epochs = 25,
                .BatchSize = 16,
                .Solver = CnnSolver.SGD,
                .LearningRate = 0.01,
                .L2Decay = 0,
                .Dropout = 0.2
            },
            .ProductBranch = New CnnBranchOptions With {
                .EmbeddingSize = 12,
                .ConvFilters = New Integer() {8, 16, 16},
                .KernelSize = 3,
                .Stride = 1,
                .Padding = 1,
                .PoolSize = 2,
                .Epochs = 25,
                .BatchSize = 16,
                .Solver = CnnSolver.SGD,
                .LearningRate = 0.01,
                .L2Decay = 0,
                .Dropout = 0.2
            },
            .Ensemble = New EnsembleOptions With {
                .AuxScale = 2.0,
                .ForestTrees = 60,
                .XGBoostRounds = 120,
                .XGBoostMaxDepth = 4,
                .ClassifierRounds = 60,
                .ClassifierMaxDepth = 4,
                .MinSamplesPerClass = 5,
                .Seed = 42
            },
            .Seed = 42
        }

        Dim validateError As String = Nothing

        Call DebugAudit.Test(options.Validate(validateError), "默认配置应当通过校验：" & If(validateError, ""))

        Dim model As New KcatFusionModel(options)

        CnnBranch.SetThreads(4)

        Dim features As KcatFeatureSet = model.PrepareFeatures(split.Train, trace)

        Call DebugAudit.AreEqual(split.Train.Count, features.SampleCount, "特征样本数量应当与训练集一致")
        Call DebugAudit.AreEqual(16 + 12 + 12, features.Features(0).Length,
                                 "拼接特征维度应当等于三路嵌入维度之和")

        Dim featureVarianceValue As Double = featureVariance(features.Features)

        Call trace($"concat feature variance (mean over columns) = {featureVarianceValue:G6}")
        Call DebugAudit.Test(featureVarianceValue > 0.000001,
                             "拼接特征在样本之间必须存在差异，否则融合层无法学习")

        Call trace($"enzyme loss    first={features.EnzymeLoss.First():G5} last={features.EnzymeLoss.Last():G5}")
        Call trace($"substrate loss first={features.SubstrateLoss.First():G5} last={features.SubstrateLoss.Last():G5}")
        Call trace($"product loss   first={features.ProductLoss.First():G5} last={features.ProductLoss.Last():G5}")

        Call DebugAudit.Test(features.EnzymeLoss.Last() < features.EnzymeLoss.First() * 0.99,
                             "酶分支的损失应当下降")
        Call DebugAudit.Test(features.SubstrateLoss.Last() < features.SubstrateLoss.First() * 0.9,
                             "底物分支的损失应当明显下降")
        Call DebugAudit.Test(features.ProductLoss.Last() < features.ProductLoss.First() * 0.9,
                             "产物分支的损失应当明显下降")

        Dim report As KcatTrainingReport = model.FitFusion(trace)
        Dim trainMetrics As KcatMetric() = report.Metrics
        Dim trainDirection As KcatClassificationMetric = report.DirectionMetric
        Dim trainEc As KcatEcMetric = report.EcMetric

        Call trace("training set metrics:" & vbCrLf &
                   KcatEvaluation.FormatTable(trainMetrics) &
                   If(trainDirection Is Nothing, "", trainDirection.ToString() & vbCrLf) &
                   If(trainEc Is Nothing, "", trainEc.ToString()))

        Call DebugAudit.Test(report.MeanR2 > 0.35, $"训练集平均 R² 应当大于 0.35，实际 {report.MeanR2:F4}")

        If trainDirection IsNot Nothing Then
            Call DebugAudit.Test(trainDirection.Accuracy > 0.70,
                                 $"方向分类的训练集准确率应当大于 0.70，实际 {trainDirection.Accuracy:F4}")
        Else
            Call DebugAudit.Test(False, "合成数据同时包含两个方向，方向分类器不应当被禁用")
        End If

        If trainEc IsNot Nothing Then
            Call DebugAudit.Test(trainEc.Top1 > 0.40,
                                 $"EC 分类的训练集 Top-1 应当大于 0.40，实际 {trainEc.Top1:F4}")
        Else
            Call DebugAudit.Test(False, "合成数据覆盖 7 个 EC 类别，EC 分类器不应当被禁用")
        End If

        ' ---- 4.1 测试集评估 ----
        Dim testTargets As Double()() = split.Test.Select(Function(s) s.TargetVector()).ToArray()
        Dim testPredictions As KcatPrediction() = model.PredictBatch(split.Test)

        Call DebugAudit.AreEqual(split.Test.Count, testPredictions.Length, "测试集预测数量应当与样本数量一致")

        Dim testMetrics As KcatMetric() = KcatEvaluation.Evaluate(testPredictions, testTargets)
        Dim testDirection As KcatClassificationMetric = KcatEvaluation.EvaluateDirection(testPredictions, testTargets)
        Dim testEc As KcatEcMetric = KcatEvaluation.EvaluateEc(testPredictions, testTargets)

        Call trace("test set metrics:" & vbCrLf &
                   KcatEvaluation.FormatTable(testMetrics) &
                   If(testDirection Is Nothing, "", testDirection.ToString() & vbCrLf) &
                   If(testEc Is Nothing, "", testEc.ToString()))

        Call trace("prediction diagnostics:" & vbCrLf & predictionDiagnostics(testTargets, testPredictions, model))

        Call assertTestQuality("ensemble", testMetrics, 0.05)

        Call DebugAudit.Test(testPredictions.All(Function(p) isFinite(p.Kcat) AndAlso p.Kcat > 0),
                             "预测的 kcat 应当为有限正数")
        Call DebugAudit.Test(testPredictions.All(Function(p) isFinite(p.Vmax) AndAlso p.Vmax > 0),
                             "预测的 Vmax 应当为有限正数")
        Call DebugAudit.Test(testPredictions.All(Function(p) isFinite(p.Km) AndAlso p.Km > 0),
                             "预测的 Km 应当为有限正数")
        Call DebugAudit.Test(testPredictions.All(Function(p) p.Direction = 0 OrElse p.Direction = 1),
                             "预测的反应方向应当只有 0 与 1")
        Call DebugAudit.Test(testPredictions.All(Function(p) p.EcOneHot.Length = KcatTargetIndex.EcCount),
                             "预测的 EC one-hot 应当为 7 维")
        Call DebugAudit.Test(testPredictions.All(Function(p) p.EcOneHot.Sum() <= 1.0),
                             "预测的 EC one-hot 最多命中一位")

        If testDirection IsNot Nothing Then
            Call DebugAudit.Test(testDirection.Accuracy > 0.60,
                                 $"方向分类的测试集准确率应当大于 0.60，实际 {testDirection.Accuracy:F4}")
        End If

        If testEc IsNot Nothing Then
            Call DebugAudit.Test(testEc.Top1 > 0.35,
                                 $"EC 分类的测试集 Top-1 应当大于 0.35，实际 {testEc.Top1:F4}")
            Call DebugAudit.Test(testEc.Top3 > 0.55,
                                 $"EC 分类的测试集 Top-3 应当大于 0.55，实际 {testEc.Top3:F4}")
        End If

        Call DebugAudit.Capture("trainR2", report.MeanR2)
        Call DebugAudit.Capture("testR2", KcatEvaluation.MeanR2(testMetrics))

        If testDirection IsNot Nothing Then
            Call DebugAudit.Capture("directionAccuracy", testDirection.Accuracy)
        End If
        If testEc IsNot Nothing Then
            Call DebugAudit.Capture("ecTop1", testEc.Top1)
            Call DebugAudit.Capture("ecTop3", testEc.Top3)
        End If

        ' ------------------------------------------------------------------
        ' 5. 模型持久化往返
        ' ------------------------------------------------------------------
        Call trace("stage 5: model persistence round trip")

        Dim modelDir As String = IO.Path.Combine(outDir, "model")

        Call model.SaveModel(modelDir)

        ' 覆盖保存一次，确保旧模型残留不会影响装载
        Call model.SaveModel(modelDir)

        Call DebugAudit.Test(File.Exists(IO.Path.Combine(modelDir, "manifest.txt")), "模型清单应当写出")
        Call DebugAudit.Test(File.Exists(IO.Path.Combine(modelDir, "targets.txt")), "目标编解码参数应当写出")
        Call DebugAudit.Test(File.Exists(IO.Path.Combine(modelDir, "enzyme.cnn")), "酶分支模型应当写出")
        Call DebugAudit.Test(File.Exists(IO.Path.Combine(modelDir, "substrate.cnn")), "底物分支模型应当写出")
        Call DebugAudit.Test(File.Exists(IO.Path.Combine(modelDir, "product.cnn")), "产物分支模型应当写出")

        For Each name As String In EnsembleKcatFusion.ContinuousNames
            Call DebugAudit.Test(File.Exists(IO.Path.Combine(modelDir, "fusion", name, "model.json")),
                                 $"融合子模型 {name} 应当写出模型包清单")
        Next

        Dim reloaded As New KcatFusionModel()
        Call reloaded.LoadModel(modelDir)

        Call DebugAudit.Test(reloaded.IsTrained, "模型装载之后应当处于已训练状态")
        Call DebugAudit.Test(reloaded.Options.Product.GridSize = moleculeGrid, "装载之后产物网格尺寸应当保持一致")
        Call DebugAudit.Test(reloaded.Fusion.EcModel IsNot Nothing, "装载之后 EC 分类器应当存在")
        Call DebugAudit.Test(reloaded.Fusion.DirectionModel IsNot Nothing, "装载之后方向分类器应当存在")

        Dim probe As KcatSample = split.Test.First()
        Dim before As KcatPrediction = model.Predict(probe.Sequence, probe.Smiles, probe.ProductSmiles, probe.ProteinId)
        Dim after As KcatPrediction = reloaded.Predict(probe.Sequence, probe.Smiles, probe.ProductSmiles, probe.ProteinId)

        Call DebugAudit.Test(nearlyEqual(before.Kcat, after.Kcat, 1.0E-6),
                             $"往返之后 kcat 应当一致：{before.Kcat} vs {after.Kcat}")
        Call DebugAudit.Test(nearlyEqual(before.Vmax, after.Vmax, 1.0E-6),
                             $"往返之后 Vmax 应当一致：{before.Vmax} vs {after.Vmax}")
        Call DebugAudit.Test(nearlyEqual(before.Km, after.Km, 1.0E-6),
                             $"往返之后 Km 应当一致：{before.Km} vs {after.Km}")
        Call DebugAudit.AreEqual(before.Direction, after.Direction, "往返之后反应方向应当一致")
        Call DebugAudit.AreEqual(before.EcLevel1, after.EcLevel1, "往返之后 EC 一级分类应当一致")
        Call DebugAudit.Test(before.EcOneHot.Zip(after.EcOneHot, Function(a, b) nearlyEqual(a, b, 1.0E-9)).All(Function(ok) ok),
                             "往返之后 EC one-hot 应当一致")

        Dim embeddingA As Double() = model.Embed(probe.Sequence, probe.Smiles, probe.ProductSmiles)
        Dim embeddingB As Double() = reloaded.Embed(probe.Sequence, probe.Smiles, probe.ProductSmiles)

        Call DebugAudit.Test(embeddingA.Length = embeddingB.Length AndAlso
                             embeddingA.Zip(embeddingB, Function(a, b) nearlyEqual(a, b, 1.0E-9)).All(Function(ok) ok),
                             "往返之后嵌入向量应当一致")

        ' 整批预测逐条比对，确认融合层的五个子模型都被完整恢复
        Dim reloadedPredictions As KcatPrediction() = reloaded.PredictBatch(split.Test)
        Dim maxKcatDrift As Double = testPredictions.Zip(reloadedPredictions,
                                                         Function(a, b) Math.Abs(a.Kcat - b.Kcat)).Max()

        Call trace($"max kcat drift after reload = {maxKcatDrift:G6}")
        Call DebugAudit.Test(maxKcatDrift < 1.0E-6 * Math.Max(1.0, testPredictions.Max(Function(p) Math.Abs(p.Kcat))),
                             $"整批预测在往返之后应当保持一致，最大漂移 {maxKcatDrift:G6}")
        Call DebugAudit.Test(testPredictions.Zip(reloadedPredictions,
                                                 Function(a, b) a.Direction = b.Direction AndAlso a.EcLevel1 = b.EcLevel1).All(Function(ok) ok),
                             "整批预测在往返之后方向与 EC 分类应当完全一致")

        ' ------------------------------------------------------------------
        ' 6. 表格读写往返（真实数据接入路径）
        ' ------------------------------------------------------------------
        Call trace("stage 6: dataset io round trip")

        Dim csvPath As String = IO.Path.Combine(outDir, "synthetic-samples.csv")

        Call KcatDatasetIO.SaveSamples(samples, csvPath)

        Dim restored As List(Of KcatSample) = KcatDatasetIO.LoadSamples(csvPath)

        Call DebugAudit.AreEqual(samples.Count, restored.Count, "CSV 往返之后样本数量应当一致")
        Call DebugAudit.Test(restored.All(Function(s) Not String.IsNullOrWhiteSpace(s.Sequence) AndAlso
                                                  Not String.IsNullOrWhiteSpace(s.Smiles)),
                             "CSV 往返之后序列与底物 SMILES 不应为空")
        Call DebugAudit.Test(restored.All(Function(s) Not String.IsNullOrWhiteSpace(s.ProductSmiles)),
                             "CSV 往返之后产物 SMILES 不应为空")
        Call DebugAudit.Test(restored.All(Function(s) s.Direction = 0 OrElse s.Direction = 1),
                             "CSV 往返之后反应方向应当保留")
        Call DebugAudit.Test(restored.All(Function(s) s.EcLevel1 >= 1 AndAlso s.EcLevel1 <= 7),
                             "CSV 往返之后 EC 一级分类应当保留")
        Call DebugAudit.Test(nearlyEqual(samples(0).Kcat, restored(0).Kcat, 1.0E-6),
                             $"CSV 往返之后 kcat 应当一致：{samples(0).Kcat} vs {restored(0).Kcat}")
        Call DebugAudit.AreEqual(samples(0).EcLevel1, restored(0).EcLevel1, "CSV 往返之后 EC 一级分类应当一致")

        Dim predictionPath As String = IO.Path.Combine(outDir, "predictions.csv")

        Call KcatDatasetIO.SavePredictions(testPredictions, predictionPath)
        Call DebugAudit.Test(File.Exists(predictionPath) AndAlso New FileInfo(predictionPath).Length > 0,
                             "预测结果表应当写出非空内容")

        Dim comparisonPath As String = IO.Path.Combine(outDir, "comparison.csv")

        Call KcatDatasetIO.SaveComparison(split.Test, testPredictions, comparisonPath)
        Call DebugAudit.Test(File.Exists(comparisonPath) AndAlso New FileInfo(comparisonPath).Length > 0,
                             "预测对照表应当写出非空内容")

        ' ------------------------------------------------------------------
        ' 7. 报告落盘
        ' ------------------------------------------------------------------
        Call trace("stage 7: writing reports")

        Dim summary As New StringBuilder()

        Call summary.AppendLine("=== enzyme reaction triplet ensemble self test ===")
        Call summary.AppendLine()
        Call summary.AppendLine("[training]")
        Call summary.AppendLine(report.FormatSummary())
        Call summary.AppendLine("[test set]")
        Call summary.AppendLine(KcatEvaluation.FormatTable(testMetrics))
        If testDirection IsNot Nothing Then
            Call summary.AppendLine(testDirection.ToString())
        End If
        If testEc IsNot Nothing Then
            Call summary.AppendLine(testEc.ToString())
        End If
        Call summary.AppendLine()
        Call summary.AppendLine("[persistence] model directory = " & modelDir)
        Call summary.AppendLine("[assertions] failures = " & DebugAudit.FailureCount)

        Dim summaryPath As String = IO.Path.Combine(outDir, "kcat-summary.txt")

        Call File.WriteAllText(summaryPath, summary.ToString(), Encoding.UTF8)
        Call File.WriteAllText(IO.Path.Combine(outDir, "kcat-training-log.txt"), log.ToString(), Encoding.UTF8)

        Dim reportPath As String = IO.Path.Combine(outDir, "kcat-test-report.txt")

        Call DebugAudit.SaveReport(reportPath)

        Call trace("summary written to: " & summaryPath)
        Call trace("audit report written to: " & reportPath)
        Call trace("assertion failures: " & DebugAudit.FailureCount)

        Console.WriteLine()
        Console.WriteLine(DebugAudit.Dump())

        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    ''' <summary>判断二维方阵是否对称。</summary>
    Private Function isSymmetric(m As Double(,), tolerance As Double) As Boolean
        Dim n As Integer = m.GetLength(0)

        For i As Integer = 0 To n - 1
            For j As Integer = 0 To n - 1
                If Math.Abs(m(i, j) - m(j, i)) > tolerance Then Return False
            Next
        Next

        Return True
    End Function

    ''' <summary>计算特征矩阵各列方差再取平均，用于判断嵌入是否含有样本间差异。</summary>
    Private Function featureVariance(x As Double()()) As Double
        If x Is Nothing OrElse x.Length < 2 Then Return 0

        Dim columns As Integer = x(0).Length
        Dim total As Double = 0

        For c As Integer = 0 To columns - 1
            Dim col As Integer = c
            Dim values As Double() = x.Select(Function(r) r(col)).ToArray()
            Dim mean As Double = values.Average()

            total += values.Select(Function(v) (v - mean) * (v - mean)).Average()
        Next

        Return total / columns
    End Function

    Private Function isFinite(v As Double) As Boolean
        Return Not Double.IsNaN(v) AndAlso Not Double.IsInfinity(v)
    End Function

    Private Function nearlyEqual(a As Double, b As Double, tolerance As Double) As Boolean
        Return Math.Abs(a - b) <= tolerance * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)))
    End Function

    ''' <summary>
    ''' 生成预测分布的诊断文本：每个连续目标的观测/预测均值与标准差、前几行明细，
    ''' 以及 EC 分类器的类别顺序与前几行的概率分布。指标异常时用来定位问题。
    ''' </summary>
    Private Function predictionDiagnostics(targets As Double()(), predictions As KcatPrediction(),
                                           model As KcatFusionModel) As String
        Dim fusion As EnsembleKcatFusion = model.Fusion
        Dim sb As New StringBuilder()
        Dim transform As KcatTargetTransform = model.Encoder.Continuous

        Call sb.AppendLine($"  transform    log10={String.Join(",", transform.Log10)} " &
                           $"mean=[{String.Join(", ", transform.Mean.Select(Function(v) v.ToString("G6")))}] " &
                           $"std=[{String.Join(", ", transform.Std.Select(Function(v) v.ToString("G6")))}]")

        For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
            Dim column As Integer = j
            Dim actual As Double() = targets.Select(Function(r) r(column)).ToArray()
            Dim predicted As Double() = predictions.Select(Function(p) p.ContinuousVector()(column)).ToArray()

            Call sb.AppendLine($"  {KcatTargetIndex.Names(column),-6} actual mean={actual.Average():G6} sd={sd(actual):G6} " &
                               $"min={actual.Min():G6} max={actual.Max():G6} | " &
                               $"predicted mean={predicted.Average():G6} sd={sd(predicted):G6} " &
                               $"min={predicted.Min():G6} max={predicted.Max():G6}")
        Next

        Call sb.AppendLine("  first 5 rows (kcat / Vmax / Km):")

        For i As Integer = 0 To Math.Min(5, targets.Length) - 1
            Call sb.AppendLine($"    actual    {targets(i)(0):G6} {targets(i)(1):G6} {targets(i)(2):G6}  " &
                               $"predicted {predictions(i).Kcat:G6} {predictions(i).Vmax:G6} {predictions(i).Km:G6}")
        Next

        If fusion IsNot Nothing AndAlso fusion.EcModel IsNot Nothing Then
            Call sb.AppendLine("  EC classes: " &
                               String.Join(",", fusion.EcModel.Classes.Select(Function(v) v.ToString("F0"))))
            Call sb.AppendLine("  first 5 EC predictions (observed -> predicted, probabilities):")

            For i As Integer = 0 To Math.Min(5, targets.Length) - 1
                Dim observed As Integer = KcatTargetEncoder.EcLevelOfOneHotOf(targets(i))

                Call sb.AppendLine($"    EC{observed} -> EC{predictions(i).EcLevel1}  [" &
                                   String.Join(", ", predictions(i).EcProbability.Select(Function(v) v.ToString("F3"))) & "]")
            Next
        End If

        ' 各基学习器在训练集上的单独表现，用于定位是哪一个算法拖累了投票结果
        If model.LastFeatures IsNot Nothing AndAlso fusion.ContinuousModels IsNot Nothing Then
            Dim features As Double()() = model.LastFeatures.ScaledFeatures
            Dim trainTargets As Double()() = model.LastFeatures.Targets

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim column As Integer = j
                Dim actual As Double() = trainTargets.Select(Function(r) r(column)).ToArray()
                Dim voting = fusion.ContinuousModels(j)
                Dim ensembleZ As Double() = features.Select(Function(row) voting.Predict(row)).ToArray()

                Call sb.AppendLine($"  train R2 ({KcatTargetIndex.Names(column)}): " &
                                   $"voting={r2(inverseColumn(model, column, ensembleZ), actual):F4}")

                For k As Integer = 0 To voting.BaseModels.Length - 1
                    Dim baseModel = voting.BaseModels(k)
                    Dim z As Double() = features.Select(Function(row) baseModel.Predict(row)).ToArray()

                    Call sb.AppendLine($"    base[{k}] {baseModel.GetType().Name} = " &
                                       $"{r2(inverseColumn(model, column, z), actual):F4} " &
                                       $"z[{z.Min():F2},{z.Max():F2}] sd={sd(z):F2} " &
                                       $"expected z[{model.LastFeatures.EncodedTargets.Min(Function(r) r(column)):F2}," &
                                       $"{model.LastFeatures.EncodedTargets.Max(Function(r) r(column)):F2}]")
                Next
            Next
        End If

        If model.LastFeatures IsNot Nothing AndAlso fusion.EcModel IsNot Nothing Then
            Dim features As Double()() = model.LastFeatures.ScaledFeatures
            Dim level As Integer() = model.LastFeatures.Targets _
                .Select(Function(r) KcatTargetEncoder.EcLevelOfOneHotOf(r)).ToArray()

            Call sb.AppendLine("  EC train accuracy:")

            For k As Integer = 0 To fusion.EcModel.BaseModels.Length - 1
                Dim baseModel = fusion.EcModel.BaseModels(k)
                Dim classes As Double() = baseModel.Classes
                Dim hit As Integer = 0
                Dim total As Integer = 0

                For i As Integer = 0 To features.Length - 1
                    If level(i) < 1 Then Continue For

                    total += 1

                    Dim probability As Double() = baseModel.PredictProbability(features(i))
                    Dim best As Integer = -1
                    Dim bestValue As Double = -1

                    For t As Integer = 0 To probability.Length - 1
                        If probability(t) > bestValue Then
                            bestValue = probability(t)
                            best = t
                        End If
                    Next

                    If best >= 0 AndAlso best < classes.Length AndAlso
                       CInt(Math.Round(classes(best))) = level(i) Then
                        hit += 1
                    End If
                Next

                Call sb.AppendLine($"    base[{k}] {baseModel.GetType().Name} = " &
                                   $"{If(total = 0, 0, hit / CDbl(total)):F4}")
            Next
        End If

        Return sb.ToString()
    End Function

    ''' <summary>把单列的训练空间预测值还原为原始量纲。</summary>
    Private Function inverseColumn(model As KcatFusionModel, column As Integer, z As Double()) As Double()
        Dim result As Double() = New Double(z.Length - 1) {}
        Dim probe As Double() = New Double(KcatTargetIndex.ContinuousCount - 1) {}

        For i As Integer = 0 To z.Length - 1
            probe(column) = z(i)
            result(i) = model.Encoder.Continuous.Inverse(probe)(column)
        Next

        Return result
    End Function

    ''' <summary>计算决定系数。</summary>
    Private Function r2(predicted As Double(), actual As Double()) As Double
        If predicted Is Nothing OrElse actual Is Nothing OrElse actual.Length < 2 Then Return 0

        Dim mean As Double = actual.Average()
        Dim ssTotal As Double = actual.Sum(Function(v) (v - mean) * (v - mean))
        Dim ssResidual As Double = predicted.Zip(actual, Function(p, a) (p - a) * (p - a)).Sum()

        Return If(ssTotal <= 0.000000001, 0.0, 1.0 - ssResidual / ssTotal)
    End Function

    ''' <summary>样本标准差。</summary>
    Private Function sd(values As Double()) As Double
        If values Is Nothing OrElse values.Length < 2 Then Return 0

        Dim mean As Double = values.Average()

        Return Math.Sqrt(values.Select(Function(v) (v - mean) * (v - mean)).Average())
    End Function

    ''' <summary>逐个连续目标断言测试集的决定系数达到给定阈值。</summary>
    Private Sub assertTestQuality(label As String, metrics As KcatMetric(), threshold As Double)
        For Each metric As KcatMetric In metrics
            Call DebugAudit.Test(metric.R2 > threshold,
                                 $"{label} 测试集 {metric.Target} 的 R² 应当大于 {threshold}，实际 {metric.R2:F4}")
        Next
    End Sub

End Module
