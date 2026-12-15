Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Models.Official

Namespace Inference

    ''' <summary>
    ''' The official-weights CataPro inference entry point: converts 1959-dimensional features through a ten-fold ensemble into output rows matching <c>predict.py</c>.
    ''' </summary>
    Public Class OfficialCataProPipeline

        ''' <summary>
        ''' The loaded official model set used for ten-fold ensemble inference.
        ''' </summary>
        Private ReadOnly models As OfficialModelSet

        ''' <summary>
        ''' Initializes a new pipeline by loading the official CataPro model set from a model root directory.
        ''' </summary>
        ''' <param name="modelRoot">Root directory of the official CataPro models.</param>
        ''' <exception cref="System.IO.DirectoryNotFoundException">Thrown when <paramref name="modelRoot"/> does not exist.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when no complete fold models are found.</exception>
        Public Sub New(modelRoot As String)
            models = OfficialModelSet.Load(modelRoot)
        End Sub

        ''' <summary>
        ''' Gets the number of loaded official fold models in the ensemble.
        ''' </summary>
        Public ReadOnly Property FoldCount As Integer
            Get
                Return models.Folds.Count
            End Get
        End Property

        ''' <summary>
        ''' Predicts the kinetic parameters of the given samples using the official ten-fold ensemble.
        ''' </summary>
        ''' <param name="samples">The samples corresponding to the rows of <paramref name="features"/>.</param>
        ''' <param name="features">A two-dimensional feature matrix with at least <paramref name="samples"/>.Count rows.</param>
        ''' <returns>A list of <see cref="PredictionRow"/> results aligned with <paramref name="samples"/>.</returns>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="samples"/> or <paramref name="features"/> is Nothing.</exception>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="features"/> has fewer rows than <paramref name="samples"/>.</exception>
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

        ''' <summary>
        ''' Extracts one row of a two-dimensional feature matrix as a one-dimensional vector.
        ''' </summary>
        ''' <param name="matrix">The feature matrix.</param>
        ''' <param name="index">Zero-based row index to extract.</param>
        ''' <returns>The feature values of the requested row.</returns>
        Private Shared Function row(matrix As Double(,), index As Integer) As Double()
            Dim values(matrix.GetLength(1) - 1) As Double

            For j As Integer = 0 To values.Length - 1
                values(j) = matrix(index, j)
            Next

            Return values
        End Function

    End Class

End Namespace
