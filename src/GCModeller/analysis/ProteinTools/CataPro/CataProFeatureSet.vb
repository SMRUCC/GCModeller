Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix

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

End Class
