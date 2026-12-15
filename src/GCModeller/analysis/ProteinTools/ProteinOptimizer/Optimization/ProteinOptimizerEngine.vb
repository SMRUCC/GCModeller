' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ProteinOptimizerEngine.vb
' /********************************************************************************/

Imports System.Diagnostics
Imports Microsoft.VisualBasic.MachineLearning.Darwinism.GAF.Population
Imports Microsoft.VisualBasic.MachineLearning.Darwinism.NSGA2
Imports Microsoft.VisualBasic.Math
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

Namespace Optimization

    ''' <summary>
    ''' The NSGA-II driver for directed evolution of protein sequences, minimizing <c>[-logKcat, +logKm, mutation count]</c>.
    ''' </summary>
    Public Class ProteinOptimizerEngine

        ''' <summary>
        ''' The optimizer configuration options.
        ''' </summary>
        Private ReadOnly _options As ProteinOptimizerOptions
        ''' <summary>
        ''' The scorer used to evaluate candidate sequences.
        ''' </summary>
        Private ReadOnly _scorer As CataProScorer
        ''' <summary>
        ''' The mutation policy applied to chromosomes.
        ''' </summary>
        Private ReadOnly _policy As MutationPolicy
        ''' <summary>
        ''' The wild-type chromosome.
        ''' </summary>
        Private ReadOnly _wild As ProteinChromosome
        ''' <summary>
        ''' The cached multi-objective function used by NSGA-II.
        ''' </summary>
        Private ReadOnly _objective As CataProObjective
        ''' <summary>
        ''' The underlying NSGA-II engine.
        ''' </summary>
        Private ReadOnly _engine As NSGA2Engine(Of ProteinChromosome)
        ''' <summary>
        ''' The recorded per-generation history entries.
        ''' </summary>
        Private ReadOnly _history As New List(Of OptimizerHistory)
        ''' <summary>
        ''' The stopwatch measuring elapsed optimization time.
        ''' </summary>
        Private ReadOnly _watch As Stopwatch
        ''' <summary>
        ''' The random number generator seeded from the optimizer options.
        ''' </summary>
        Private ReadOnly _rnd As Random

        ''' <summary>
        ''' The remaining evaluation budget before stopping.
        ''' </summary>
        Private _budget As Integer
        ''' <summary>
        ''' Indicates whether a stop request has been issued.
        ''' </summary>
        Private _stopped As Boolean
        ''' <summary>
        ''' The signature of the previous Pareto front used to detect stagnation.
        ''' </summary>
        Private _lastSignature As String
        ''' <summary>
        ''' The number of consecutive generations without Pareto front changes.
        ''' </summary>
        Private _stagnant As Integer
        ''' <summary>
        ''' The result produced by the latest completed run.
        ''' </summary>
        Private _lastResult As ProteinOptimizationResult

        ''' <summary>
        ''' Gets the number of generations completed by the underlying NSGA-II engine.
        ''' </summary>
        Public ReadOnly Property Generation As Integer
            Get
                Return _engine.Generation
            End Get
        End Property

        ''' <summary>
        ''' Gets the mutation policy used to generate and recombine chromosomes.
        ''' </summary>
        Public ReadOnly Property Policy As MutationPolicy
            Get
                Return _policy
            End Get
        End Property

        ''' <summary>
        ''' Gets the normalized wild-type protein sequence.
        ''' </summary>
        Public ReadOnly Property WildType As String
            Get
                Return _wild.Sequence
            End Get
        End Property

        ''' <summary>
        ''' Gets a copy of the recorded per-generation optimization history.
        ''' </summary>
        Public ReadOnly Property History As OptimizerHistory()
            Get
                Return _history.ToArray()
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of unique CataPro evaluations performed.
        ''' </summary>
        Public ReadOnly Property UniqueEvaluations As Long
            Get
                Return _scorer.Evaluations
            End Get
        End Property

        ''' <summary>
        ''' Gets the total number of objective evaluation requests.
        ''' </summary>
        Public ReadOnly Property TotalEvaluations As Long
            Get
                Return _objective.Requests
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of objective evaluations served from the cache.
        ''' </summary>
        Public ReadOnly Property CacheHits As Long
            Get
                Return _objective.Hits
            End Get
        End Property

        ''' <summary>
        ''' Initializes a new NSGA-II protein optimizer engine, builds the initial population, and prepares the objective function.
        ''' </summary>
        ''' <param name="wildType">The wild-type protein sequence to optimize.</param>
        ''' <param name="options">The optimizer configuration options.</param>
        ''' <param name="scorer">The CataPro scorer used to evaluate candidate sequences.</param>
        ''' <param name="uniprotXml">Optional UniProt XML file used to exclude annotated functional sites from mutation.</param>
        ''' <param name="userMask">Optional Boolean residue mask aligned with the wild-type sequence; <c>True</c> marks a mutable position.</param>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="wildType"/> is empty or invalid.</exception>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> or <paramref name="scorer"/> is Nothing.</exception>
        Public Sub New(wildType As String, options As ProteinOptimizerOptions,
                       scorer As CataProScorer,
                       Optional uniprotXml As String = Nothing,
                       Optional userMask As Boolean() = Nothing)
            If String.IsNullOrWhiteSpace(wildType) Then Throw New ArgumentException("野生型序列不能为空", NameOf(wildType))
            If options Is Nothing Then Throw New ArgumentNullException(NameOf(options))
            If scorer Is Nothing Then Throw New ArgumentNullException(NameOf(scorer))

            Call options.Validate()

            _options = options
            _scorer = scorer
            _budget = options.MaxEvaluations
            _rnd = New Random(options.Seed)
            _watch = Stopwatch.StartNew()

            Dim sequence As String = wildType.Trim().ToUpperInvariant()
            Dim whitelist As MutationSiteWhitelist = MutationSiteWhitelist.Build(sequence.Length, uniprotXml, userMask)

            _policy = New MutationPolicy(whitelist, options.MinMutations, options.MaxMutations,
                                          options.MutationTemperature)
            _wild = New ProteinChromosome(sequence, sequence, _policy,
                                          options.MaxMutations / CDbl(sequence.Length))
            _objective = New CataProObjective(scorer)

            Dim population As Population(Of ProteinChromosome) = createInitialPopulation()

            Dim seeds As IRandomSeeds = Function() _rnd

            _engine = New NSGA2Engine(Of ProteinChromosome)(
                population,
                _objective,
                seeds,
                Function(a, b, r) a.Crossover(b, _policy, r),
                Function(c, r) c.Mutate(_policy, r),
                0
            )
        End Sub

        ''' <summary>
        ''' Advances the optimizer by a number of generations and returns the history summary of the last completed generation.
        ''' </summary>
        ''' <param name="generations">Number of generations to advance; values less than or equal to zero are treated as 1.</param>
        ''' <returns>The last recorded <see cref="OptimizerHistory"/> entry, or Nothing when no generation was completed.</returns>
        Public Function Advance(Optional generations As Integer = 1) As OptimizerHistory
            If generations <= 0 Then generations = 1

            Dim last As OptimizerHistory = Nothing

            For i As Integer = 1 To generations
                If _stopped OrElse _scorer.Evaluations >= _budget Then Exit For

                Call _engine.Evolve()
                last = record()

                If _stagnant >= _options.StagnationGenerations Then Exit For
            Next

            Return last
        End Function

        ''' <summary>
        ''' Runs the optimizer until the generation target, evaluation budget, stop request, or stagnation condition is reached.
        ''' </summary>
        ''' <param name="generations">Target generation count; a negative value uses the configured number of generations.</param>
        ''' <param name="maxEvaluations">Maximum number of evaluations; a positive value overrides the configured budget.</param>
        ''' <returns>The final <see cref="ProteinOptimizationResult"/>.</returns>
        Public Function Run(Optional generations As Integer = -1,
                             Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult
            Dim target As Integer = If(generations < 0, _options.Generations, generations)

            If maxEvaluations > 0 Then _budget = maxEvaluations

            While _engine.Generation < target
                If _stopped OrElse _scorer.Evaluations >= _budget Then Exit While
                If _stagnant >= _options.StagnationGenerations Then Exit While

                Call Advance(1)
            End While

            _lastResult = buildResult()

            Return _lastResult
        End Function

        ''' <summary>
        ''' Returns the current Pareto front, triggering any objective evaluations required to determine it.
        ''' </summary>
        ''' <returns>An array of non-dominated variant results.</returns>
        Public Function CurrentFront() As ProteinVariantResult()
            Dim front As ParetoSolution(Of ProteinChromosome)() = _engine.ParetoFront

            Return front.Select(AddressOf toVariant).ToArray()
        End Function

        ''' <summary>
        ''' Requests the optimizer to stop before the next generation begins.
        ''' </summary>
        Public Sub RequestStop()
            _stopped = True
        End Sub

        ''' <summary>
        ''' Gets the latest optimization result, building a result from the current engine state if the run has not completed yet.
        ''' </summary>
        Public ReadOnly Property LastResult As ProteinOptimizationResult
            Get
                Return If(_lastResult, buildResult())
            End Get
        End Property

        ''' <summary>
        ''' Creates the initial NSGA-II population containing the wild type and distinct single-step mutants, padding with additional mutants if the sequence is too short to generate enough unique individuals.
        ''' </summary>
        ''' <returns>The initialized population.</returns>
        Private Function createInitialPopulation() As Population(Of ProteinChromosome)
            Dim population As New Population(Of ProteinChromosome)(
                New PopulationList(Of ProteinChromosome), False) With {
                .capacitySize = _options.PopulationSize
            }

            Dim seen As New HashSet(Of String)(StringComparer.Ordinal) From {_wild.Identity}

            Call population.Add(_wild)

            Dim attempts As Integer = 0

            While population.Size < _options.PopulationSize AndAlso attempts < 10000
                attempts += 1

                Dim candidate = _wild.Mutate(_policy, _rnd)

                If seen.Add(candidate.Identity) Then
                    Call population.Add(candidate)
                End If
            End While

            ' 极端小序列可能无法产生足够多互不相同的个体；允许重复以满足引擎的 N 约束
            While population.Size < _options.PopulationSize
                Call population.Add(_wild.Mutate(_policy, _rnd))
            End While

            Return population
        End Function

        ''' <summary>
        ''' Records a history summary for the current generation and updates the stagnation counter based on whether the Pareto front sequences changed.
        ''' </summary>
        ''' <returns>The recorded <see cref="OptimizerHistory"/> entry.</returns>
        Private Function record() As OptimizerHistory
            Dim front As ParetoSolution(Of ProteinChromosome)() = _engine.ParetoFront
            Dim signature As String = String.Join("|", front _
                .Select(Function(x) x.Chromosome.Sequence) _
                .OrderBy(Function(x) x, StringComparer.Ordinal))

            If signature = _lastSignature Then
                _stagnant += 1
            Else
                _lastSignature = signature
                _stagnant = 0
            End If

            Dim bestKcat As Double = Double.NaN
            Dim bestKm As Double = Double.NaN
            Dim bestActivity As Double = Double.NaN

            If front.Length > 0 Then
                bestKcat = front.Max(Function(x) -x.Objectives(0))
                bestKm = front.Min(Function(x) x.Objectives(1))
                bestActivity = front.Max(Function(x) (-x.Objectives(0)) - x.Objectives(1))
            End If

            Dim item As New OptimizerHistory With {
                .Generation = _engine.Generation,
                .FrontSize = front.Length,
                .BestLogKcat = bestKcat,
                .BestLogKm = bestKm,
                .BestLogActivity = bestActivity,
                .UniqueEvaluations = _scorer.Evaluations,
                .TotalEvaluations = _objective.Requests,
                .CacheHits = _objective.Hits,
                .Elapsed = _watch.Elapsed.TotalSeconds
            }

            Call _history.Add(item)

            Return item
        End Function

        ''' <summary>
        ''' Builds the final optimization result from the current Pareto front, wild-type score, and recorded history.
        ''' </summary>
        ''' <returns>The populated <see cref="ProteinOptimizationResult"/>.</returns>
        Private Function buildResult() As ProteinOptimizationResult
            Dim front As ParetoSolution(Of ProteinChromosome)() = _engine.ParetoFront
            Dim variants As ProteinVariantResult() = front.Select(AddressOf toVariant).ToArray()

            Dim wildObjectives As Double() = _engine.GetObjectives(_wild)

            Dim result As New ProteinOptimizationResult With {
                .WildType = _wild.Sequence,
                .WildTypeScore = New CataProScore With {
                    .LogKcat = -wildObjectives(0),
                    .LogKm = wildObjectives(1),
                    .LogActivity = -wildObjectives(0) - wildObjectives(1)
                },
                .ParetoFront = variants.ToList(),
                .History = _history.ToList(),
                .Generations = _engine.Generation,
                .UniqueEvaluations = _scorer.Evaluations,
                .TotalEvaluations = _objective.Requests,
                .CacheHits = _objective.Hits,
                .Elapsed = _watch.Elapsed.TotalSeconds,
                .Stopped = _stopped
            }

            result.BestByActivity = variants _
                .OrderByDescending(Function(x) x.LogActivity) _
                .FirstOrDefault()

            Return result
        End Function

        ''' <summary>
        ''' Converts a Pareto solution returned by the NSGA-II engine into a <see cref="ProteinVariantResult"/>.
        ''' </summary>
        ''' <param name="solution">The Pareto solution to convert.</param>
        ''' <returns>The converted variant result.</returns>
        Private Shared Function toVariant(solution As ParetoSolution(Of ProteinChromosome)) As ProteinVariantResult
            Dim logKcat As Double = -solution.Objectives(0)
            Dim logKm As Double = solution.Objectives(1)

            Return New ProteinVariantResult With {
                .Sequence = solution.Chromosome.Sequence,
                .Mutations = solution.Chromosome.Mutations,
                .LogKcat = logKcat,
                .LogKm = logKm,
                .LogActivity = logKcat - logKm,
                .Objectives = solution.Objectives,
                .Rank = solution.Rank,
                .CrowdingDistance = solution.CrowdingDistance
            }
        End Function

    End Class

End Namespace
