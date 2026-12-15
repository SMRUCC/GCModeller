' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ProteinChromosome.vb
' /********************************************************************************/

Imports System.Linq
Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.MachineLearning.Darwinism.Models

Namespace Optimization

    ''' <summary>
    ''' An immutable chromosome whose genome is a protein amino acid sequence.
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <see cref="Identity"/> must be the full sequence because NSGA-II uses it as the cache key for <c>ObjectivePool</c>; if distinct sequences share an identifier, incorrect fitness values would be read.
    ''' </para>
    ''' <para>
    ''' <see cref="Mutate()"/> and <see cref="Crossover(ProteinChromosome)"/> both return new objects; the engine retains parents and reuses their cache, so in-place modification would break the search.
    ''' </para>
    ''' </remarks>
    Public Class ProteinChromosome : Implements Chromosome(Of ProteinChromosome)

        ''' <summary>
        ''' Gets the current normalized (trimmed, uppercase) protein sequence.
        ''' </summary>
        Public ReadOnly Property Sequence As String
        ''' <summary>
        ''' Gets the normalized wild-type protein sequence.
        ''' </summary>
        Public ReadOnly Property WildType As String
        ''' <summary>
        ''' Gets the mutation policy applied when mutating this chromosome.
        ''' </summary>
        Public ReadOnly Property Policy As MutationPolicy

        ''' <summary>
        ''' Gets or sets the mutation rate associated with this chromosome.
        ''' </summary>
        Public Property MutationRate As Double Implements Chromosome(Of ProteinChromosome).MutationRate

        ''' <summary>
        ''' Gets the chromosome identity, which is the current sequence.
        ''' </summary>
        Public ReadOnly Property Identity As String Implements IReadOnlyId.Identity
            Get
                Return Sequence
            End Get
        End Property

        ''' <summary>
        ''' Gets the residue mutations of this chromosome relative to the wild type.
        ''' </summary>
        Public ReadOnly Property Mutations As ResidueMutation()

        ''' <summary>
        ''' Initializes a new chromosome from a sequence, its wild-type reference, and an optional mutation policy.
        ''' </summary>
        ''' <param name="sequence">The amino acid sequence of this chromosome.</param>
        ''' <param name="wildType">The wild-type reference sequence; must have the same length as <paramref name="sequence"/>.</param>
        ''' <param name="policy">Optional mutation policy; defaults to a policy that allows all positions.</param>
        ''' <param name="mutationRate">Mutation rate associated with the chromosome; defaults to 0.01.</param>
        ''' <exception cref="ArgumentException">Thrown when either sequence is empty or their lengths differ.</exception>
        ''' <remarks>If recombination produces more mutations than the policy allows, excess mutations beyond the policy limit are reverted to the wild-type residues.</remarks>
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

        ''' <summary>
        ''' Produces a mutant chromosome using the current policy and <see cref="Random.Shared"/>.
        ''' </summary>
        ''' <returns>A new mutated chromosome.</returns>
        Public Function Mutate() As ProteinChromosome Implements Chromosome(Of ProteinChromosome).Mutate
            Return Mutate(Policy, Random.Shared)
        End Function

        ''' <summary>
        ''' Produces a mutant chromosome using the specified policy and random number generator.
        ''' </summary>
        ''' <param name="policy">The mutation policy to apply.</param>
        ''' <param name="rnd">The random number generator used for mutation.</param>
        ''' <returns>A new mutated chromosome.</returns>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="policy"/> is Nothing.</exception>
        Public Function Mutate(policy As MutationPolicy, rnd As Random) As ProteinChromosome
            If policy Is Nothing Then Throw New ArgumentNullException(NameOf(policy))

            Dim child As String = policy.Apply(Sequence, rnd)

            Return New ProteinChromosome(child, WildType, policy, MutationRate)
        End Function

        ''' <summary>
        ''' Crosses this chromosome with another using the current policy and <see cref="Random.Shared"/>.
        ''' </summary>
        ''' <param name="another">The other parent chromosome.</param>
        ''' <returns>The offspring chromosomes; empty when no valid crossover can be performed.</returns>
        Public Function Crossover(another As ProteinChromosome) As IEnumerable(Of ProteinChromosome) Implements Chromosome(Of ProteinChromosome).Crossover
            Return Crossover(another, Policy, Random.Shared)
        End Function

        ''' <summary>
        ''' Performs a single-point or two-point crossover between equal-length sequences.
        ''' </summary>
        ''' <param name="another">The other parent chromosome.</param>
        ''' <param name="policy">The mutation policy inherited by the offspring.</param>
        ''' <param name="rnd">The random number generator used to select crossover points.</param>
        ''' <returns>Two offspring chromosomes, or an empty sequence when the parents are identical or are too short for a valid cut.</returns>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="another"/> or <paramref name="policy"/> is Nothing.</exception>
        ''' <exception cref="ArgumentException">Thrown when the parent sequences have different lengths.</exception>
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

        ''' <summary>
        ''' Returns the sequence followed by its mutation list for reporting.
        ''' </summary>
        ''' <returns>The sequence with a bracketed mutation list, or just the sequence when there are no mutations.</returns>
        Public Overrides Function ToString() As String
            If Mutations.Length = 0 Then Return Sequence

            Return $"{Sequence} [{String.Join(", ", Mutations.Select(Function(m) m.ToString()))}]"
        End Function

        ''' <summary>
        ''' Normalizes a sequence by trimming whitespace and converting it to uppercase.
        ''' </summary>
        ''' <param name="sequence">The sequence to normalize.</param>
        ''' <returns>The trimmed uppercase sequence.</returns>
        Private Shared Function normalize(sequence As String) As String
            Return sequence.Trim().ToUpperInvariant()
        End Function

    End Class

End Namespace
