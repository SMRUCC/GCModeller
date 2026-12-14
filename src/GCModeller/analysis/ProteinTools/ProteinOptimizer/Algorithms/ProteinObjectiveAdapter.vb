
Imports Microsoft.VisualBasic.Optimization.Core
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Algorithms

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
End Namespace