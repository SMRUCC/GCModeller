
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

Namespace Algorithms

    ''' <summary>
    ''' A unified interface for protein sequence optimization engines, abstracting iterative and stepwise optimization algorithms.
    ''' </summary>
    Public Interface IProteinOptimizer
        ''' <summary>
        ''' Gets the name of the optimization algorithm.
        ''' </summary>
        ReadOnly Property Algorithm As String
        ''' <summary>
        ''' Gets the number of generations (iterations) completed so far.
        ''' </summary>
        ReadOnly Property Generation As Integer
        ''' <summary>
        ''' Gets the optimization history recorded so far.
        ''' </summary>
        ReadOnly Property History As OptimizerHistory()
        ''' <summary>
        ''' Gets the number of unique fitness evaluations performed.
        ''' </summary>
        ReadOnly Property UniqueEvaluations As Long
        ''' <summary>
        ''' Gets the total number of fitness evaluations, including cache hits.
        ''' </summary>
        ReadOnly Property TotalEvaluations As Long
        ''' <summary>
        ''' Gets the number of fitness evaluations served from the cache.
        ''' </summary>
        ReadOnly Property CacheHits As Long
        ''' <summary>
        ''' Gets the result of the latest completed optimization run.
        ''' </summary>
        ReadOnly Property LastResult As ProteinOptimizationResult
        ''' <summary>
        ''' Advances the optimization by the specified number of generations.
        ''' </summary>
        ''' <param name="generations">Number of generations to advance; defaults to 1.</param>
        ''' <returns>The history entry of the latest generation reached, or Nothing when no history is available.</returns>
        Function Advance(Optional generations As Integer = 1) As OptimizerHistory
        ''' <summary>
        ''' Runs the optimization until the generation or evaluation budget is exhausted.
        ''' </summary>
        ''' <param name="generations">Maximum number of generations to run; a non-positive value uses the configured default.</param>
        ''' <param name="maxEvaluations">Maximum number of evaluations for this run; a non-positive value keeps the configured budget.</param>
        ''' <returns>The final <see cref="ProteinOptimizationResult"/>.</returns>
        Function Run(Optional generations As Integer = -1, Optional maxEvaluations As Integer = -1) As ProteinOptimizationResult
        ''' <summary>
        ''' Returns the current Pareto front of the optimization.
        ''' </summary>
        ''' <returns>An array of non-dominated variant results.</returns>
        Function CurrentFront() As ProteinVariantResult()
        ''' <summary>
        ''' Requests the optimizer to stop after finishing the current step.
        ''' </summary>
        Sub RequestStop()
    End Interface

End Namespace
