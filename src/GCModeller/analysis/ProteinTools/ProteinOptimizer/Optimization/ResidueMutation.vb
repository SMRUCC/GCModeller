' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ResidueMutation.vb
' /********************************************************************************/

Imports System.ComponentModel

Namespace Optimization

    Public Enum EditType
        ''' <summary>
        ''' Replace the amino acid from current one to another
        ''' </summary>
        <Description("X")> Replace

        ' 20261219 需要特别注意：下面两种突变操作都会让突变位点后面的突变的position位置产生位移

        ''' <summary>
        ''' Delete one amino acid from the sequence.
        ''' NOTE: this edit will make <see cref="ResidueMutation.Position"/> offset +1/-1
        ''' </summary>
        <Description("D")> Delete
        ''' <summary>
        ''' Insert one amino acid into the sequence.
        ''' NOTE: this edit will make <see cref="ResidueMutation.Position"/> offset +1/-1
        ''' </summary>
        <Description("I")> Insert
    End Enum

    ''' <summary>
    ''' A single residue substitution relative to the wild-type sequence.
    ''' </summary>
    Public Class ResidueMutation

        ''' <summary>
        ''' Gets the one-based residue position.
        ''' </summary>
        Public ReadOnly Property Position As Integer
        ''' <summary>
        ''' Gets the wild-type residue at <see cref="Position"/>. (omit in <see cref="EditType.Delete"/>)
        ''' </summary>
        Public ReadOnly Property FromResidue As Char
        ''' <summary>
        ''' Gets the substituted residue at <see cref="Position"/>. (omit in <see cref="EditType.Delete"/> and <see cref="EditType.Insert"/>)
        ''' </summary>
        Public ReadOnly Property ToResidue As Char

        Public ReadOnly Property Edit As EditType

        ''' <summary>
        ''' Initializes a new residue mutation record.
        ''' </summary>
        ''' <param name="position">One-based residue position; must be positive.</param>
        ''' <param name="fromResidue">Wild-type residue.</param>
        ''' <param name="toResidue">Substituted residue.</param>
        ''' <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="position"/> is not positive.</exception>
        Public Sub New(position As Integer, fromResidue As Char, toResidue As Char)
            If position <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(position))

            Me.Position = position
            Me.FromResidue = fromResidue
            Me.ToResidue = toResidue
        End Sub

        ''' <summary>
        ''' Formats the mutation in standard notation as <c>FromResiduePositionToResidue</c>, for example <c>A10V</c>.
        ''' </summary>
        ''' <returns>The formatted mutation string.</returns>
        Public Overrides Function ToString() As String
            Select Case Edit
                Case EditType.Delete
                    Return $"D{Position}"
                Case EditType.Insert
                    Return $"I{Position}{FromResidue}"
                Case Else
                    ' Replace
                    Return $"X{FromResidue}{Position}{ToResidue}"
            End Select
        End Function

        ''' <summary>
        ''' Compares a wild-type sequence and a variant sequence and returns all differing positions.
        ''' </summary>
        ''' <param name="wildType">The wild-type amino acid sequence.</param>
        ''' <param name="sequence">The variant amino acid sequence; must have the same length as <paramref name="wildType"/>.</param>
        ''' <returns>An array of mutations with one-based positions, in ascending position order.</returns>
        ''' <exception cref="ArgumentNullException">Thrown when either sequence is Nothing.</exception>
        ''' <exception cref="ArgumentException">Thrown when the two sequences have different lengths.</exception>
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
