' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Reporting\ProteinOptimizationResult.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Reporting

    ''' <summary>
    ''' A summary record for one evolution generation.
    ''' </summary>
    Public Class OptimizerHistory

        ''' <summary>
        ''' The generation number.
        ''' </summary>
        Public Property Generation As Integer
        ''' <summary>
        ''' The number of solutions on the Pareto front at this generation.
        ''' </summary>
        Public Property FrontSize As Integer

        ''' <summary>
        ''' The maximum <c>log10(kcat)</c> on the Pareto front.
        ''' </summary>
        Public Property BestLogKcat As Double

        ''' <summary>
        ''' The minimum <c>log10(Km)</c> on the Pareto front.
        ''' </summary>
        Public Property BestLogKm As Double

        ''' <summary>
        ''' The maximum <c>log10(kcat/Km)</c> on the Pareto front.
        ''' </summary>
        Public Property BestLogActivity As Double

        ''' <summary>
        ''' The number of unique fitness evaluations performed up to this generation.
        ''' </summary>
        Public Property UniqueEvaluations As Long
        ''' <summary>
        ''' The total number of fitness evaluations, including cache hits.
        ''' </summary>
        Public Property TotalEvaluations As Long
        ''' <summary>
        ''' The number of fitness evaluations served from the cache.
        ''' </summary>
        Public Property CacheHits As Long
        ''' <summary>
        ''' The elapsed wall-clock time in seconds since optimization started.
        ''' </summary>
        Public Property Elapsed As Double

    End Class

    ''' <summary>
    ''' A protein sequence variant on the Pareto front.
    ''' </summary>
    Public Class ProteinVariantResult

        ''' <summary>
        ''' The variant amino acid sequence.
        ''' </summary>
        Public Property Sequence As String
        ''' <summary>
        ''' The mutations carried by this variant relative to the wild type.
        ''' </summary>
        Public Property Mutations As ResidueMutation()

        ''' <summary>
        ''' The predicted log10 kcat value.
        ''' </summary>
        Public Property LogKcat As Double
        ''' <summary>
        ''' The predicted log10 Km value.
        ''' </summary>
        Public Property LogKm As Double
        ''' <summary>
        ''' The predicted log10 catalytic efficiency (kcat/Km) value.
        ''' </summary>
        Public Property LogActivity As Double

        ''' <summary>
        ''' The raw minimization objective vector <c>[-logKcat, +logKm, mutationCount]</c>.
        ''' </summary>
        Public Property Objectives As Double()
        ''' <summary>
        ''' The non-dominated rank assigned by NSGA-II.
        ''' </summary>
        Public Property Rank As Integer
        ''' <summary>
        ''' The NSGA-II crowding distance of this variant.
        ''' </summary>
        Public Property CrowdingDistance As Double

        ''' <summary>
        ''' Gets the number of mutations carried by this variant, or zero when <see cref="Mutations"/> is Nothing.
        ''' </summary>
        Public ReadOnly Property MutationCount As Integer
            Get
                Return If(Mutations Is Nothing, 0, Mutations.Length)
            End Get
        End Property

        ''' <summary>
        ''' Returns a readable summary of the sequence and its predicted kinetic values.
        ''' </summary>
        ''' <returns>A formatted description of the variant.</returns>
        Public Overrides Function ToString() As String
            Return $"{Sequence} [kcat={LogKcat:F4}, Km={LogKm:F4}, activity={LogActivity:F4}, mutations={MutationCount}]"
        End Function

    End Class

    ''' <summary>
    ''' The complete result of an optimization run.
    ''' </summary>
    Public Class ProteinOptimizationResult

        ''' <summary>
        ''' The wild-type protein sequence used as the optimization starting point.
        ''' </summary>
        Public Property WildType As String
        ''' <summary>
        ''' The predicted kinetic values of the wild-type sequence.
        ''' </summary>
        Public Property WildTypeScore As CataProScore

        ''' <summary>
        ''' The variant on the Pareto front with the maximum <c>log10(kcat/Km)</c>.
        ''' </summary>
        Public Property BestByActivity As ProteinVariantResult

        ''' <summary>
        ''' The non-dominated variants forming the final Pareto front.
        ''' </summary>
        Public Property ParetoFront As New List(Of ProteinVariantResult)
        ''' <summary>
        ''' The per-generation optimization history.
        ''' </summary>
        Public Property History As New List(Of OptimizerHistory)

        ''' <summary>
        ''' The number of generations completed.
        ''' </summary>
        Public Property Generations As Integer
        ''' <summary>
        ''' The number of unique fitness evaluations performed.
        ''' </summary>
        Public Property UniqueEvaluations As Long
        ''' <summary>
        ''' The total number of fitness evaluations, including cache hits.
        ''' </summary>
        Public Property TotalEvaluations As Long
        ''' <summary>
        ''' The number of fitness evaluations served from the cache.
        ''' </summary>
        Public Property CacheHits As Long
        ''' <summary>
        ''' The elapsed wall-clock time in seconds.
        ''' </summary>
        Public Property Elapsed As Double
        ''' <summary>
        ''' Indicates whether the run terminated because a stop request was issued.
        ''' </summary>
        Public Property Stopped As Boolean

    End Class

End Namespace
