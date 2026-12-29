' ========================================================================
' MODULE 10: PROTEIN SEQUENCE RECONSTRUCTION
' ========================================================================

Imports System.Text
Imports SMRUCC.genomics.ComponentModel.Loci
Imports SMRUCC.genomics.SequenceModel.FASTA

Public Class ProteinReconstructor

    ''' <summary>
    ''' Reconstruct the predicted protein sequence from exon coordinates.
    ''' Exons are joined in transcription order into one continuous coding sequence, and
    ''' the joined sequence is translated in a single frame (as in the original MetaEuk unitesetstofasta).
    ''' </summary>
    Public Shared Sub ReconstructAll(predictions As List(Of GenePrediction), contigs As IEnumerable(Of FastaSeq), Optional config As MetaEukConfig = Nothing)
        Dim contigDict As New Dictionary(Of String, FastaSeq)

        For Each c In contigs
            If c Is Nothing Then Continue For
            Dim key = SixFrameTranslator.GetSequenceId(c)
            If Not String.IsNullOrEmpty(key) AndAlso Not contigDict.ContainsKey(key) Then
                contigDict.Add(key, c)
            End If
        Next

        Dim geneticCode = If(config Is Nothing, 1, config.TranslationTable)

        For Each pred In predictions
            Dim protSB As New StringBuilder()
            Dim contig As FastaSeq = Nothing

            If contigDict.TryGetValue(pred.ContigID, contig) AndAlso contig IsNot Nothing Then
                Dim dna = contig.SequenceData.ToUpper()
                pred.ContigSequence = contig.SequenceData
                pred.ContigTitle = If(contig.Headers IsNot Nothing AndAlso contig.Headers.Length > 0, contig.Headers(0), contig.locus_tag)
                pred.ContigLength = dna.Length

                ' genomic order is kept on the exon objects (for output writers)
                pred.Exons.Sort(Function(a, b) a.DnaStart.CompareTo(b.DnaStart))

                ' transcription order
                Dim txExons As List(Of CandidateExon)
                If pred.Strand = Strands.Forward Then
                    txExons = pred.Exons.OrderBy(Function(e) e.DnaStart).ToList()
                Else
                    txExons = pred.Exons.OrderByDescending(Function(e) e.DnaEnd).ToList()
                End If

                Dim lastTargetEnd As Integer = -1

                For Each exon In txExons
                    Dim cdsStart As Integer = exon.DnaStart
                    Dim cdsEnd As Integer = exon.DnaEnd
                    Dim trim As Integer = 0

                    If lastTargetEnd >= 0 AndAlso exon.TargetLength > 0 Then
                        If lastTargetEnd >= exon.TargetStart Then
                            trim = lastTargetEnd - exon.TargetStart + 1
                        End If
                    End If

                    Dim aaLen = (exon.DnaEnd - exon.DnaStart + 1) \ 3
                    If trim >= aaLen Then trim = 0

                    If trim > 0 Then
                        If pred.Strand = Strands.Forward Then
                            cdsStart = exon.DnaStart + trim * 3
                        Else
                            cdsEnd = exon.DnaEnd - trim * 3
                        End If
                    End If

                    exon.CdsStart = cdsStart
                    exon.CdsEnd = cdsEnd

                    Dim start0 = Math.Max(0, cdsStart - 1)
                    Dim end0 = Math.Min(dna.Length - 1, cdsEnd - 1)
                    If start0 <= end0 AndAlso start0 < dna.Length Then
                        Dim exonDna = dna.Substring(start0, end0 - start0 + 1)
                        If pred.Strand = Strands.Reverse Then
                            exonDna = CodonTable.ReverseComplement(exonDna)
                        End If
                        protSB.Append(exonDna)
                    End If

                    If exon.TargetEnd > lastTargetEnd Then lastTargetEnd = exon.TargetEnd
                Next

                Dim transcript = protSB.ToString()
                Dim pep = CodonTable.Translate(transcript, 0, geneticCode)
                If pep.EndsWith("*"c) Then
                    pep = pep.Substring(0, pep.Length - 1)
                End If
                pred.ProteinSequence = pep
            Else
                pred.ProteinSequence = ""
            End If
        Next
    End Sub

End Class
