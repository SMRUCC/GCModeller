Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

''' <summary>一次蛋白序列优化运行的 R# 会话。</summary>
Public Class ProteinOptimizerSession

    Public Property Name As String
    Public Property Options As ProteinOptimizerOptions
    Public Property Engine As IProteinOptimizer
    Public Property LastResult As ProteinOptimizationResult
    Public Property Completed As Boolean

    Public ReadOnly Property Progress As OptimizerHistory()
        Get
            Return Engine.History
        End Get
    End Property

    Public ReadOnly Property Front As ProteinVariantResult()
        Get
            If LastResult IsNot Nothing Then Return LastResult.ParetoFront.ToArray()

            Return Engine.CurrentFront()
        End Get
    End Property

End Class