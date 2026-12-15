
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

Namespace Algorithms

    ''' <summary>
    ''' Adapts the existing NSGA-II optimization engine to the unified <see cref="IProteinOptimizer"/> interface.
    ''' </summary>
    Public Class NSGA2OptimizerAdapter : Implements IProteinOptimizer

        ''' <summary>
        ''' The wrapped NSGA-II optimizer engine.
        ''' </summary>
        Private ReadOnly _engine As ProteinOptimizerEngine

        ''' <summary>
        ''' Initializes a new adapter wrapping an existing NSGA-II optimizer engine.
        ''' </summary>
        ''' <param name="engine">The NSGA-II optimizer engine to wrap.</param>
        Public Sub New(engine As ProteinOptimizerEngine)
            _engine = engine
        End Sub

        ''' <summary>
        ''' Gets the algorithm name, always <c>NSGA2</c>.
        ''' </summary>
        Public ReadOnly Property Algorithm As String Implements IProteinOptimizer.Algorithm
            Get
                Return "NSGA2"
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of generations completed by the underlying engine.
        ''' </summary>
        Public ReadOnly Property Generation As Integer Implements IProteinOptimizer.Generation
            Get
                Return _engine.Generation
            End Get
        End Property

        ''' <summary>
        ''' Gets the per-generation optimization history of the underlying engine.
        ''' </summary>
        Public ReadOnly Property History As OptimizerHistory() Implements IProteinOptimizer.History
            Get
                Return _engine.History
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of unique fitness evaluations performed by the engine.
        ''' </summary>
        Public ReadOnly Property UniqueEvaluations As Long Implements IProteinOptimizer.UniqueEvaluations
            Get
                Return _engine.UniqueEvaluations
            End Get
        End Property

        ''' <summary>
        ''' Gets the total number of fitness evaluations, including cache hits.
        ''' </summary>
        Public ReadOnly Property TotalEvaluations As Long Implements IProteinOptimizer.TotalEvaluations
            Get
                Return _engine.TotalEvaluations
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of fitness evaluations served from the cache.
        ''' </summary>
        Public ReadOnly Property CacheHits As Long Implements IProteinOptimizer.CacheHits
            Get
                Return _engine.CacheHits
            End Get
        End Property

        ''' <summary>
        ''' Gets the result of the latest completed optimization run.
        ''' </summary>
        Public ReadOnly Property LastResult As ProteinOptimizationResult Implements IProteinOptimizer.LastResult
            Get
                Return _engine.LastResult
            End Get
        End Property

        ''' <summary>
        ''' Advances the NSGA-II engine by the specified number of generations.
        ''' </summary>
        ''' <param name="generations">Number of generations to advance; defaults to 1.</param>
        ''' <returns>The history entry of the latest generation reached.</returns>
        Public Function Advance(Optional generations As Integer = 1) As OptimizerHistory Implements IProteinOptimizer.Advance
            Return _engine.Advance(generations)
        End Function

        ''' <summary>
        ''' Runs the NSGA-II engine until the generation or evaluation budget is exhausted.
        ''' </summary>
        ''' <param name="generations">Maximum number of generations to run; a non-positive value uses the configured default.</param>
        ''' <param name="maxEvaluations">Maximum number of evaluations for this run; a non-positive value keeps the configured budget.</param>
        ''' <returns>The final <see cref="ProteinOptimizationResult"/>.</returns>
        Public Function Run(Optional generations As Integer = -1,
                             Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult Implements IProteinOptimizer.Run
            Return _engine.Run(generations, maxEvaluations)
        End Function

        ''' <summary>
        ''' Returns the current Pareto front of the NSGA-II engine.
        ''' </summary>
        ''' <returns>An array of non-dominated variant results.</returns>
        Public Function CurrentFront() As ProteinVariantResult() Implements IProteinOptimizer.CurrentFront
            Return _engine.CurrentFront()
        End Function

        ''' <summary>
        ''' Requests the underlying NSGA-II engine to stop after the current generation.
        ''' </summary>
        Public Sub RequestStop() Implements IProteinOptimizer.RequestStop
            _engine.RequestStop()
        End Sub

    End Class

End Namespace
