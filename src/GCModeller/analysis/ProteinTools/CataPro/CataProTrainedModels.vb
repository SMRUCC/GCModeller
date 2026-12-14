
Imports SMRUCC.genomics.Analysis.CataPro.Models

''' <summary>
''' 已训练的 CataPro 三个头（kcat / Km / activity）。
''' </summary>
Public Class CataProTrainedModels

    Public Property Kcat As KineticMlp
    Public Property Km As KineticMlp
    Public Property Activity As ActivityCorrectionModel

    Public Function Predict(features As CataProFeatureSet) As CataProPredictionSet
        Dim x = features.AsMatrix()
        Dim kcatValues = Kcat.Predict(x)
        Dim kmValues = Km.Predict(x)
        Dim activityValues = Activity.Predict(x)

        Return New CataProPredictionSet With {
            .Ids = features.Ids,
            .Smiles = features.Smiles,
            .Kcat = kcatValues,
            .Km = kmValues,
            .Activity = activityValues
        }
    End Function

End Class