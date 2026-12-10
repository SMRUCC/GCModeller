' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ResidueMutation.vb
' /********************************************************************************/

Namespace Optimization

    ''' <summary>相对野生型的一个残基替换。</summary>
    Public Class ResidueMutation

        ''' <summary>1-based 位点。</summary>
        Public ReadOnly Property Position As Integer
        Public ReadOnly Property FromResidue As Char
        Public ReadOnly Property ToResidue As Char

        Public Sub New(position As Integer, fromResidue As Char, toResidue As Char)
            If position <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(position))

            Me.Position = position
            Me.FromResidue = fromResidue
            Me.ToResidue = toResidue
        End Sub

        Public Overrides Function ToString() As String
            Return $"{FromResidue}{Position}{ToResidue}"
        End Function

        ''' <summary>比较野生型与当前序列，返回所有差异位点（1-based）。</summary>
        Public Shared Function Diff(wildType As String, sequence As String) As ResidueMutation()
            If wildType Is Nothing Then Throw New ArgumentNullException(NameOf(wildType))
            If sequence Is Nothing Then Throw New ArgumentNullException(NameOf(sequence))
            If wildType.Length <> sequence.Length Then
                Throw New ArgumentException("野生型与当前序列长度不一致，无法比较突变位点")
            End If

            Dim result As New List(Of ResidueMutation)

            For i As Integer = 0 To wildType.Length - 1
                If wildType(i) <> sequence(i) Then
                    result.Add(New ResidueMutation(i + 1, wildType(i), sequence(i)))
                End If
            Next

            Return result.ToArray()
        End Function

    End Class

End Namespace
