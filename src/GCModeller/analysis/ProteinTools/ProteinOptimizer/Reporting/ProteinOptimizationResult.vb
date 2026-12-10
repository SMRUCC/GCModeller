' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Reporting\ProteinOptimizationResult.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Reporting

    ''' <summary>一代进化的摘要。</summary>
    Public Class OptimizerHistory

        Public Property Generation As Integer
        Public Property FrontSize As Integer

        ''' <summary>前沿中最大的 <c>log10(kcat)</c>。</summary>
        Public Property BestLogKcat As Double

        ''' <summary>前沿中最小的 <c>log10(Km)</c>。</summary>
        Public Property BestLogKm As Double

        ''' <summary>前沿中最大的 <c>log10(kcat/Km)</c>。</summary>
        Public Property BestLogActivity As Double

        Public Property UniqueEvaluations As Long
        Public Property TotalEvaluations As Long
        Public Property CacheHits As Long
        Public Property Elapsed As Double

    End Class

    ''' <summary>Pareto 前沿上的一个序列方案。</summary>
    Public Class ProteinVariantResult

        Public Property Sequence As String
        Public Property Mutations As ResidueMutation()

        Public Property LogKcat As Double
        Public Property LogKm As Double
        Public Property LogActivity As Double

        Public Property Objectives As Double()
        Public Property Rank As Integer
        Public Property CrowdingDistance As Double

        Public ReadOnly Property MutationCount As Integer
            Get
                Return If(Mutations Is Nothing, 0, Mutations.Length)
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return $"{Sequence} [kcat={LogKcat:F4}, Km={LogKm:F4}, activity={LogActivity:F4}, mutations={MutationCount}]"
        End Function

    End Class

    ''' <summary>优化结束后的完整结果。</summary>
    Public Class ProteinOptimizationResult

        Public Property WildType As String
        Public Property WildTypeScore As CataProScore

        ''' <summary>前沿中 <c>log10(kcat/Km)</c> 最大的方案。</summary>
        Public Property BestByActivity As ProteinVariantResult

        Public Property ParetoFront As New List(Of ProteinVariantResult)
        Public Property History As New List(Of OptimizerHistory)

        Public Property Generations As Integer
        Public Property UniqueEvaluations As Long
        Public Property TotalEvaluations As Long
        Public Property CacheHits As Long
        Public Property Elapsed As Double
        Public Property Stopped As Boolean

    End Class

End Namespace
