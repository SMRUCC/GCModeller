' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Fitness\CataProObjective.vb
' /********************************************************************************/

Imports Microsoft.VisualBasic.MachineLearning.Darwinism.NSGA2
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Fitness

    ''' <summary>
    ''' NSGA-II 三目标：<c>[-log10(kcat), +log10(Km), 突变数]</c>，全部按最小化处理。
    ''' </summary>
    ''' <remarks>
    ''' <c>kcat/Km</c> 不进入目标向量；结果表用 <c>logKcat - logKm</c> 还原。
    ''' NaN/Inf 会替换成固定大惩罚值，避免非支配排序出现不可比较的结果。
    ''' </remarks>
    Public Class CataProObjective : Implements IMultiObjective(Of ProteinChromosome)

        Public Const Penalty As Double = 1000000.0

        Private ReadOnly _scorer As CataProScorer
        Private ReadOnly _cache As New Dictionary(Of String, Double())
        Private ReadOnly _sync As New Object()

        Private _requests As Long
        Private _hits As Long
        Private _calls As Long

        Public Sub New(scorer As CataProScorer)
            If scorer Is Nothing Then Throw New ArgumentNullException(NameOf(scorer))

            _scorer = scorer
        End Sub

        ''' <summary>目标求值请求数（包含缓存命中）。</summary>
        Public ReadOnly Property Requests As Long
            Get
                Return _requests
            End Get
        End Property

        ''' <summary>缓存命中次数。</summary>
        Public ReadOnly Property Hits As Long
            Get
                Return _hits
            End Get
        End Property

        ''' <summary>实际调用 CataPro 模型的次数。</summary>
        Public ReadOnly Property Calls As Long
            Get
                Return _calls
            End Get
        End Property

        Public ReadOnly Property Objectives As Integer Implements IMultiObjective(Of ProteinChromosome).Objectives
            Get
                Return 3
            End Get
        End Property

        ''' <remarks>
        ''' 本类自己维护序列 → 目标向量的缓存，因此关闭 NSGA-II 的 <c>ObjectivePool</c> 缓存，
        ''' 以便准确统计缓存命中数。
        ''' </remarks>
        Public ReadOnly Property Cacheable As Boolean Implements IMultiObjective(Of ProteinChromosome).Cacheable
            Get
                Return False
            End Get
        End Property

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

        Private Shared Function IsInvalid(value As Double) As Boolean
            Return Double.IsNaN(value) OrElse Double.IsInfinity(value)
        End Function

    End Class

End Namespace
