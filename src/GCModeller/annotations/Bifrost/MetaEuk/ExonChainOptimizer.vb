' ========================================================================
' MODULE 7: DYNAMIC PROGRAMMING - OPTIMAL EXON SET SELECTION
' ========================================================================

Public Class ExonChainOptimizer

    Private Class DpRow
        Public PrevId As Integer
        Public Score As Double
        Public NumExons As Integer
        Public TargetCov As Double
        Public AaLength As Integer
        Public Exon As CandidateExon
    End Class

    ''' <summary>
    ''' For each TCS group, use dynamic programming to find the optimal
    ''' non-overlapping exon chain that maximizes total score minus gap penalty.
    ''' </summary>
    Public Shared Sub OptimizeAll(groups As List(Of TCSGroup), config As MetaEukConfig, Optional totalDatabaseAA As Long = 0)
        Console.WriteLine($"[INFO] Running DP exon chain optimization on {groups.Count} TCS groups...")
        If totalDatabaseAA <= 0 Then totalDatabaseAA = 1

        For Each g In groups
            OptimizeGroup(g, config, totalDatabaseAA)
        Next

        Dim withChain = groups.Where(Function(g) g.OptimalChain.Count > 0).Count
        Console.WriteLine($"[INFO] {withChain} TCS groups have non-empty optimal exon chains")
    End Sub

    ''' <summary>Check compatibility of two consecutive exons (prev before curr in transcription order)</summary>
    Private Shared Function IsPairCompatible(prev As CandidateExon, curr As CandidateExon,
                                             config As MetaEukConfig,
                                             ByRef targetOverlap As Integer) As Boolean
        targetOverlap = 0

        ' the second exon must not be contained in the first one
        If curr.TxEnd < prev.TxEnd Then Return False

        ' contig overlap is not allowed
        Dim gapBp As Integer = curr.TxStart - prev.TxEnd - 1
        If gapBp < 0 Then Return False
        If gapBp < config.MinIntronLength OrElse gapBp > config.MaxIntronLength Then Return False

        ' target ordering and allowed small target overlap
        If curr.TargetStart < prev.TargetStart Then Return False

        Dim diffAAs As Integer = curr.TargetStart - prev.TargetEnd - 1
        If diffAAs < 0 Then
            targetOverlap = -diffAAs
            If targetOverlap > config.MaxAaOverlap Then Return False
        End If

        Return True
    End Function

    Private Shared Function GapPenalty(prev As CandidateExon, curr As CandidateExon, config As MetaEukConfig) As Double
        Dim diffAAs As Integer = curr.TargetStart - prev.TargetEnd - 1
        If diffAAs < 0 Then
            ' penalize target overlap
            Return -config.GapPenaltyLambda * (-diffAAs)
        ElseIf diffAAs <= 1 Then
            ' no penalty for missing up to one AA in between exons
            Return 0.0
        Else
            Return -config.GapPenaltyLambda * diffAAs
        End If
    End Function

    ''' <summary>Optimize a single TCS group using dynamic programming on target-ordered exons</summary>
    Private Shared Sub OptimizeGroup(g As TCSGroup, config As MetaEukConfig, totalDatabaseAA As Long)
        ' filter too short exons
        Dim exons As New List(Of CandidateExon)
        For Each e In g.Exons
            If e.AaLength >= config.MinExonAaLength Then
                exons.Add(e)
            End If
        Next

        Dim n = exons.Count
        If n = 0 Then Return

        Dim targetLen As Integer = Math.Max(1, g.TargetLength)
        Dim rows(n - 1) As DpRow

        For i As Integer = 0 To n - 1
            Dim e = exons(i)
            rows(i) = New DpRow With {
                .PrevId = i,
                .Score = e.Score,
                .NumExons = 1,
                .TargetCov = (e.TargetEnd - e.TargetStart + 1) / CDbl(targetLen),
                .AaLength = e.AaLength,
                .Exon = e
            }
        Next

        Dim bestPathScore As Double = 0
        Dim bestIndex As Integer = -1

        For i As Integer = 0 To n - 1
            Dim curr = exons(i)

            For j As Integer = 0 To i - 1
                Dim prev = exons(j)
                Dim overlap As Integer
                If Not IsPairCompatible(prev, curr, config, overlap) Then Continue For

                Dim penalty = GapPenalty(prev, curr, config)
                Dim numExonsWithPrev = rows(j).NumExons + 1
                Dim bonus = Math.Floor(Math.Log(numExonsWithPrev, 2.0))
                Dim scoreWithPrev = rows(j).Score + penalty + curr.Score + bonus

                If scoreWithPrev > rows(i).Score Then
                    rows(i).PrevId = j
                    rows(i).Score = scoreWithPrev
                    rows(i).NumExons = numExonsWithPrev
                    rows(i).TargetCov = rows(j).TargetCov + (curr.TargetEnd - curr.TargetStart + 1) / CDbl(targetLen)
                    rows(i).AaLength = rows(j).AaLength + curr.AaLength - overlap
                End If
            Next

            ' update global optimum if current path covers enough of the target
            Dim coverage = rows(i).AaLength / CDbl(targetLen)
            If coverage >= config.MinTargetCoverage AndAlso rows(i).Score > bestPathScore Then
                bestPathScore = rows(i).Score
                bestIndex = i
            End If
        Next

        If bestIndex < 0 OrElse bestPathScore <= 0 Then
            g.OptimalChain = New List(Of CandidateExon)
            g.ChainScore = 0
            g.ChainEvalue = Double.MaxValue
            g.ChainCoverage = 0
            Return
        End If

        ' combined E-value of the optimal exon set (MetaEuk: E = 2 * dbSize * 2^-S)
        Dim evalue As Double = 2.0 * totalDatabaseAA * Math.Pow(2.0, -bestPathScore)
        If evalue > config.EvalueThreshold Then
            g.OptimalChain = New List(Of CandidateExon)
            g.ChainScore = 0
            g.ChainEvalue = evalue
            g.ChainCoverage = rows(bestIndex).AaLength / CDbl(targetLen)
            Return
        End If

        Dim chain As New List(Of CandidateExon)
        Dim idx As Integer = bestIndex
        Do
            chain.Add(exons(idx))
            Dim prevIdx = rows(idx).PrevId
            If prevIdx = idx Then Exit Do
            idx = prevIdx
        Loop
        chain.Reverse()

        g.OptimalChain = chain
        g.ChainScore = bestPathScore
        g.ChainEvalue = evalue
        g.ChainCoverage = rows(bestIndex).AaLength / CDbl(targetLen)
    End Sub

End Class
