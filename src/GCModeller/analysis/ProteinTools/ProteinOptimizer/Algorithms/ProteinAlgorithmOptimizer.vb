
Imports Microsoft.VisualBasic.Optimization.Bayesian
Imports Microsoft.VisualBasic.Optimization.Core
Imports Microsoft.VisualBasic.Optimization.Estimation
Imports Microsoft.VisualBasic.Optimization.Metaheuristics
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Search

Namespace Algorithms

    ''' <summary>
    ''' Drives protein sequence optimization with any algorithm provided by the general optimization library.
    ''' </summary>
    Public Class ProteinAlgorithmOptimizer : Implements IProteinOptimizer

        ''' <summary>
        ''' The selected optimization algorithm.
        ''' </summary>
        Private ReadOnly _algorithm As ProteinOptimizerAlgorithm
        ''' <summary>
        ''' The optimizer configuration options.
        ''' </summary>
        Private ReadOnly _options As ProteinOptimizerOptions
        ''' <summary>
        ''' The scorer used to evaluate candidate sequences.
        ''' </summary>
        Private ReadOnly _scorer As CataProScorer
        ''' <summary>
        ''' The wild-type chromosome at the center of the search.
        ''' </summary>
        Private ReadOnly _wild As ProteinChromosome
        ''' <summary>
        ''' The protein sequence search space.
        ''' </summary>
        Private ReadOnly _space As ProteinSearchSpace
        ''' <summary>
        ''' The adapted multi-objective function.
        ''' </summary>
        Private ReadOnly _objective As ProteinObjectiveAdapter
        ''' <summary>
        ''' The optimization algorithm context shared by all generic algorithms.
        ''' </summary>
        Private ReadOnly _ctx As AlgorithmContext(Of ProteinChromosome)
        ''' <summary>
        ''' The featurizer used by Bayesian optimization algorithms.
        ''' </summary>
        Private ReadOnly _featurizer As ProteinFeaturizer
        ''' <summary>
        ''' The candidate pool generator used by Bayesian optimization algorithms.
        ''' </summary>
        Private ReadOnly _generator As ProteinCandidateGenerator

        ''' <summary>
        ''' The stepwise runner that drives advanced algorithms one generation at a time.
        ''' </summary>
        Private ReadOnly _runner As IIterativeOptimizer(Of ProteinChromosome)
        ''' <summary>
        ''' The cached result of the latest completed run.
        ''' </summary>
        Private _result As ProteinOptimizationResult

        ''' <summary>
        ''' Initializes a new optimizer that selects the concrete algorithm implementation based on <paramref name="algorithm"/>.
        ''' </summary>
        ''' <param name="wildType">The wild-type protein sequence to optimize.</param>
        ''' <param name="options">The optimizer configuration options.</param>
        ''' <param name="scorer">The CataPro scorer used to evaluate candidate sequences.</param>
        ''' <param name="algorithm">The optimization algorithm to use.</param>
        ''' <param name="uniprotXml">Optional UniProt XML file used to exclude annotated functional sites from mutation.</param>
        ''' <param name="userMask">Optional Boolean residue mask aligned with the wild-type sequence; <c>True</c> marks a mutable position.</param>
        Public Sub New(wildType As String, options As ProteinOptimizerOptions, scorer As CataProScorer,
                       algorithm As ProteinOptimizerAlgorithm,
                       Optional uniprotXml As String = Nothing,
                       Optional userMask As Boolean() = Nothing)
            Call options.Validate()

            _algorithm = algorithm
            _options = options
            _scorer = scorer

            Dim sequence As String = wildType.Trim().ToUpperInvariant()
            Dim whitelist As MutationSiteWhitelist = MutationSiteWhitelist.Build(sequence.Length, uniprotXml, userMask)
            Dim policy As New MutationPolicy(whitelist, options.MinMutations, options.MaxMutations,
                                              options.MutationTemperature)

            _wild = New ProteinChromosome(sequence, sequence, policy, options.MaxMutations / CDbl(sequence.Length))
            _space = New ProteinSearchSpace(_wild, policy)
            _featurizer = New ProteinFeaturizer(_wild, useGrid:=True)
            _generator = New ProteinCandidateGenerator(_space)
            _objective = New ProteinObjectiveAdapter(New CataProObjective(scorer))
            _ctx = New AlgorithmContext(Of ProteinChromosome)(
                _space, _objective,
                Function(x) x.Identity,
                New EvaluationBudget(options.MaxEvaluations),
                options.Seed)

            _runner = New StepwiseOptimizer(Of ProteinChromosome)(_ctx, algorithm.ToString(),
                                                                  Sub() execute())
        End Sub

        ''' <summary>
        ''' Gets the name of the configured optimization algorithm.
        ''' </summary>
        Public ReadOnly Property Algorithm As String Implements IProteinOptimizer.Algorithm
            Get
                Return _algorithm.ToString()
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of generations completed in the latest result, or zero before any result exists.
        ''' </summary>
        Public ReadOnly Property Generation As Integer Implements IProteinOptimizer.Generation
            Get
                If _result Is Nothing Then Return 0

                Return _result.Generations
            End Get
        End Property

        ''' <summary>
        ''' Gets the optimization history entries of the latest result.
        ''' </summary>
        Public ReadOnly Property History As OptimizerHistory() Implements IProteinOptimizer.History
            Get
                If _result Is Nothing Then Return New OptimizerHistory() {}

                Return _result.History.ToArray()
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of unique evaluations consumed from the optimizer budget.
        ''' </summary>
        Public ReadOnly Property UniqueEvaluations As Long Implements IProteinOptimizer.UniqueEvaluations
            Get
                Return _ctx.Budget.Evaluations
            End Get
        End Property

        ''' <summary>
        ''' Gets the total number of evaluations, including objective cache hits.
        ''' </summary>
        Public ReadOnly Property TotalEvaluations As Long Implements IProteinOptimizer.TotalEvaluations
            Get
                Return _ctx.Budget.Evaluations + _ctx.Objective.Hits
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of objective evaluations served from the cache.
        ''' </summary>
        Public ReadOnly Property CacheHits As Long Implements IProteinOptimizer.CacheHits
            Get
                Return _ctx.Objective.Hits
            End Get
        End Property

        ''' <summary>
        ''' Gets the latest optimization result, running the optimizer if no result has been produced yet.
        ''' </summary>
        Public ReadOnly Property LastResult As ProteinOptimizationResult Implements IProteinOptimizer.LastResult
            Get
                If _result Is Nothing Then Return Run()

                Return _result
            End Get
        End Property

        ''' <summary>
        ''' Advances the stepwise optimizer by the specified number of generations.
        ''' </summary>
        ''' <param name="generations">Number of generations to advance; defaults to 1.</param>
        ''' <returns>The latest history entry, or Nothing when no history is available.</returns>
        Public Function Advance(Optional generations As Integer = 1) As OptimizerHistory Implements IProteinOptimizer.Advance
            If _runner IsNot Nothing Then
                For i As Integer = 1 To Math.Max(1, generations)
                    If _runner.AdvanceOne() Then
                        _result = map(_runner.Result())
                    Else
                        Exit For
                    End If
                Next

                Return If(_result Is Nothing OrElse _result.History.Count = 0, Nothing, _result.History.Last())
            End If

            If _result Is Nothing Then _result = Run()

            Return If(_result.History.Count = 0, Nothing, _result.History.Last())
        End Function

        ''' <summary>
        ''' Runs the optimization until the stepwise runner completes or the configured budget is exhausted.
        ''' </summary>
        ''' <param name="generations">Maximum number of generations; a non-positive value uses the configured default.</param>
        ''' <param name="maxEvaluations">Maximum number of evaluations; a positive value overrides the configured budget.</param>
        ''' <returns>The final <see cref="ProteinOptimizationResult"/>.</returns>
        Public Function Run(Optional generations As Integer = -1,
                             Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult Implements IProteinOptimizer.Run
            If _result IsNot Nothing Then Return _result

            If maxEvaluations > 0 Then _ctx.Budget.MaxEvaluations = maxEvaluations

            If _runner IsNot Nothing Then
                While _runner.AdvanceOne()
                    _result = map(_runner.Result())
                End While

                If _result Is Nothing Then _result = map(_runner.Result())

                Return _result
            End If

            Return execute(generations, maxEvaluations)
        End Function

        ''' <summary>
        ''' Executes the selected optimization algorithm directly and maps its result into a <see cref="ProteinOptimizationResult"/>.
        ''' </summary>
        ''' <param name="generations">Maximum number of generations; a non-positive value uses the configured default.</param>
        ''' <param name="maxEvaluations">Maximum number of evaluations; a positive value overrides the configured budget.</param>
        ''' <returns>The mapped optimization result.</returns>
        ''' <exception cref="NotSupportedException">Thrown when <see cref="_algorithm"/> is not supported by the direct dispatch.</exception>
        Private Function execute(Optional generations As Integer = -1,
                                 Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult
            If _result IsNot Nothing Then Return _result

            If maxEvaluations > 0 Then _ctx.Budget.MaxEvaluations = maxEvaluations

            Dim iterations As Integer = If(generations > 0, generations, _options.Generations)
            Dim raw As OptimizationResult(Of ProteinChromosome)

            Select Case _algorithm
                Case ProteinOptimizerAlgorithm.MOEAD
                    raw = MOEAD.Run(_ctx, New MOEADOptions With {
                        .Divisions = 4,
                        .NeighborhoodSize = 3,
                        .MaxIterations = iterations
                    })
                Case ProteinOptimizerAlgorithm.SPEA2
                    raw = SPEA2.Run(_ctx, New SPEA2Options With {
                        .PopulationSize = _options.PopulationSize,
                        .ArchiveSize = _options.PopulationSize,
                        .MaxIterations = iterations
                    })
                Case ProteinOptimizerAlgorithm.SMSEMOA
                    raw = SMSEMOA.Run(_ctx, New SMSEMOAOptions With {
                        .PopulationSize = _options.PopulationSize,
                        .MaxIterations = iterations,
                        .HypervolumeSamples = 512
                    })
                Case ProteinOptimizerAlgorithm.EDA
                    raw = EDA.Run(_ctx, New ProteinMutationDistribution(_space), New EDAOptions With {
                        .PopulationSize = _options.PopulationSize,
                        .EliteCount = Math.Max(2, _options.PopulationSize \ 4),
                        .MaxIterations = iterations
                    })
                Case ProteinOptimizerAlgorithm.SA
                    raw = SimulatedAnnealing.Run(_ctx, New SAOptions With {
                        .Iterations = Math.Max(50, iterations * 50),
                        .InitialTemperature = 0.5,
                        .CoolingRate = 0.97
                    })
                Case ProteinOptimizerAlgorithm.TABU
                    raw = TabuSearch.Run(_ctx, New TabuOptions With {
                        .Iterations = Math.Max(20, iterations * 10),
                        .Tenure = 8,
                        .CandidateCount = 12
                    })
                Case ProteinOptimizerAlgorithm.BEAM
                    raw = BeamSearch.Run(_ctx, New BeamOptions(Of ProteinChromosome) With {
                        .BeamWidth = Math.Max(4, _options.PopulationSize \ 2),
                        .MaxDepth = _options.MaxMutations,
                        .ExpansionLimit = 32
                    })
                Case ProteinOptimizerAlgorithm.SSM
                    raw = GreedySearch.Run(_ctx, New GreedyOptions(Of ProteinChromosome) With {
                        .MaxSteps = _options.MaxMutations,
                        .TopK = 8
                    })
                Case ProteinOptimizerAlgorithm.PAREGO, ProteinOptimizerAlgorithm.QEHVI, ProteinOptimizerAlgorithm.ACTIVE
                    Dim pool As List(Of ProteinChromosome) = _generator.BuildPool(
                        Math.Max(60, _options.PopulationSize * 20), _ctx.Random)
                    Dim bayesian As New BayesianOptions With {
                        .InitialDesign = Math.Min(_options.PopulationSize, 8),
                        .BatchSize = 2,
                        .MaxIterations = iterations,
                        .HypervolumeSamples = 256
                    }

                    Select Case _algorithm
                        Case ProteinOptimizerAlgorithm.PAREGO
                            raw = ParEGO.Run(_ctx, pool, AddressOf _featurizer.Featurize, bayesian)
                        Case ProteinOptimizerAlgorithm.QEHVI
                            raw = QEHVI.Run(_ctx, pool, AddressOf _featurizer.Featurize, bayesian)
                        Case Else
                            raw = ActiveLearning.Run(_ctx, pool, AddressOf _featurizer.Featurize, bayesian)
                    End Select
                Case Else
                    Throw New NotSupportedException($"Unsupported algorithm: {_algorithm}")
            End Select

            _result = map(raw)

            Return _result
        End Function

        ''' <summary>
        ''' Returns the Pareto front from the latest result, or an empty array when no result exists.
        ''' </summary>
        ''' <returns>An array of non-dominated variant results.</returns>
        Public Function CurrentFront() As ProteinVariantResult() Implements IProteinOptimizer.CurrentFront
            If _result Is Nothing Then Return New ProteinVariantResult() {}

            Return _result.ParetoFront.ToArray()
        End Function

        ''' <summary>
        ''' Requests the optimizer budget to stop after the current step.
        ''' </summary>
        Public Sub RequestStop() Implements IProteinOptimizer.RequestStop
            _ctx.Budget.RequestStop()
        End Sub

        ''' <summary>
        ''' Converts a raw optimizer result into a <see cref="ProteinOptimizationResult"/> containing the scored Pareto front and history.
        ''' </summary>
        ''' <param name="raw">The raw generic optimization result.</param>
        ''' <returns>The mapped protein optimization result.</returns>
        Private Function map(raw As OptimizationResult(Of ProteinChromosome)) As ProteinOptimizationResult
            Dim front As New List(Of ProteinVariantResult)

            For Each item As EvaluatedSolution(Of ProteinChromosome) In raw.ParetoFront
                Dim logKcat As Double = -item.Objectives(0)
                Dim logKm As Double = item.Objectives(1)

                Call front.Add(New ProteinVariantResult With {
                    .Sequence = item.Solution.Sequence,
                    .Mutations = item.Solution.Mutations,
                    .LogKcat = logKcat,
                    .LogKm = logKm,
                    .LogActivity = logKcat - logKm,
                    .Objectives = item.Objectives,
                    .Rank = If(item.Rank < 0, -1, item.Rank),
                    .CrowdingDistance = item.Crowding
                })
            Next

            Dim wildObjectives As Double() = _objective.Evaluate(_wild)
            Dim result As New ProteinOptimizationResult With {
                .WildType = _wild.Sequence,
                .WildTypeScore = New CataProScore With {
                    .LogKcat = -wildObjectives(0),
                    .LogKm = wildObjectives(1),
                    .LogActivity = -wildObjectives(0) - wildObjectives(1)
                },
                .ParetoFront = front,
                .History = raw.History.Select(AddressOf toHistory).ToList(),
                .Generations = If(raw.History.Count = 0, 0, raw.History.Last().Iteration),
                .UniqueEvaluations = raw.Evaluations,
                .TotalEvaluations = raw.Evaluations + raw.CacheHits,
                .CacheHits = raw.CacheHits,
                .Elapsed = raw.Elapsed,
                .Stopped = raw.Stopped
            }

            result.BestByActivity = front.OrderByDescending(Function(x) x.LogActivity).FirstOrDefault()

            Return result
        End Function

        ''' <summary>
        ''' Converts one raw iteration history entry into an <see cref="OptimizerHistory"/> record.
        ''' </summary>
        ''' <param name="item">The raw iteration history to convert.</param>
        ''' <returns>The converted optimizer history entry.</returns>
        Private Shared Function toHistory(item As IterationHistory) As OptimizerHistory
            Dim bestKcat As Double = If(item.Best.Length > 0, -item.Best(0), Double.NaN)
            Dim bestKm As Double = If(item.Best.Length > 1, item.Best(1), Double.NaN)

            Return New OptimizerHistory With {
                .Generation = item.Iteration,
                .FrontSize = item.FrontSize,
                .BestLogKcat = bestKcat,
                .BestLogKm = bestKm,
                .BestLogActivity = bestKcat - bestKm,
                .UniqueEvaluations = item.Evaluations,
                .TotalEvaluations = item.Evaluations + item.CacheHits,
                .CacheHits = item.CacheHits,
                .Elapsed = item.Elapsed
            }
        End Function

    End Class


End Namespace
