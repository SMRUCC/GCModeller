Namespace ProteinStructure

    ''' <summary>
    ''' Converts a trRosetta distogram into a continuous pair potential.
    ''' score(k) = -alpha * ln(p(k) / p_ref), alpha = 1.57, then a cubic spline.
    ''' Only pairs above the probability cutoff and inside the current sequence
    ''' separation stage contribute, matching the staged Rosetta protocol.
    ''' </summary>
    Public NotInheritable Class TrRosettaDistancePotential

        ''' <summary>Distance normalisation factor of the trRosetta/Rosetta implementation.</summary>
        Public Const Alpha As Double = 1.57

        Private ReadOnly splines As New Dictionary(Of Long, SplinePotential)()
        Private ReadOnly n As Integer

        ''' <summary>Global scorefunction weight of AtomPair constraints in centroid mode.</summary>
        Public Property GlobalWeight As Double = 5.0

        ''' <summary>Offset added to the C-alpha distance to emulate C-beta geometry.</summary>
        Public Property DistanceOffset As Double = 0.0

        Public ReadOnly Property ProbabilityCutoff As Double
        Public ReadOnly Property Stage As Integer

        Public Sub New(distogram As Distogram, Optional cutoff As Double = 0.05,
                       Optional stage As Integer = 3)
            If distogram Is Nothing Then Throw New ArgumentNullException(NameOf(distogram))

            Me.n = distogram.Length
            Me.ProbabilityCutoff = cutoff
            Me.Stage = Math.Max(1, Math.Min(3, stage))

            For i As Integer = 0 To n - 1
                For j As Integer = i + 1 To n - 1
                    Dim separation As Integer = j - i

                    If stage = 1 AndAlso separation >= 12 Then Continue For
                    If stage = 2 AndAlso separation >= 24 Then Continue For
                    If distogram.PeakProbability(i, j) <= cutoff Then Continue For

                    Dim reference As Double = distogram.ReferenceProbability(i, j)
                    Dim scores(Distogram.DistanceBins - 1) As Double

                    For k As Integer = 0 To Distogram.DistanceBins - 1
                        Dim p As Double = Math.Max(0.000000001, distogram.Probability(i, j, k))
                        Dim score As Double = -Alpha * Math.Log(p / reference)
                        scores(k) = Math.Max(-8.0, Math.Min(8.0, score))
                    Next

                    splines(CLng(i) * n + j) = New SplinePotential(scores)
                Next
            Next
        End Sub

        Public ReadOnly Property ConstraintCount As Integer
            Get
                Return splines.Count
            End Get
        End Property

        ''' <summary>
        ''' Evaluate all selected AtomPair restraints and accumulate the analytic gradient.
        ''' </summary>
        Public Function Evaluate(coordinates As Double(), Optional gradient As Double() = Nothing) As Double
            Dim total As Double = 0.0

            For Each item As KeyValuePair(Of Long, SplinePotential) In splines
                Dim i As Integer = CInt(item.Key \ n)
                Dim j As Integer = CInt(item.Key Mod n)
                Dim a As Integer = i * 3
                Dim b As Integer = j * 3
                Dim dx As Double = coordinates(a) - coordinates(b)
                Dim dy As Double = coordinates(a + 1) - coordinates(b + 1)
                Dim dz As Double = coordinates(a + 2) - coordinates(b + 2)
                Dim distance As Double = Math.Max(0.1, Math.Sqrt(dx * dx + dy * dy + dz * dz) + DistanceOffset)
                Dim energy As Double = 0.0
                Dim slope As Double = 0.0

                Call item.Value.Evaluate(distance, energy, slope)

                total += GlobalWeight * energy

                If gradient IsNot Nothing Then
                    Dim factor As Double = GlobalWeight * slope / distance
                    gradient(a) += factor * dx
                    gradient(a + 1) += factor * dy
                    gradient(a + 2) += factor * dz
                    gradient(b) -= factor * dx
                    gradient(b + 1) -= factor * dy
                    gradient(b + 2) -= factor * dz
                End If
            Next

            Return total
        End Function
    End Class
End Namespace