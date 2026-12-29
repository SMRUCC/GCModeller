' ========================================================================
' MODULE 8: REDUNDANCY REMOVAL
' ========================================================================

Imports Microsoft.VisualBasic.Linq

Public Class RedundancyReducer

    ''' <summary>
    ''' Remove redundant gene predictions by clustering TCS groups that
    ''' share exons on the same contig/strand, and selecting a representative.
    ''' </summary>
    Public Shared Function Reduce(
        groups As List(Of TCSGroup),
        config As MetaEukConfig) As List(Of GenePrediction)

        Console.WriteLine("[INFO] Running redundancy removal...")

        Dim predictions As New List(Of GenePrediction)()

        For Each g In groups
            If g.OptimalChain.Count = 0 Then Continue For
            If g.ChainEvalue > config.EvalueThreshold Then Continue For

            Dim pred As New GenePrediction()
            pred.GeneID = "gene_000000"
            pred.ContigID = g.ContigID
            pred.Strand = g.Strand
            pred.TargetID = g.TargetID
            ' keep exons in genomic ascending order for output; translation will sort them back
            pred.Exons = New List(Of CandidateExon)(g.OptimalChain.OrderBy(Function(e) e.DnaStart))
            pred.TotalScore = g.ChainScore
            pred.BestEvalue = g.ChainEvalue
            predictions.Add(pred)
        Next

        Console.WriteLine($"[INFO] Initial predictions: {predictions.Count}")

        Dim representatives As New List(Of GenePrediction)()
        Dim clusterID As Integer = 0

        For Each strandGroup In predictions.GroupBy(Function(p) $"{p.ContigID}|{CStr(p.Strand)}")
            Dim strandPreds = strandGroup.OrderBy(Function(p) p.DnaStart).ToList()
            Dim assigned(strandPreds.Count - 1) As Boolean

            For i As Integer = 0 To strandPreds.Count - 1
                If assigned(i) Then Continue For

                Dim cluster As New List(Of GenePrediction)()
                cluster.Add(strandPreds(i))
                assigned(i) = True

                Dim maxEnd As Integer = strandPreds(i).DnaEnd
                Dim j As Integer = i + 1

                While j < strandPreds.Count
                    If strandPreds(j).DnaStart > maxEnd Then Exit While

                    If Not assigned(j) Then
                        Dim isShared As Boolean = False
                        For Each member In cluster
                            If SharesExons(strandPreds(j), member, config) Then
                                isShared = True
                                Exit For
                            End If
                        Next
                        If isShared Then
                            cluster.Add(strandPreds(j))
                            assigned(j) = True
                            If strandPreds(j).DnaEnd > maxEnd Then maxEnd = strandPreds(j).DnaEnd
                        End If
                    End If
                    j += 1
                End While

                clusterID += 1
                Dim best = cluster.OrderByDescending(Function(p) p.TotalScore).ThenBy(Function(p) p.BestEvalue).First()
                For Each member In cluster
                    member.ClusterID = clusterID
                    member.IsRepresentative = (member Is best)
                Next
                representatives.Add(best)
            Next
        Next

        Console.WriteLine($"[INFO] After redundancy removal: {representatives.Count} representative predictions (from {predictions.Count} total)")
        Return representatives
    End Function

    ''' <summary>Check if two gene predictions share at least one overlapping exon</summary>
    Private Shared Function SharesExons(a As GenePrediction, b As GenePrediction, config As MetaEukConfig) As Boolean
        If a.ContigID <> b.ContigID Then Return False
        If a.Strand <> b.Strand Then Return False

        For Each ea In a.Exons
            For Each eb In b.Exons
                Dim overlapLen = Math.Min(ea.DnaEnd, eb.DnaEnd) - Math.Max(ea.DnaStart, eb.DnaStart) + 1
                If overlapLen > 0 Then
                    Dim minLen = Math.Max(1, Math.Min(ea.Length, eb.Length))
                    Dim overlapFrac = overlapLen / CDbl(minLen)
                    If overlapFrac >= config.MinExonOverlapFraction Then
                        Return True
                    End If
                End If
            Next
        Next

        Return False
    End Function

End Class
