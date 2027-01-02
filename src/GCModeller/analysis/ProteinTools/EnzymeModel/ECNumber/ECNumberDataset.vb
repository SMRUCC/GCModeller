#Region "Microsoft.VisualBasic::ec-number-dataset, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\ECNumberDataset.vb"

' FASTA parsing, hierarchical EC label encoding, k-mer feature encoding and stratified splitting.

Imports System.Globalization
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.Model.ProteinLanguage.Kmer
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.Slicer
Imports ECNumberObj = SMRUCC.genomics.ComponentModel.Annotation.ECNumber

Namespace ECNumber

    ''' <summary>Hierarchical EC label of one sequence (level 0-4; 0 denotes a non-enzyme).</summary>
    Public Class ECLabel

        ''' <summary>EnzymeClass (0 = non-enzyme, 1-7 = EC top-level class).</summary>
        Public Property ClassIndex As Integer

        ''' <summary>Parsed EC number; Nothing for non-enzymes.</summary>
        Public Property EC As ECNumberObj

        Public Property Level2 As Integer
        Public Property Level3 As Integer
        Public Property Level4 As Integer

        Public Shared Function Parse(code As String) As ECLabel
            Return FromEC(ECNumberObj.ValueParser(code))
        End Function

        Public Shared Function FromEC(ec As ECNumberObj) As ECLabel
            If ec Is Nothing Then
                Return New ECLabel With {.ClassIndex = 0}
            End If

            Return New ECLabel With {
                .EC = ec,
                .ClassIndex = CInt(ec.type),
                .Level2 = ec.subType,
                .Level3 = ec.subCategory,
                .Level4 = ec.serialNumber
            }
        End Function

        Public ReadOnly Property ECString As String
            Get
                Return If(EC Is Nothing, "0.-.-.-", EC.ECNumberString)
            End Get
        End Property

        Public ReadOnly Property Level2Key As String
            Get
                Return $"{ClassIndex}.{If(Level2 > 0, Level2.ToString, "-")}.-.-"
            End Get
        End Property

        Public ReadOnly Property Level3Key As String
            Get
                Return $"{ClassIndex}.{If(Level2 > 0, Level2.ToString, "-")}.{If(Level3 > 0, Level3.ToString, "-")}.-"
            End Get
        End Property

        Public ReadOnly Property Level4Key As String
            Get
                Return $"{ClassIndex}.{If(Level2 > 0, Level2.ToString, "-")}.{If(Level3 > 0, Level3.ToString, "-")}.{If(Level4 > 0, Level4.ToString, "-")}"
            End Get
        End Property

        Public ReadOnly Property IsComplete As Boolean
            Get
                Return ClassIndex >= 1 AndAlso Level2 > 0 AndAlso Level3 > 0 AndAlso Level4 > 0
            End Get
        End Property
    End Class

    ''' <summary>One decoded EC prediction with its hierarchical depth and confidence.</summary>
    Public Class ECDecodedLabel
        Public Property EC As String
        Public Property Level As Integer
        Public Property Score As Double

        Public Overrides Function ToString() As String
            Return $"{EC} (level {Level}, score {Score:F3})"
        End Function
    End Class

    ''' <summary>
    ''' Output label space of one EnzymeClass head: concatenated level-2, level-3 and level-4
    ''' multi-hot entries. Hierarchical children are only allowed under their parent key.
    ''' </summary>
    Public Class ECClassVocabulary

        Public Property ClassIndex As Integer
        Public Property Level2Keys As New List(Of String)
        Public Property Level3Keys As New List(Of String)
        Public Property Level4Keys As New List(Of String)

        Public ReadOnly Property VectorSize As Integer
            Get
                Return Level2Keys.Count + Level3Keys.Count + Level4Keys.Count
            End Get
        End Property

        ''' <summary>Builds the multi-hot target vector for a label; partial labels stop at their known depth.</summary>
        Public Function TargetVector(label As ECLabel) As Double()
            Dim vec As Double() = New Double(Math.Max(1, VectorSize) - 1) {}

            If VectorSize = 0 OrElse label Is Nothing OrElse label.ClassIndex <> ClassIndex Then
                Return vec
            End If

            Dim i2 As Integer = Level2Keys.IndexOf(label.Level2Key)
            Dim i3 As Integer = Level3Keys.IndexOf(label.Level3Key)
            Dim i4 As Integer = Level4Keys.IndexOf(label.Level4Key)

            If i4 >= 0 Then
                If i2 >= 0 Then vec(i2) = 1.0
                If i3 >= 0 Then vec(Level2Keys.Count + i3) = 1.0
                vec(Level2Keys.Count + Level3Keys.Count + i4) = 1.0
            ElseIf i3 >= 0 Then
                If i2 >= 0 Then vec(i2) = 1.0
                vec(Level2Keys.Count + i3) = 1.0
            ElseIf i2 >= 0 Then
                vec(i2) = 1.0
            End If

            Return vec
        End Function

        ''' <summary>
        ''' Decodes raw head outputs along the level-2 -&gt; level-3 -&gt; level-4 hierarchy,
        ''' enforcing parent-child consistency and allowing partial EC strings when a deeper
        ''' level falls below <paramref name="threshold"/>.
        ''' </summary>
        Public Function Decode(raw As Double(), Optional threshold As Double = 0.5) As ECDecodedLabel
            If raw Is Nothing OrElse VectorSize = 0 OrElse raw.Length < VectorSize Then
                Return Nothing
            End If

            Dim best2 = ArgMax(raw, 0, Level2Keys)

            If best2.Value < 0 OrElse best2.Key < threshold Then Return Nothing

            Dim l2 As String = Level2Keys(best2.Value)
            Dim prefix2 As String = String.Join(".", l2.Split("."c).Take(2)) & "."
            Dim best3 = ArgMax(raw, Level2Keys.Count, Level3Keys, prefix2)

            If best3.Value < 0 OrElse best3.Key < threshold Then
                Return New ECDecodedLabel With {.EC = l2, .Level = 2, .Score = Clamp01(best2.Key)}
            End If

            Dim l3 As String = Level3Keys(best3.Value)
            Dim prefix3 As String = String.Join(".", l3.Split("."c).Take(3)) & "."
            Dim best4 = ArgMax(raw, Level2Keys.Count + Level3Keys.Count, Level4Keys, prefix3)

            If best4.Value < 0 OrElse best4.Key < threshold Then
                Return New ECDecodedLabel With {.EC = l3, .Level = 3, .Score = Math.Min(Clamp01(best2.Key), Clamp01(best3.Key))}
            End If

            Dim l4 As String = Level4Keys(best4.Value)

            Return New ECDecodedLabel With {
                .EC = l4,
                .Level = 4,
                .Score = Math.Min(Clamp01(best2.Key), Math.Min(Clamp01(best3.Key), Clamp01(best4.Key)))
            }
        End Function

        Private Shared Function ArgMax(raw As Double(), offset As Integer, keys As List(Of String),
                                       Optional prefix As String = Nothing) As KeyValuePair(Of Double, Integer)
            Dim bestValue As Double = Double.NegativeInfinity
            Dim bestIndex As Integer = -1

            For i As Integer = 0 To keys.Count - 1
                If prefix IsNot Nothing AndAlso Not keys(i).StartsWith(prefix, StringComparison.Ordinal) Then Continue For

                Dim v As Double = raw(offset + i)

                If v > bestValue Then
                    bestValue = v
                    bestIndex = i
                End If
            Next

            Return New KeyValuePair(Of Double, Integer)(bestValue, bestIndex)
        End Function

        Private Shared Function Clamp01(x As Double) As Double
            Return Math.Max(0.0, Math.Min(1.0, x))
        End Function

        Public Sub Save(path As String)
            Dim lines As New List(Of String)

            For Each k In Level2Keys : lines.Add("L2" & vbTab & k) : Next
            For Each k In Level3Keys : lines.Add("L3" & vbTab & k) : Next
            For Each k In Level4Keys : lines.Add("L4" & vbTab & k) : Next

            Call IO.File.WriteAllLines(path, lines)
        End Sub

        Public Shared Function Load(path As String, classIndex As Integer) As ECClassVocabulary
            Dim vocab As New ECClassVocabulary With {.ClassIndex = classIndex}

            For Each line As String In IO.File.ReadAllLines(path)
                Dim parts As String() = line.Split(vbTab)

                If parts.Length < 2 Then Continue For

                Select Case parts(0)
                    Case "L2" : vocab.Level2Keys.Add(parts(1))
                    Case "L3" : vocab.Level3Keys.Add(parts(1))
                    Case "L4" : vocab.Level4Keys.Add(parts(1))
                End Select
            Next

            Return vocab
        End Function
    End Class

    ''' <summary>One protein sequence and its EC annotation(s).</summary>
    Public Class ECSample
        Public Property Id As String
        Public Property Sequence As String
        Public Property Labels As ECLabel()

        Public ReadOnly Property PrimaryLabel As ECLabel
            Get
                Return If(Labels Is Nothing OrElse Labels.Length = 0, Nothing, Labels(0))
            End Get
        End Property

        Public ReadOnly Property PrimaryClass As Integer
            Get
                Return If(PrimaryLabel Is Nothing, 0, PrimaryLabel.ClassIndex)
            End Get
        End Property
    End Class

    ''' <summary>Encoded training / validation split used by the EC number pipeline.</summary>
    ''' <remarks>
    ''' Feature vectors are encoded on demand by the trainer (streaming chunks for the CNN) so that
    ''' full production datasets never hold every feature tensor in memory at once.
    ''' </remarks>
    Public Class ECNumberDataset

        Public Property Options As ECNumberOptions
        Public Property Train As ECSample()
        Public Property Validation As ECSample()
        Public Property Vocabularies As Dictionary(Of Integer, ECClassVocabulary)
        Public Property InputChannels As Integer
        Public Property AlphabetSize As Integer
        Public Property TotalRead As Integer
        Public Property SkippedInvalid As Integer
        Public Property NegativeCount As Integer
    End Class

    ''' <summary>
    ''' Builds an <see cref="ECNumberDataset"/> from a positive enzyme FASTA (EC number in the first
    ''' header token, i.e. <c>FastaSeq.locus_tag</c>) and an optional non-enzyme negative FASTA.
    ''' </summary>
    Public Module ECNumberDatasetBuilder

        ''' <summary>
        ''' Shared feature geometry of <see cref="GappedOneHotTensor"/>: flat index
        ''' <c>(window * channels + channel) * alpha + residue</c> matches
        ''' <c>DataBlock(sx:=channels, sy:=WindowMax, depth:=alpha)</c> exactly.
        ''' </summary>
        Public Function CnnChannels(options As ECNumberOptions) As Integer
            Return GappedKmerAlphabet.ValidateMasks(options.Masks).Sum(Function(m) GappedKSeq.Weight(m))
        End Function

        Public Function CnnAlphabetSize() As Integer
            Return GappedKmerAlphabet.AlphabetSize(UnknownResiduePolicy.UnknownBin)
        End Function

        ''' <summary>Level-1 gapped k-mer count vector.</summary>
        Public Function CountVector(sequence As String, options As ECNumberOptions) As Double()
            Return GappedCountVectorizer.GappedCountVector(
                sequence, options.CountMasks, True, options.CountPolicy, options.ApproximateAmbiguous)
        End Function

        ''' <summary>
        ''' Level-2 CNN one-hot gapped k-mer image, truncated or zero-padded to WindowMax windows.
        ''' Written directly into the output array (no intermediate <see cref="OneHotTensor"/> large
        ''' object allocations) so parallel encoding on many cores does not thrash the GC.
        ''' </summary>
        Public Function CnnImage(sequence As String, options As ECNumberOptions) As Double()
            Dim masks As String() = GappedKmerAlphabet.ValidateMasks(options.Masks)
            Dim residues As String = GappedKmerAlphabet.NormalizeSequence(sequence, options.ApproximateAmbiguous)
            Dim alpha As Integer = CnnAlphabetSize()
            Dim channels As Integer = 0

            For Each mask As String In masks
                channels += GappedKSeq.Weight(mask)
            Next

            Dim maxSpan As Integer = masks.Max(Function(m) m.Length)
            Dim n As Integer = Math.Max(0, Math.Min(residues.Length - maxSpan + 1, options.WindowMax))
            Dim image As Double() = New Double(options.WindowMax * channels * alpha - 1) {}
            Dim channelOffset As Integer = 0

            For Each mask As String In masks
                Dim sampleIndex As Integer() = GappedKSeq.GetSampleIndex(mask)

                For i As Integer = 0 To n - 1
                    For j As Integer = 0 To sampleIndex.Length - 1
                        Dim idx As Integer = GappedKmerAlphabet.IndexOf(residues(i + sampleIndex(j)))

                        If idx < 0 Then
                            idx = GappedKmerAlphabet.UnknownIndex
                        End If

                        image((i * channels + channelOffset + j) * alpha + idx) = 1.0
                    Next
                Next

                channelOffset += sampleIndex.Length
            Next

            Return image
        End Function

        ''' <summary>Reads and encodes the dataset with a stratified train/validation split.</summary>
        Public Function Build(fastaPath As String,
                              Optional negativeFasta As String = Nothing,
                              Optional options As ECNumberOptions = Nothing,
                              Optional log As Action(Of String) = Nothing) As ECNumberDataset
            If String.IsNullOrWhiteSpace(fastaPath) Then
                Throw New ArgumentException("positive enzyme fasta path is required", NameOf(fastaPath))
            End If

            Dim opt As ECNumberOptions = If(options, New ECNumberOptions())
            Dim raw As New List(Of ECSample)
            Dim perClass As New Dictionary(Of Integer, Integer)
            Dim skipped As Integer = 0
            Dim readCount As Integer = 0

            For Each seq As FastaSeq In FastaFile.Read(fastaPath, strict:=False)
                readCount += 1

                If opt.MaxSamples > 0 AndAlso raw.Count >= opt.MaxSamples Then Exit For

                Dim label As ECLabel = ECLabel.Parse(seq.locus_tag)

                If label Is Nothing OrElse label.ClassIndex < 1 OrElse label.ClassIndex > 7 Then
                    skipped += 1
                    Continue For
                End If

                Dim c As Integer = label.ClassIndex

                If opt.MaxSamplesPerClass > 0 AndAlso perClass.GetValueOrDefault(c) >= opt.MaxSamplesPerClass Then
                    Continue For
                End If

                perClass(c) = perClass.GetValueOrDefault(c) + 1
                Call raw.Add(New ECSample With {
                    .Id = seq.Title,
                    .Sequence = seq.SequenceData,
                    .Labels = New ECLabel() {label}
                })
            Next

            Dim negativeCount As Integer = 0

            If Not String.IsNullOrWhiteSpace(negativeFasta) AndAlso IO.File.Exists(negativeFasta) Then
                For Each seq As FastaSeq In FastaFile.Read(negativeFasta, strict:=False)
                    If opt.MaxNegatives > 0 AndAlso negativeCount >= opt.MaxNegatives Then Exit For

                    Call raw.Add(New ECSample With {
                        .Id = seq.Title,
                        .Sequence = seq.SequenceData,
                        .Labels = New ECLabel() {New ECLabel With {.ClassIndex = 0}}
                    })

                    negativeCount += 1
                Next
            End If

            Call log?.Invoke($"read {raw.Count} samples (positives={raw.Count - negativeCount}, negatives={negativeCount}, skipped={skipped})")

            If raw.Count = 0 Then
                Throw New InvalidOperationException("no valid protein sequences were found in the input FASTA files")
            End If

            Dim trainList As New List(Of ECSample)
            Dim valList As New List(Of ECSample)
            Dim splitSeed As New Random(opt.Seed)

            For Each group As System.Linq.IGrouping(Of Integer, ECSample) In raw.GroupBy(Function(s) s.PrimaryClass).OrderBy(Function(g) g.Key)
                Dim arr As ECSample() = group.OrderBy(Function(x) splitSeed.Next()).ToArray
                Dim nVal As Integer = If(arr.Length >= 2, Math.Max(1, CInt(Math.Round(arr.Length * opt.ValidationRatio))), 0)

                Call trainList.AddRange(arr.Take(arr.Length - nVal))
                Call valList.AddRange(arr.Skip(arr.Length - nVal))
            Next

            Dim trainArr As ECSample() = trainList.OrderBy(Function(x) splitSeed.Next()).ToArray
            Dim valArr As ECSample() = valList.OrderBy(Function(x) splitSeed.Next()).ToArray
            Dim vocabs As Dictionary(Of Integer, ECClassVocabulary) = BuildVocabularies(trainArr, opt)

            Call log?.Invoke($"split: train={trainArr.Length}, validation={valArr.Length}")

            Dim vocabSummary As String = String.Join(", ",
                vocabs.Values.Select(Function(v) $"EC{v.ClassIndex}={v.VectorSize}"))

            Call log?.Invoke($"hierarchical vocabularies: {vocabSummary}")

            Return New ECNumberDataset With {
                .Options = opt,
                .Train = trainArr,
                .Validation = valArr,
                .Vocabularies = vocabs,
                .InputChannels = CnnChannels(opt),
                .AlphabetSize = CnnAlphabetSize(),
                .TotalRead = readCount,
                .SkippedInvalid = skipped,
                .NegativeCount = negativeCount
            }
        End Function

        ''' <summary>
        ''' Builds one hierarchical label vocabulary per EnzymeClass using training labels only.
        ''' Rare level-4 terms (&lt; MinSamplesPerEC) are merged into their level-3 parent.
        ''' </summary>
        Private Function BuildVocabularies(train As ECSample(), opt As ECNumberOptions) As Dictionary(Of Integer, ECClassVocabulary)
            Dim result As New Dictionary(Of Integer, ECClassVocabulary)

            For c As Integer = 1 To 7
                Dim vocab As New ECClassVocabulary With {.ClassIndex = c}
                Dim l4Counts As New Dictionary(Of String, Integer)
                Dim l3Partial As New HashSet(Of String)
                Dim l2Partial As New HashSet(Of String)

                For Each sample As ECSample In train
                    For Each label As ECLabel In sample.Labels
                        If label.ClassIndex <> c Then Continue For

                        If label.Level4 > 0 AndAlso label.Level3 > 0 AndAlso label.Level2 > 0 Then
                            l4Counts(label.Level4Key) = l4Counts.GetValueOrDefault(label.Level4Key) + 1
                        ElseIf label.Level3 > 0 AndAlso label.Level2 > 0 Then
                            l3Partial.Add(label.Level3Key)
                        ElseIf label.Level2 > 0 Then
                            l2Partial.Add(label.Level2Key)
                        End If
                    Next
                Next

                Dim keptL4 As New HashSet(Of String)(
                    l4Counts.Where(Function(kv) kv.Value >= opt.MinSamplesPerEC).Select(Function(kv) kv.Key))

                Dim l3Support As New Dictionary(Of String, Integer)

                For Each key As String In keptL4
                    Dim p As String() = key.Split("."c)
                    Dim l3 As String = $"{p(0)}.{p(1)}.{p(2)}.-"

                    l3Support(l3) = l3Support.GetValueOrDefault(l3) + l4Counts(key)
                Next

                For Each key As String In l3Partial
                    If Not l3Support.ContainsKey(key) Then l3Support(key) = 1
                Next

                Dim keptL3 As New HashSet(Of String)(
                    l3Support.Where(Function(kv) kv.Value >= opt.MinSamplesPerEC).Select(Function(kv) kv.Key))

                For Each key As String In keptL3
                    Dim p As String() = key.Split("."c)
                    vocab.Level2Keys.Add($"{p(0)}.{p(1)}.-.-")
                Next

                For Each key As String In l2Partial
                    vocab.Level2Keys.Add(key)
                Next

                vocab.Level2Keys = vocab.Level2Keys.Distinct.OrderBy(Function(s) s, StringComparer.Ordinal).ToList
                vocab.Level3Keys = keptL3.OrderBy(Function(s) s, StringComparer.Ordinal).ToList
                vocab.Level4Keys = keptL4.OrderBy(Function(s) s, StringComparer.Ordinal).ToList

                result(c) = vocab
            Next

            Return result
        End Function
    End Module

End Namespace

#End Region
