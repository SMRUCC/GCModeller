Namespace ProteinStructure

    ''' <summary>
    ''' trRosetta style inter-residue distance distribution. 36 bins cover
    ''' 2.0 - 20.0 angstrom in 0.5 angstrom steps, channel 36 is the
    ''' "no contact" reference state. Probabilities are softmax normalised.
    ''' </summary>
    Public NotInheritable Class Distogram

        Public Const DistanceBins As Integer = 36
        Public Const Channels As Integer = 37
        Public Const MinDistance As Double = 2.0
        Public Const BinWidth As Double = 0.5

        Private ReadOnly data As Double(,,)

        Public ReadOnly Property Length As Integer
            Get
                Return data.GetLength(0)
            End Get
        End Property

        Private Sub New(length As Integer)
            ReDim data(length - 1, length - 1, Channels - 1)
        End Sub

        ''' <summary>
        ''' Wrap a probability tensor produced by an external trained network.
        ''' Dimensions must be [L, L, 37].
        ''' </summary>
        Public Shared Function FromArray(values As Double(,,)) As Distogram
            If values Is Nothing Then Throw New ArgumentNullException(NameOf(values))
            If values.GetLength(2) <> Channels Then
                Throw New ArgumentException($"distogram needs {Channels} channels (36 distance bins + no-contact)")
            End If
            If values.GetLength(0) <> values.GetLength(1) Then
                Throw New ArgumentException("distogram must be square over residues")
            End If

            Dim result As New Distogram(values.GetLength(0))

            For i As Integer = 0 To result.Length - 1
                For j As Integer = 0 To result.Length - 1
                    For k As Integer = 0 To Channels - 1
                        result.data(i, j, k) = Math.Max(0.0, values(i, j, k))
                    Next
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Build a distogram from the sequence based physics prior when no trained
        ''' network is available. Predicted local / hydrophobic contact distances
        ''' are smeared with a Gaussian; all other pairs remain in the reference bin.
        ''' </summary>
        Public Shared Function FromPhysicsPrior(sequence As ProteinSequence) As Distogram
            If sequence Is Nothing Then Throw New ArgumentNullException(NameOf(sequence))

            Dim n As Integer = sequence.Length
            Dim result As New Distogram(n)
            Dim restraints As DistanceRestraint() = New PhysicsDistancePredictor().Predict(sequence)
            Dim signals(n - 1, n - 1, DistanceBins - 1) As Double
            Dim hasSignal(n - 1, n - 1) As Boolean

            For Each restraint As DistanceRestraint In restraints
                Dim i As Integer = restraint.I
                Dim j As Integer = restraint.J

                If i < 0 OrElse j < 0 OrElse i >= n OrElse j >= n OrElse i = j Then
                    Continue For
                End If

                Dim target As Double = (restraint.Lower + restraint.Upper) / 2.0
                Dim spread As Double = Math.Max(0.6, (restraint.Upper - restraint.Lower) / 2.5)
                Dim amplitude As Double = Math.Min(1.0, restraint.Weight / 2.5)

                For k As Integer = 0 To DistanceBins - 1
                    Dim deviation As Double = (BinCenter(k) - target) / spread
                    signals(i, j, k) += amplitude * Math.Exp(-0.5 * deviation * deviation)
                    signals(j, i, k) = signals(i, j, k)
                Next

                hasSignal(i, j) = True
                hasSignal(j, i) = True
            Next

            For i As Integer = 0 To n - 1
                For j As Integer = 0 To n - 1
                    If i = j Then
                        result.data(i, j, DistanceBins) = 1.0
                        Continue For
                    End If

                    Dim reference As Double = If(hasSignal(i, j), 0.35, 1.0)
                    Dim total As Double = reference

                    For k As Integer = 0 To DistanceBins - 1
                        total += signals(i, j, k)
                    Next

                    For k As Integer = 0 To DistanceBins - 1
                        result.data(i, j, k) = signals(i, j, k) / total
                    Next

                    result.data(i, j, DistanceBins) = reference / total
                Next
            Next

            Return result
        End Function

        ''' <summary>Centre of distance bin k (zero based).</summary>
        Public Shared Function BinCenter(k As Integer) As Double
            Return MinDistance + BinWidth * (k + 0.5)
        End Function

        ''' <summary>Highest probability among the 36 distance bins (no-contact excluded).</summary>
        Public Function PeakProbability(i As Integer, j As Integer) As Double
            Dim peak As Double = 0.0

            For k As Integer = 0 To DistanceBins - 1
                peak = Math.Max(peak, data(i, j, k))
            Next

            Return peak
        End Function

        Public Function Probability(i As Integer, j As Integer, bin As Integer) As Double
            Return data(i, j, bin)
        End Function

        ''' <summary>Probability of the final, "no contact" channel.</summary>
        Public Function ReferenceProbability(i As Integer, j As Integer) As Double
            Return Math.Max(0.000000001, data(i, j, DistanceBins))
        End Function
    End Class

End Namespace
