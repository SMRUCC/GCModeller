Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix

''' <summary>
''' 一批「酶序列 + 底物 SMILES」对应的 1959 维 CataPro 特征。
''' </summary>
Public Class CataProFeatureSet

    Public Property Ids As String()
    Public Property Smiles As String()
    Public Property Values As Double(,)

    Public ReadOnly Property Rows As Integer
        Get
            Return If(Values Is Nothing, 0, Values.GetLength(0))
        End Get
    End Property

    Public ReadOnly Property Dimension As Integer
        Get
            Return If(Values Is Nothing, 0, Values.GetLength(1))
        End Get
    End Property

    Public Function AsMatrix() As NumericMatrix
        Return New NumericMatrix(Values)
    End Function

End Class