' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Search\ProteinSearchSpace.vb
' /********************************************************************************/

Imports Microsoft.VisualBasic.Optimization.Core
Imports Microsoft.VisualBasic.Optimization.Estimation
Imports SMRUCC.genomics.Analysis.CataPro.Features
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Search

    ''' <summary>
    ''' A generic protein sequence search space reused by multiple algorithms in the optimization library.
    ''' </summary>
    Public Class ProteinSearchSpace : Implements ISearchSpace(Of ProteinChromosome)

        ''' <summary>
        ''' Gets the wild-type chromosome used as the center of the search space.
        ''' </summary>
        Public ReadOnly Property WildType As ProteinChromosome
        ''' <summary>
        ''' Gets the mutation policy governing valid mutations in the search space.
        ''' </summary>
        Public ReadOnly Property Policy As MutationPolicy
        ''' <summary>
        ''' Gets the maximum neighborhood size used when enumerating neighboring variants.
        ''' </summary>
        Public ReadOnly Property MaxNeighborhood As Integer

        ''' <summary>
        ''' Initializes a new protein search space around a wild-type chromosome and mutation policy.
        ''' </summary>
        ''' <param name="wildType">The wild-type chromosome defining the starting sequence.</param>
        ''' <param name="policy">The mutation policy applied by all search operators.</param>
        ''' <param name="maxNeighborhood">Maximum neighborhood size; defaults to 400.</param>
        Public Sub New(wildType As ProteinChromosome, policy As MutationPolicy,
                       Optional maxNeighborhood As Integer = 400)
            Me.WildType = wildType
            Me.Policy = policy
            Me.MaxNeighborhood = maxNeighborhood
        End Sub

        ''' <summary>
        ''' Samples a random mutant chromosome from the wild type.
        ''' </summary>
        ''' <param name="rnd">The random number generator used for sampling.</param>
        ''' <returns>A new candidate chromosome.</returns>
        Public Function Sample(rnd As Random) As ProteinChromosome Implements ISearchSpace(Of ProteinChromosome).Sample
            Return WildType.Mutate(Policy, rnd)
        End Function

        ''' <summary>
        ''' Mutates a solution to produce a neighboring candidate.
        ''' </summary>
        ''' <param name="solution">The parent chromosome to mutate.</param>
        ''' <param name="rnd">The random number generator used for mutation.</param>
        ''' <returns>A new mutated chromosome.</returns>
        Public Function Mutate(solution As ProteinChromosome, rnd As Random) As ProteinChromosome Implements ISearchSpace(Of ProteinChromosome).Mutate
            Return solution.Mutate(Policy, rnd)
        End Function

        ''' <summary>
        ''' Recombines two chromosomes using the search space mutation policy.
        ''' </summary>
        ''' <param name="a">The first parent chromosome.</param>
        ''' <param name="b">The second parent chromosome.</param>
        ''' <param name="rnd">The random number generator used to select crossover points.</param>
        ''' <returns>The offspring chromosomes; may be empty when crossover is not applicable.</returns>
        Public Function Crossover(a As ProteinChromosome, b As ProteinChromosome,
                                  rnd As Random) As IEnumerable(Of ProteinChromosome) Implements ISearchSpace(Of ProteinChromosome).Crossover
            Return a.Crossover(b, Policy, rnd)
        End Function

        ''' <summary>
        ''' Generates eight random mutant neighbors of the specified solution.
        ''' </summary>
        ''' <param name="solution">The chromosome whose neighbors are generated.</param>
        ''' <param name="rnd">The random number generator used for mutation.</param>
        ''' <returns>A collection of neighboring chromosomes.</returns>
        Public Function Neighbors(solution As ProteinChromosome, rnd As Random) As IEnumerable(Of ProteinChromosome) Implements ISearchSpace(Of ProteinChromosome).Neighbors
            Dim result As New List(Of ProteinChromosome)

            For i As Integer = 1 To 8
                Call result.Add(solution.Mutate(Policy, rnd))
            Next

            Return result
        End Function

        ''' <summary>
        ''' Enumerates a deterministic neighborhood by substituting each allowed site with the other canonical amino acids, limited by <see cref="MaxNeighborhood"/>.
        ''' </summary>
        ''' <param name="solution">The chromosome whose neighborhood is enumerated.</param>
        ''' <returns>A collection of single-residue variant chromosomes.</returns>
        Public Function EnumerateNeighborhood(solution As ProteinChromosome) As IEnumerable(Of ProteinChromosome) Implements ISearchSpace(Of ProteinChromosome).EnumerateNeighborhood
            Dim result As New List(Of ProteinChromosome)
            Dim sequence As String = solution.Sequence
            Dim sites As Integer() = Policy.Whitelist.AllowedPositions()
            Dim limit As Integer = Math.Max(1, MaxNeighborhood \ MutationPolicy.Std20.Length)

            For Each site As Integer In sites.Take(limit)
                Dim original As Char = sequence(site)

                For Each residue As Char In MutationPolicy.Std20
                    If residue = original Then Continue For

                    Dim buffer As Char() = sequence.ToCharArray()
                    buffer(site) = residue

                    Call result.Add(New ProteinChromosome(New String(buffer), WildType.Sequence, Policy, solution.MutationRate))
                Next
            Next

            Return result
        End Function

    End Class

    ''' <summary>
    ''' A cheap sequence descriptor used as surrogate model input for genetic programming and Bayesian optimization.
    ''' </summary>
    Public Class ProteinFeaturizer

        ''' <summary>
        ''' Gets the wild-type chromosome providing the reference sequence and mutation limits.
        ''' </summary>
        Public ReadOnly Property WildType As ProteinChromosome
        ''' <summary>
        ''' Gets the maximum number of mutations per chromosome used to normalize mutation counts.
        ''' </summary>
        Public ReadOnly Property MaxMutations As Integer

        ''' <summary>
        ''' The optional ProteinGrid encoder used when grid-based features are requested.
        ''' </summary>
        Private ReadOnly _grid As ProteinGridEnzymeProvider

        ''' <summary>
        ''' Initializes a new featurizer for chromosomes in the given search region.
        ''' </summary>
        ''' <param name="wildType">The wild-type chromosome.</param>
        ''' <param name="useGrid">When <c>True</c>, features are generated with the ProteinGrid encoder instead of the 16-dimensional mutation descriptor.</param>
        Public Sub New(wildType As ProteinChromosome, Optional useGrid As Boolean = False)
            Me.WildType = wildType
            Me.MaxMutations = Math.Max(1, wildType.Policy.MaxMutations)

            If useGrid Then _grid = New ProteinGridEnzymeProvider()
        End Sub

        ''' <summary>
        ''' Computes a feature vector for a candidate chromosome.
        ''' </summary>
        ''' <param name="solution">The chromosome to featurize.</param>
        ''' <returns>A 1024-dimensional ProteinGrid embedding when grid mode is enabled, otherwise a 16-dimensional mutation descriptor vector.</returns>
        Public Function Featurize(solution As ProteinChromosome) As Double()
            If _grid IsNot Nothing Then Return _grid.Encode(solution.Sequence)

            Dim features(15) As Double
            Dim mutations As ResidueMutation() = solution.Mutations
            Dim length As Double = Math.Max(1, solution.Sequence.Length)

            features(0) = mutations.Length / CDbl(MaxMutations)

            For i As Integer = 0 To Math.Min(2, mutations.Length - 1)
                Dim offset As Integer = 1 + i * 5
                Dim mutation As ResidueMutation = mutations(i)
                Dim fromIndex As Integer = MutationPolicy.Std20.IndexOf(mutation.FromResidue)
                Dim toIndex As Integer = MutationPolicy.Std20.IndexOf(mutation.ToResidue)

                features(offset) = mutation.Position / length
                features(offset + 1) = fromIndex / 20.0
                features(offset + 2) = toIndex / 20.0
                features(offset + 3) = If(fromIndex >= 0 AndAlso toIndex >= 0, 1.0, 0.0)

                ' 疏水性分组差异（AILMFWV 视为疏水）
                features(offset + 4) = If(isHydrophobic(mutation.FromResidue) = isHydrophobic(mutation.ToResidue), 0.0, 1.0)
            Next

            Return features
        End Function

        ''' <summary>
        ''' Determines whether a residue belongs to the hydrophobic group AILMFWV.
        ''' </summary>
        ''' <param name="residue">The amino acid residue to classify.</param>
        ''' <returns><c>True</c> when the residue is treated as hydrophobic.</returns>
        Private Shared Function isHydrophobic(residue As Char) As Boolean
            Return "AILMFWV".IndexOf(residue) >= 0
        End Function

    End Class

    ''' <summary>
    ''' Generates a candidate pool from random multi-point mutants and recombined offspring.
    ''' </summary>
    Public Class ProteinCandidateGenerator

        ''' <summary>
        ''' Gets the search space used to sample and recombine candidates.
        ''' </summary>
        Public ReadOnly Property Space As ProteinSearchSpace

        ''' <summary>
        ''' Initializes a new candidate generator over the specified search space.
        ''' </summary>
        ''' <param name="space">The protein search space providing sampling and crossover operations.</param>
        Public Sub New(space As ProteinSearchSpace)
            Me.Space = space
        End Sub

        ''' <summary>
        ''' Builds a pool of the requested size containing the wild type, distinct random mutants, and recombinant offspring.
        ''' </summary>
        ''' <param name="count">The desired number of candidates in the pool.</param>
        ''' <param name="rnd">The random number generator used for sampling and crossover.</param>
        ''' <returns>A list of distinct candidate chromosomes starting with the wild type.</returns>
        Public Function BuildPool(count As Integer, rnd As Random) As List(Of ProteinChromosome)
            Dim result As New List(Of ProteinChromosome)
            Dim seen As New HashSet(Of String)(StringComparer.Ordinal)

            Call seen.Add(Space.WildType.Identity)
            Call result.Add(Space.WildType)

            Dim attempts As Integer = 0

            While result.Count < count AndAlso attempts < count * 20
                attempts += 1

                Dim candidate As ProteinChromosome = Space.Sample(rnd)

                If seen.Add(candidate.Identity) Then Call result.Add(candidate)
            End While

            ' 加入一些重组体
            attempts = 0

            While result.Count < count AndAlso attempts < count * 20 AndAlso result.Count > 2
                attempts += 1

                Dim a As ProteinChromosome = result(rnd.Next(result.Count))
                Dim b As ProteinChromosome = result(rnd.Next(result.Count))
                Dim children As ProteinChromosome() = Space.Crossover(a, b, rnd).ToArray()

                For Each child As ProteinChromosome In children
                    If result.Count >= count Then Exit For
                    If seen.Add(child.Identity) Then Call result.Add(child)
                Next
            End While

            Return result
        End Function

    End Class

    ''' <summary>
    ''' The protein distribution model used by the EDA algorithm: site selection probabilities, per-site conditional residue probabilities, and a mutation-count distribution.
    ''' </summary>
    Public Class ProteinMutationDistribution : Implements IDistributionModel(Of ProteinChromosome)

        ''' <summary>
        ''' The search space defining the wild type and mutation policy.
        ''' </summary>
        Private ReadOnly _space As ProteinSearchSpace
        ''' <summary>
        ''' The wild-type chromosome used as the mutation template.
        ''' </summary>
        Private ReadOnly _wild As ProteinChromosome
        ''' <summary>
        ''' The mutation policy applied to sampled variants.
        ''' </summary>
        Private ReadOnly _policy As MutationPolicy
        ''' <summary>
        ''' The zero-based positions that are allowed to mutate.
        ''' </summary>
        Private ReadOnly _sites As Integer()
        ''' <summary>
        ''' The normalized probability weights for selecting each mutable site.
        ''' </summary>
        Private ReadOnly _siteWeight As Double()
        ''' <summary>
        ''' The per-site normalized probability weights for choosing each replacement residue.
        ''' </summary>
        Private ReadOnly _residueWeight As Double()()
        ''' <summary>
        ''' The normalized probability weights for the number of mutations per variant.
        ''' </summary>
        Private ReadOnly _countWeight As Double()
        ''' <summary>
        ''' The maximum number Of mutations modeled by the distribution.
        ''' </summary>
        Private ReadOnly _maxMutations As Integer

        ''' <summary>
        ''' Initializes a uniform mutation distribution over the allowed sites and residues of a search space.
        ''' </summary>
        ''' <param name="space">The protein search space defining the wild type, policy, and mutable sites.</param>
        Public Sub New(space As ProteinSearchSpace)
            _space = space
            _wild = space.WildType
            _policy = space.Policy
            _sites = _policy.Whitelist.AllowedPositions()
            _siteWeight = Enumerable.Repeat(1.0, _sites.Length).ToArray()
            _maxMutations = Math.Max(1, _policy.MaxMutations)
            _countWeight = Enumerable.Repeat(1.0, _maxMutations).ToArray()
            _residueWeight = New Double(_sites.Length - 1)() {}

            For i As Integer = 0 To _sites.Length - 1
                _residueWeight(i) = Enumerable.Repeat(1.0, MutationPolicy.Std20.Length).ToArray()
            Next
        End Sub

        ''' <summary>
        ''' Updates the site, residue, and mutation-count distributions from a set of elite chromosomes.
        ''' </summary>
        ''' <param name="elites">The elite chromosomes observed in the current generation; ignored when Nothing or empty.</param>
        Public Sub Fit(elites As IReadOnlyList(Of ProteinChromosome)) Implements IDistributionModel(Of ProteinChromosome).Fit
            If elites Is Nothing OrElse elites.Count = 0 Then Return

            ' 旧权重衰减，保留一定探索能力
            For i As Integer = 0 To _siteWeight.Length - 1
                _siteWeight(i) *= 0.5
            Next

            For i As Integer = 0 To _countWeight.Length - 1
                _countWeight(i) *= 0.5
            Next

            For Each elite As ProteinChromosome In elites
                For Each mutation As ResidueMutation In elite.Mutations
                    Dim site As Integer = Array.IndexOf(_sites, mutation.Position - 1)

                    If site < 0 Then Continue For

                    _siteWeight(site) += 1.0

                    Dim residue As Integer = MutationPolicy.Std20.IndexOf(mutation.ToResidue)

                    If residue >= 0 Then _residueWeight(site)(residue) += 1.0
                Next

                Dim count As Integer = Math.Min(elite.Mutations.Length, _maxMutations)

                If count > 0 Then _countWeight(count - 1) += 1.0
            Next

            Call normalize(_siteWeight)

            For i As Integer = 0 To _residueWeight.Length - 1
                Call normalize(_residueWeight(i))
            Next

            Call normalize(_countWeight)
        End Sub

        ''' <summary>
        ''' Samples a number of mutant chromosomes from the learned mutation distribution.
        ''' </summary>
        ''' <param name="rnd">The random number generator used for sampling.</param>
        ''' <param name="count">The number of chromosomes to generate.</param>
        ''' <returns>A collection of newly sampled mutant chromosomes.</returns>
        Public Function Sample(rnd As Random, count As Integer) As IEnumerable(Of ProteinChromosome) Implements IDistributionModel(Of ProteinChromosome).Sample
            Dim result As New List(Of ProteinChromosome)

            For i As Integer = 1 To count
                Dim mutationCount As Integer = sampleIndex(_countWeight, rnd) + 1
                Dim buffer As Char() = _wild.Sequence.ToCharArray()
                Dim weights As Double() = DirectCast(_siteWeight.Clone, Double())

                mutationCount = Math.Min(mutationCount, _sites.Length)

                For k As Integer = 1 To mutationCount
                    Dim site As Integer = sampleIndex(weights, rnd)

                    If site < 0 Then Exit For

                    weights(site) = 0.0

                    Dim original As Char = buffer(_sites(site))
                    Dim residue As Char = chooseResidue(site, original, rnd)

                    buffer(_sites(site)) = residue
                Next

                Call result.Add(New ProteinChromosome(New String(buffer), _wild.Sequence, _policy,
                                                      _maxMutations / CDbl(_wild.Sequence.Length)))
            Next

            Return result
        End Function

        ''' <summary>
        ''' Chooses a substitution residue for a site using the learned residue distribution, excluding the original residue.
        ''' </summary>
        ''' <param name="site">Zero-based index into the mutable site array.</param>
        ''' <param name="original">The original residue at the site.</param>
        ''' <param name="rnd">The random number generator used for sampling.</param>
        ''' <returns>The sampled residue, falling back to <see cref="MutationPolicy.ChooseSubstitution"/> when learned weights are unavailable.</returns>
        Private Function chooseResidue(site As Integer, original As Char, rnd As Random) As Char
            Dim weights As Double() = DirectCast(_residueWeight(site).Clone, Double())
            Dim originalIndex As Integer = MutationPolicy.Std20.IndexOf(original)

            If originalIndex >= 0 Then weights(originalIndex) = 0.0

            Dim index As Integer = sampleIndex(weights, rnd)

            If index < 0 Then
                Return _policy.ChooseSubstitution(original, rnd)
            End If

            Return MutationPolicy.Std20(index)
        End Function

        ''' <summary>
        ''' Samples a zero-based index from a discrete weight vector by inverse cumulative probability.
        ''' </summary>
        ''' <param name="weights">The non-negative weight vector.</param>
        ''' <param name="rnd">The random number generator used for sampling.</param>
        ''' <returns>The sampled index, or -1 when the total weight is not positive.</returns>
        Private Shared Function sampleIndex(weights As Double(), rnd As Random) As Integer
            Dim total As Double = weights.Sum()

            If total <= 0 Then Return -1

            Dim pick As Double = rnd.NextDouble() * total

            For i As Integer = 0 To weights.Length - 1
                pick -= weights(i)

                If pick <= 0 Then Return i
            Next

            Return weights.Length - 1
        End Function

        ''' <summary>
        ''' Normalizes a weight vector in place to sum to one, or assigns a uniform distribution when the total weight is not positive.
        ''' </summary>
        ''' <param name="weights">The weight vector to normalize.</param>
        Private Shared Sub normalize(weights As Double())
            Dim total As Double = weights.Sum()

            If total <= 0 Then
                For i As Integer = 0 To weights.Length - 1
                    weights(i) = 1.0 / weights.Length
                Next

                Return
            End If

            For i As Integer = 0 To weights.Length - 1
                weights(i) /= total
            Next
        End Sub

    End Class

End Namespace
