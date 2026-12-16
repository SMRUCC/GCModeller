Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT

Namespace Models.Official

    ''' <summary>
    ''' A single CataPro prediction result on the log10 scale.
    ''' </summary>
    Public Class OfficialPrediction

        ''' <summary>
        ''' Predicted log10 kcat value.
        ''' </summary>
        Public Property LogKcat As Double
        ''' <summary>
        ''' Predicted log10 Km value.
        ''' </summary>
        Public Property LogKm As Double
        ''' <summary>
        ''' Predicted log10 catalytic efficiency (kcat/Km) value.
        ''' </summary>
        Public Property LogActivity As Double

    End Class

    ''' <summary>
    ''' The official ten-fold CataPro model set, where each fold contains independent kcat, Km, and activity weights.
    ''' </summary>
    Public Class OfficialModelSet

        ''' <summary>
        ''' The weights of one CataPro fold.
        ''' </summary>
        Public Class Fold

            ''' <summary>
            ''' Zero-based fold index (0 to 9).
            ''' </summary>
            Public Property Index As Integer
            ''' <summary>
            ''' The kcat prediction head of this fold.
            ''' </summary>
            Public Property Kcat As OfficialKineticHead
            ''' <summary>
            ''' The Km prediction head of this fold.
            ''' </summary>
            Public Property Km As OfficialKineticHead
            ''' <summary>
            ''' The activity correction head of this fold.
            ''' </summary>
            Public Property Activity As OfficialActivityHead

        End Class

        ''' <summary>
        ''' The loaded fold models in ascending fold index order.
        ''' </summary>
        Public Property Folds As New List(Of Fold)

        ''' <summary>
        ''' Loads all available folds from a <c>models</c> directory, skipping any fold with missing files.
        ''' </summary>
        ''' <param name="modelRoot">Root directory containing <c>kcat_models</c>, <c>Km_models</c>, and <c>act_models</c> directories.</param>
        ''' <returns>An <see cref="OfficialModelSet"/> containing all complete folds.</returns>
        ''' <exception cref="DirectoryNotFoundException">Thrown when <paramref name="modelRoot"/> does not exist.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when no complete fold models are found.</exception>
        Public Shared Function Load(modelRoot As String) As OfficialModelSet
            If Not Directory.Exists(modelRoot) Then
                Throw New DirectoryNotFoundException("CataPro 模型目录不存在：" & modelRoot)
            End If

            Dim result As New OfficialModelSet()

            For i As Integer = 0 To 9
                Dim kcatFile As String = Path.Combine(modelRoot, "kcat_models", i & "_bestmodel.pth")
                Dim kmFile As String = Path.Combine(modelRoot, "Km_models", i & "_bestmodel.pth")
                Dim actFile As String = Path.Combine(modelRoot, "act_models", i & "_bestmodel.pth")

                If Not File.Exists(kcatFile) OrElse Not File.Exists(kmFile) OrElse Not File.Exists(actFile) Then
                    Continue For
                End If

                Dim fold As New Fold With {.Index = i}
                Dim kcat As New OfficialKineticHead()
                Dim km As New OfficialKineticHead()
                Dim act As New OfficialActivityHead()

                kcat.LoadFrom(PtFile.LoadStateDict(kcatFile).AsTensors())
                km.LoadFrom(PtFile.LoadStateDict(kmFile).AsTensors())
                act.LoadFrom(PtFile.LoadStateDict(actFile).AsTensors())

                fold.Kcat = kcat
                fold.Km = km
                fold.Activity = act
                result.Folds.Add(fold)
            Next

            If result.Folds.Count = 0 Then
                Throw New InvalidOperationException("没有找到任何完整的 CataPro 折模型：" & modelRoot)
            End If

            Return result
        End Function

        ''' <summary>
        ''' Performs a ten-fold ensemble prediction for one 1959-dimensional feature vector by averaging all loaded folds.
        ''' </summary>
        ''' <param name="features">The 1959-dimensional feature vector to evaluate.</param>
        ''' <returns>An <see cref="OfficialPrediction"/> containing the averaged log10 kinetic predictions.</returns>
        ''' <exception cref="InvalidOperationException">Thrown when no fold models are loaded.</exception>
        Public Function PredictFold(features As Double(), fold As Integer) As OfficialPrediction
            If Folds.Count = 0 Then Throw New InvalidOperationException("模型集合为空")

            Dim selected As Fold = Folds.FirstOrDefault(Function(f) f.Index = fold)

            If selected Is Nothing Then
                Throw New ArgumentOutOfRangeException(NameOf(fold), $"找不到 fold {fold} 的官方 CataPro 子模型")
            End If

            Return New OfficialPrediction With {
                .LogKcat = selected.Kcat.Predict(features),
                .LogKm = selected.Km.Predict(features),
                .LogActivity = selected.Activity.Predict(features)
            }
        End Function

        Public Function Predict(features As Double()) As OfficialPrediction
            If Folds.Count = 0 Then Throw New InvalidOperationException("模型集合为空")

            Dim kcat As Double = 0.0
            Dim km As Double = 0.0
            Dim act As Double = 0.0

            For Each fold As Fold In Folds
                kcat += fold.Kcat.Predict(features)
                km += fold.Km.Predict(features)
                act += fold.Activity.Predict(features)
            Next

            Dim count As Double = Folds.Count

            Return New OfficialPrediction With {
                .LogKcat = kcat / count,
                .LogKm = km / count,
                .LogActivity = act / count
            }
        End Function

    End Class

End Namespace
