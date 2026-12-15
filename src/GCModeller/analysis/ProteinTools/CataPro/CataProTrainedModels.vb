
Imports SMRUCC.genomics.Analysis.CataPro.Models

''' <summary>
''' A bundle of the three trained CataPro prediction heads for kcat, Km, and activity.
''' </summary>
Public Class CataProTrainedModels

    ''' <summary>
    ''' The trained multilayer perceptron head that predicts log10 kcat.
    ''' </summary>
    Public Property Kcat As KineticMlp

    ''' <summary>
    ''' The trained multilayer perceptron head that predicts log10 Km.
    ''' </summary>
    Public Property Km As KineticMlp

    ''' <summary>
    ''' The trained activity correction head that predicts log10 kcat/Km from the kcat and Km heads.
    ''' </summary>
    Public Property Activity As ActivityCorrectionModel

    ''' <summary>
    ''' Predicts kcat, Km, and activity for every sample in the specified feature set using the three trained heads.
    ''' </summary>
    ''' <param name="features">The feature set to evaluate.</param>
    ''' <returns>A <see cref="CataProPredictionSet"/> containing the predicted log10 kinetic values for each sample.</returns>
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
