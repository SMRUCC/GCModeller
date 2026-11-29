Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat

''' <summary>
''' kcat 融合预测模型的自测程序：用合成数据走通「编码 → 分支训练 → 融合回归 → 评估 → 持久化」
''' 全流程，并通过 <see cref="DebugAudit"/> 记录断言与指标，最终落盘为测试报告。
''' </summary>
Module KcatDemo

    ''' <summary>
    ''' 运行 kcat 融合模型的自测。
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
        ' 1. 编码器自检
        ' ------------------------------------------------------------------
        Call trace("stage 1: encoder smoke test")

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
        Call DebugAudit.Test(moleculeImage.Where(Function(v) v > 0).Count() > 0,
                             "分子图像应当包含非零像素")

        Dim badImage As Double() = Nothing
        Dim badError As String = Nothing

        Call DebugAudit.Test(Not moleculeEncoder.TryEncode("", badImage, badError),
                             "空 SMILES 应当编码失败并返回 False")

        ' 无法解析的输入不允许让流程中断：要么返回 False，要么产出确定形状的矩阵
        Dim garbage As Double() = moleculeEncoder.Encode("这不是一个SMILES")

        Call DebugAudit.Test(garbage IsNot Nothing AndAlso
                             garbage.Length = moleculeGrid * moleculeGrid * MoleculeGridEncoder.ChannelCount,
                             "无法解析的 SMILES 也应当返回确定形状的矩阵")

        ' 卷积前向探针：验证不同输入确实会产生不同的嵌入向量（区分单通道与多通道输入）
        Call trace("conv probe d=1 distinct=" & convProbeDistinct(1))
        Call trace("conv probe d=2 distinct=" & convProbeDistinct(2))
        Call trace("conv probe d=13 distinct=" & convProbeDistinct(MoleculeGridEncoder.ChannelCount))

        ' ------------------------------------------------------------------
        ' 2. 合成数据集
        ' ------------------------------------------------------------------
        Call trace("stage 2: synthetic dataset")

        Dim samples As List(Of KcatSample) = SyntheticKcatData.Generate(500, seed:=20261129)
        Dim split As KcatDataSplit = SyntheticKcatData.Split(samples, testRatio:=0.25, seed:=7)

        Call DebugAudit.AreEqual(500, samples.Count, "合成样本数量")
        Call DebugAudit.Test(split.Train.Count + split.Test.Count = samples.Count,
                             "训练集与测试集数量之和应当等于样本总数")
        Call DebugAudit.Test(samples.All(Function(s) s.Kcat > 0 AndAlso s.Vmax > 0 AndAlso s.Km > 0),
                             "合成标签应当全部为正数")

        Call DebugAudit.Capture("trainSamples", split.Train.Count)
        Call DebugAudit.Capture("testSamples", split.Test.Count)

        ' ------------------------------------------------------------------
        ' 3. 训练：分支只训练一次，融合头分别用 MLP 与 XGBoost
        ' ------------------------------------------------------------------
        Call trace("stage 3: train fusion model")

        Dim options As New KcatOptions With {
            .Protein = New ProteinMatrixOptions With {
                .GridSize = proteinGrid
            },
            .Molecule = New MoleculeMatrixOptions With {
                .GridSize = moleculeGrid
            },
            .ProteinBranch = New CnnBranchOptions With {
                .EmbeddingSize = 16,
                .ConvFilters = New Integer() {8, 16, 16},
                .KernelSize = 3,
                .Stride = 1,
                .Padding = 1,
                .PoolSize = 2,
                .Epochs = 60,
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
                .Epochs = 40,
                .BatchSize = 16,
                .Solver = CnnSolver.SGD,
                .LearningRate = 0.01,
                .L2Decay = 0,
                .Dropout = 0.2
            },
            .Fusion = New FusionOptions With {
                .Backend = KcatFusionBackend.MLP,
                .HiddenSizes = New Integer() {32},
                .Epochs = 400,
                .LearningRate = 0.001,
                .BatchSize = 32
            },
            .Seed = 42
        }

        Dim validateError As String = Nothing

        Call DebugAudit.Test(options.Validate(validateError), "默认配置应当通过校验：" & If(validateError, ""))

        Dim model As New KcatFusionModel(options)

        CnnBranch.SetThreads(4)

        Dim features As KcatFeatureSet = model.PrepareFeatures(split.Train, trace)

        Call DebugAudit.AreEqual(split.Train.Count, features.SampleCount, "特征样本数量应当与训练集一致")
        Call DebugAudit.AreEqual(16 + 12, features.Features(0).Length, "拼接特征维度应当等于两路嵌入维度之和")

        Dim featureVarianceValue As Double = featureVariance(features.Features)

        Call trace($"concat feature variance (mean over columns) = {featureVarianceValue:G6}")
        Call trace("row0 first 6: " & String.Join(", ", features.Features(0).Take(6).Select(Function(v) v.ToString("G4"))))
        Call trace("row1 first 6: " & String.Join(", ", features.Features(1).Take(6).Select(Function(v) v.ToString("G4"))))

        Call DebugAudit.Test(featureVarianceValue > 0.000001,
                             "拼接特征在样本之间必须存在差异，否则融合头无法学习")
        Call trace($"protein loss first={features.ProteinLoss.First():G5} last={features.ProteinLoss.Last():G5}")
        Call trace($"molecule loss first={features.MoleculeLoss.First():G5} last={features.MoleculeLoss.Last():G5}")

        Call DebugAudit.Test(features.ProteinLoss.Last() < features.ProteinLoss.First() * 0.99,
                             "蛋白分支的损失应当下降")
        Call DebugAudit.Test(features.MoleculeLoss.Last() < features.MoleculeLoss.First() * 0.9,
                             "代谢物分支的损失应当明显下降")

        ' ---- 3.1 MLP 融合 ----
        options.Fusion.Backend = KcatFusionBackend.MLP

        Dim mlpReport As KcatTrainingReport = model.FitFusion(trace)
        Dim mlpTest As KcatMetric() = evaluate(model, split.Test)

        Call trace("MLP training metrics:" & vbCrLf & KcatEvaluation.FormatTable(mlpReport.Metrics))
        Call trace("MLP test metrics:" & vbCrLf & KcatEvaluation.FormatTable(mlpTest))

        Call DebugAudit.Test(mlpReport.MeanR2 > 0.30, $"MLP 训练集平均 R² 应当大于 0.30，实际 {mlpReport.MeanR2:F4}")

        Call assertTestQuality("MLP", mlpTest, 0.05)

        Dim mlpPredictions As KcatPrediction() = model.PredictBatch(split.Test)

        Call DebugAudit.Test(mlpPredictions.All(Function(p) isFinite(p.Kcat) AndAlso p.Kcat > 0), "MLP 预测的 kcat 应当为有限正数")
        Call DebugAudit.Test(mlpPredictions.All(Function(p) isFinite(p.Vmax) AndAlso p.Vmax > 0), "MLP 预测的 Vmax 应当为有限正数")
        Call DebugAudit.Test(mlpPredictions.All(Function(p) isFinite(p.Km) AndAlso p.Km > 0), "MLP 预测的 Km 应当为有限正数")

        Call DebugAudit.Capture("mlpTrainR2", mlpReport.MeanR2)
        Call DebugAudit.Capture("mlpTestR2", KcatEvaluation.MeanR2(mlpTest))

        ' ---- 3.2 XGBoost 融合（复用同一个分支特征） ----
        options.Fusion.Backend = KcatFusionBackend.XGBoost

        Dim xgbReport As KcatTrainingReport = model.FitFusion(trace)
        Dim xgbTest As KcatMetric() = evaluate(model, split.Test)

        Call trace("XGBoost training metrics:" & vbCrLf & KcatEvaluation.FormatTable(xgbReport.Metrics))
        Call trace("XGBoost test metrics:" & vbCrLf & KcatEvaluation.FormatTable(xgbTest))

        Call DebugAudit.Test(xgbReport.MeanR2 > 0.30, $"XGBoost 训练集平均 R² 应当大于 0.30，实际 {xgbReport.MeanR2:F4}")

        Call assertTestQuality("XGBoost", xgbTest, 0.05)

        Call DebugAudit.Capture("xgbTrainR2", xgbReport.MeanR2)
        Call DebugAudit.Capture("xgbTestR2", KcatEvaluation.MeanR2(xgbTest))

        ' ------------------------------------------------------------------
        ' 4. 模型持久化往返
        ' ------------------------------------------------------------------
        Call trace("stage 4: model persistence round trip")

        Dim modelDir As String = IO.Path.Combine(outDir, "model")

        Call model.SaveModel(modelDir)

        Dim reloaded As New KcatFusionModel()
        Call reloaded.LoadModel(modelDir)

        Call DebugAudit.Test(reloaded.IsTrained, "模型装载之后应当处于已训练状态")

        Dim probe As KcatSample = split.Test.First()
        Dim before As KcatPrediction = model.Predict(probe.Sequence, probe.Smiles, probe.ProteinId)
        Dim after As KcatPrediction = reloaded.Predict(probe.Sequence, probe.Smiles, probe.ProteinId)

        Call DebugAudit.Test(nearlyEqual(before.Kcat, after.Kcat, 1.0E-6), $"往返之后 kcat 应当一致：{before.Kcat} vs {after.Kcat}")
        Call DebugAudit.Test(nearlyEqual(before.Vmax, after.Vmax, 1.0E-6), $"往返之后 Vmax 应当一致：{before.Vmax} vs {after.Vmax}")
        Call DebugAudit.Test(nearlyEqual(before.Km, after.Km, 1.0E-6), $"往返之后 Km 应当一致：{before.Km} vs {after.Km}")

        Dim embeddingA As Double() = model.Embed(probe.Sequence, probe.Smiles)
        Dim embeddingB As Double() = reloaded.Embed(probe.Sequence, probe.Smiles)

        Call DebugAudit.Test(embeddingA.Length = embeddingB.Length AndAlso
                             embeddingA.Zip(embeddingB, Function(a, b) nearlyEqual(a, b, 1.0E-9)).All(Function(ok) ok),
                             "往返之后嵌入向量应当一致")

        ' ------------------------------------------------------------------
        ' 5. 表格读写往返（真实数据接入路径）
        ' ------------------------------------------------------------------
        Call trace("stage 5: dataset io round trip")

        Dim csvPath As String = IO.Path.Combine(outDir, "synthetic-samples.csv")

        Call KcatDatasetIO.SaveSamples(samples, csvPath)

        Dim restored As List(Of KcatSample) = KcatDatasetIO.LoadSamples(csvPath)

        Call DebugAudit.AreEqual(samples.Count, restored.Count, "CSV 往返之后样本数量应当一致")
        Call DebugAudit.Test(restored.All(Function(s) Not String.IsNullOrWhiteSpace(s.Sequence) AndAlso
                                                  Not String.IsNullOrWhiteSpace(s.Smiles)),
                             "CSV 往返之后序列与 SMILES 不应为空")
        Call DebugAudit.Test(nearlyEqual(samples(0).Kcat, restored(0).Kcat, 1.0E-6),
                             $"CSV 往返之后 kcat 应当一致：{samples(0).Kcat} vs {restored(0).Kcat}")

        Dim comparisonPath As String = IO.Path.Combine(outDir, "mlp-comparison.csv")

        Call KcatDatasetIO.SaveComparison(split.Test, mlpPredictions, comparisonPath)
        Call DebugAudit.Test(File.Exists(comparisonPath) AndAlso new FileInfo(comparisonPath).Length > 0,
                             "预测对照表应当写出非空内容")

        ' ------------------------------------------------------------------
        ' 6. 报告落盘
        ' ------------------------------------------------------------------
        Call trace("stage 6: writing reports")

        Dim summary As New StringBuilder()

        Call summary.AppendLine("=== kcat fusion model self test ===")
        Call summary.AppendLine()
        Call summary.AppendLine("[MLP fusion]")
        Call summary.AppendLine(mlpReport.FormatSummary())
        Call summary.AppendLine("test set:")
        Call summary.AppendLine(KcatEvaluation.FormatTable(mlpTest))
        Call summary.AppendLine()
        Call summary.AppendLine("[XGBoost fusion]")
        Call summary.AppendLine(xgbReport.FormatSummary())
        Call summary.AppendLine("test set:")
        Call summary.AppendLine(KcatEvaluation.FormatTable(xgbTest))
        Call summary.AppendLine()
        Call summary.AppendLine($"[persistence] model directory = {modelDir}")
        Call summary.AppendLine($"[assertions] failures = {DebugAudit.FailureCount}")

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

    ''' <summary>
    ''' 构造一个未训练的卷积分支，用两张差异明显的图像调用前向，返回两个嵌入向量的最大逐元素差异。
    ''' 该值接近 0 说明卷积链路对输入不敏感。
    ''' </summary>
    Private Function convProbeDistinct(depth As Integer) As Double
        Dim size As Integer = 8
        Dim options As New CnnBranchOptions With {
            .EmbeddingSize = 6,
            .ConvFilters = New Integer() {4, 4},
            .KernelSize = 3,
            .Padding = 1,
            .PoolSize = 2,
            .Epochs = 1
        }

        Dim branch As New CnnBranch($"probe-d{depth}", size, size, depth, options)
        Dim imageA As Double() = New Double(size * size * depth - 1) {}
        Dim imageB As Double() = New Double(size * size * depth - 1) {}

        For i As Integer = 0 To imageA.Length - 1
            imageA(i) = If(i Mod 3 = 0, 1.0, 0.0)
            imageB(i) = If(i Mod 5 = 0, 1.0, 0.0)
        Next

        Dim embeddingA As Double() = branch.Encode(imageA)
        Dim embeddingB As Double() = branch.Encode(imageB)

        Return embeddingA.Zip(embeddingB, Function(a, b) Math.Abs(a - b)).Max()
    End Function

    ''' <summary>计算特征矩阵各列方差再取平均，用于判断嵌入是否含有样本间差异。</summary>
    Private Function featureVariance(x As Double()()) As Double
        If x Is Nothing OrElse x.Length < 2 Then Return 0

        Dim columns As Integer = x(0).Length
        Dim total As Double = 0

        For c As Integer = 0 To columns - 1
            Dim values As Double() = x.Select(Function(r) r(c)).ToArray()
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

    ''' <summary>逐个目标断言测试集的决定系数达到给定阈值。</summary>
    Private Sub assertTestQuality(label As String, metrics As KcatMetric(), threshold As Double)
        For Each metric As KcatMetric In metrics
            Call DebugAudit.Test(metric.R2 > threshold,
                                 $"{label} 测试集 {metric.Target} 的 R² 应当大于 {threshold}，实际 {metric.R2:F4}")
        Next
    End Sub

    ''' <summary>在给定样本集合上评估模型。</summary>
    Private Function evaluate(model As KcatFusionModel, samples As IEnumerable(Of KcatSample)) As KcatMetric()
        Dim list As KcatSample() = samples.ToArray()
        Dim predicted As Double()() = model.PredictBatch(list).Select(Function(p) p.TargetVector()).ToArray()
        Dim actual As Double()() = list.Select(Function(s) s.TargetVector()).ToArray()

        Return KcatEvaluation.Evaluate(predicted, actual)
    End Function

End Module
