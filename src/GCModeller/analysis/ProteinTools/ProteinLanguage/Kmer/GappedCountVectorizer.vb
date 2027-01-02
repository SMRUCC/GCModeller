Imports System.Runtime.CompilerServices
Imports System.Text
Imports Microsoft.VisualBasic.Data.Framework
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.Slicer

Namespace Kmer

    ''' <summary>
    ''' 非标准氨基酸残基（X/B/Z/U/O 等）的处理策略。
    ''' </summary>
    Public Enum UnknownResiduePolicy

        ''' <summary>窗口中出现非标准残基时跳过该窗口，对应 kmer.md 方案 A/C 中的 <c>ok=False</c>。</summary>
        SkipWindow = 0

        ''' <summary>将非标准残基映射到 UNK（索引 20），对应 kmer.md 第 3 节。</summary>
        UnknownBin = 1

    End Enum

    ''' <summary>
    ''' 四种 gapped k-mer 数据生成方案共用的氨基酸字母表、mask 校验与采样工具。
    ''' </summary>
    Public Module GappedKmerAlphabet

        ''' <summary>标准 20 种氨基酸字母表，索引顺序与 kmer.md 方案 A/C 一致。</summary>
        Public Const AminoAcids As String = "ACDEFGHIKLMNPQRSTVWY"

        ''' <summary>标准氨基酸数量。</summary>
        Public Const StandardCount As Integer = 20

        ''' <summary>非标准残基映射到 UNK 时使用的索引。</summary>
        Public Const UnknownIndex As Integer = 20

        Private ReadOnly lookup As Integer() = initLookup()

        ''' <summary>kmer.md 第 5 节推荐的起步 mask 集合：k=3、span=5、4 个 mask。</summary>
        Public ReadOnly Property DefaultMasks As String()
            Get
                Return New String() {"10101", "11010", "10011", "11100"}
            End Get
        End Property

        Private Function initLookup() As Integer()
            Dim table As Integer() = New Integer(255) {}

            For i As Integer = 0 To table.Length - 1
                table(i) = -1
            Next

            For i As Integer = 0 To AminoAcids.Length - 1
                table(AscW(AminoAcids(i))) = i
            Next

            Return table
        End Function

        ''' <summary>返回标准氨基酸在 <see cref="AminoAcids"/> 中的 0-based 索引；非标准残基返回 -1。</summary>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function IndexOf(residue As Char) As Integer
            Dim code As Integer = AscW(residue)

            If code < 0 OrElse code >= lookup.Length Then
                Return -1
            Else
                Return lookup(code)
            End If
        End Function

        ''' <summary>根据残基处理策略返回字母表大小：<c>SkipWindow</c> 为 20，<c>UnknownBin</c> 为 21。</summary>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function AlphabetSize(policy As UnknownResiduePolicy) As Integer
            Return If(policy = UnknownResiduePolicy.UnknownBin, StandardCount + 1, StandardCount)
        End Function

        ''' <summary>计算 alpha^k，并在超出 Int32 范围时抛出异常。</summary>
        Public Function Power(alpha As Integer, k As Integer) As Integer
            If k < 0 OrElse alpha < 1 Then
                Throw New ArgumentException($"Invalid gapped k-mer alphabet/weight pair: alpha={alpha}, k={k}!")
            End If

            Dim value As Double = Math.Pow(alpha, k)

            If value > Integer.MaxValue Then
                Throw New ArgumentException(
                    $"gapped k-mer feature space {alpha}^{k} exceeds Int32 range; please use a smaller weight k or a reduced alphabet!")
            End If

            Return CInt(value)
        End Function

        ''' <summary>计算单个 mask 的词表/特征空间大小 |Σ|^k。</summary>
        Public Function VocabularySize(mask As String,
                                       Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow) As Integer
            Return Power(AlphabetSize(policy), GappedKSeq.Weight(mask))
        End Function

        ''' <summary>计算多个 mask 拼接后的总特征维度 Σ|Σ|^k。</summary>
        Public Function FeatureDimension(masks As IEnumerable(Of String),
                                         Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow) As Integer
            Dim maskList As String() = ValidateMasks(masks)
            Dim total As Long = 0

            For Each mask As String In maskList
                total += CLng(VocabularySize(mask, policy))
            Next

            If total > Integer.MaxValue Then
                Throw New ArgumentException("Total gapped k-mer feature dimension exceeds Int32 range!")
            End If

            Return CInt(total)
        End Function

        ''' <summary>校验 0/1 mask 列表；传入 Nothing 时使用 <see cref="DefaultMasks"/>。</summary>
        Public Function ValidateMasks(masks As IEnumerable(Of String)) As String()
            If masks Is Nothing Then
                Return DefaultMasks
            End If

            Dim list As String() = masks.ToArray()

            If list.Length = 0 Then
                Throw New ArgumentException("At least one gapped k-mer mask is required!", NameOf(masks))
            End If

            For Each mask As String In list
                If Not GappedKSeq.ValidateMask(mask) Then
                    Throw New ArgumentException($"Invalid gapped k-mer mask template: '{mask}'!", NameOf(masks))
                End If
            Next

            Return list
        End Function

        ''' <summary>
        ''' 清洗序列：转大写、剔除空白与非字母字符，并可选将 B/Z 近似为 D/E。
        ''' </summary>
        Public Function NormalizeSequence(sequence As String, Optional approximateAmbiguous As Boolean = False) As String
            If String.IsNullOrEmpty(sequence) Then
                Return String.Empty
            End If

            Dim buffer As New StringBuilder(sequence.Length)

            For Each c As Char In sequence.ToUpperInvariant()
                If c >= "A"c AndAlso c <= "Z"c Then
                    If approximateAmbiguous Then
                        If c = "B"c Then
                            c = "D"c
                        ElseIf c = "Z"c Then
                            c = "E"c
                        End If
                    End If

                    Call buffer.Append(c)
                End If
            Next

            Return buffer.ToString()
        End Function

        ''' <summary>
        ''' 按 mask 采样位置将窗口内的 k 个残基编码为 |Σ| 进制整数。
        ''' 若窗口含非标准残基且策略为 <see cref="UnknownResiduePolicy.SkipWindow"/>，返回 False。
        ''' </summary>
        Public Function TrySampleCode(residues As String,
                                      start As Integer,
                                      sampleIndex As Integer(),
                                      policy As UnknownResiduePolicy,
                                      ByRef code As Integer) As Boolean
            Dim alpha As Integer = AlphabetSize(policy)

            code = 0

            For j As Integer = 0 To sampleIndex.Length - 1
                Dim idx As Integer = IndexOf(residues(start + sampleIndex(j)))

                If idx < 0 Then
                    If policy = UnknownResiduePolicy.SkipWindow Then
                        Return False
                    End If

                    idx = UnknownIndex
                End If

                code = code * alpha + idx
            Next

            Return True
        End Function

        ''' <summary>读取 FASTA 文件中的全部序列对象。</summary>
        Public Function ReadFasta(path As String) As FastaSeq()
            Dim fasta As FastaFile = FastaFile.Read(path, strict:=False)
            Return fasta.ToArray()
        End Function

    End Module

    ''' <summary>
    ''' 方案 A：全局 gapped k-mer 计数向量（gkm-SVM 风格，适合 MLP / 线性模型）。
    ''' </summary>
    ''' <remarks>
    ''' 维度为 Σ_masks |Σ|^k，输出向量按 mask 顺序拼接；默认做 <c>log1p(count / max(L-w+1, 1))</c> 长度归一化，
    ''' 使特征与序列长度无关。蛋白序列不需要反向互补处理。
    ''' </remarks>
    Public Module GappedCountVectorizer

        ''' <summary>生成各特征维度的列名，格式为 <c>mask:code</c>。</summary>
        Public Function FeatureNames(Optional masks As IEnumerable(Of String) = Nothing,
                                     Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow) As String()
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim names As New List(Of String)

            For Each mask As String In maskList
                Dim size As Integer = GappedKmerAlphabet.VocabularySize(mask, policy)

                For code As Integer = 0 To size - 1
                    names.Add($"{mask}:{code}")
                Next
            Next

            Return names.ToArray()
        End Function

        ''' <summary>计算单条氨基酸序列的全局 gapped k-mer 计数向量。</summary>
        ''' <param name="sequence">蛋白氨基酸序列。</param>
        ''' <param name="masks">0/1 采样模板集合；为 Nothing 时使用 k=3、span=5 的 4 个推荐 mask。</param>
        ''' <param name="normalize">是否执行 <c>log1p</c> 长度归一化。</param>
        ''' <param name="policy">非标准残基处理策略。</param>
        ''' <param name="approximateAmbiguous">是否将 B/Z 近似映射为 D/E。</param>
        Public Function GappedCountVector(sequence As String,
                                          Optional masks As IEnumerable(Of String) = Nothing,
                                          Optional normalize As Boolean = True,
                                          Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                          Optional approximateAmbiguous As Boolean = False) As Double()
            Dim maskList As String() = GappedKmerAlphabet.ValidateMasks(masks)
            Dim residues As String = GappedKmerAlphabet.NormalizeSequence(sequence, approximateAmbiguous)
            Dim chunks As New List(Of Double())(maskList.Length)
            Dim total As Integer = 0

            For Each mask As String In maskList
                Dim sampleIndex As Integer() = GappedKSeq.GetSampleIndex(mask)
                Dim w As Integer = mask.Length
                Dim n As Integer = Math.Max(residues.Length - w + 1, 0)
                Dim vec As Double() = New Double(GappedKmerAlphabet.Power(
                    GappedKmerAlphabet.AlphabetSize(policy), sampleIndex.Length) - 1) {}

                For i As Integer = 0 To n - 1
                    Dim code As Integer = 0

                    If GappedKmerAlphabet.TrySampleCode(residues, i, sampleIndex, policy, code) Then
                        vec(code) += 1
                    End If
                Next

                If normalize Then
                    Dim denom As Double = Math.Max(n, 1)

                    For j As Integer = 0 To vec.Length - 1
                        vec(j) = Math.Log(1.0 + vec(j) / denom)
                    Next
                End If

                chunks.Add(vec)
                total += vec.Length
            Next

            Dim feature As Double() = New Double(total - 1) {}
            Dim offset As Integer = 0

            For Each chunk As Double() In chunks
                Call Array.Copy(chunk, 0, feature, offset, chunk.Length)
                offset += chunk.Length
            Next

            Return feature
        End Function

        ''' <summary>计算单条 FASTA 序列的全局 gapped k-mer 计数向量。</summary>
        Public Function GappedCountVector(seq As FastaSeq,
                                          Optional masks As IEnumerable(Of String) = Nothing,
                                          Optional normalize As Boolean = True,
                                          Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                          Optional approximateAmbiguous As Boolean = False) As Double()
            Return GappedCountVector(seq.SequenceData, masks, normalize, policy, approximateAmbiguous)
        End Function

        ''' <summary>读取 FASTA 文件并生成以序列标题为键的计数向量字典。</summary>
        Public Function EncodeFasta(path As String,
                                    Optional masks As IEnumerable(Of String) = Nothing,
                                    Optional normalize As Boolean = True,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, Double())
            Return EncodeFasta(GappedKmerAlphabet.ReadFasta(path), masks, normalize, policy, approximateAmbiguous)
        End Function

        ''' <summary>将一组 FASTA 序列编码为以序列标题为键的计数向量字典。</summary>
        Public Function EncodeFasta(seqs As IEnumerable(Of FastaSeq),
                                    Optional masks As IEnumerable(Of String) = Nothing,
                                    Optional normalize As Boolean = True,
                                    Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                    Optional approximateAmbiguous As Boolean = False) As Dictionary(Of String, Double())
            Dim result As New Dictionary(Of String, Double())(StringComparer.Ordinal)

            For Each seq As FastaSeq In seqs
                result(seq.Title) = GappedCountVector(seq.SequenceData, masks, normalize, policy, approximateAmbiguous)
            Next

            Return result
        End Function

        ''' <summary>将一组 FASTA 序列编码为 R 风格 DataFrame（行=序列，列=各 mask 的 gapped k-mer 特征）。</summary>
        Public Function EncodeDataFrame(seqs As IEnumerable(Of FastaSeq),
                                        Optional masks As IEnumerable(Of String) = Nothing,
                                        Optional normalize As Boolean = True,
                                        Optional policy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow,
                                        Optional approximateAmbiguous As Boolean = False) As DataFrame
            Dim encoded As Dictionary(Of String, Double()) =
                EncodeFasta(seqs, masks, normalize, policy, approximateAmbiguous)
            Dim names As String() = encoded.Keys.ToArray
            Dim matrix As Double()() = names.Select(Function(id) encoded(id)).ToArray
            Dim colNames As String() = FeatureNames(masks, policy)
            Dim df As New DataFrame With {
                .rownames = names
            }

            For j As Integer = 0 To colNames.Length - 1
                Dim col As Integer = j
                Call df.add(colNames(col), matrix.Select(Function(row) row(col)).ToArray)
            Next

            Return df
        End Function

    End Module

End Namespace
