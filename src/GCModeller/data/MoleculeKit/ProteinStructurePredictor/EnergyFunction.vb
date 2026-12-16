Imports Microsoft.VisualBasic.Math.SIMD
Imports std = System.Math

Namespace ProteinStructure

    ''' <summary>
    ''' A reduced C-alpha protein energy function. The bonded terms keep an
    ''' idealised backbone geometry, the distance restraints encode predicted
    ''' contacts (trRosetta style), and the non-bonded terms provide excluded
    ''' volume, electrostatics and a weak compactness bias.
    ''' </summary>
    ''' <remarks>
    ''' Coordinates are a flat array [x0,y0,z0,x1,y1,z1,...] in angstroms.
    ''' Every term supplies an analytic gradient so that L-BFGS-B can refine
    ''' the simulated annealing solution efficiently.
    ''' </remarks>
    Public NotInheritable Class EnergyFunction

        Private Const CaBondLength As Double = 3.8
        Private Const NonbondedCutoff As Double = 9.0
        Private Const ElectrostaticCutoff As Double = 12.0

        Private ReadOnly sequence As ProteinSequence
        Private ReadOnly restraints As DistanceRestraint()
        Private ReadOnly residues As Integer
        Private ReadOnly charges As Double()
        Private ReadOnly trRosetta As TrRosettaDistancePotential

        Public Property BondWeight As Double = 20.0
        Public Property AngleWeight As Double = 6.0
        Public Property RepulsionWeight As Double = 0.6
        Public Property ElectrostaticWeight As Double = 0.35
        Public Property CompactnessWeight As Double = 0.8
        Public Property TargetRadiusOfGyration As Double

        ''' <summary>
        ''' Index of the energy terms in the breakdown array:
        ''' 0 bond, 1 angle, 2 restraints, 3 repulsion, 4 electrostatics,
        ''' 5 compactness, 6 trRosetta spline distance potential.
        ''' </summary>
        Public Const BondTerm As Integer = 0
        Public Const AngleTerm As Integer = 1
        Public Const RestraintTerm As Integer = 2
        Public Const RepulsionTerm As Integer = 3
        Public Const ElectrostaticTerm As Integer = 4
        Public Const CompactnessTerm As Integer = 5
        Public Const TrRosettaTerm As Integer = 6

        Public Sub New(sequence As ProteinSequence, restraints As DistanceRestraint(),
                       Optional trRosettaPotential As TrRosettaDistancePotential = Nothing)
            If sequence Is Nothing Then Throw New ArgumentNullException(NameOf(sequence))
            If restraints Is Nothing Then Throw New ArgumentNullException(NameOf(restraints))

            Me.sequence = sequence
            Me.restraints = restraints
            Me.trRosetta = trRosettaPotential
            Me.residues = sequence.Length
            Me.TargetRadiusOfGyration = 2.0 * std.Pow(residues, 1.0 / 3.0) + 2.0

            Me.charges = New Double(residues - 1) {}

            For i As Integer = 0 To residues - 1
                charges(i) = ResidueProperties.Charge(sequence.Residues(i))
            Next
        End Sub

        Public Function Evaluate(coordinates As Double()) As Double
            Return EvaluateCore(coordinates, Nothing, Nothing)
        End Function

        ''' <summary>
        ''' Evaluate energy and write the analytic gradient into <paramref name="gradient"/>.
        ''' </summary>
        Public Function Evaluate(coordinates As Double(), gradient As Double()) As Double
            If gradient IsNot Nothing Then
                Array.Clear(gradient, 0, gradient.Length)
            End If

            Return EvaluateCore(coordinates, gradient, Nothing)
        End Function

        Public Function Breakdown(coordinates As Double()) As Double()
            Dim parts(6) As Double

            Call EvaluateCore(coordinates, Nothing, parts)

            Return parts
        End Function

        Private Function EvaluateCore(coordinates As Double(), gradient As Double(), parts As Double()) As Double
            Dim total As Double = 0.0

            ' ---------------- bonded terms ----------------
            For i As Integer = 0 To residues - 2
                Dim a As Integer = i * 3
                Dim b As Integer = (i + 1) * 3
                Dim dx As Double = coordinates(a) - coordinates(b)
                Dim dy As Double = coordinates(a + 1) - coordinates(b + 1)
                Dim dz As Double = coordinates(a + 2) - coordinates(b + 2)
                Dim d As Double = std.Sqrt(dx * dx + dy * dy + dz * dz)

                If d < 0.1 Then d = 0.1

                Dim dr As Double = d - CaBondLength
                Dim energy As Double = BondWeight * dr * dr

                total += energy

                If parts IsNot Nothing Then parts(BondTerm) += energy

                If gradient IsNot Nothing Then
                    Dim f As Double = 2.0 * BondWeight * dr / d
                    gradient(a) += f * dx
                    gradient(a + 1) += f * dy
                    gradient(a + 2) += f * dz
                    gradient(b) -= f * dx
                    gradient(b + 1) -= f * dy
                    gradient(b + 2) -= f * dz
                End If
            Next

            ' ---------------- cosine angle terms ----------------
            For i As Integer = 1 To residues - 2
                Dim p As Integer = (i - 1) * 3
                Dim c As Integer = i * 3
                Dim n As Integer = (i + 1) * 3
                Dim ux As Double = coordinates(p) - coordinates(c)
                Dim uy As Double = coordinates(p + 1) - coordinates(c + 1)
                Dim uz As Double = coordinates(p + 2) - coordinates(c + 2)
                Dim vx As Double = coordinates(n) - coordinates(c)
                Dim vy As Double = coordinates(n + 1) - coordinates(c + 1)
                Dim vz As Double = coordinates(n + 2) - coordinates(c + 2)
                Dim nu As Double = std.Sqrt(ux * ux + uy * uy + uz * uz)
                Dim nv As Double = std.Sqrt(vx * vx + vy * vy + vz * vz)

                If nu < 0.1 OrElse nv < 0.1 Then
                    Continue For
                End If

                Dim cosine As Double = (ux * vx + uy * vy + uz * vz) / (nu * nv)
                Dim target As Double = std.Cos(ResidueProperties.TargetBondAngle(sequence, i))
                Dim err As Double = cosine - target
                Dim energy As Double = AngleWeight * err * err

                total += energy

                If parts IsNot Nothing Then parts(AngleTerm) += energy

                If gradient IsNot Nothing Then
                    Dim s As Double = 2.0 * AngleWeight * err
                    Dim inv As Double = 1.0 / (nu * nv)
                    Dim guX As Double = s * (vx * inv - cosine * ux / (nu * nu))
                    Dim guY As Double = s * (vy * inv - cosine * uy / (nu * nu))
                    Dim guZ As Double = s * (vz * inv - cosine * uz / (nu * nu))
                    Dim gvX As Double = s * (ux * inv - cosine * vx / (nv * nv))
                    Dim gvY As Double = s * (uy * inv - cosine * vy / (nv * nv))
                    Dim gvZ As Double = s * (uz * inv - cosine * vz / (nv * nv))

                    gradient(p) += guX
                    gradient(p + 1) += guY
                    gradient(p + 2) += guZ
                    gradient(n) += gvX
                    gradient(n + 1) += gvY
                    gradient(n + 2) += gvZ
                    gradient(c) -= guX + gvX
                    gradient(c + 1) -= guY + gvY
                    gradient(c + 2) -= guZ + gvZ
                End If
            Next

            ' ---------------- flat-bottom distance restraints ----------------
            For Each restraint As DistanceRestraint In restraints
                Dim i As Integer = restraint.I
                Dim j As Integer = restraint.J

                If i < 0 OrElse j < 0 OrElse i >= residues OrElse j >= residues OrElse i = j Then
                    Continue For
                End If

                Dim a As Integer = i * 3
                Dim b As Integer = j * 3
                Dim dx As Double = coordinates(a) - coordinates(b)
                Dim dy As Double = coordinates(a + 1) - coordinates(b + 1)
                Dim dz As Double = coordinates(a + 2) - coordinates(b + 2)
                Dim d As Double = std.Sqrt(dx * dx + dy * dy + dz * dz)

                If d < 0.1 Then d = 0.1

                Dim violation As Double = 0.0

                If d < restraint.Lower Then
                    violation = d - restraint.Lower
                ElseIf d > restraint.Upper Then
                    violation = d - restraint.Upper
                End If

                If violation = 0.0 Then
                    Continue For
                End If

                Dim energy As Double = restraint.Weight * violation * violation

                total += energy

                If parts IsNot Nothing Then parts(RestraintTerm) += energy

                If gradient IsNot Nothing Then
                    Dim f As Double = 2.0 * restraint.Weight * violation / d
                    gradient(a) += f * dx
                    gradient(a + 1) += f * dy
                    gradient(a + 2) += f * dz
                    gradient(b) -= f * dx
                    gradient(b + 1) -= f * dy
                    gradient(b + 2) -= f * dz
                End If
            Next

            ' ---------------- non-bonded terms, SIMD + parallel ----------------
            Dim repulsion As Double() = New Double(residues - 1) {}
            Dim electrostatic As Double() = New Double(residues - 1) {}
            Dim cutoff2 As Double = NonbondedCutoff * NonbondedCutoff

            Call SimdParallel.ForRange(residues,
                Sub(start, [end])
                    For i As Integer = start To [end] - 1
                        Dim a As Integer = i * 3
                        Dim xi As Double = coordinates(a)
                        Dim yi As Double = coordinates(a + 1)
                        Dim zi As Double = coordinates(a + 2)
                        Dim ei As Double = 0.0
                        Dim qi As Double = charges(i)

                        For j As Integer = 0 To residues - 1
                            If j = i OrElse std.Abs(i - j) < 2 Then
                                Continue For
                            End If

                            Dim b As Integer = j * 3
                            Dim dx As Double = xi - coordinates(b)
                            Dim dy As Double = yi - coordinates(b + 1)
                            Dim dz As Double = zi - coordinates(b + 2)
                            Dim d2 As Double = dx * dx + dy * dy + dz * dz

                            If d2 < 0.25 Then d2 = 0.25

                            If d2 < cutoff2 Then
                                Dim rmin As Double = If(std.Abs(i - j) = 2, 4.2, 4.9)
                                Dim ratio As Double = std.Min(3.0, rmin / std.Sqrt(d2))
                                Dim e As Double = RepulsionWeight * std.Pow(ratio, 12.0)

                                ei += e

                                If gradient IsNot Nothing Then
                                    Dim f As Double = -12.0 * e / d2
                                    gradient(a) += f * dx
                                    gradient(a + 1) += f * dy
                                    gradient(a + 2) += f * dz
                                End If
                            End If

                            Dim qj As Double = charges(j)

                            If qi <> 0.0 AndAlso qj <> 0.0 AndAlso std.Abs(i - j) >= 4 AndAlso d2 < ElectrostaticCutoff * ElectrostaticCutoff Then
                                Dim d As Double = std.Sqrt(d2)
                                Dim q As Double = qi * qj
                                Dim e As Double = ElectrostaticWeight * Microsoft.VisualBasic.Engine.Physics.ForceMath.CoulombsLaw(qi, qj, d, 332.0) * d

                                electrostatic(i) += e

                                If gradient IsNot Nothing Then
                                    Dim f As Double = -ElectrostaticWeight * 332.0 * q / (d2 * d)
                                    gradient(a) += f * dx
                                    gradient(a + 1) += f * dy
                                    gradient(a + 2) += f * dz
                                End If
                            End If
                        Next

                        repulsion(i) = ei
                    Next
                    End Sub, minLength:=32)

            Dim repulsionEnergy As Double = repulsion.SimdSum() * 0.5
            Dim electrostaticEnergy As Double = electrostatic.SimdSum() * 0.5

            total += repulsionEnergy + electrostaticEnergy

            If parts IsNot Nothing Then
                parts(RepulsionTerm) = repulsionEnergy
                parts(ElectrostaticTerm) = electrostaticEnergy
            End If

            ' ---------------- compactness ----------------
            Dim cx As Double = 0, cy As Double = 0, cz As Double = 0

            For i As Integer = 0 To residues - 1
                cx += coordinates(i * 3)
                cy += coordinates(i * 3 + 1)
                cz += coordinates(i * 3 + 2)
            Next

            cx /= residues
            cy /= residues
            cz /= residues

            Dim rg2 As Double = 0.0

            For i As Integer = 0 To residues - 1
                Dim dx As Double = coordinates(i * 3) - cx
                Dim dy As Double = coordinates(i * 3 + 1) - cy
                Dim dz As Double = coordinates(i * 3 + 2) - cz
                rg2 += dx * dx + dy * dy + dz * dz
            Next

            rg2 /= residues

            Dim rg As Double = std.Sqrt(rg2)

            If rg > TargetRadiusOfGyration Then
                Dim dr As Double = rg - TargetRadiusOfGyration
                Dim energy As Double = CompactnessWeight * dr * dr

                total += energy

                If parts IsNot Nothing Then parts(CompactnessTerm) = energy

                If gradient IsNot Nothing Then
                    Dim f As Double = 2.0 * CompactnessWeight * dr / (residues * rg)

                    For i As Integer = 0 To residues - 1
                        gradient(i * 3) += f * (coordinates(i * 3) - cx)
                        gradient(i * 3 + 1) += f * (coordinates(i * 3 + 1) - cy)
                        gradient(i * 3 + 2) += f * (coordinates(i * 3 + 2) - cz)
                    Next
                End If
            End If

            ' ---------------- trRosetta spline distance constraints ----------------
            If trRosetta IsNot Nothing Then
                Dim trRosettaEnergy As Double = trRosetta.Evaluate(coordinates, gradient)

                total += trRosettaEnergy

                If parts IsNot Nothing Then parts(TrRosettaTerm) = trRosettaEnergy
            End If

            Return total
        End Function
    End Class

    ''' <summary>
    ''' Adapter that exposes the energy function to the L-BFGS-B solver.
    ''' </summary>
    Public NotInheritable Class EnergyGradientFunction : Inherits Microsoft.VisualBasic.Math.Framework.Optimization.LBFGSB.IGradFunction

        Private ReadOnly energy As EnergyFunction

        Public Sub New(energy As EnergyFunction)
            Me.energy = energy
        End Sub

        Public Overrides Function evaluate(x As Double(), grad As Double()) As Double
            Return energy.Evaluate(x, grad)
        End Function

        Public Overrides Function in_place_gradient() As Boolean
            Return True
        End Function
    End Class
End Namespace
