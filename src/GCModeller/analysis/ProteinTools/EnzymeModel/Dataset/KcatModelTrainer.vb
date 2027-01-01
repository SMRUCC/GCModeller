Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Kcat.Dataset

    ''' <summary>
    ''' 一组样本上的评估结果：连续目标回归指标、方向分类指标与 EC 一级分类指标。
    ''' </summary>
    Public Class KcatEvaluationResult

        ''' <summary>参与评估的样本数量。</summary>
        Public Property Count As Integer

        ''' <summary>kcat / Vmax / Km 的回归指标。</summary>
        Public Property Metrics As KcatMetric() = New KcatMetric() {}

        ''' <summary>反应方向的分类指标。</summary>
        Public Property Direction As KcatClassificationMetric

        ''' <summary>EC 一级分类的指标。</summary>
        Public Property Ec As KcatEcMetric

        ''' <summary>三个连续目标 R² 的平均值。</summary>
        Public ReadOnly Property MeanR2 As Double
            Get
                Return KcatEvaluation.MeanR2(Metrics)
            End Get
        End Property

        ''' <summary>把评估结果渲染为多行文本。</summary>
        ''' <returns>回归表格 + 方向 + EC 指标。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"samples: {Count}")
            Call sb.Append(KcatEvaluation.FormatTable(Metrics))

            If Direction IsNot Nothing Then
                Call sb.AppendLine(Direction.ToString())
            End If
            If Ec IsNot Nothing Then
                Call sb.AppendLine(Ec.ToString())
            End If

            Return sb.ToString()
        End Function

        ''' <summary>返回单行摘要。</summary>
        ''' <returns>包含平均 R² 与方向准确率的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"n={Count} meanR2={MeanR2:F4} " &
                   $"direction={If(Direction Is Nothing, Double.NaN, Direction.Accuracy):F4} " &
                   $"ecTop1={If(Ec Is Nothing, Double.NaN, Ec.Top1):F4}"
        End Function

    End Class

    ''' <summary>
    ''' 训练 + 验证结果：模型、训练报告、训练/测试集指标与测试集预测。
    ''' </summary>
    Public Class KcatTrainingResult

        ''' <summary>训练好的模型。</summary>
        Public Property Model As KcatFusionModel

        ''' <summary>训练报告（损失曲线与配置快照）。</summary>
        Public Property Report As KcatTrainingReport

        ''' <summary>训练集指标。</summary>
        Public Property Train As KcatEvaluationResult

        ''' <summary>测试集指标。</summary>
        Public Property Test As KcatEvaluationResult

        ''' <summary>测试集预测结果。</summary>
        Public Property TestPredictions As KcatPrediction() = New KcatPrediction() {}

        ''' <summary>评估所用的测试样本（用于模型往返比对的探针）。</summary>
        Public Property TestSamples As KcatSample() = New KcatSample() {}

        ''' <summary>模型目录（调用 <see cref="Save"/> 之后才有值）。</summary>
        Public Property ModelDir As String

        ''' <summary>测试集上的平均 R²。</summary>
        Public ReadOnly Property MeanR2 As Double
            Get
                Return If(Test Is Nothing, 0.0, Test.MeanR2)
            End Get
        End Property

        ''' <summary>把训练与验证结果渲染为多行文本。</summary>
        ''' <returns>训练报告 + 训练集/测试集指标。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            If Report IsNot Nothing Then
                Call sb.AppendLine(Report.FormatSummary())
            End If

            Call sb.AppendLine("[training set]")

            If Train IsNot Nothing Then
                Call sb.Append(Train.FormatSummary())
            End If

            Call sb.AppendLine("[test set]")

            If Test IsNot Nothing Then
                Call sb.Append(Test.FormatSummary())
            End If

            Return sb.ToString()
        End Function

        ''' <summary>
        ''' 把模型、评估文本与预测表写入目录。
        ''' </summary>
        ''' <param name="outputDir">输出目录。</param>
        ''' <param name="modelDir">写出的模型目录。</param>
        ''' <param name="evaluationPath">写出的评估文本路径。</param>
        ''' <param name="predictionPath">写出的预测表路径。</param>
        Public Sub Save(outputDir As String, ByRef modelDir As String, ByRef evaluationPath As String,
                        ByRef predictionPath As String)
            If Model Is Nothing Then
                Throw New InvalidOperationException("模型尚未训练，无法保存")
            End If
            If String.IsNullOrWhiteSpace(outputDir) Then
                Throw New ArgumentException("输出目录不能为空", NameOf(outputDir))
            End If

            Call Directory.CreateDirectory(outputDir)

            modelDir = Path.Combine(outputDir, "model")
            evaluationPath = Path.Combine(outputDir, "kcat-evaluation.txt")
            predictionPath = Path.Combine(outputDir, "kcat-test-predictions.csv")

            Call Model.SaveModel(modelDir)
            Call File.WriteAllText(evaluationPath, FormatSummary(), Encoding.UTF8)

            If TestPredictions IsNot Nothing AndAlso TestPredictions.Length > 0 Then
                Call KcatDatasetIO.SavePredictions(TestPredictions, predictionPath)
            End If

            Me.ModelDir = modelDir
        End Sub

        ''' <summary>返回训练结果的单行摘要。</summary>
        ''' <returns>包含测试集平均 R² 的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"kcat training: test {Test}"
        End Function

    End Class

    ''' <summary>
    ''' 把数据集接到三路 CNN + Ensemble 模型上，完成训练、评估与模型落盘。
    ''' </summary>
    Public Module KcatModelTrainer

        ''' <summary>训练时至少需要的样本数量（由 <see cref="KcatFusionModel.PrepareFeatures"/> 决定）。</summary>
        Public Const MinSamples As Integer = 16

        ''' <summary>
        ''' 创建一个与数据集规模匹配的默认模型配置。
        ''' </summary>
        ''' <param name="grid">输入网格边长。</param>
        ''' <param name="epochs">三路 CNN 的训练轮数。</param>
        ''' <param name="seed">随机种子。</param>
        ''' <param name="minSamplesPerClass">类别参与训练所需的最少样本数。</param>
        ''' <param name="epochSampleSize">每个 epoch 参与更新的样本上限；0 表示全部。</param>
        ''' <param name="maxKernelSamples">SVR / SVM 最多使用的训练行数；0 表示不限。</param>
        ''' <returns>模型配置。</returns>
        Public Function CreateDefaultOptions(Optional grid As Integer = 24, Optional epochs As Integer = 25,
                                             Optional seed As Integer = 42,
                                             Optional minSamplesPerClass As Integer = 5,
                                             Optional epochSampleSize As Integer = 0,
                                             Optional maxKernelSamples As Integer = 1200) As KcatOptions
            Dim proteinBranch As New CnnBranchOptions With {
                .EmbeddingSize = 16,
                .ConvFilters = New Integer() {8, 16, 16},
                .Epochs = epochs,
                .Dropout = 0.15,
                .EpochSampleSize = epochSampleSize
            }
            Dim moleculeBranch As New CnnBranchOptions With {
                .EmbeddingSize = 12,
                .ConvFilters = New Integer() {8, 16, 16},
                .Epochs = epochs,
                .Dropout = 0.2,
                .EpochSampleSize = epochSampleSize
            }
            Dim productBranch As New CnnBranchOptions With {
                .EmbeddingSize = 12,
                .ConvFilters = New Integer() {8, 16, 16},
                .Epochs = epochs,
                .Dropout = 0.2,
                .EpochSampleSize = epochSampleSize
            }

            Return New KcatOptions With {
                .Protein = New ProteinMatrixOptions With {.GridSize = grid},
                .Molecule = New MoleculeMatrixOptions With {.GridSize = grid},
                .Product = New MoleculeMatrixOptions With {.GridSize = grid},
                .ProteinBranch = proteinBranch,
                .MoleculeBranch = moleculeBranch,
                .ProductBranch = productBranch,
                .Ensemble = New EnsembleOptions With {
                    .AuxScale = 2.0,
                    .ForestTrees = 60,
                    .XGBoostRounds = 120,
                    .XGBoostMaxDepth = 4,
                    .ClassifierRounds = 60,
                    .ClassifierMaxDepth = 4,
                    .MinSamplesPerClass = Math.Max(1, minSamplesPerClass),
                    .MaxKernelSamples = maxKernelSamples,
                    .Seed = seed
                },
                .Seed = seed
            }
        End Function

        ''' <summary>
        ''' 用数据集结果训练模型。
        ''' </summary>
        ''' <param name="dataset">数据集结果。</param>
        ''' <param name="options">模型配置；为空时使用 <see cref="CreateDefaultOptions"/>。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>训练与验证结果。</returns>
        Public Function Train(dataset As KcatDatasetResult, Optional options As KcatOptions = Nothing,
                              Optional log As Action(Of String) = Nothing) As KcatTrainingResult
            If dataset Is Nothing Then Throw New ArgumentNullException(NameOf(dataset))

            Return Train(dataset.Train, dataset.Test, options, log)
        End Function

        ''' <summary>
        ''' 用给定的训练集与测试集训练模型并评估。
        ''' </summary>
        ''' <param name="trainSamples">训练样本。</param>
        ''' <param name="testSamples">测试样本；为空时用训练集自评。</param>
        ''' <param name="options">模型配置。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>训练与验证结果。</returns>
        Public Function Train(trainSamples As KcatSample(), testSamples As KcatSample(),
                              Optional options As KcatOptions = Nothing,
                              Optional log As Action(Of String) = Nothing) As KcatTrainingResult
            If trainSamples Is Nothing OrElse trainSamples.Length < MinSamples Then
                Throw New InvalidOperationException(
                    $"训练样本只有 {If(trainSamples, New KcatSample() {}).Length} 条，至少需要 {MinSamples} 条")
            End If

            Dim config As KcatOptions = If(options, CreateDefaultOptions())
            Dim model As New KcatFusionModel(config)
            Dim report As KcatTrainingReport = model.Train(trainSamples, log)
            Dim trainEval As KcatEvaluationResult = Evaluate(model, trainSamples)
            Dim probes As KcatSample() = If(testSamples, trainSamples)
            Dim testEval As KcatEvaluationResult = Evaluate(model, probes)

            Return New KcatTrainingResult With {
                .Model = model,
                .Report = report,
                .Train = trainEval,
                .Test = testEval,
                .TestSamples = probes,
                .TestPredictions = model.PredictBatch(probes)
            }
        End Function

        ''' <summary>
        ''' 在给定样本上评估模型。
        ''' </summary>
        ''' <param name="model">已训练的模型。</param>
        ''' <param name="samples">评估样本。</param>
        ''' <returns>评估结果。</returns>
        Public Function Evaluate(model As KcatFusionModel, samples As KcatSample()) As KcatEvaluationResult
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            If samples Is Nothing OrElse samples.Length = 0 Then
                Return New KcatEvaluationResult()
            End If

            Dim predictions As KcatPrediction() = model.PredictBatch(samples)
            Dim targets As Double()() = samples.Select(Function(item) item.TargetVector()).ToArray()

            Return New KcatEvaluationResult With {
                .Count = samples.Length,
                .Metrics = KcatEvaluation.Evaluate(predictions, targets),
                .Direction = KcatEvaluation.EvaluateDirection(predictions, targets),
                .Ec = KcatEvaluation.EvaluateEc(predictions, targets)
            }
        End Function

        ''' <summary>
        ''' 保存模型并重新装载，返回两次预测之间的最大相对漂移。
        ''' </summary>
        ''' <param name="model">已训练的模型。</param>
        ''' <param name="samples">用于比对的样本。</param>
        ''' <param name="modelDir">模型目录（会被创建/覆盖）。</param>
        ''' <param name="reloaded">装载之后的模型。</param>
        ''' <returns>
        ''' kcat/Vmax/Km 的最大相对漂移；方向或 EC 分类不一致时返回
        ''' <see cref="Double.PositiveInfinity"/>。
        ''' </returns>
        Public Function RoundTripDrift(model As KcatFusionModel, samples As KcatSample(), modelDir As String,
                                       ByRef reloaded As KcatFusionModel) As Double
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            If samples Is Nothing OrElse samples.Length = 0 Then
                Throw New ArgumentException("用于往返比对的样本不能为空", NameOf(samples))
            End If

            Call model.SaveModel(modelDir)

            reloaded = New KcatFusionModel()
            Call reloaded.LoadModel(modelDir)

            Dim before As KcatPrediction() = model.PredictBatch(samples)
            Dim after As KcatPrediction() = reloaded.PredictBatch(samples)
            Dim drift As Double = 0

            For i As Integer = 0 To before.Length - 1
                If before(i).Direction <> after(i).Direction Then Return Double.PositiveInfinity
                If before(i).EcLevel1 <> after(i).EcLevel1 Then Return Double.PositiveInfinity

                drift = Math.Max(drift, relativeDrift(before(i).Kcat, after(i).Kcat))
                drift = Math.Max(drift, relativeDrift(before(i).Vmax, after(i).Vmax))
                drift = Math.Max(drift, relativeDrift(before(i).Km, after(i).Km))
            Next

            Return drift
        End Function

        Private Function relativeDrift(a As Double, b As Double) As Double
            If Double.IsNaN(a) AndAlso Double.IsNaN(b) Then Return 0
            If Double.IsNaN(a) OrElse Double.IsNaN(b) Then Return Double.PositiveInfinity

            Return Math.Abs(a - b) / Math.Max(1.0, Math.Abs(a))
        End Function

    End Module

End Namespace
