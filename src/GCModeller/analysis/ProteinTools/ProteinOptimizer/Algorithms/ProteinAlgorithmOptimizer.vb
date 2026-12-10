' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Algorithms\ProteinAlgorithmOptimizer.vb
' /********************************************************************************/

Imports Microsoft.VisualBasic.Optimization.Core
Imports Microsoft.VisualBasic.Optimization.Metaheuristics
Imports Microsoft.VisualBasic.Optimization.Estimation
Imports Microsoft.VisualBasic.Optimization.Bayesian
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Search

Namespace Algorithms

    Public Enum ProteinOptimizerAlgorithm
        NSGA2
        MOEAD
        SPEA2
        SMSEMOA
        EDA
        PAREGO
        QEHVI
        ACTIVE
        SA
        TABU
        BEAM
        SSM
    End Enum

    Public Interface IProteinOptimizer
        ReadOnly Property Algorithm As String
        ReadOnly Property Generation As Integer
        ReadOnly Property History As OptimizerHistory()
        ReadOnly Property UniqueEvaluations As Long
        ReadOnly Property TotalEvaluations As Long
        ReadOnly Property CacheHits As Long
        ReadOnly Property LastResult As ProteinOptimizationResult
        Function Advance(Optional generations As Integer = 1) As OptimizerHistory
        Function Run(Optional generations As Integer = -1, Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult
        Function CurrentFront() As ProteinVariantResult()
        Sub RequestStop()
    End Interface

    ''' <summary>把现有 NSGA-II 引擎包装成统一接口。</summary>
    Public Class NSGA2OptimizerAdapter : Implements IProteinOptimizer

        Private ReadOnly _engine As ProteinOptimizerEngine

        Public Sub New(engine As ProteinOptimizerEngine)
            _engine = engine
        End Sub

        Public ReadOnly Property Algorithm As String Implements IProteinOptimizer.Algorithm
            Get
                Return "NSGA2"
            End Get
        End Property

        Public ReadOnly Property Generation As Integer Implements IProteinOptimizer.Generation
            Get
                Return _engine.Generation
            End Get
        End Property

        Public ReadOnly Property History As OptimizerHistory() Implements IProteinOptimizer.History
            Get
                Return _engine.History
            End Get
        End Property

        Public ReadOnly Property UniqueEvaluations As Long Implements IProteinOptimizer.UniqueEvaluations
            Get
                Return _engine.UniqueEvaluations
            End Get
        End Property

        Public ReadOnly Property TotalEvaluations As Long Implements IProteinOptimizer.TotalEvaluations
            Get
                Return _engine.TotalEvaluations
            End Get
        End Property

        Public ReadOnly Property CacheHits As Long Implements IProteinOptimizer.CacheHits
            Get
                Return _engine.CacheHits
            End Get
        End Property

        Public ReadOnly Property LastResult As ProteinOptimizationResult Implements IProteinOptimizer.LastResult
            Get
                Return _engine.LastResult
            End Get
        End Property

        Public Function Advance(Optional generations As Integer = 1) As OptimizerHistory Implements IProteinOptimizer.Advance
            Return _engine.Advance(generations)
        End Function

        Public Function Run(Optional generations As Integer = -1,
                             Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult Implements IProteinOptimizer.Run
            Return _engine.Run(generations, maxEvaluations)
        End Function

        Public Function CurrentFront() As ProteinVariantResult() Implements IProteinOptimizer.CurrentFront
            Return _engine.CurrentFront()
        End Function

        Public Sub RequestStop() Implements IProteinOptimizer.RequestStop
            _engine.RequestStop()
        End Sub

    End Class

    ''' <summary>把 CataProObjective 适配为通用优化库的目标接口。</summary>
    Public Class ProteinObjectiveAdapter : Implements IObjectiveFunction(Of ProteinChromosome)

        Private ReadOnly _inner As CataProObjective

        Public Sub New(inner As CataProObjective)
            _inner = inner
        End Sub

        Public ReadOnly Property Objectives As Integer Implements IObjectiveFunction(Of ProteinChromosome).Objectives
            Get
                Return _inner.Objectives
            End Get
        End Property

        Public Function Evaluate(solution As ProteinChromosome) As Double() Implements IObjectiveFunction(Of ProteinChromosome).Evaluate
            Return _inner.Evaluate(solution, False)
        End Function

    End Class

    ''' <summary>用通用优化库的任一算法驱动蛋白序列优化。</summary>
    Public Class ProteinAlgorithmOptimizer : Implements IProteinOptimizer

        Private ReadOnly _algorithm As ProteinOptimizerAlgorithm
        Private ReadOnly _options As ProteinOptimizerOptions
        Private ReadOnly _scorer As CataProScorer
        Private ReadOnly _wild As ProteinChromosome
        Private ReadOnly _space As ProteinSearchSpace
        Private ReadOnly _objective As ProteinObjectiveAdapter
        Private ReadOnly _ctx As AlgorithmContext(Of ProteinChromosome)
        Private ReadOnly _featurizer As ProteinFeaturizer
        Private ReadOnly _generator As ProteinCandidateGenerator

        Private ReadOnly _runner As IIterativeOptimizer(Of ProteinChromosome)
        Private _result As ProteinOptimizationResult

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

        Public ReadOnly Property Algorithm As String Implements IProteinOptimizer.Algorithm
            Get
                Return _algorithm.ToString()
            End Get
        End Property

        Public ReadOnly Property Generation As Integer Implements IProteinOptimizer.Generation
            Get
                If _result Is Nothing Then Return 0

                Return _result.Generations
            End Get
        End Property

        Public ReadOnly Property History As OptimizerHistory() Implements IProteinOptimizer.History
            Get
                If _result Is Nothing Then Return New OptimizerHistory() {}

                Return _result.History.ToArray()
            End Get
        End Property

        Public ReadOnly Property UniqueEvaluations As Long Implements IProteinOptimizer.UniqueEvaluations
            Get
                Return _ctx.Budget.Evaluations
            End Get
        End Property

        Public ReadOnly Property TotalEvaluations As Long Implements IProteinOptimizer.TotalEvaluations
            Get
                Return _ctx.Budget.Evaluations + _ctx.Objective.Hits
            End Get
        End Property

        Public ReadOnly Property CacheHits As Long Implements IProteinOptimizer.CacheHits
            Get
                Return _ctx.Objective.Hits
            End Get
        End Property

        Public ReadOnly Property LastResult As ProteinOptimizationResult Implements IProteinOptimizer.LastResult
            Get
                If _result Is Nothing Then Return Run()

                Return _result
            End Get
        End Property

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

        Public Function CurrentFront() As ProteinVariantResult() Implements IProteinOptimizer.CurrentFront
            If _result Is Nothing Then Return New ProteinVariantResult() {}

            Return _result.ParetoFront.ToArray()
        End Function

        Public Sub RequestStop() Implements IProteinOptimizer.RequestStop
            _ctx.Budget.RequestStop()
        End Sub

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

    Public Module ProteinOptimizerFactory

        Public Function Parse(text As String) As ProteinOptimizerAlgorithm
            If String.IsNullOrWhiteSpace(text) Then Return ProteinOptimizerAlgorithm.NSGA2

            Select Case text.Trim().ToLowerInvariant()
                Case "nsga2", "nsga-ii", "ga" : Return ProteinOptimizerAlgorithm.NSGA2
                Case "moead", "moea/d" : Return ProteinOptimizerAlgorithm.MOEAD
                Case "spea2" : Return ProteinOptimizerAlgorithm.SPEA2
                Case "smsemoa", "sms-emoa" : Return ProteinOptimizerAlgorithm.SMSEMOA
                Case "eda" : Return ProteinOptimizerAlgorithm.EDA
                Case "parego" : Return ProteinOptimizerAlgorithm.PAREGO
                Case "qehvi" : Return ProteinOptimizerAlgorithm.QEHVI
                Case "active", "active_learning", "surrogate" : Return ProteinOptimizerAlgorithm.ACTIVE
                Case "sa", "annealing" : Return ProteinOptimizerAlgorithm.SA
                Case "tabu" : Return ProteinOptimizerAlgorithm.TABU
                Case "beam" : Return ProteinOptimizerAlgorithm.BEAM
                Case "ssm", "greedy" : Return ProteinOptimizerAlgorithm.SSM
                Case Else
                    Throw New ArgumentException($"Unknown protein optimizer algorithm: {text}", NameOf(text))
            End Select
        End Function

        Public Function Create(wildType As String, options As ProteinOptimizerOptions, scorer As CataProScorer,
                               algorithm As ProteinOptimizerAlgorithm,
                               Optional uniprotXml As String = Nothing,
                               Optional userMask As Boolean() = Nothing) As IProteinOptimizer
            If algorithm = ProteinOptimizerAlgorithm.NSGA2 Then
                Return New NSGA2OptimizerAdapter(New ProteinOptimizerEngine(wildType, options, scorer, uniprotXml, userMask))
            End If

            Return New ProteinAlgorithmOptimizer(wildType, options, scorer, algorithm, uniprotXml, userMask)
        End Function

    End Module

End Namespace
