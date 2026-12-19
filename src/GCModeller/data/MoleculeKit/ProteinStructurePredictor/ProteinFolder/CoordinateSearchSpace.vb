Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Math
Imports Microsoft.VisualBasic.Optimization.Core
Imports SMRUCC.genomics.MoleculeKit.TrRosetta.Protein

Namespace ProteinFolder

    ''' <summary>
    ''' Continuous coordinate search space used by the simulated annealing stage.
    ''' Moves are local C-alpha displacements whose amplitude decays with progress.
    ''' </summary>
    Friend NotInheritable Class CoordinateSearchSpace : Implements ISearchSpace(Of CoordinateSolution)

        Private ReadOnly sequence As ProteinSequence
        Private ReadOnly totalMoves As Integer
        Private moves As Integer
        Private ReadOnly reference As CoordinateSolution

        Public Sub New(sequence As ProteinSequence, totalMoves As Integer, seed As Integer)
            Me.sequence = sequence
            Me.totalMoves = Math.Max(1, totalMoves)
            Dim rnd As New Random(seed)
            reference = New CoordinateSolution(InitialConformation(sequence, rnd))
        End Sub

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function Sample(rnd As Random) As CoordinateSolution Implements ISearchSpace(Of CoordinateSolution).Sample
            Return New CoordinateSolution(DirectCast(reference.Coordinates.Clone(), Double()))
        End Function

        Public Function Mutate(solution As CoordinateSolution, rnd As Random) As CoordinateSolution Implements ISearchSpace(Of CoordinateSolution).Mutate
            Dim copy As Double() = DirectCast(solution.Coordinates.Clone(), Double())
            Dim progress As Double = Math.Min(1.0, moves / CDbl(totalMoves))
            Dim amplitude As Double = Math.Max(0.18, 1.6 * Math.Exp(-3.0 * progress))
            Dim picked As Integer = rnd.Next(1, 4)

            For k As Integer = 1 To picked
                Dim residue As Integer = rnd.Next(0, sequence.Length)
                Dim index As Integer = residue * 3
                copy(index) += rnd.Gaussian() * amplitude
                copy(index + 1) += rnd.Gaussian() * amplitude
                copy(index + 2) += rnd.Gaussian() * amplitude
            Next

            moves += 1

            Return New CoordinateSolution(copy)
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function Crossover(a As CoordinateSolution, b As CoordinateSolution, rnd As Random) As IEnumerable(Of CoordinateSolution) Implements ISearchSpace(Of CoordinateSolution).Crossover
            Return New CoordinateSolution() {}
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function Neighbors(solution As CoordinateSolution, rnd As Random) As IEnumerable(Of CoordinateSolution) Implements ISearchSpace(Of CoordinateSolution).Neighbors
            Return {Mutate(solution, rnd)}
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function EnumerateNeighborhood(solution As CoordinateSolution) As IEnumerable(Of CoordinateSolution) Implements ISearchSpace(Of CoordinateSolution).EnumerateNeighborhood
            Return New CoordinateSolution() {}
        End Function

        ''' <summary>
        ''' Build a secondary-structure seeded trace: each virtual bond preserves
        ''' the target CA-CA-CA angle and uses helix / strand / coil torsions.
        ''' </summary>
        Private Shared Function InitialConformation(seq As ProteinSequence, rnd As Random) As Double()
            Dim n As Integer = seq.Length
            Dim coords(n * 3 - 1) As Double
            Dim tx As Double = 1.0, ty As Double = 0.0, tz As Double = 0.0
            Dim nx As Double = 0.0, ny As Double = 1.0, nz As Double = 0.0
            Dim bx As Double = 0.0, by As Double = 0.0, bz As Double = 1.0
            Dim x As Double = 0.0, y As Double = 0.0, z As Double = 0.0

            For i As Integer = 1 To n - 1
                Dim theta As Double = If(i >= 2, ResidueProperties.TargetBondAngle(seq, i), 110.0 * Math.PI / 180.0)
                Dim alpha As Double = Math.PI - theta + Gaussian(rnd) * 0.08
                Dim torsion As Double = 0.0

                If i >= 2 Then
                    Select Case ResidueProperties.SecondaryStructure(seq, i)
                        Case 1
                            torsion = -Math.PI / 3.0
                        Case -1
                            torsion = Math.PI
                        Case Else
                            torsion = Math.PI + (rnd.NextDouble() - 0.5) * 1.6
                    End Select
                Else
                    torsion = Math.PI
                End If

                torsion += Gaussian(rnd) * 0.18

                Dim ca As Double = Math.Cos(alpha)
                Dim sa As Double = Math.Sin(alpha)
                Dim ntx As Double = tx * ca + nx * sa
                Dim nty As Double = ty * ca + ny * sa
                Dim ntz As Double = tz * ca + nz * sa
                Dim norm As Double = Math.Sqrt(ntx * ntx + nty * nty + ntz * ntz)

                If norm < 0.0000001 Then
                    ntx = 1.0
                    nty = 0.0
                    ntz = 0.0
                    norm = 1.0
                End If

                ntx /= norm
                nty /= norm
                ntz /= norm

                ' Rodrigues rotation of the local normal around the new tangent.
                Dim ct As Double = Math.Cos(torsion)
                Dim st As Double = Math.Sin(torsion)
                Dim cx As Double = ntx * ny - nty * nx
                Dim cy As Double = nty * nz - ntz * ny
                Dim cz As Double = ntz * nx - ntx * nz
                Dim dot As Double = ntx * nx + nty * ny + ntz * nz
                Dim mnx As Double = nx * ct + cx * st + ntx * dot * (1.0 - ct)
                Dim mny As Double = ny * ct + cy * st + nty * dot * (1.0 - ct)
                Dim mnz As Double = nz * ct + cz * st + ntz * dot * (1.0 - ct)
                Dim mn As Double = Math.Sqrt(mnx * mnx + mny * mny + mnz * mnz)

                If mn < 0.0000001 Then
                    mnx = 0.0
                    mny = 1.0
                    mnz = 0.0
                    mn = 1.0
                End If

                mnx /= mn
                mny /= mn
                mnz /= mn

                tx = ntx
                ty = nty
                tz = ntz
                nx = mnx
                ny = mny
                nz = mnz
                bx = ty * nz - tz * ny
                by = tz * nx - tx * nz
                bz = tx * ny - ty * nx

                x += tx * 3.8
                y += ty * 3.8
                z += tz * 3.8
                coords(i * 3) = x
                coords(i * 3 + 1) = y
                coords(i * 3 + 2) = z
            Next

            Return coords
        End Function
    End Class

End Namespace