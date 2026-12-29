' ========================================================================
' MODULE 6: TCS GROUPING
' ========================================================================

Imports SMRUCC.genomics.ComponentModel.Loci

Public Class TCSGrouper

    ''' <summary>
    ''' Group homology hits by (Target, Contig, Strand) and convert to candidate exons.
    ''' Within each TCS group exons are sorted in transcription direction (5'->3').
    ''' </summary>
    Public Shared Function GroupHits(hits As List(Of HomologyHit), config As MetaEukConfig) As List(Of TCSGroup)
        Dim groupDict As New Dictionary(Of String, TCSGroup)()

        For Each hit In hits
            If hit.Score < config.MinExonScore Then Continue For

            Dim frag = hit.Fragment
            If frag Is Nothing Then Continue For

            Dim exon As New CandidateExon()
            exon.Hit = hit
            exon.ContigID = frag.ContigID
            exon.Strand = frag.Strand
            exon.TargetID = hit.TargetID
            exon.Score = hit.Score
            exon.Evalue = hit.Evalue
            exon.TargetStart = hit.AlignStartTarget
            exon.TargetEnd = hit.AlignEndTarget
            exon.TargetLength = Math.Max(1, hit.TargetLength)

            Dim pepOffsetStart = hit.AlignStartQuery
            Dim pepOffsetEnd = hit.AlignEndQuery

            If frag.Strand = Strands.Forward Then
                exon.DnaStart = frag.DnaStart + pepOffsetStart * 3
                exon.DnaEnd = frag.DnaStart + pepOffsetEnd * 3 + 2
            Else
                exon.DnaEnd = frag.DnaEnd - pepOffsetStart * 3
                exon.DnaStart = frag.DnaEnd - pepOffsetEnd * 3 - 2
            End If

            If exon.DnaStart > exon.DnaEnd Then
                Dim tmp = exon.DnaStart
                exon.DnaStart = exon.DnaEnd
                exon.DnaEnd = tmp
            End If

            ' keep alignment within the contig boundaries
            If frag.Strand = Strands.Forward Then
                If exon.DnaStart < 1 Then exon.DnaStart = 1
            End If
            exon.CdsStart = exon.DnaStart
            exon.CdsEnd = exon.DnaEnd

            Dim key = $"{hit.TargetID}|{frag.ContigID}|{CStr(frag.Strand)}"
            Dim group As TCSGroup = Nothing
            If Not groupDict.TryGetValue(key, group) Then
                group = New TCSGroup() With {
                    .TargetID = hit.TargetID,
                    .ContigID = frag.ContigID,
                    .Strand = frag.Strand,
                    .TargetLength = exon.TargetLength
                }
                groupDict(key) = group
            ElseIf group.TargetLength < exon.TargetLength Then
                group.TargetLength = exon.TargetLength
            End If

            group.Exons.Add(exon)
        Next

        Dim groups = groupDict.Values.ToList()
        For Each g In groups
            ' sort in transcription order: plus ascending, minus descending genomic coordinates
            If g.Strand = Strands.Forward Then
                g.Exons.Sort(Function(a, b)
                                 Dim c = a.DnaStart.CompareTo(b.DnaStart)
                                 If c <> 0 Then Return c
                                 Return a.DnaEnd.CompareTo(b.DnaEnd)
                             End Function)
            Else
                g.Exons.Sort(Function(a, b)
                                 Dim c = b.DnaEnd.CompareTo(a.DnaEnd)
                                 If c <> 0 Then Return c
                                 Return b.DnaStart.CompareTo(a.DnaStart)
                             End Function)
            End If
            For i As Integer = 0 To g.Exons.Count - 1
                g.Exons(i).ExonIndex = i
            Next
        Next

        Console.WriteLine($"[INFO] Created {groups.Count} TCS groups")
        Return groups
    End Function

End Class
