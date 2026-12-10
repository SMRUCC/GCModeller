' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Search\ProteinSearchSpace.vb
' /********************************************************************************/

Imports Microsoft.VisualBasic.Optimization.Core
Imports Microsoft.VisualBasic.Optimization.Estimation
Imports SMRUCC.genomics.Analysis.CataPro.Features
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Search

    ''' <summary>蛋白序列的通用搜索空间，供优化库的各算法复用。</summary>
    Public Class ProteinSearchSpace : Implements ISearchSpace(Of ProteinChromosome)

        Public ReadOnly Property WildType As ProteinChromosome
        Public ReadOnly Property Policy As MutationPolicy
        Public ReadOnly Property MaxNeighborhood As Integer

        Public Sub New(wildType As ProteinChromosome, policy As MutationPolicy,
                       Optional maxNeighborhood As Integer = 400)
            Me.WildType = wildType
            Me.Policy = policy
            Me.MaxNeighborhood = maxNeighborhood
        End Sub

        Public Function Sample(rnd As Random) As ProteinChromosome Implements ISearchSpace(Of ProteinChromosome).Sample
            Return WildType.Mutate(Policy, rnd)
        End Function

        Public Function Mutate(solution As ProteinChromosome, rnd As Random) As ProteinChromosome Implements ISearchSpace(Of ProteinChromosome).Mutate
            Return solution.Mutate(Policy, rnd)
        End Function

        Public Function Crossover(a As ProteinChromosome, b As ProteinChromosome,
                                  rnd As Random) As IEnumerable(Of ProteinChromosome) Implements ISearchSpace(Of ProteinChromosome).Crossover
            Return a.Crossover(b, Policy, rnd)
        End Function

        Public Function Neighbors(solution As ProteinChromosome, rnd As Random) As IEnumerable(Of ProteinChromosome) Implements ISearchSpace(Of ProteinChromosome).Neighbors
            Dim result As New List(Of ProteinChromosome)

            For i As Integer = 1 To 8
                Call result.Add(solution.Mutate(Policy, rnd))
            Next

            Return result
        End Function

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

    ''' <summary>廉价的序列描述子，供 GP/BO 做代理输入。</summary>
    Public Class ProteinFeaturizer

        Public ReadOnly Property WildType As ProteinChromosome
        Public ReadOnly Property MaxMutations As Integer

        Private ReadOnly _grid As ProteinGridEnzymeProvider

        Public Sub New(wildType As ProteinChromosome, Optional useGrid As Boolean = False)
            Me.WildType = wildType
            Me.MaxMutations = Math.Max(1, wildType.Policy.MaxMutations)

            If useGrid Then _grid = New ProteinGridEnzymeProvider()
        End Sub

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

        Private Shared Function isHydrophobic(residue As Char) As Boolean
            Return "AILMFWV".IndexOf(residue) >= 0
        End Function

    End Class

    ''' <summary>候选池生成：随机多点突变 + 交叉。</summary>
    Public Class ProteinCandidateGenerator

        Public ReadOnly Property Space As ProteinSearchSpace

        Public Sub New(space As ProteinSearchSpace)
            Me.Space = space
        End Sub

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
    ''' EDA 的蛋白分布模型：位点选择概率 + 每位点残基条件概率 + 突变数分布。
    ''' </summary>
    Public Class ProteinMutationDistribution : Implements IDistributionModel(Of ProteinChromosome)

        Private ReadOnly _space As ProteinSearchSpace
        Private ReadOnly _wild As ProteinChromosome
        Private ReadOnly _policy As MutationPolicy
        Private ReadOnly _sites As Integer()
        Private ReadOnly _siteWeight As Double()
        Private ReadOnly _residueWeight As Double()()
        Private ReadOnly _countWeight As Double()
        Private ReadOnly _maxMutations As Integer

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
