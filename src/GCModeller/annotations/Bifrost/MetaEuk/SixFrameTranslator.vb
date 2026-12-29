' ========================================================================
' MODULE 3: SIX-FRAME TRANSLATION & CANDIDATE FRAGMENT GENERATION
' ========================================================================

Imports SMRUCC.genomics.ComponentModel.Loci
Imports SMRUCC.genomics.SequenceModel.FASTA

Public Class SixFrameTranslator

    ''' <summary>
    ''' Perform six-frame translation on a contig and extract candidate coding fragments.
    ''' Fragments are delimited by stop codons (*). Only fragments meeting minimum
    ''' length criteria are retained.
    ''' </summary>
    Public Shared Function GenerateFragments(contig As FastaSeq, config As MetaEukConfig) As List(Of CandidateFragment)
        Dim fragments As New List(Of CandidateFragment)
        Dim dna = contig.SequenceData.ToUpper()
        Dim contigID = contig.locus_tag
        Dim fragIdx As Integer = 0

        ' --- Forward strand (frames 0, 1, 2) ---
        For frame = 0 To 2
            Dim peptide = CodonTable.Translate(dna, frame, config.TranslationTable)
            Dim newFrags = ExtractFragmentsFromPeptide(peptide, contigID, Strands.Forward, frame, dna.Length, config)
            For Each f In newFrags
                f.FragmentIndex = fragIdx
                fragIdx += 1
            Next
            fragments.AddRange(newFrags)
        Next

        ' --- Reverse strand (frames 0, 1, 2 on reverse complement) ---
        Dim rcDna = CodonTable.ReverseComplement(dna)
        For frame = 0 To 2
            Dim peptide = CodonTable.Translate(rcDna, frame, config.TranslationTable)
            Dim newFrags = ExtractFragmentsFromPeptide(peptide, contigID, Strands.Reverse, frame, dna.Length, config)
            For Each f In newFrags
                f.FragmentIndex = fragIdx
                fragIdx += 1
            Next
            fragments.AddRange(newFrags)
        Next

        Return fragments
    End Function

    ''' <summary>
    ''' Extract candidate fragments from a translated peptide sequence.
    ''' Split at stop codons (*), filter by length, compute DNA coordinates.
    ''' </summary>
    Private Shared Function ExtractFragmentsFromPeptide(
        peptide As String,
        contigID As String,
        strand As Strands,
        frame As Integer,
        dnaLength As Integer,
        config As MetaEukConfig) As List(Of CandidateFragment)

        Dim fragments As New List(Of CandidateFragment)
        Dim minLen = config.MinFragmentLength
        Dim maxLen = config.MaxFragmentLength
        Dim segStart As Integer = 0
        Dim pepLength = peptide.Length

        ' scan the peptide once and split at stop codons (do not lose offsets for repeated segments)
        For pos As Integer = 0 To pepLength
            If pos = pepLength OrElse peptide(pos) = "*"c Then
                Dim segLen = pos - segStart

                If segLen >= minLen Then
                    If segLen > maxLen Then
                        Dim stepSize As Integer = Math.Max(minLen, CInt(maxLen * 0.75))
                        Dim winStart As Integer = 0
                        While winStart < segLen
                            Dim winEnd As Integer = Math.Min(winStart + maxLen - 1, segLen - 1)
                            Dim winLen = winEnd - winStart + 1
                            If winLen >= minLen Then
                                Dim winSeq = peptide.Substring(segStart + winStart, winLen)
                                fragments.Add(CreateFragment(contigID, strand, frame, dnaLength,
                                                             segStart + winStart, segStart + winEnd, winSeq))
                            End If
                            winStart += stepSize
                        End While
                    Else
                        Dim seg = peptide.Substring(segStart, segLen)
                        fragments.Add(CreateFragment(contigID, strand, frame, dnaLength,
                                                     segStart, pos - 1, seg))
                    End If
                End If

                segStart = pos + 1
            End If
        Next

        Return fragments
    End Function

    ''' <summary>
    ''' Create a CandidateFragment with proper DNA coordinate mapping.
    ''' Converts peptide coordinates back to DNA coordinates on the original contig.
    ''' </summary>
    Private Shared Function CreateFragment(
        contigID As String,
        strand As Strands,
        frame As Integer,
        dnaLength As Integer,
        pepStart As Integer,
        pepEnd As Integer,
        peptide As String) As CandidateFragment

        Dim frag As New CandidateFragment()
        frag.ContigID = contigID
        frag.Strand = strand
        frag.Frame = frame
        frag.Peptide = peptide

        If strand = Strands.Forward Then
            frag.DnaStart = frame + pepStart * 3 + 1       ' 1-based
            frag.DnaEnd = frame + pepEnd * 3 + 3           ' 1-based, inclusive
        Else
            ' On reverse complement, position i maps to (dnaLength - 1 - i) on forward strand
            Dim rcStart = frame + pepStart * 3              ' 0-based on RC
            Dim rcEnd = frame + pepEnd * 3 + 2              ' 0-based on RC
            frag.DnaStart = dnaLength - rcEnd               ' 1-based low coordinate
            frag.DnaEnd = dnaLength - rcStart               ' 1-based high coordinate
        End If

        Return frag
    End Function

End Class
