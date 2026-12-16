Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Features

''' <summary>
''' A batch of 1959-dimensional CataPro feature vectors computed from enzyme sequence and substrate SMILES pairs.
''' </summary>
Public Class CataProFeatureSet

    ''' <summary>
    ''' Sample identifiers aligned with the rows of <see cref="Values"/>.
    ''' </summary>
    Public Property Ids As String()

    ''' <summary>
    ''' Substrate SMILES strings aligned with the rows of <see cref="Values"/>.
    ''' </summary>
    Public Property Smiles As String()

    ''' <summary>
    ''' Two-dimensional feature matrix indexed as <c>Values(row, feature)</c>.
    ''' </summary>
    Public Property Values As Double(,)

    ''' <summary>
    ''' Gets the number of samples (rows) in the feature matrix, or zero when <see cref="Values"/> is Nothing.
    ''' </summary>
    Public ReadOnly Property Rows As Integer
        Get
            Return If(Values Is Nothing, 0, Values.GetLength(0))
        End Get
    End Property

    ''' <summary>
    ''' Gets the number of features (columns) in the feature matrix, or zero when <see cref="Values"/> is Nothing.
    ''' </summary>
    Public ReadOnly Property Dimension As Integer
        Get
            Return If(Values Is Nothing, 0, Values.GetLength(1))
        End Get
    End Property

    ''' <summary>
    ''' Converts the feature matrix into a <see cref="NumericMatrix"/> for model training and inference.
    ''' </summary>
    ''' <returns>A numeric matrix representation of <see cref="Values"/>.</returns>
    Public Function AsMatrix() As NumericMatrix
        Return New NumericMatrix(Values)
    End Function

    Public Shared Function BuildFeatures(t5 As CataProT5Model, sequences As String(), smiles As String(), ids As String(), ByRef errorMessage As String) As CataProFeatureSet
        If t5 Is Nothing Then
            errorMessage = "the T5 handle is nothing!"
            Return Nothing
        End If
        If sequences Is Nothing OrElse sequences.Length = 0 Then
            errorMessage = "the sequence vector is empty!"
            Return Nothing
        End If
        If smiles Is Nothing OrElse smiles.Length <> sequences.Length Then
            errorMessage = "the SMILES vector length must equal the sequence vector length!"
            Return Nothing
        End If

        Dim n As Integer = sequences.Length

        If ids Is Nothing OrElse ids.Length <> n Then
            ids = Enumerable.Range(1, n).Select(Function(i) "sample" & i).ToArray()
        End If

        Try
            Dim samples As New List(Of CataProSample)

            For i As Integer = 0 To n - 1
                samples.Add(New CataProSample With {
                    .UniProtID = ids(i),
                    .EnzymeType = "wild",
                    .Sequence = sequences(i),
                    .Smiles = smiles(i)
                })
            Next

            Dim builder As New FeatureBuilder(t5.Prot, t5.Molt)

            Return New CataProFeatureSet With {
                .Ids = ids,
                .Smiles = smiles,
                .Values = builder.Build(samples)
            }
        Catch ex As Exception
            errorMessage = $"failed to compute the CataPro features: {ex.Message}"
            Return Nothing
        End Try
    End Function
End Class
