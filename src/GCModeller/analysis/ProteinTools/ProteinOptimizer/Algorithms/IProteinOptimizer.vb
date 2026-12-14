
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

Namespace Algorithms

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
End Namespace