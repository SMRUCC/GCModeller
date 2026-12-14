
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting

Namespace Algorithms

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

End Namespace