Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.Slicer

Namespace Kmer

    ''' <summary>
    ''' 逐位置 one-hot gapped k-mer 张量的扁平数据与形状描述。
    ''' </summary>
    ''' <remarks>
    ''' 形状为 <c>(n, channels, alpha)</c>：n 为采样窗口数，channels = Σ_masks k（每个 mask 沿通道维拼接），
    ''' alpha 为 20（或含 UNK 时为 21）。扁平数组按行优先排列，索引公式为
    ''' <c>(i * channels + c) * alpha + a</c>，可直接送入 Conv1D（通道 = channels * alpha）或 Conv2D。
    ''' </remarks>
    Public Class OneHotTensor

        ''' <summary>张量形状 (n, channels, alpha)。</summary>
        Public Property Shape As Integer()

        ''' <summary>行优先扁平化的 float32 数据。</summary>
        Public Property Data As Single()

        Public ReadOnly Property Windows As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 3, 0, Shape(0))
            End Get
        End Property

        Public ReadOnly Property Channels As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 3, 0, Shape(1))
            End Get
        End Property

        Public ReadOnly Property AlphabetSize As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 3, 0, Shape(2))
            End Get
        End Property

        ''' <summary>取出第 <paramref name="window"/> 个窗口的 (channels, alpha) 切片。</summary>
        Public Function GetWindow(window As Integer) As Single(,)
            If window < 0 OrElse window >= Windows Then
                Throw New ArgumentOutOfRangeException(NameOf(window))
            End If

            Dim slice As Single(,) = New Single(Channels - 1, AlphabetSize - 1) {}
            Dim offset As Integer = window * Channels * AlphabetSize

            Call Array.Copy(Data, offset, slice, 0, slice.Length)
            Return slice
        End Function

    End Class

    ''' <summary>
    ''' 方案 B：逐位置 one-hot gapped k-mer 张量（kmer.md 中最适合 CNN 的输入形态）。
    ''' </summary>
    ''' <remarks>
    ''' 对每一个采样窗口 i 输出 (k, 20) 的 one-hot；多个 mask 沿通道维拼接为 (n, m*k, 20)。
    ''' n = max(L - max(span) + 1, 0)，未知残基窗口的对应通道保持全零（等价于 UNK/PAD）。
    ''' </remarks>
    Public Module GappedOneHotTensor

        ''' <summary>单个 mask 的逐位置 one-hot 张量，形状为 (L-w+1, k, alpha)。</summary>
        Public Function GappedOneHot(sequence As String,
                                     mask As String,
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                     Optional approximateAmbiguous As Boolean = False) As OneHotTensor
            Return GappedOneHot(sequence, New String() {mask}, policy, approximateAmbiguous)
        End Function

        ''' <summary>单条 FASTA 序列、单个 mask 的逐位置 one-hot 张量。</summary>
        Public Function GappedOneHot(seq As FastaSeq,
                                     mask As String,
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                     Optional approximateAmbiguous As Boolean = False) As OneHotTensor
            Return GappedOneHot(seq.SequenceData, mask, policy, approximateAmbiguous)
        End Function

        ''' <summary>多个 mask 沿通道维拼接后的逐位置 one-hot 张量，形状为 (n, m*k, alpha)。</summary>
        Public Function GappedOneHot(sequence As String,
                                     masks As IEnumerable(Of String),
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                     Optional approximateAmbiguous As Boolean = False) As OneHotTensor
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim residues As String = GappedKmerAlphabet.NormalizeSequence(sequence, approximateAmbiguous)
            Dim maxSpan As Integer = maskList.Max(Function(m) GappedKSeq.Span(m))
            Dim n As Integer = Math.Max(residues.Length - maxSpan + 1, 0)
            Dim alpha As Integer = GappedKmerAlphabet.AlphabetSize(policy)
            Dim channels As Integer = maskList.Sum(Function(m) GappedKSeq.Weight(m))
            Dim data As Single() = If(n > 0, New Single(n * channels * alpha - 1) {}, New Single() {})
            Dim channelOffset As Integer = 0

            For m As Integer = 0 To maskList.Length - 1
                Dim sampleIndex As Integer() = GappedKSeq.GetSampleIndex(maskList(m))

                For i As Integer = 0 To n - 1
                    For j As Integer = 0 To sampleIndex.Length - 1
                        Dim idx As Integer = GappedKmerAlphabet.IndexOf(residues(i + sampleIndex(j)))

                        If idx < 0 Then
                            If policy = UnknownResiduePolicy.SkipWindow Then
                                Continue For
                            End If

                            idx = GappedKmerAlphabet.UnknownIndex
                        End If

                        Dim channel As Integer = channelOffset + j
                        data((i * channels + channel) * alpha + idx) = 1.0!
                    Next
                Next

                channelOffset += sampleIndex.Length
            Next

            Return New OneHotTensor With {
                .Shape = New Integer() {n, channels, alpha},
                .Data = data
            }
        End Function

        ''' <summary>将张量展平为 (L, m*k*20) 的 float32 数组，供 Conv1D(channel-first) 使用。</summary>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function Flatten(tensor As OneHotTensor) As Single()
            Return tensor.Data
        End Function

        ''' <summary>读取 FASTA 文件并生成以序列标题为键的 one-hot 张量字典。</summary>
        Public Function EncodeFasta(path As String,
                                    Optional masks As IEnumerable(Of String) = Nothing,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, OneHotTensor)
            Return EncodeFasta(GappedKmerAlphabet.ReadFasta(path), masks, policy, approximateAmbiguous)
        End Function

        ''' <summary>将一组 FASTA 序列编码为以序列标题为键的 one-hot 张量字典。</summary>
        Public Function EncodeFasta(seqs As IEnumerable(Of FastaSeq),
                                    Optional masks As IEnumerable(Of String) = Nothing,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, OneHotTensor)
            Dim result As New Dictionary(Of String, OneHotTensor)(StringComparer.Ordinal)

            For Each seq As FastaSeq In seqs
                result(seq.Title) = GappedOneHot(seq.SequenceData, masks, policy, approximateAmbiguous)
            Next

            Return result
        End Function

    End Module

End Namespace
