Imports Microsoft.VisualBasic.Math.Framework.Optimization.LBFGSB
Imports Microsoft.VisualBasic.Optimization.Core
Imports Microsoft.VisualBasic.Optimization.Metaheuristics
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports std = System.Math

Namespace ProteinStructure

    ''' <summary>Controls the two stage folding protocol.</summary>
    Public NotInheritable Class FoldingOptions

        ''' <summary>Number of simulated annealing moves per restart.</summary>
        Public Property SaIterations As Integer = 6000

        ''' <summary>Initial Metropolis temperature in energy units.</summary>
        Public Property SaInitialTemperature As Double = 8.0

        ''' <summary>Geometric cooling factor.</summary>
        Public Property SaCoolingRate As Double = 0.9985

        ''' <summary>Maximum L-BFGS-B iterations of the refinement stage.</summary>
        Public Property LbfgsIterations As Integer = 600

        ''' <summary>Number of independent annealing / refinement runs.</summary>
        Public Property Restarts As Integer = 2

        ''' <summary>Random seed for reproducible models.</summary>
        Public Property RandomSeed As Integer = 42

        ''' <summary>Optional external distance restraints (one based tabular file).</summary>
        Public Property DistanceRestraintFile As String

        ''' <summary>Optional trained distance predictor.</summary>
        Public Property Predictor As IDistancePredictor

        ''' <summary>Enable the trRosetta distogram spline potential.</summary>
        Public Property UseTrRosetta As Boolean = True

        ''' <summary>Probability cutoffs sampled in the trRosetta constraint protocol.</summary>
        Public Property TrRosettaCutoffs As Double() = {0.05, 0.15, 0.25}

        ''' <summary>Sequence separation stages: 1 short, 2 medium, 3 all.</summary>
        Public Property TrRosettaStages As Integer() = {1, 2, 3}

        ''' <summary>Global weight of the AtomPair spline constraints in centroid mode.</summary>
        Public Property TrRosettaWeight As Double = 5.0

        ''' <summary>Distogram from a trained network [L,L,37]. A physics prior is used when absent.</summary>
        Public Property Distogram As Distogram
    End Class

    ''' <summary>Result of a complete folding run.</summary>
    Public NotInheritable Class FoldingResult

        Public Property Sequence As ProteinSequence
        Public Property Coordinates As Double()
        Public Property Energy As Double
        Public Property Breakdown As Double()
        Public Property Restraints As DistanceRestraint()
        Public Property Model As Molecule(Of Atom)
        Public Property SaEvaluations As Long
        Public Property ElapsedSeconds As Double
        Public Property GpuAvailable As Boolean
        Public Property Distogram As Distogram
        Public Property ProbabilityCutoff As Double
        Public Property Stage As Integer
        Public Property TrRosettaConstraints As Integer
        Public Property TrRosettaEnergy As Double

        Public Function SavePdb(path As String, Optional title As String = Nothing) As String
            Return StructureBuilder.SavePdb(Model, path, If(title, Sequence.Title))
        End Function

        Public Overrides Function ToString() As String
            Return $"[{Sequence}] E={Energy:F3}, CA={Coordinates.Length \ 3}, t={ElapsedSeconds:F2}s"
        End Function
    End Class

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
                copy(index) += Gaussian(rnd) * amplitude
                copy(index + 1) += Gaussian(rnd) * amplitude
                copy(index + 2) += Gaussian(rnd) * amplitude
            Next

            moves += 1

            Return New CoordinateSolution(copy)
        End Function

        Public Function Crossover(a As CoordinateSolution, b As CoordinateSolution,
                                  rnd As Random) As IEnumerable(Of CoordinateSolution) Implements ISearchSpace(Of CoordinateSolution).Crossover
            Return New CoordinateSolution() {}
        End Function

        Public Function Neighbors(solution As CoordinateSolution,
                                  rnd As Random) As IEnumerable(Of CoordinateSolution) Implements ISearchSpace(Of CoordinateSolution).Neighbors
            Return {Mutate(solution, rnd)}
        End Function

        Public Function EnumerateNeighborhood(solution As CoordinateSolution) As IEnumerable(Of CoordinateSolution) Implements ISearchSpace(Of CoordinateSolution).EnumerateNeighborhood
            Return New CoordinateSolution() {}
        End Function

        Private Shared Function Gaussian(rnd As Random) As Double
            Dim u As Double = Math.Max(rnd.NextDouble(), 0.0000001)
            Dim v As Double = rnd.NextDouble()

            Return Math.Sqrt(-2.0 * Math.Log(u)) * Math.Cos(2.0 * Math.PI * v)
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

    Friend NotInheritable Class CoordinateObjective : Implements IObjectiveFunction(Of CoordinateSolution)

        Private ReadOnly model As EnergyFunction

        Public Sub New(model As EnergyFunction)
            Me.model = model
        End Sub

        Public ReadOnly Property Objectives As Integer Implements IObjectiveFunction(Of CoordinateSolution).Objectives
            Get
                Return 1
            End Get
        End Property

        Public Function Evaluate(solution As CoordinateSolution) As Double() Implements IObjectiveFunction(Of CoordinateSolution).Evaluate
            Return {model.Evaluate(solution.Coordinates)}
        End Function
    End Class

    ''' <summary>Main entry point of the sequence to structure pipeline.</summary>
    Public Module ProteinFolder

        Public Function Fold(sequence As String, Optional options As FoldingOptions = Nothing,
                             Optional restraints As DistanceRestraint() = Nothing) As FoldingResult
            Return Fold(New ProteinSequence(sequence), options, restraints)
        End Function

        ''' <summary>Fold the first sequence of a FASTA file.</summary>
        Public Function FoldFasta(file As String, Optional options As FoldingOptions = Nothing) As FoldingResult
            Return Fold(ProteinSequence.FromFasta(file), options)
        End Function

        Public Function Fold(sequence As ProteinSequence, Optional options As FoldingOptions = Nothing,
                             Optional restraints As DistanceRestraint() = Nothing) As FoldingResult
            If sequence Is Nothing Then Throw New ArgumentNullException(NameOf(sequence))

            Dim config As FoldingOptions = If(options, New FoldingOptions())
            Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
            Dim distanceRestraints As DistanceRestraint() = restraints
            Dim dist As Distogram = config.Distogram

            If config.UseTrRosetta AndAlso dist Is Nothing Then
                dist = Distogram.FromPhysicsPrior(sequence)
            End If

            If distanceRestraints Is Nothing Then
                If Not config.UseTrRosetta AndAlso Not String.IsNullOrEmpty(config.DistanceRestraintFile) Then
                    distanceRestraints = DistanceRestraintIO.Load(config.DistanceRestraintFile)
                ElseIf Not config.UseTrRosetta Then
                    Dim predictor As IDistancePredictor = If(config.Predictor, New PhysicsDistancePredictor())
                    distanceRestraints = predictor.Predict(sequence)
                Else
                    ' trRosetta AtomPair constraints replace the flat bottom restraints.
                    distanceRestraints = Array.Empty(Of DistanceRestraint)()
                End If
            End If

            Dim cutoffs As Double() = If(config.TrRosettaCutoffs, New Double() {0.05})
            Dim stages As Integer() = If(config.TrRosettaStages, New Integer() {3})
            Dim restartCount As Integer = Math.Max(1, config.Restarts)
            Dim bestCoordinates As Double() = Nothing
            Dim bestEnergy As Double = Double.MaxValue
            Dim bestModel As EnergyFunction = Nothing
            Dim bestPotential As TrRosettaDistancePotential = Nothing
            Dim bestCutoff As Double = If(cutoffs.Length > 0, cutoffs(0), 0.05)
            Dim bestStage As Integer = If(stages.Length > 0, stages(0), 3)
            Dim totalEvaluations As Long = 0

            For Each cutoff As Double In cutoffs
                For Each stage As Integer In stages
                    For restart As Integer = 0 To restartCount - 1
                        Dim potential As TrRosettaDistancePotential = Nothing

                        If config.UseTrRosetta Then
                            potential = New TrRosettaDistancePotential(dist, cutoff, stage) With {
                                .GlobalWeight = config.TrRosettaWeight
                            }
                        End If

                        Dim model As New EnergyFunction(sequence, distanceRestraints, potential)
                        Dim seed As Integer = config.RandomSeed + restart + stage * 97 + CInt(cutoff * 1000)
                        Dim rnd As New Random(seed)
                        Dim space As New CoordinateSearchSpace(sequence, config.SaIterations, seed)
                        Dim objective As New CoordinateObjective(model)
                        Dim budget As New EvaluationBudget(config.SaIterations + 2)
                        Dim context As New AlgorithmContext(Of CoordinateSolution)(
                            space, objective, Function(solution) solution.Id, budget, seed)
                        Dim optionsSA As New SAOptions With {
                            .Iterations = config.SaIterations,
                            .InitialTemperature = config.SaInitialTemperature,
                            .CoolingRate = config.SaCoolingRate
                        }
                        Dim result As OptimizationResult(Of CoordinateSolution) =
                            SimulatedAnnealing.Run(context, optionsSA)

                        totalEvaluations += result.Evaluations

                        Dim start As Double() = If(result.Best IsNot Nothing,
                            DirectCast(result.Best.Solution.Coordinates.Clone(), Double()),
                            space.Sample(rnd).Coordinates)
                        Dim gradient As New EnergyGradientFunction(model)
                        Dim lower(start.Length - 1) As Double
                        Dim upper(start.Length - 1) As Double

                        For i As Integer = 0 To start.Length - 1
                            lower(i) = -100000.0
                            upper(i) = 100000.0
                        Next

                        Dim refined As Double() =
                            New LBFGSB().maxit(config.LbfgsIterations).minimize(gradient, start, lower, upper)
                        Dim energy As Double = model.Evaluate(refined)

                        If energy < bestEnergy Then
                            bestEnergy = energy
                            bestCoordinates = refined
                            bestModel = model
                            bestPotential = potential
                            bestCutoff = cutoff
                            bestStage = stage
                        End If
                    Next
                Next
            Next

            clock.Stop()

            Return New FoldingResult With {
                .Sequence = sequence,
                .Coordinates = bestCoordinates,
                .Energy = bestEnergy,
                .Breakdown = bestModel.Breakdown(bestCoordinates),
                .Restraints = distanceRestraints,
                .Model = StructureBuilder.Build(sequence, bestCoordinates),
                .SaEvaluations = totalEvaluations,
                .ElapsedSeconds = clock.Elapsed.TotalSeconds,
                .GpuAvailable = GpuDistanceEngine.IsAvailable,
                .Distogram = dist,
                .ProbabilityCutoff = bestCutoff,
                .Stage = bestStage,
                .TrRosettaConstraints = If(bestPotential IsNot Nothing, bestPotential.ConstraintCount, 0),
                .TrRosettaEnergy = If(bestPotential IsNot Nothing, bestPotential.Evaluate(bestCoordinates), 0.0)
            }
        End Function
    End Module
End Namespace
