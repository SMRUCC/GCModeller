' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Fitness\CataProObjective.vb
' /********************************************************************************/

Imports Microsoft.VisualBasic.MachineLearning.Darwinism.NSGA2
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Fitness

    ''' <summary>
    ''' The three-objective NSGA-II function <c>[-log10(kcat), +log10(Km), mutation count]</c>, with all objectives minimized.
    ''' </summary>
    ''' <remarks>
    ''' <c>kcat/Km</c> is not included as a separate objective; it is reconstructed in result tables as <c>logKcat - logKm</c>.
    ''' NaN and infinite values are replaced with a fixed large penalty to avoid incomparable values in non-dominated sorting.
    ''' </remarks>
    Public Class CataProObjective : Implements IMultiObjective(Of ProteinChromosome)

        ''' <summary>
        ''' The fixed penalty value used when a prediction contains NaN or infinite values.
        ''' </summary>
        Public Const Penalty As Double = 1000000.0

        ''' <summary>
        ''' The scorer used to predict kinetic parameters of candidate sequences.
        ''' </summary>
        Private ReadOnly _scorer As IScorer
        ''' <summary>
        ''' The sequence-keyed cache of objective vectors.
        ''' </summary>
        Private ReadOnly _cache As New Dictionary(Of String, Double())
        ''' <summary>
        ''' The synchronization object guarding access to the objective cache and counters.
        ''' </summary>
        Private ReadOnly _sync As New Object()

        ''' <summary>
        ''' The number of objective evaluation requests.
        ''' </summary>
        Private _requests As Long
        ''' <summary>
        ''' The number of evaluation requests served from the cache.
        ''' </summary>
        Private _hits As Long
        ''' <summary>
        ''' The number of actual CataPro model calls.
        ''' </summary>
        Private _calls As Long

        ''' <summary>
        ''' Initializes a new objective function using the specified CataPro scorer.
        ''' </summary>
        ''' <param name="scorer">The scorer used to predict kinetic parameters of candidate sequences.</param>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="scorer"/> is Nothing.</exception>
        Public Sub New(scorer As IScorer)
            If scorer Is Nothing Then
                Throw New ArgumentNullException(NameOf(scorer))
            Else
                _scorer = scorer
            End If
        End Sub

        ''' <summary>
        ''' Gets the number of objective evaluation requests, including cache hits.
        ''' </summary>
        Public ReadOnly Property Requests As Long
            Get
                Return _requests
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of objective evaluations served from the cache.
        ''' </summary>
        Public ReadOnly Property Hits As Long
            Get
                Return _hits
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of actual calls made to the CataPro model.
        ''' </summary>
        Public ReadOnly Property Calls As Long
            Get
                Return _calls
            End Get
        End Property

        ''' <summary>
        ''' Gets the number of objectives (3).
        ''' </summary>
        Public ReadOnly Property Objectives As Integer Implements IMultiObjective(Of ProteinChromosome).Objectives
            Get
                Return 3
            End Get
        End Property

        ''' <summary>
        ''' Gets a value indicating whether the NSGA-II engine should cache objective values; always <c>False</c> because this class maintains its own sequence cache to count hits accurately.
        ''' </summary>
        Public ReadOnly Property Cacheable As Boolean Implements IMultiObjective(Of ProteinChromosome).Cacheable
            Get
                Return False
            End Get
        End Property

        ''' <summary>
        ''' Evaluates the three minimization objectives for a protein chromosome using an internal identity-keyed cache.
        ''' </summary>
        ''' <param name="chromosome">The protein chromosome to evaluate.</param>
        ''' <param name="parallel">Indicates whether the evaluation is requested in parallel; currently unused.</param>
        ''' <returns>The objective vector <c>[-log10(kcat), +log10(Km), mutationCount]</c>, or penalty values when the prediction is invalid.</returns>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="chromosome"/> is Nothing.</exception>
        Public Function Evaluate(chromosome As ProteinChromosome, parallel As Boolean) As Double() Implements IMultiObjective(Of ProteinChromosome).Evaluate
            If chromosome Is Nothing Then Throw New ArgumentNullException(NameOf(chromosome))

            Dim key As String = chromosome.Identity

            _requests += 1

            SyncLock _sync
                Dim cached As Double() = Nothing

                If _cache.TryGetValue(key, cached) Then
                    _hits += 1
                    Return DirectCast(cached.Clone, Double())
                End If
            End SyncLock

            _calls += 1

            Dim score As CataProScore = _scorer.Score(chromosome.Sequence)
            Dim mutationCount As Double = chromosome.Mutations.Length
            Dim value As Double()

            If IsInvalid(score.LogKcat) OrElse IsInvalid(score.LogKm) Then
                value = {Penalty, Penalty, mutationCount}
            Else
                value = {-score.LogKcat, score.LogKm, mutationCount}
            End If

            SyncLock _sync
                _cache(key) = DirectCast(value.Clone, Double())
            End SyncLock

            Return value
        End Function

        ''' <summary>
        ''' Determines whether a value is NaN or infinite.
        ''' </summary>
        ''' <param name="value">The value to check.</param>
        ''' <returns><c>True</c> when the value is NaN or infinite.</returns>
        Private Shared Function IsInvalid(value As Double) As Boolean
            Return Double.IsNaN(value) OrElse Double.IsInfinity(value)
        End Function

    End Class

End Namespace
