' ========================================================================
' MODULE 9: SAME-STRAND CONFLICT RESOLUTION
' ========================================================================

Imports System.Runtime.CompilerServices

Public Class ConflictResolver

    ''' <summary>
    ''' Resolve conflicts where predicted genes on the same strand overlap.
    ''' Keep the prediction with the better (lower) E-value; discard the other.
    ''' </summary>
    Public Shared Function Resolve(predictions As List(Of GenePrediction), config As MetaEukConfig) As List(Of GenePrediction)
        Console.WriteLine("[INFO] Running same-strand conflict resolution...")

        Dim resolved As New List(Of GenePrediction)()

        For Each grp In predictions.GroupBy(Function(p) $"{p.ContigID}|{CStr(p.Strand)}")
            Dim kept = ResolveStrand(grp.ToList(), config)
            resolved.AddRange(kept)
        Next

        Console.WriteLine($"[INFO] After conflict resolution: {resolved.Count} predictions")
        Return resolved
    End Function

    ''' <summary>Resolve conflicts on a single contig+strand</summary>
    Private Shared Function ResolveStrand(preds As List(Of GenePrediction), config As MetaEukConfig) As List(Of GenePrediction)
        Dim sorted = preds.OrderBy(Function(p) p.BestEvalue).ThenByDescending(Function(p) p.TotalScore).ToList()
        Dim kept As New List(Of GenePrediction)()
        Dim keptByStart As New List(Of Integer)()

        For Each pred In sorted
            Dim conflicts As Boolean = False
            For Each existing In kept
                If Overlaps(pred, existing, config) Then
                    conflicts = True
                    Exit For
                End If
            Next
            If Not conflicts Then kept.Add(pred)
        Next

        Return kept
    End Function

    ''' <summary>Check if two gene predictions overlap on the genome</summary>
    Private Shared Function Overlaps(a As GenePrediction, b As GenePrediction, config As MetaEukConfig) As Boolean
        If a.ContigID <> b.ContigID Then Return False
        If a.Strand <> b.Strand Then Return False

        Dim overlapLen = Math.Min(a.DnaEnd, b.DnaEnd) - Math.Max(a.DnaStart, b.DnaStart) + 1
        Return overlapLen > config.OverlapBpThreshold
    End Function

End Class
