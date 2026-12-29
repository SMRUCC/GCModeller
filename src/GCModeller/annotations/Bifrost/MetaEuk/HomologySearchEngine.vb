' ========================================================================
' MODULE 5: HOMOLOGY SEARCH ENGINE (k-mer seeded + banded Smith-Waterman)
' ========================================================================

Imports System.Diagnostics
Imports System.Threading
Imports System.Threading.Tasks
Imports SMRUCC.genomics.SequenceModel.FASTA

Public Class HomologySearchEngine

    Private Const KMER As Integer = 5
    Private Const ALPHABET As Integer = 20
    Private Const BUCKET_COUNT As Integer = 3200000     ' 20^5
    Private Const LAST_POWER As Integer = 160000        ' 20^4
    Private Const DIAG_OFFSET As Integer = 100000
    Private Const DIAG_RANGE As Long = 400000
    Private Const MAX_KMER_FREQ As Integer = 500
    Private Const MAX_SEEDS_PER_FRAGMENT As Integer = 2000
    Private Const MAX_CANDIDATES As Integer = 64
    Private Const MIN_SEEDS As Integer = 2

    Private Shared ReadOnly AA_CODES As Integer() = BuildAACodes()
    Private Shared ReadOnly LOW_COMPLEXITY As Boolean() = BuildLowComplexityTable()

    Private Shared Function BuildAACodes() As Integer()
        Dim codes(255) As Integer
        For i As Integer = 0 To codes.Length - 1
            codes(i) = -1
        Next
        Dim alphabet As String = "ARNDCQEGHILKMFPSTWYV"
        For i As Integer = 0 To alphabet.Length - 1
            codes(AscW(alphabet(i))) = i
            codes(AscW(Char.ToLowerInvariant(alphabet(i)))) = i
        Next
        Return codes
    End Function

    Private Shared Function BuildLowComplexityTable() As Boolean()
        Dim table(BUCKET_COUNT - 1) As Boolean
        Dim letters(KMER - 1) As Integer
        For code As Integer = 0 To BUCKET_COUNT - 1
            Dim v = code
            For i As Integer = KMER - 1 To 0 Step -1
                letters(i) = v Mod ALPHABET
                v \= ALPHABET
            Next
            ' count distinct amino acids: skip k-mers built from at most 2 distinct residues
            Dim first = letters(0)
            Dim second = -1
            Dim distinct = 1
            For i As Integer = 1 To KMER - 1
                If letters(i) <> first AndAlso letters(i) <> second Then
                    If second < 0 Then
                        second = letters(i)
                        distinct += 1
                    Else
                        distinct += 1
                        Exit For
                    End If
                End If
            Next
            table(code) = distinct <= 2
        Next
        Return table
    End Function

    Private Shared Function EncodeKmer(seq As String, pos As Integer) As Integer
        Dim code As Integer = 0
        For i As Integer = 0 To KMER - 1
            Dim aa = AA_CODES(AscW(seq(pos + i)))
            If aa < 0 Then Return -1
            code = code * ALPHABET + aa
        Next
        Return code
    End Function

    Private Class KmerIndex
        Public ReadOnly SeqIds As String()
        Public ReadOnly Sequences As String()
        Public ReadOnly Offsets As Integer()
        Public ReadOnly Seeds As Integer()
        Public ReadOnly DatabaseAA As Integer

        Public Sub New(references As List(Of FastaSeq))
            SeqIds = New String(references.Count - 1) {}
            Sequences = New String(references.Count - 1) {}
            Dim dbAA As Long = 0

            For i As Integer = 0 To references.Count - 1
                SeqIds(i) = SixFrameTranslator.GetSequenceId(references(i))
                Sequences(i) = references(i).SequenceData.ToUpperInvariant()
                dbAA += Sequences(i).Length
            Next
            DatabaseAA = CInt(Math.Min(dbAA, Integer.MaxValue))

            Dim counts(BUCKET_COUNT - 1) As Integer
            For r As Integer = 0 To Sequences.Length - 1
                Dim seq = Sequences(r)
                Dim code As Integer = 0
                Dim valid As Integer = 0
                For p As Integer = 0 To seq.Length - 1
                    Dim aa = AA_CODES(AscW(seq(p)))
                    If aa < 0 Then
                        valid = 0
                        code = 0
                        Continue For
                    End If
                    If valid >= KMER Then
                        code = ((code Mod LAST_POWER) * ALPHABET) + aa
                    Else
                        code = code * ALPHABET + aa
                    End If
                    valid += 1
                    If valid >= KMER Then
                        counts(code) += 1
                    End If
                Next
            Next

            Offsets = New Integer(BUCKET_COUNT) {}
            For i As Integer = 0 To BUCKET_COUNT - 1
                Offsets(i + 1) = Offsets(i) + counts(i)
            Next

            Seeds = New Integer(Offsets(BUCKET_COUNT) - 1) {}
            Dim cursor = CType(Offsets.Clone, Integer())

            For r As Integer = 0 To Sequences.Length - 1
                Dim seq = Sequences(r)
                Dim code As Integer = 0
                Dim valid As Integer = 0
                For p As Integer = 0 To seq.Length - 1
                    Dim aa = AA_CODES(AscW(seq(p)))
                    If aa < 0 Then
                        valid = 0
                        code = 0
                        Continue For
                    End If
                    If valid >= KMER Then
                        code = ((code Mod LAST_POWER) * ALPHABET) + aa
                    Else
                        code = code * ALPHABET + aa
                    End If
                    valid += 1
                    If valid >= KMER Then
                        Dim startPos = p - KMER + 1
                        If startPos <= &Hffff Then
                            Dim idx = cursor(code)
                            Seeds(idx) = (r << 16) Or startPos
                            cursor(code) = idx + 1
                        End If
                    End If
                Next
            Next
        End Sub
    End Class

    Private Structure SeedCandidate
        Public RefId As Integer
        Public Diagonal As Integer
        Public Votes As Integer
    End Structure

    Private Class SearchBuffer
        Public ReadOnly Votes As New Dictionary(Of Long, Integer)
        Public ReadOnly Candidates As New List(Of SeedCandidate)
    End Class

    Private Shared Function FindCandidates(frag As CandidateFragment, index As KmerIndex, buffer As SearchBuffer) As List(Of SeedCandidate)
        Dim peptide = frag.Peptide
        Dim kmerCount = peptide.Length - KMER + 1
        buffer.Candidates.Clear()
        If kmerCount <= 0 Then Return buffer.Candidates

        buffer.Votes.Clear()
        Dim stride = If(kmerCount > 128, kmerCount \ 128, 1)
        Dim seedBudget = MAX_SEEDS_PER_FRAGMENT

        For qpos As Integer = 0 To kmerCount - 1 Step stride
            Dim code = EncodeKmer(peptide, qpos)
            If code < 0 OrElse LOW_COMPLEXITY(code) Then Continue For

            Dim startIdx = index.Offsets(code)
            Dim count = index.Offsets(code + 1) - startIdx
            If count <= 0 OrElse count > MAX_KMER_FREQ Then Continue For

            If seedBudget <= 0 Then Exit For
            seedBudget -= count

            For idx As Integer = startIdx To startIdx + count - 1
                Dim entry = index.Seeds(idx)
                Dim refId = entry >> 16
                Dim tpos = entry And &Hffff
                Dim diag = tpos - qpos
                If diag < -DIAG_OFFSET OrElse diag >= DIAG_OFFSET Then Continue For

                Dim key = CLng(refId) * DIAG_RANGE + (diag + DIAG_OFFSET)
                Dim votes As Integer
                If buffer.Votes.TryGetValue(key, votes) Then
                    buffer.Votes(key) = votes + 1
                Else
                    buffer.Votes(key) = 1
                End If
            Next
        Next

        Dim candidates = buffer.Candidates
        For Each kv As KeyValuePair(Of Long, Integer) In buffer.Votes
            If kv.Value < MIN_SEEDS Then Continue For

            Dim refId = CInt(kv.Key \ DIAG_RANGE)
            Dim diag = CInt(kv.Key - CLng(refId) * DIAG_RANGE) - DIAG_OFFSET

            Dim found As Boolean = False
            For i As Integer = 0 To candidates.Count - 1
                If candidates(i).RefId = refId Then
                    If kv.Value > candidates(i).Votes Then
                        candidates(i) = New SeedCandidate With {.RefId = refId, .Diagonal = diag, .Votes = kv.Value}
                    End If
                    found = True
                    Exit For
                End If
            Next
            If Not found Then
                candidates.Add(New SeedCandidate With {.RefId = refId, .Diagonal = diag, .Votes = kv.Value})
            End If
        Next

        If candidates.Count > 1 Then
            candidates.Sort(Function(a, b) b.Votes.CompareTo(a.Votes))
        End If
        If candidates.Count > MAX_CANDIDATES Then
            candidates.RemoveRange(MAX_CANDIDATES, candidates.Count - MAX_CANDIDATES)
        End If

        Return candidates
    End Function

    ''' <summary>
    ''' Search all candidate fragments against reference protein database.
    ''' Returns list of significant homology hits.
    ''' </summary>
    Public Shared Function SearchAll(
        fragments As List(Of CandidateFragment),
        references As List(Of FastaSeq),
        config As MetaEukConfig) As List(Of HomologyHit)

        Dim results As New List(Of HomologyHit)
        If fragments.Count = 0 OrElse references.Count = 0 Then Return results

        Dim sw As Stopwatch = Stopwatch.StartNew()
        Dim index As New KmerIndex(references)
        Console.WriteLine($"[INFO] Built k-mer index for {references.Count} reference proteins ({index.DatabaseAA:N0} AA) in {sw.ElapsedMilliseconds} ms")

        sw.Restart()
        Dim totalHits As Long = 0
        Dim completed As Integer = 0
        Dim threads = Math.Max(1, config.NumThreads)
        Dim parallelOptions As New ParallelOptions With {.MaxDegreeOfParallelism = threads}
        Dim gate As New Object()
        Dim progressStep = Math.Max(1000, fragments.Count \ 20)

        Using tls As New ThreadLocal(Of SearchBuffer)(Function() New SearchBuffer())
            Parallel.For(0, fragments.Count, parallelOptions,
                Sub(fi As Integer)
                    Dim frag = fragments(fi)
                    Dim buffer = tls.Value
                    Dim candidates = FindCandidates(frag, index, buffer)
                    Dim localHits As List(Of HomologyHit) = Nothing

                    For Each cand As SeedCandidate In candidates
                        Dim hit = SmithWatermanAligner.Align(
                            frag.Peptide,
                            index.Sequences(cand.RefId),
                            gapOpen:=11,
                            gapExtend:=1,
                            config:=config,
                            diagonal:=cand.Diagonal,
                            databaseAA:=index.DatabaseAA)

                        If hit IsNot Nothing Then
                            hit.Fragment = frag
                            hit.TargetID = index.SeqIds(cand.RefId)
                            hit.TargetLength = index.Sequences(cand.RefId).Length
                            If localHits Is Nothing Then localHits = New List(Of HomologyHit)
                            localHits.Add(hit)
                        End If
                    Next

                    If localHits IsNot Nothing Then
                        SyncLock gate
                            results.AddRange(localHits)
                            totalHits += localHits.Count
                        End SyncLock
                    End If

                    Dim n = Interlocked.Increment(completed)
                    If n Mod progressStep = 0 OrElse n = fragments.Count Then
                        SyncLock gate
                            Console.WriteLine($"[INFO] Searched {n}/{fragments.Count} fragments, hits: {results.Count}, elapsed: {sw.Elapsed.TotalSeconds:F1}s")
                        End SyncLock
                    End If
                End Sub)
        End Using

        Console.WriteLine($"[INFO] Found {results.Count} significant homology hits in {sw.Elapsed.TotalSeconds:F2}s")
        Return results
    End Function

End Class
