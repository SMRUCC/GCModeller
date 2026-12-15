' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\MutationPolicy.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Analysis.SequenceAlignment.BestLocalAlignment
Imports std = System.Math

Namespace Optimization

    ''' <summary>
    ''' A BLOSUM62-biased residue mutation policy that introduces 1 to 3 point mutations per individual.
    ''' </summary>
    Public Class MutationPolicy

        ''' <summary>
        ''' The canonical 20 amino acid alphabet used for substitution sampling.
        ''' </summary>
        Friend Const Std20 As String = "ARNDCQEGHILKMFPSTWYV"

        ''' <summary>
        ''' Minimum number of mutation sites per mutated sequence; defaults to 1.
        ''' </summary>
        Public Property MinMutations As Integer = 1

        ''' <summary>
        ''' Maximum number of mutation sites per mutated sequence; defaults to 3.
        ''' </summary>
        Public Property MaxMutations As Integer = 3

        ''' <summary>
        ''' Temperature applied to BLOSUM scores; larger values approach uniform random substitutions, while smaller values are more conservative.
        ''' </summary>
        Public Property Temperature As Double = 1.0

        ''' <summary>
        ''' Gets the mutation site whitelist restricting which positions may be mutated.
        ''' </summary>
        Public ReadOnly Property Whitelist As MutationSiteWhitelist

        ''' <summary>
        ''' The BLOSUM62 substitution score matrix used to weight residue replacements.
        ''' </summary>
        Private ReadOnly _matrix As Blosum

        ''' <summary>
        ''' Initializes a new mutation policy with the specified site whitelist and mutation bounds.
        ''' </summary>
        ''' <param name="whitelist">The whitelist of positions allowed to mutate.</param>
        ''' <param name="minMutations">Minimum number of mutated positions; defaults to 1.</param>
        ''' <param name="maxMutations">Maximum number of mutated positions; defaults to 3.</param>
        ''' <param name="temperature">Temperature applied to BLOSUM62 substitution scores; defaults to 1.0.</param>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="whitelist"/> is Nothing.</exception>
        ''' <exception cref="ArgumentOutOfRangeException">Thrown when the mutation bounds or temperature are invalid.</exception>
        Public Sub New(whitelist As MutationSiteWhitelist,
                       Optional minMutations As Integer = 1,
                       Optional maxMutations As Integer = 3,
                       Optional temperature As Double = 1.0)
            If whitelist Is Nothing Then Throw New ArgumentNullException(NameOf(whitelist))
            If minMutations < 1 Then Throw New ArgumentOutOfRangeException(NameOf(minMutations))
            If maxMutations < minMutations Then Throw New ArgumentOutOfRangeException(NameOf(maxMutations))
            If temperature <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(temperature))

            Me.Whitelist = whitelist
            Me.MinMutations = minMutations
            Me.MaxMutations = maxMutations
            Me.Temperature = temperature
            _matrix = Blosum.FromInnerBlosum62()
        End Sub

        ''' <summary>
        ''' Applies one multi-point mutation event to a sequence and returns the mutated sequence.
        ''' </summary>
        ''' <param name="sequence">The parent amino acid sequence.</param>
        ''' <param name="rnd">The random number generator used for site and residue selection.</param>
        ''' <returns>The mutated sequence, or the original sequence when it is empty or has no mutable positions.</returns>
        Public Function Apply(sequence As String, rnd As Random) As String
            If String.IsNullOrEmpty(sequence) Then Return sequence

            Dim sites As Integer() = Whitelist _
                .AllowedPositions() _
                .Where(Function(i) i < sequence.Length AndAlso Std20.IndexOf(sequence(i)) >= 0) _
                .ToArray()

            If sites.Length = 0 Then Return sequence

            Dim count As Integer = rnd.Next(MinMutations, MaxMutations + 1)

            count = std.Min(count, sites.Length)

            ' 部分 Fisher-Yates，只打乱前 count 个
            For i As Integer = 0 To count - 1
                Dim j As Integer = rnd.Next(i, sites.Length)
                Dim tmp As Integer = sites(i)
                sites(i) = sites(j)
                sites(j) = tmp
            Next

            Dim buffer As Char() = sequence.ToCharArray()

            For i As Integer = 0 To count - 1
                Dim site As Integer = sites(i)
                Dim original As Char = buffer(site)
                Dim replacement As Char = ChooseSubstitution(original, rnd)

                For attempt As Integer = 1 To 8
                    If replacement <> original Then Exit For
                    replacement = ChooseSubstitution(original, rnd)
                Next

                If replacement = original Then
                    ' 极端情况下按字母表顺序取下一个
                    Dim index As Integer = Std20.IndexOf(original)
                    replacement = Std20((index + 1) Mod Std20.Length)
                End If

                buffer(site) = replacement
            Next

            Return New String(buffer)
        End Function

        ''' <summary>
        ''' Samples a replacement residue for the original residue using BLOSUM62 weights and the configured temperature.
        ''' </summary>
        ''' <param name="original">The original amino acid residue.</param>
        ''' <param name="rnd">The random number generator used to sample the substitution.</param>
        ''' <returns>The sampled replacement residue, which differs from <paramref name="original"/> when any candidate is available.</returns>
        Public Function ChooseSubstitution(original As Char, rnd As Random) As Char
            Dim candidates As New List(Of Char)(19)
            Dim weights As New List(Of Double)(19)
            Dim total As Double = 0.0

            For Each residue As Char In Std20
                If residue = original Then Continue For

                Dim score As Integer = _matrix.GetDistance(original, residue)
                Dim weight As Double = std.Exp(score / Temperature)

                If Double.IsNaN(weight) OrElse Double.IsInfinity(weight) OrElse weight <= 0 Then
                    Continue For
                End If

                candidates.Add(residue)
                weights.Add(weight)
                total += weight
            Next

            If candidates.Count = 0 Then Return Std20(rnd.Next(Std20.Length))

            Dim pick As Double = rnd.NextDouble() * total

            For i As Integer = 0 To candidates.Count - 1
                pick -= weights(i)

                If pick <= 0 Then Return candidates(i)
            Next

            Return candidates(candidates.Count - 1)
        End Function

    End Class

End Namespace
