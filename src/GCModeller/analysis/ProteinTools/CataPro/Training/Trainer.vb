Imports System.IO
Imports System.Text.Json
Imports Microsoft.VisualBasic.Math.Correlations
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Models

Namespace Training

    ''' <summary>
    ''' The evaluation result of one cross-validation fold.
    ''' </summary>
    Public Class FoldResult

        ''' <summary>
        ''' The fold index this result belongs to.
        ''' </summary>
        Public Property Fold As Integer
        ''' <summary>
        ''' Number of samples used for training in this fold.
        ''' </summary>
        Public Property TrainSize As Integer
        ''' <summary>
        ''' Number of samples used for validation in this fold.
        ''' </summary>
        Public Property ValidSize As Integer
        ''' <summary>
        ''' Number of completed training epochs.
        ''' </summary>
        Public Property Epochs As Integer
        ''' <summary>
        ''' Final training loss value.
        ''' </summary>
        Public Property TrainLoss As Double
        ''' <summary>
        ''' Pearson correlation coefficient between predicted and actual validation values.
        ''' </summary>
        Public Property Pcc As Double
        ''' <summary>
        ''' Spearman rank correlation coefficient between predicted and actual validation values.
        ''' </summary>
        Public Property Scc As Double
        ''' <summary>
        ''' Root mean squared error on the validation set.
        ''' </summary>
        Public Property RMSE As Double

    End Class

    ''' <summary>
    ''' An aggregated ten-fold training report for one prediction target.
    ''' </summary>
    Public Class TrainingReport

        ''' <summary>
        ''' Name of the target, such as <c>kcat</c>, <c>km</c>, or <c>activity</c>.
        ''' </summary>
        Public Property Target As String
        ''' <summary>
        ''' Directory where the trained models for this target are saved.
        ''' </summary>
        Public Property ModelDirectory As String
        ''' <summary>
        ''' The per-fold evaluation results.
        ''' </summary>
        Public Property Folds As New List(Of FoldResult)

    End Class

    ''' <summary>
    ''' Performs ten-fold training according to the fold column of a dataset and saves the per-fold models and metrics.
    ''' </summary>
    Public Class Trainer

        ''' <summary>
        ''' The root directory where per-target model folders and reports are written.
        ''' </summary>
        Private ReadOnly outputRoot As String

        ''' <summary>
        ''' Initializes a new trainer that writes models and reports under the specified output directory.
        ''' </summary>
        ''' <param name="outputRoot">Root directory for trained models and training reports; it is created if missing.</param>
        Public Sub New(outputRoot As String)
            Me.outputRoot = outputRoot
            Directory.CreateDirectory(Me.outputRoot)
        End Sub

        ''' <summary>
        ''' Trains a kcat or Km predictor for each fold and saves the per-fold model and report.
        ''' </summary>
        ''' <param name="dataset">The dataset whose target and fold assignments define the training task.</param>
        ''' <param name="features">The feature matrix aligned with the dataset samples.</param>
        ''' <param name="folds">Optional subset of fold indices to train; Nothing trains all folds present in the dataset.</param>
        ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
        ''' <param name="learningRate">Learning rate used by the optimizer; defaults to 0.001.</param>
        ''' <param name="batchSize">Mini-batch size; defaults to 64.</param>
        ''' <returns>A <see cref="TrainingReport"/> summarizing the metrics of all trained folds.</returns>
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

        ''' <summary>
        ''' Trains the kcat/Km activity corrector; for each fold it first fits the kcat and Km predictors on that fold's training split and then fits the correction branch.
        ''' </summary>
        ''' <param name="kcatData">The dataset containing kcat labels and fold assignments.</param>
        ''' <param name="kcatFeatures">The feature matrix aligned with <paramref name="kcatData"/>.</param>
        ''' <param name="kmData">The dataset containing Km labels and fold assignments.</param>
        ''' <param name="kmFeatures">The feature matrix aligned with <paramref name="kmData"/>.</param>
        ''' <param name="activityData">The dataset containing activity labels and fold assignments.</param>
        ''' <param name="activityFeatures">The feature matrix aligned with <paramref name="activityData"/>.</param>
        ''' <param name="folds">Optional subset of fold indices to train; Nothing trains all folds present in the activity dataset.</param>
        ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
        ''' <param name="learningRate">Learning rate used by the optimizer; defaults to 0.001.</param>
        ''' <param name="batchSize">Mini-batch size; defaults to 64.</param>
        ''' <returns>A <see cref="TrainingReport"/> summarizing the evaluation metrics of all trained folds.</returns>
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

        ''' <summary>
        ''' Resolves the sorted distinct fold indices to train from an optional selection or from the dataset.
        ''' </summary>
        ''' <param name="dataset">The dataset providing default fold indices.</param>
        ''' <param name="selected">Optional explicitly selected fold indices.</param>
        ''' <returns>The sorted distinct fold indices to process.</returns>
        Private Shared Function resolveFolds(dataset As CataProDataset, selected As IEnumerable(Of Integer)) As Integer()
            Dim values As IEnumerable(Of Integer) = If(selected, dataset.Folds.Distinct().OrderBy(Function(f) f))

            Return values.Distinct().OrderBy(Function(f) f).ToArray()
        End Function

        ''' <summary>
        ''' Returns the sample indices of a dataset that are inside or outside the specified fold.
        ''' </summary>
        ''' <param name="dataset">The dataset whose fold assignments are inspected.</param>
        ''' <param name="fold">The fold index to compare against.</param>
        ''' <param name="within">When <c>True</c>, returns samples inside the fold; otherwise returns samples outside the fold.</param>
        ''' <returns>The matching sample indices.</returns>
        Private Shared Function indicesOf(dataset As CataProDataset, fold As Integer, within As Boolean) As Integer()
            Return Enumerable.Range(0, dataset.Count).Where(Function(i) (dataset.Folds(i) = fold) = within).ToArray()
        End Function

        ''' <summary>
        ''' Extracts the specified rows of a feature matrix into a new <see cref="NumericMatrix"/>.
        ''' </summary>
        ''' <param name="features">The source feature matrix.</param>
        ''' <param name="indices">The zero-based row indices to extract.</param>
        ''' <returns>A numeric matrix containing only the selected rows.</returns>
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

        ''' <summary>
        ''' Extracts the label values at the specified indices.
        ''' </summary>
        ''' <param name="labels">The full label array.</param>
        ''' <param name="indices">The indices to select.</param>
        ''' <returns>An array of labels ordered by <paramref name="indices"/>.</returns>
        Private Shared Function subsetLabels(labels As Double(), indices As Integer()) As Double()
            Return indices.Select(Function(i) labels(i)).ToArray()
        End Function

        ''' <summary>
        ''' Builds a fold evaluation result from the validation predictions and actual values.
        ''' </summary>
        ''' <param name="fold">The fold index.</param>
        ''' <param name="trainSize">Number of training samples.</param>
        ''' <param name="validSize">Number of validation samples.</param>
        ''' <param name="history">Optional training loss history used to report epoch count and final loss.</param>
        ''' <param name="predicted">The predicted validation values.</param>
        ''' <param name="actual">The actual validation labels.</param>
        ''' <returns>A populated <see cref="FoldResult"/>.</returns>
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

        ''' <summary>
        ''' Computes the root mean squared error between predicted and actual values.
        ''' </summary>
        ''' <param name="predicted">The predicted values.</param>
        ''' <param name="actual">The actual target values.</param>
        ''' <returns>The RMSE value, or NaN when <paramref name="predicted"/> is empty.</returns>
        Private Shared Function rootMeanSquaredError(predicted As Double(), actual As Double()) As Double
            If predicted.Length = 0 Then Return Double.NaN

            Dim sum As Double = 0

            For i As Integer = 0 To predicted.Length - 1
                Dim diff As Double = predicted(i) - actual(i)
                sum += diff * diff
            Next

            Return System.Math.Sqrt(sum / predicted.Length)
        End Function

        ''' <summary>
        ''' Serializes a training report to JSON, allowing NaN and infinity literals.
        ''' </summary>
        ''' <param name="report">The report to serialize.</param>
        ''' <param name="path">Destination JSON file path.</param>
        Private Shared Sub saveReport(report As TrainingReport, path As String)
            Dim text As String = JsonSerializer.Serialize(report, New JsonSerializerOptions With {
                .WriteIndented = True,
                .NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
            })
            File.WriteAllText(path, text)
        End Sub

    End Class

End Namespace
