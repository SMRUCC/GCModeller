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
    ''' 蛋白序列定向进化的 NSGA-II 驱动：<c>[-logKcat, +logKm, 突变数]</c>。
    ''' </summary>
    Public Class ProteinOptimizerEngine

        Private ReadOnly _options As ProteinOptimizerOptions
        Private ReadOnly _scorer As CataProScorer
        Private ReadOnly _policy As MutationPolicy
        Private ReadOnly _wild As ProteinChromosome
        Private ReadOnly _objective As CataProObjective
        Private ReadOnly _engine As NSGA2Engine(Of ProteinChromosome)
        Private ReadOnly _history As New List(Of OptimizerHistory)
        Private ReadOnly _watch As Stopwatch
        Private ReadOnly _rnd As Random

        Private _budget As Integer
        Private _stopped As Boolean
        Private _lastSignature As String
        Private _stagnant As Integer
        Private _lastResult As ProteinOptimizationResult

        Public ReadOnly Property Generation As Integer
            Get
                Return _engine.Generation
            End Get
        End Property

        Public ReadOnly Property Policy As MutationPolicy
            Get
                Return _policy
            End Get
        End Property

        Public ReadOnly Property WildType As String
            Get
                Return _wild.Sequence
            End Get
        End Property

        Public ReadOnly Property History As OptimizerHistory()
            Get
                Return _history.ToArray()
            End Get
        End Property

        Public ReadOnly Property UniqueEvaluations As Long
            Get
                Return _scorer.Evaluations
            End Get
        End Property

        Public ReadOnly Property TotalEvaluations As Long
            Get
                Return _objective.Requests
            End Get
        End Property

        Public ReadOnly Property CacheHits As Long
            Get
                Return _objective.Hits
            End Get
        End Property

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

        ''' <summary>推进若干代；返回最后一代的摘要。</summary>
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

        ''' <summary>运行到代数、评估预算或停滞条件触发。</summary>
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

        ''' <summary>返回当前 Pareto 前沿（会触发必要的目标求值）。</summary>
        Public Function CurrentFront() As ProteinVariantResult()
            Dim front As ParetoSolution(Of ProteinChromosome)() = _engine.ParetoFront

            Return front.Select(AddressOf toVariant).ToArray()
        End Function

        Public Sub RequestStop()
            _stopped = True
        End Sub

        Public ReadOnly Property LastResult As ProteinOptimizationResult
            Get
                Return If(_lastResult, buildResult())
            End Get
        End Property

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
