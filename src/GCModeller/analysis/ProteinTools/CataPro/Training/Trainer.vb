Imports System.IO
Imports System.Text.Json
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Models
Imports Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron
Imports Microsoft.VisualBasic.Math.Correlations
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix

Namespace Training

    ''' <summary>一折的训练结果。</summary>
    Public Class FoldResult

        Public Property Fold As Integer
        Public Property TrainSize As Integer
        Public Property ValidSize As Integer
        Public Property Epochs As Integer
        Public Property TrainLoss As Double
        Public Property Pcc As Double
        Public Property Scc As Double
        Public Property RMSE As Double

    End Class

    ''' <summary>一个目标的十折训练报告。</summary>
    Public Class TrainingReport

        Public Property Target As String
        Public Property ModelDirectory As String
        Public Property Folds As New List(Of FoldResult)

    End Class

    ''' <summary>按数据集自带的 fold 列做十折训练，并保存每折模型与指标。</summary>
    Public Class Trainer

        Private ReadOnly outputRoot As String

        Public Sub New(outputRoot As String)
            Me.outputRoot = outputRoot
            Directory.CreateDirectory(Me.outputRoot)
        End Sub

        ''' <summary>训练 kcat 或 Km 预测器。</summary>
        Public Function TrainKinetic(dataset As CataProDataset, features As Double(,),
                                     Optional folds As IEnumerable(Of Integer) = Nothing,
                                     Optional epochs As Integer = 150,
                                     Optional learningRate As Double = 0.001,
                                     Optional batchSize As Integer = 64) As TrainingReport
            Dim targetName As String = dataset.Target.ToString().ToLowerInvariant()
            Dim report As New TrainingReport With {
                .Target = targetName,
                .ModelDirectory = Path.Combine(outputRoot, targetName)
            }
            Directory.CreateDirectory(report.ModelDirectory)

            For Each fold As Integer In resolveFolds(dataset, folds)
                Dim trainIndex As Integer() = indicesOf(dataset, fold, False)
                Dim validIndex As Integer() = indicesOf(dataset, fold, True)

                If trainIndex.Length = 0 OrElse validIndex.Length = 0 Then Continue For

                Dim model As New KineticMlp()
                Call model.Fit(subsetRows(features, trainIndex), subsetLabels(dataset.Labels, trainIndex),
                               epochs, learningRate, batchSize)

                Dim predicted As Double() = model.Predict(subsetRows(features, validIndex))
                Dim actual As Double() = subsetLabels(dataset.Labels, validIndex)
                Dim foldDir As String = Path.Combine(report.ModelDirectory, "fold_" & fold)

                Directory.CreateDirectory(foldDir)
                Call model.Save(Path.Combine(foldDir, "model.json"))
                report.Folds.Add(evaluate(fold, trainIndex.Length, validIndex.Length,
                                          model.LossHistory, predicted, actual))
            Next

            Call saveReport(report, Path.Combine(outputRoot, targetName & "-report.json"))
            Return report
        End Function

        ''' <summary>训练 kcat/Km 校正器：每折先在该折的训练集上拟合两个预测器，再拟合校正分支。</summary>
        Public Function TrainActivity(kcatData As CataProDataset, kcatFeatures As Double(,),
                                      kmData As CataProDataset, kmFeatures As Double(,),
                                      activityData As CataProDataset, activityFeatures As Double(,),
                                      Optional folds As IEnumerable(Of Integer) = Nothing,
                                      Optional epochs As Integer = 150,
                                      Optional learningRate As Double = 0.001,
                                      Optional batchSize As Integer = 64) As TrainingReport
            Dim report As New TrainingReport With {
                .Target = "activity",
                .ModelDirectory = Path.Combine(outputRoot, "activity")
            }
            Directory.CreateDirectory(report.ModelDirectory)

            For Each fold As Integer In resolveFolds(activityData, folds)
                Dim kcatTrain As Integer() = indicesOf(kcatData, fold, False)
                Dim kmTrain As Integer() = indicesOf(kmData, fold, False)
                Dim actTrain As Integer() = indicesOf(activityData, fold, False)
                Dim actValid As Integer() = indicesOf(activityData, fold, True)

                If kcatTrain.Length = 0 OrElse kmTrain.Length = 0 OrElse
                   actTrain.Length = 0 OrElse actValid.Length = 0 Then
                    Continue For
                End If

                Dim kcat As New KineticMlp()
                Dim km As New KineticMlp()

                Call kcat.Fit(subsetRows(kcatFeatures, kcatTrain), subsetLabels(kcatData.Labels, kcatTrain),
                              epochs, learningRate, batchSize)
                Call km.Fit(subsetRows(kmFeatures, kmTrain), subsetLabels(kmData.Labels, kmTrain),
                            epochs, learningRate, batchSize)

                Dim corrector As New ActivityCorrectionModel(kcat, km)
                Call corrector.Fit(subsetRows(activityFeatures, actTrain), subsetLabels(activityData.Labels, actTrain),
                                   epochs, learningRate, batchSize)

                Dim predicted As Double() = corrector.Predict(subsetRows(activityFeatures, actValid))
                Dim actual As Double() = subsetLabels(activityData.Labels, actValid)
                Dim foldDir As String = Path.Combine(report.ModelDirectory, "fold_" & fold)

                Directory.CreateDirectory(foldDir)
                Call kcat.Save(Path.Combine(foldDir, "kcat.json"))
                Call km.Save(Path.Combine(foldDir, "km.json"))
                Call corrector.Save(Path.Combine(foldDir, "activity.json"))
                report.Folds.Add(evaluate(fold, actTrain.Length, actValid.Length,
                                          Nothing, predicted, actual))
            Next

            Call saveReport(report, Path.Combine(outputRoot, "activity-report.json"))
            Return report
        End Function

        Private Shared Function resolveFolds(dataset As CataProDataset, selected As IEnumerable(Of Integer)) As Integer()
            Dim values As IEnumerable(Of Integer) = If(selected, dataset.Folds.Distinct().OrderBy(Function(f) f))

            Return values.Distinct().OrderBy(Function(f) f).ToArray()
        End Function

        Private Shared Function indicesOf(dataset As CataProDataset, fold As Integer, within As Boolean) As Integer()
            Return Enumerable.Range(0, dataset.Count).Where(Function(i) (dataset.Folds(i) = fold) = within).ToArray()
        End Function

        Private Shared Function subsetRows(features As Double(,), indices As Integer()) As NumericMatrix
            Dim values(indices.Length - 1)() As Double

            For i As Integer = 0 To indices.Length - 1
                values(i) = New Double(features.GetLength(1) - 1) {}

                For j As Integer = 0 To values(i).Length - 1
                    values(i)(j) = features(indices(i), j)
                Next
            Next

            Return New NumericMatrix(values)
        End Function

        Private Shared Function subsetLabels(labels As Double(), indices As Integer()) As Double()
            Return indices.Select(Function(i) labels(i)).ToArray()
        End Function

        Private Shared Function evaluate(fold As Integer, trainSize As Integer, validSize As Integer,
                                         history As IReadOnlyList(Of Double),
                                         predicted As Double(), actual As Double()) As FoldResult
            Dim pcc As Double = Double.NaN
            Dim scc As Double = Double.NaN

            Try
                pcc = Correlations.GetPearson(predicted, actual)
                scc = Correlations.Spearman(predicted, actual)
            Catch ex As Exception
                ' 常量预测时相关系数没有定义，保留 NaN。
            End Try

            Return New FoldResult With {
                .Fold = fold,
                .TrainSize = trainSize,
                .ValidSize = validSize,
                .Epochs = If(history Is Nothing, 0, history.Count),
                .TrainLoss = If(history Is Nothing OrElse history.Count = 0, Double.NaN, history(history.Count - 1)),
                .Pcc = pcc,
                .Scc = scc,
                .RMSE = rootMeanSquaredError(predicted, actual)
            }
        End Function

        Private Shared Function rootMeanSquaredError(predicted As Double(), actual As Double()) As Double
            If predicted.Length = 0 Then Return Double.NaN

            Dim sum As Double = 0

            For i As Integer = 0 To predicted.Length - 1
                Dim diff As Double = predicted(i) - actual(i)
                sum += diff * diff
            Next

            Return System.Math.Sqrt(sum / predicted.Length)
        End Function

        Private Shared Sub saveReport(report As TrainingReport, path As String)
            Dim text As String = JsonSerializer.Serialize(report, New JsonSerializerOptions With {
                .WriteIndented = True,
                .NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
            })
            File.WriteAllText(path, text)
        End Sub

    End Class

End Namespace
