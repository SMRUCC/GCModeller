Imports System.IO
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow

Namespace Models.Official

    ''' <summary>一条 CataPro 预测结果（log10 尺度）。</summary>
    Public Class OfficialPrediction

        Public Property LogKcat As Double
        Public Property LogKm As Double
        Public Property LogActivity As Double

    End Class

    ''' <summary>
    ''' CataPro 官方 10 折模型集合：每折包含独立的 kcat / Km / activity 权重。
    ''' </summary>
    Public Class OfficialModelSet

        Public Class Fold

            Public Property Index As Integer
            Public Property Kcat As OfficialKineticHead
            Public Property Km As OfficialKineticHead
            Public Property Activity As OfficialActivityHead

        End Class

        Public Property Folds As New List(Of Fold)

        ''' <summary>从 <c>models</c> 目录加载全部可用折（缺少某折时自动跳过）。</summary>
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

        ''' <summary>对一条 1959 维特征做 10 折集成。</summary>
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
