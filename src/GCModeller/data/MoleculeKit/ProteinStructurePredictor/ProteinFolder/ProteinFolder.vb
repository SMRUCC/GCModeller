Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Math.Framework.Optimization.LBFGSB
Imports Microsoft.VisualBasic.Optimization.Core
Imports Microsoft.VisualBasic.Optimization.Metaheuristics
Imports SMRUCC.genomics.MoleculeKit.TrRosetta.Protein

Namespace ProteinFolder

    ''' <summary>Main entry point of the sequence to structure pipeline.</summary>
    Public Module ProteinFolder

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function Fold(sequence As String, Optional options As FoldingOptions = Nothing,
                             Optional restraints As DistanceRestraint() = Nothing) As FoldingResult
            Return Fold(New ProteinSequence(sequence), options, restraints)
        End Function

        ''' <summary>Fold the first sequence of a FASTA file.</summary>
        ''' 
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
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
