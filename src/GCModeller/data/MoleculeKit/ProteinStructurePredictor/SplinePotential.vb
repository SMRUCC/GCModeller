Namespace ProteinStructure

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

End Namespace