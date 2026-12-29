' ========================================================================
' MODULE 8: REDUNDANCY REMOVAL
' ========================================================================

Imports Microsoft.VisualBasic.Linq

Public Class RedundancyReducer

    ''' <summary>
    ''' Remove redundant gene predictions by clustering predictions that share exons on the
    ''' same contig/strand, and selecting the best scoring representative as the cluster seed.
    ''' Predictions are processed in descending score order, so a strong full-length gene model
    ''' can never be swallowed by a weak chimeric chain at another locus.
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
            ' process best scoring predictions first so strong gene models always become representatives
            Dim strandPreds = strandGroup.OrderByDescending(Function(p) p.TotalScore).ThenBy(Function(p) p.BestEvalue).ToList()
            Dim assigned(strandPreds.Count - 1) As Boolean

            For i As Integer = 0 To strandPreds.Count - 1
                If assigned(i) Then Continue For

                Dim seed = strandPreds(i)
                assigned(i) = True
                clusterID += 1
                seed.ClusterID = clusterID
                seed.IsRepresentative = True
                representatives.Add(seed)

                For j As Integer = 0 To strandPreds.Count - 1
                    If assigned(j) Then Continue For

                    Dim other = strandPreds(j)
                    ' only predictions with overlapping genomic spans can share an exon
                    If other.DnaStart > seed.DnaEnd OrElse other.DnaEnd < seed.DnaStart Then Continue For

                    If SharesExons(other, seed, config) Then
                        assigned(j) = True
                        other.ClusterID = clusterID
                        other.IsRepresentative = False
                    End If
                Next
            Next
        Next

        Console.WriteLine($"[INFO] After redundancy removal: {representatives.Count} representative predictions (from {predictions.Count} total)")
        Return representatives
    End Function

    ''' <summary>
    ''' Check if two gene predictions share a sufficiently similar exon.
    ''' Using the longer exon as denominator avoids merging a short spurious exon
    ''' sitting inside a long genuine exon.
    ''' </summary>
    Private Shared Function SharesExons(a As GenePrediction, b As GenePrediction, config As MetaEukConfig) As Boolean
        If a.ContigID <> b.ContigID Then Return False
        If a.Strand <> b.Strand Then Return False

        For Each ea In a.Exons
            For Each eb In b.Exons
                Dim overlapLen = Math.Min(ea.DnaEnd, eb.DnaEnd) - Math.Max(ea.DnaStart, eb.DnaStart) + 1
                If overlapLen > 0 Then
                    Dim maxLen = Math.Max(1, Math.Max(ea.Length, eb.Length))
                    Dim overlapFrac = overlapLen / CDbl(maxLen)
                    If overlapFrac >= config.MinExonOverlapFraction Then
                        Return True
                    End If
                End If
            Next
        Next

        Return False
    End Function

End Class
