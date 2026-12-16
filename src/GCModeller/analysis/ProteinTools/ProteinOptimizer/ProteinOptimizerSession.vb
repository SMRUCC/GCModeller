Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

''' <summary>
''' An R# session for a single protein sequence optimization run.
''' </summary>
Public Class ProteinOptimizerSession

    ''' <summary>
    ''' Display name used to label the session and its result rows.
    ''' </summary>
    Public Property Name As String
    ''' <summary>
    ''' The configuration options used by the optimizer.
    ''' </summary>
    Public Property Options As ProteinOptimizerOptions
    ''' <summary>
    ''' The underlying optimizer engine implementing the selected algorithm.
    ''' </summary>
    Public Property Engine As IProteinOptimizer
    ''' <summary>
    ''' The result of the latest completed optimization run, if any.
    ''' </summary>
    Public Property LastResult As ProteinOptimizationResult
    ''' <summary>
    ''' The normalized scoring backend name, such as <c>catapro</c> or <c>light</c>.
    ''' </summary>
    Public Property Backend As String = "catapro"
    ''' <summary>
    ''' Indicates whether the optimization run has finished.
    ''' </summary>
    Public Property Completed As Boolean

    ''' <summary>
    ''' Gets the per-generation optimization history reported by the engine.
    ''' </summary>
    Public ReadOnly Property Progress As OptimizerHistory()
        Get
            Return Engine.History
        End Get
    End Property

    ''' <summary>
    ''' Gets the current Pareto front from the last result when available, or from the engine otherwise.
    ''' </summary>
    Public ReadOnly Property Front As ProteinVariantResult()
        Get
            If LastResult IsNot Nothing Then Return LastResult.ParetoFront.ToArray()

            Return Engine.CurrentFront()
        End Get
    End Property

End Class
