' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\MutationPolicy.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Analysis.SequenceAlignment.BestLocalAlignment
Imports std = System.Math

Namespace Optimization

    ''' <summary>
    ''' BLOSUM62 偏置的残基突变策略：每个个体产生 1–3 个位点突变。
    ''' </summary>
    Public Class MutationPolicy

        Friend Const Std20 As String = "ARNDCQEGHILKMFPSTWYV"

        ''' <summary>最少突变位点数。</summary>
        Public Property MinMutations As Integer = 1

        ''' <summary>最多突变位点数。</summary>
        Public Property MaxMutations As Integer = 3

        ''' <summary>
        ''' BLOSUM 分数的温度；值越大越接近均匀随机，值越小越保守。
        ''' </summary>
        Public Property Temperature As Double = 1.0

        Public ReadOnly Property Whitelist As MutationSiteWhitelist

        Private ReadOnly _matrix As Blosum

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

        ''' <summary>对序列应用一次多点突变，返回新序列。</summary>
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

        ''' <summary>按 BLOSUM62 权重抽取一个替换残基。</summary>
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
