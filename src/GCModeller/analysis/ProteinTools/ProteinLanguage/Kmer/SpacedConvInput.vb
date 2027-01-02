Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.Slicer

Namespace Kmer

    ''' <summary>
    ''' 方案 D 的普通 one-hot 蛋白序列输入样本。
    ''' </summary>
    ''' <remarks>
    ''' 形状为 <c>(L, alpha)</c>，扁平数组按行优先排列（索引 <c>i * alpha + a</c>）；
    ''' 每个残基仅在对应氨基酸通道上为 1，非标准残基在 <c>SkipWindow</c> 策略下为全零向量。
    ''' </remarks>
    Public Class SpacedConvSample

        ''' <summary>形状 (L, alpha)。</summary>
        Public Property Shape As Integer()

        ''' <summary>行优先扁平化的 float32 one-hot 数据。</summary>
        Public Property Data As Single()

        Public ReadOnly Property Length As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 2, 0, Shape(0))
            End Get
        End Property

        Public ReadOnly Property AlphabetSize As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 2, 0, Shape(1))
            End Get
        End Property

        ''' <summary>转换为 channel-first 的 (alpha, L) 扁平数组，适配 PyTorch Conv1d 的 (B, 20, L) 布局。</summary>
        Public Function ChannelFirst() As Single()
            If Length = 0 OrElse AlphabetSize = 0 Then
                Return New Single() {}
            End If

            Dim result As Single() = New Single(Length * AlphabetSize - 1) {}

            For i As Integer = 0 To Length - 1
                For a As Integer = 0 To AlphabetSize - 1
                    result(a * Length + i) = Data(i * AlphabetSize + a)
                Next
            Next

            Return result
        End Function

    End Class

    ''' <summary>
    ''' 方案 D 的完整输入数据源：普通 one-hot 序列 + 各 mask 对应的卷积核二进制掩码。
    ''' </summary>
    Public Class SpacedConvDataset

        ''' <summary>卷积核二进制 mask 列表（0/1 模板）。</summary>
        Public Property Masks As String()

        ''' <summary>以序列标题为键的 one-hot 输入样本。</summary>
        Public Property Sequences As Dictionary(Of String, SpacedConvSample)

        ''' <summary>每个 mask 对应的卷积核掩码，形状 (outChannels, inChannels, span)，行优先扁平。</summary>
        Public Property KernelMasks As Single()()

    End Class

    ''' <summary>
    ''' 方案 D：不预计算 gapped 特征，输入普通 one-hot 序列，用二进制 mask 把 gapped k-mer 做进卷积核
    ''' （SpacedConv1d / masked convolution）。
    ''' </summary>
    ''' <remarks>
    ''' 卷积核形状为 <c>(outChannels, inChannels, span)</c>，mask 为 1 的位置保留权重、为 0 的位置置零；
    ''' 多 mask 时每个分支单独使用一个 <see cref="KernelMask(String, Integer, Integer)"/> 结果。
    ''' </remarks>
    Public Module SpacedConvInput

        ''' <summary>将一条蛋白序列编码为普通 one-hot 矩阵，形状 (L, alpha)。</summary>
        ''' <param name="sequence">蛋白氨基酸序列。</param>
        ''' <param name="policy">非标准残基处理策略。</param>
        ''' <param name="approximateAmbiguous">是否将 B/Z 近似映射为 D/E。</param>
        Public Function OneHotSequence(sequence As String,
                                       Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                       Optional approximateAmbiguous As Boolean = False) As SpacedConvSample
            Dim residues As String = GappedKmerAlphabet.NormalizeSequence(sequence, approximateAmbiguous)
            Dim alpha As Integer = GappedKmerAlphabet.AlphabetSize(policy)
            Dim data As Single() = If(residues.Length > 0, New Single(residues.Length * alpha - 1) {}, New Single() {})

            For i As Integer = 0 To residues.Length - 1
                Dim idx As Integer = GappedKmerAlphabet.IndexOf(residues(i))

                If idx < 0 Then
                    If policy = UnknownResiduePolicy.SkipWindow Then
                        Continue For
                    End If

                    idx = GappedKmerAlphabet.UnknownIndex
                End If

                data(i * alpha + idx) = 1.0!
            Next

            Return New SpacedConvSample With {
                .Shape = New Integer() {residues.Length, alpha},
                .Data = data
            }
        End Function

        ''' <summary>将单条 FASTA 序列编码为普通 one-hot 输入样本。</summary>
        Public Function OneHotSequence(seq As FastaSeq,
                                       Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                       Optional approximateAmbiguous As Boolean = False) As SpacedConvSample
            Return OneHotSequence(seq.SequenceData, policy, approximateAmbiguous)
        End Function

        ''' <summary>把 0/1 mask 模板展开为卷积核权重掩码，形状 (outChannels, inChannels, span)。</summary>
        ''' <param name="mask">0/1 采样模板，长度即卷积核 span。</param>
        ''' <param name="inChannels">输入通道数（普通 one-hot 输入为 20 或 21）。</param>
        ''' <param name="outChannels">输出通道数（滤波器数量）。</param>
        Public Function KernelMask(mask As String, inChannels As Integer, outChannels As Integer) As Single()
            If Not GappedKSeq.ValidateMask(mask) Then
                Throw New ArgumentException($"Invalid gapped k-mer mask template: '{mask}'!", NameOf(mask))
            End If

            If inChannels < 1 OrElse outChannels < 1 Then
                Throw New ArgumentException("inChannels and outChannels must be positive!")
            End If

            Dim w As Integer = mask.Length
            Dim buf As Single() = New Single(outChannels * inChannels * w - 1) {}
            Dim sampleIndex As Integer() = GappedKSeq.GetSampleIndex(mask)

            For oc As Integer = 0 To outChannels - 1
                For ic As Integer = 0 To inChannels - 1
                    Dim baseIndex As Integer = (oc * inChannels + ic) * w

                    For j As Integer = 0 To sampleIndex.Length - 1
                        buf(baseIndex + sampleIndex(j)) = 1.0!
                    Next
                Next
            Next

            Return buf
        End Function

        ''' <summary>为多个 mask 分别生成卷积核权重掩码，用于多分支 SpacedConv1d。</summary>
        Public Function KernelMasks(masks As IEnumerable(Of String),
                                    inChannels As Integer,
                                    outChannels As Integer) As Single()()
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim result As Single()() = New Single(maskList.Length - 1)() {}

            For i As Integer = 0 To maskList.Length - 1
                result(i) = KernelMask(maskList(i), inChannels, outChannels)
            Next

            Return result
        End Function

        ''' <summary>把 mask 列表转换为 (m, span) 的二进制矩阵，便于直接注册为网络 buffer。</summary>
        Public Function MaskMatrix(masks As IEnumerable(Of String)) As Single(,)
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim span As Integer = maskList.Max(Function(m) GappedKSeq.Span(m))
            Dim matrix As Single(,) = New Single(maskList.Length - 1, span - 1) {}

            For i As Integer = 0 To maskList.Length - 1
                For Each p As Integer In GappedKSeq.GetSampleIndex(maskList(i))
                    matrix(i, p) = 1.0!
                Next
            Next

            Return matrix
        End Function

        ''' <summary>读取 FASTA 文件并生成以序列标题为键的普通 one-hot 输入字典。</summary>
        Public Function EncodeFasta(path As String,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, SpacedConvSample)
            Return EncodeFasta(GappedKmerAlphabet.ReadFasta(path), policy, approximateAmbiguous)
        End Function

        ''' <summary>将一组 FASTA 序列编码为以序列标题为键的普通 one-hot 输入字典。</summary>
        Public Function EncodeFasta(seqs As IEnumerable(Of FastaSeq),
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, SpacedConvSample)
            Dim result As New Dictionary(Of String, SpacedConvSample)(StringComparer.Ordinal)

            For Each seq As FastaSeq In seqs
                result(seq.Title) = OneHotSequence(seq.SequenceData, policy, approximateAmbiguous)
            Next

            Return result
        End Function

        ''' <summary>一次性构建方案 D 的数据源：普通 one-hot 序列 + 各 mask 的卷积核二进制掩码。</summary>
        Public Function BuildConvInput(path As String,
                                       Optional masks As IEnumerable(Of String) = Nothing,
                                       Optional inChannels As Integer = GappedKmerAlphabet.StandardCount,
                                       Optional outChannels As Integer = 1,
                                       Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                       Optional approximateAmbiguous As Boolean = False) As SpacedConvDataset
            Return BuildConvInput(GappedKmerAlphabet.ReadFasta(path), masks, inChannels, outChannels, policy, approximateAmbiguous)
        End Function

        ''' <summary>一次性构建方案 D 的数据源（从内存中的 FASTA 序列集合）。</summary>
        Public Function BuildConvInput(seqs As IEnumerable(Of FastaSeq),
                                       Optional masks As IEnumerable(Of String) = Nothing,
                                       Optional inChannels As Integer = GappedKmerAlphabet.StandardCount,
                                       Optional outChannels As Integer = 1,
                                       Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                       Optional approximateAmbiguous As Boolean = False) As SpacedConvDataset
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)

            Return New SpacedConvDataset With {
                .Masks = maskList,
                .Sequences = EncodeFasta(seqs, policy, approximateAmbiguous),
                .KernelMasks = KernelMasks(maskList, inChannels, outChannels)
            }
        End Function

    End Module

End Namespace
