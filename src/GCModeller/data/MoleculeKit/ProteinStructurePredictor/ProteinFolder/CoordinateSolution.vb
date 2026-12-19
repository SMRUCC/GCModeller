Namespace ProteinStructure

    ''' <summary>
    ''' A C-alpha coordinate candidate. Every mutation receives a fresh id so the
    ''' generic optimisation cache never merges two distinct conformations.
    ''' </summary>
    Friend NotInheritable Class CoordinateSolution

        Public Property Id As String
        Public Property Coordinates As Double()

        Public Sub New(coordinates As Double())
            Me.Id = Guid.NewGuid().ToString("N")
            Me.Coordinates = coordinates
        End Sub
    End Class

End Namespace