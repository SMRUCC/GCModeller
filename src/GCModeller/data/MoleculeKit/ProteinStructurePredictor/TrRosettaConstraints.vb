Imports std = System.Math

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
            Return Math.Max(1.0E-9, data(i, j, DistanceBins))
        End Function
    End Class

    ''' <summary>
    ''' Natural cubic spline interpolating the 36 discrete DFIRE-like scores into
    ''' a smooth potential with an analytic first derivative.
    ''' </summary>
    Public NotInheritable Class SplinePotential

        Private ReadOnly knots(Distogram.DistanceBins - 1) As Double
        Private ReadOnly values(Distogram.DistanceBins - 1) As Double
        Private ReadOnly second(Distogram.DistanceBins - 1) As Double

        Public Sub New(scores As Double())
            If scores Is Nothing OrElse scores.Length <> Distogram.DistanceBins Then
                Throw New ArgumentException("a spline needs exactly 36 distance scores")
            End If

            Dim n As Integer = Distogram.DistanceBins
            Dim h As Double = Distogram.BinWidth

            For k As Integer = 0 To n - 1
                knots(k) = Distogram.BinCenter(k)
                values(k) = scores(k)
            Next

            ' Natural cubic spline: solve m[i-1] + 4m[i] + m[i+1] = 6*(y[i+1]-2y[i]+y[i-1])/h^2
            Dim lower(n - 1) As Double
            Dim diagonal(n - 1) As Double
            Dim upper(n - 1) As Double
            Dim rhs(n - 1) As Double

            diagonal(0) = 1.0
            rhs(0) = 0.0

            For k As Integer = 1 To n - 2
                lower(k) = h
                diagonal(k) = 4.0 * h
                upper(k) = h
                rhs(k) = 6.0 * (values(k + 1) - 2.0 * values(k) + values(k - 1)) / h
            Next

            lower(n - 1) = 0.0
            diagonal(n - 1) = 1.0
            rhs(n - 1) = 0.0

            For k As Integer = 1 To n - 1
                Dim factor As Double = lower(k) / diagonal(k - 1)
                diagonal(k) -= factor * upper(k - 1)
                rhs(k) -= factor * rhs(k - 1)
            Next

            second(n - 1) = rhs(n - 1) / diagonal(n - 1)

            For k As Integer = n - 2 To 0 Step -1
                second(k) = (rhs(k) - upper(k) * second(k + 1)) / diagonal(k)
            Next
        End Sub

        ''' <summary>Evaluate the spline and its derivative at a distance in angstroms.</summary>
        Public Sub Evaluate(distance As Double, ByRef energy As Double, ByRef derivative As Double)
            Dim n As Integer = Distogram.DistanceBins
            Dim x As Double = Math.Max(knots(0), Math.Min(knots(n - 1), distance))
            Dim k As Integer = CInt(Math.Floor((x - knots(0)) / Distogram.BinWidth))

            If k < 0 Then k = 0
            If k > n - 2 Then k = n - 2

            Dim h As Double = Distogram.BinWidth
            Dim a As Double = (knots(k + 1) - x) / h
            Dim b As Double = (x - knots(k)) / h

            energy = a * values(k) + b * values(k + 1) +
                ((a * a * a - a) * second(k) + (b * b * b - b) * second(k + 1)) * h * h / 6.0
            derivative = (values(k + 1) - values(k)) / h +
                ((3.0 * b * b - 1.0) * second(k + 1) - (3.0 * a * a - 1.0) * second(k)) * h / 6.0
        End Sub
    End Class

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

                    If Stage = 1 AndAlso separation >= 12 Then Continue For
                    If Stage = 2 AndAlso separation >= 24 Then Continue For
                    If distogram.PeakProbability(i, j) <= cutoff Then Continue For

                    Dim reference As Double = distogram.ReferenceProbability(i, j)
                    Dim scores(Distogram.DistanceBins - 1) As Double

                    For k As Integer = 0 To Distogram.DistanceBins - 1
                        Dim p As Double = Math.Max(1.0E-9, distogram.Probability(i, j, k))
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
