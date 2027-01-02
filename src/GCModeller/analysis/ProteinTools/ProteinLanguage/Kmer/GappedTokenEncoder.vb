Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.Slicer

Namespace Kmer

    ''' <summary>
    ''' 方案 C 的 gapped k-mer token 序列与词表信息。
    ''' </summary>
    ''' <remarks>
    ''' 形状为 <c>(n, m)</c>，n 为采样窗口数，m 为 mask 数量；扁平数组按行优先排列，索引 <c>i * m + j</c>。
    ''' 每个 mask 拥有独立的编号区间，token = <c>code + 1 + offset_j</c>，0 保留给 UNK/PAD。
    ''' 单个 mask 时词表大小为 20^k + 1，与 kmer.md 方案 C 一致。
    ''' </remarks>
    Public Class GappedTokenData

        ''' <summary>生成 token 所使用的 0/1 mask 列表。</summary>
        Public Property Masks As String()

        ''' <summary>Embedding 词表大小（含 0 号 UNK/PAD）。</summary>
        Public Property VocabSize As Integer

        ''' <summary>形状 (n, m)。</summary>
        Public Property Shape As Integer()

        ''' <summary>行优先扁平 token ID 数组。</summary>
        Public Property Ids As Integer()

        Public ReadOnly Property Windows As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 2, 0, Shape(0))
            End Get
        End Property

        Public ReadOnly Property Channels As Integer
            Get
                Return If(Shape Is Nothing OrElse Shape.Length < 2, 0, Shape(1))
            End Get
        End Property

        ''' <summary>取出第 <paramref name="maskIndex"/> 个 mask 对应的 1D token 序列。</summary>
        Public Function GetTokens(maskIndex As Integer) As Integer()
            If maskIndex < 0 OrElse maskIndex >= Channels Then
                Throw New ArgumentOutOfRangeException(NameOf(maskIndex))
            End If

            If Windows = 0 Then
                Return New Integer() {}
            End If

            Dim tokens As Integer() = New Integer(Windows - 1) {}

            For i As Integer = 0 To Windows - 1
                tokens(i) = Ids(i * Channels + maskIndex)
            Next

            Return tokens
        End Function

    End Class

    ''' <summary>
    ''' 方案 C：哈希 token + embedding（把 gapped k-mer 当作“单词”，适合 Embedding + CNN / Transformer）。
    ''' </summary>
    ''' <remarks>
    ''' 每个采样窗口按 mask 采样出的 k 个残基编码为 |Σ| 进制整数，token = code + 1，
    ''' 0 表示 UNK/PAD（窗口含非标准残基或超短序列时）。蛋白序列不做反向互补。
    ''' </remarks>
    Public Module GappedTokenEncoder

        ''' <summary>计算多 mask 共享 Embedding 时的词表大小 Σ(|Σ|^k + 1)。</summary>
        Public Function TokenVocabularySize(Optional masks As IEnumerable(Of String) = Nothing,
                                            Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow) As Integer
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim total As Long = 0

            For Each mask As String In maskList
                total += CLng(GappedKmerAlphabet.VocabularySize(mask, policy)) + 1
            Next

            If total > Integer.MaxValue Then
                Throw New ArgumentException("Total gapped k-mer token vocabulary exceeds Int32 range!")
            End If

            Return CInt(total)
        End Function

        ''' <summary>单个 mask 的 1D token 序列，token = code + 1，非法窗口为 0。</summary>
        ''' <param name="sequence">蛋白氨基酸序列。</param>
        ''' <param name="mask">0/1 采样模板。</param>
        ''' <param name="policy">非标准残基处理策略。</param>
        ''' <param name="approximateAmbiguous">是否将 B/Z 近似映射为 D/E。</param>
        Public Function GappedTokens(sequence As String,
                                     mask As String,
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                     Optional approximateAmbiguous As Boolean = False) As Integer()
            Return GappedTokens(sequence, New String() {mask}, policy, approximateAmbiguous).GetTokens(0)
        End Function

        ''' <summary>单条 FASTA 序列、单个 mask 的 1D token 序列。</summary>
        Public Function GappedTokens(seq As FastaSeq,
                                     mask As String,
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                     Optional approximateAmbiguous As Boolean = False) As Integer()
            Return GappedTokens(seq.SequenceData, mask, policy, approximateAmbiguous)
        End Function

        ''' <summary>多个 mask 的 token 矩阵，形状为 (L-maxSpan+1, m)，含词表大小信息。</summary>
        Public Function GappedTokens(sequence As String,
                                     masks As IEnumerable(Of String),
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                     Optional approximateAmbiguous As Boolean = False) As GappedTokenData
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim residues As String = GappedKmerAlphabet.NormalizeSequence(sequence, approximateAmbiguous)
            Dim maxSpan As Integer = maskList.Max(Function(t) GappedKSeq.Span(t))
            Dim n As Integer = Math.Max(residues.Length - maxSpan + 1, 0)
            Dim m As Integer = maskList.Length
            Dim ids As Integer() = If(n > 0, New Integer(n * m - 1) {}, New Integer() {})
            Dim tokenOffset As Integer = 0

            For j As Integer = 0 To m - 1
                Dim sampleIndex As Integer() = GappedKSeq.GetSampleIndex(maskList(j))
                Dim subVocab As Integer = GappedKmerAlphabet.VocabularySize(maskList(j), policy)

                For i As Integer = 0 To n - 1
                    Dim code As Integer = 0

                    If GappedKmerAlphabet.TrySampleCode(residues, i, sampleIndex, policy, code) Then
                        ids(i * m + j) = code + 1 + tokenOffset
                    Else
                        ids(i * m + j) = 0
                    End If
                Next

                tokenOffset += subVocab + 1
            Next

            Return New GappedTokenData With {
                .Masks = maskList,
                .VocabSize = tokenOffset,
                .Shape = New Integer() {n, m},
                .Ids = ids
            }
        End Function

        ''' <summary>读取 FASTA 文件并生成单个 mask 的 1D token 字典。</summary>
        Public Function EncodeFasta(path As String,
                                    mask As String,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, Integer())
            Return EncodeFasta(GappedKmerAlphabet.ReadFasta(path), mask, policy, approximateAmbiguous)
        End Function

        ''' <summary>将一组 FASTA 序列编码为单个 mask 的 1D token 字典。</summary>
        Public Function EncodeFasta(seqs As IEnumerable(Of FastaSeq),
                                    mask As String,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, Integer())
            Dim result As New Dictionary(Of String, Integer())(StringComparer.Ordinal)

            For Each seq As FastaSeq In seqs
                result(seq.Title) = GappedTokens(seq.SequenceData, mask, policy, approximateAmbiguous)
            Next

            Return result
        End Function

        ''' <summary>读取 FASTA 文件并生成多 mask 的 token 数据字典（含词表信息）。</summary>
        Public Function EncodeFasta(path As String,
                                    masks As IEnumerable(Of String),
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, GappedTokenData)
            Return EncodeFasta(GappedKmerAlphabet.ReadFasta(path), masks, policy, approximateAmbiguous)
        End Function

        ''' <summary>将一组 FASTA 序列编码为多 mask 的 token 数据字典（含词表信息）。</summary>
        Public Function EncodeFasta(seqs As IEnumerable(Of FastaSeq),
                                    masks As IEnumerable(Of String),
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, GappedTokenData)
            Dim result As New Dictionary(Of String, GappedTokenData)(StringComparer.Ordinal)

            For Each seq As FastaSeq In seqs
                result(seq.Title) = GappedTokens(seq.SequenceData, masks, policy, approximateAmbiguous)
            Next

            Return result
        End Function

    End Module

End Namespace
