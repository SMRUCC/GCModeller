' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ProteinChromosome.vb
' /********************************************************************************/

Imports System.Linq
Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.MachineLearning.Darwinism.Models

Namespace Optimization

    ''' <summary>
    ''' 以蛋白序列为基因组的不可变染色体。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <see cref="Identity"/> 必须是完整序列：NSGA-II 的 <c>ObjectivePool</c> 用它作为缓存键，
    ''' 如果不同序列共用同一个 id，就会读到错误的适应度。
    ''' </para>
    ''' <para>
    ''' <see cref="Mutate()"/> 与 <see cref="Crossover(ProteinChromosome)"/> 都返回新对象；
    ''' 引擎会保留父代并复用其缓存，原地修改会破坏整个搜索过程。
    ''' </para>
    ''' </remarks>
    Public Class ProteinChromosome : Implements Chromosome(Of ProteinChromosome)

        Public ReadOnly Property Sequence As String
        Public ReadOnly Property WildType As String
        Public ReadOnly Property Policy As MutationPolicy

        Public Property MutationRate As Double Implements Chromosome(Of ProteinChromosome).MutationRate

        Public ReadOnly Property Identity As String Implements IReadOnlyId.Identity
            Get
                Return Sequence
            End Get
        End Property

        ''' <summary>相对野生型的突变位点。</summary>
        Public ReadOnly Property Mutations As ResidueMutation()

        Public Sub New(sequence As String, wildType As String,
                       Optional policy As MutationPolicy = Nothing,
                       Optional mutationRate As Double = 0.01)
            If String.IsNullOrWhiteSpace(sequence) Then
                Throw New ArgumentException("序列不能为空", NameOf(sequence))
            End If
            If String.IsNullOrWhiteSpace(wildType) Then
                Throw New ArgumentException("野生型序列不能为空", NameOf(wildType))
            End If
            If sequence.Length <> wildType.Length Then
                Throw New ArgumentException("当前序列与野生型长度必须一致", NameOf(sequence))
            End If

            Dim normalized As String = normalize(sequence)
            Dim wild As String = normalize(wildType)
            Dim mutationPolicy As MutationPolicy = If(policy, New MutationPolicy(MutationSiteWhitelist.All(normalized.Length)))
            Dim mutations As ResidueMutation() = ResidueMutation.Diff(wild, normalized)

            ' 交叉可能把两个父代的突变叠加起来；按策略的总突变上限回退多余的位点
            If mutations.Length > mutationPolicy.MaxMutations Then
                Dim buffer As Char() = normalized.ToCharArray()

                For i As Integer = mutationPolicy.MaxMutations To mutations.Length - 1
                    buffer(mutations(i).Position - 1) = wild(mutations(i).Position - 1)
                Next

                normalized = New String(buffer)
                mutations = ResidueMutation.Diff(wild, normalized)
            End If

            Me.Sequence = normalized
            Me.WildType = wild
            Me.Policy = mutationPolicy
            Me.MutationRate = mutationRate
            Me.Mutations = mutations
        End Sub

        ''' <summary>使用当前策略与 <see cref="Random.Shared"/> 产生一个突变体。</summary>
        Public Function Mutate() As ProteinChromosome Implements Chromosome(Of ProteinChromosome).Mutate
            Return Mutate(Policy, Random.Shared)
        End Function

        Public Function Mutate(policy As MutationPolicy, rnd As Random) As ProteinChromosome
            If policy Is Nothing Then Throw New ArgumentNullException(NameOf(policy))

            Dim child As String = policy.Apply(Sequence, rnd)

            Return New ProteinChromosome(child, WildType, policy, MutationRate)
        End Function

        Public Function Crossover(another As ProteinChromosome) As IEnumerable(Of ProteinChromosome) Implements Chromosome(Of ProteinChromosome).Crossover
            Return Crossover(another, Policy, Random.Shared)
        End Function

        ''' <summary>
        ''' 等长序列的单点/两点交叉；父代相同或无可用切点时返回空。
        ''' </summary>
        Public Function Crossover(another As ProteinChromosome, policy As MutationPolicy,
                                  rnd As Random) As IEnumerable(Of ProteinChromosome)
            If another Is Nothing Then Throw New ArgumentNullException(NameOf(another))
            If policy Is Nothing Then Throw New ArgumentNullException(NameOf(policy))
            If another.Sequence.Length <> Sequence.Length Then
                Throw New ArgumentException("目前只支持等长序列之间的交叉")
            End If
            If another.Sequence = Sequence Then
                Return Enumerable.Empty(Of ProteinChromosome)()
            End If
            If Sequence.Length < 4 Then
                Return Enumerable.Empty(Of ProteinChromosome)()
            End If

            Dim first As Integer = rnd.Next(1, Sequence.Length - 1)
            Dim second As Integer = rnd.Next(first + 1, Sequence.Length)
            Dim left As String = Sequence.Substring(0, first)
            Dim middleSelf As String = Sequence.Substring(first, second - first)
            Dim right As String = Sequence.Substring(second)
            Dim middleOther As String = another.Sequence.Substring(first, second - first)
            Dim child1 As String = left & middleOther & right
            Dim child2 As String = another.Sequence.Substring(0, first) & middleSelf & another.Sequence.Substring(second)

            Return {
                New ProteinChromosome(child1, WildType, policy, MutationRate),
                New ProteinChromosome(child2, WildType, policy, MutationRate)
            }
        End Function

        ''' <summary>以 <c>序列 + 突变列表</c> 的形式返回，便于报告。</summary>
        Public Overrides Function ToString() As String
            If Mutations.Length = 0 Then Return Sequence

            Return $"{Sequence} [{String.Join(", ", Mutations.Select(Function(m) m.ToString()))}]"
        End Function

        Private Shared Function normalize(sequence As String) As String
            Return sequence.Trim().ToUpperInvariant()
        End Function

    End Class

End Namespace
