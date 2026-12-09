Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Models.Official

Namespace Inference

    ''' <summary>
    ''' 官方权重版的 CataPro 推理入口：1959 维特征 → 10 折集成 → 与 <c>predict.py</c> 相同的输出行。
    ''' </summary>
    Public Class OfficialCataProPipeline

        Private ReadOnly models As OfficialModelSet

        Public Sub New(modelRoot As String)
            models = OfficialModelSet.Load(modelRoot)
        End Sub

        Public ReadOnly Property FoldCount As Integer
            Get
                Return models.Folds.Count
            End Get
        End Property

        Public Function Predict(samples As IList(Of CataProSample), features As Double(,)) As List(Of PredictionRow)
            If samples Is Nothing Then Throw New ArgumentNullException(NameOf(samples))
            If features Is Nothing Then Throw New ArgumentNullException(NameOf(features))
            If features.GetLength(0) < samples.Count Then
                Throw New ArgumentException("特征行数少于样本数")
            End If

            Dim result As New List(Of PredictionRow)

            For i As Integer = 0 To samples.Count - 1
                Dim values = row(features, i)
                Dim prediction = models.Predict(values)

                result.Add(New PredictionRow With {
                    .FastaId = samples(i).SampleId,
                    .Smiles = samples(i).Smiles,
                    .LogKcat = prediction.LogKcat,
                    .LogKm = prediction.LogKm,
                    .LogActivity = prediction.LogActivity
                })
            Next

            Return result
        End Function

        Private Shared Function row(matrix As Double(,), index As Integer) As Double()
            Dim values(matrix.GetLength(1) - 1) As Double

            For j As Integer = 0 To values.Length - 1
                values(j) = matrix(index, j)
            Next

            Return values
        End Function

    End Class

End Namespace
