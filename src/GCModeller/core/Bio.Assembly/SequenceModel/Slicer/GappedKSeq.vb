Imports System.Runtime.CompilerServices
Imports System.Xml.Serialization
Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace SequenceModel.Slicer

    ''' <summary>
    ''' Gapped / Spaced k-mer sequence model.
    ''' </summary>
    ''' <remarks>
    ''' gapped k-mer(间隔 k-mer, 也叫 spaced k-mer / spaced seed): 
    ''' 使用一个 0/1 模板(mask)从序列中隔位取样, 取出 weight 个字符拼接为一个特征。
    ''' 连续 k-mer 是模板全为 1 的特例。哈希空间大小只取决于 weight(4^weight), 
    ''' 而 span 决定了上下文长度。
    '''
    ''' Reference: Ma, Tromp &amp; Li (2002). PatternHunter: faster and more sensitive homology search. Bioinformatics.
    ''' </remarks>
    Public Class GappedKSeq : Inherits ISequenceBuilder

        ''' <summary>
        ''' the gapped kmer sequence data(按 mask 模板取样得到的 weight 个字符)
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property seq As String

        ''' <summary>
        ''' location of the left(取样窗口在序列上的起始位置, 1-based)
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property location As Integer

        ''' <summary>
        ''' the 0/1 mask template for sampling.
        ''' (0/1 采样模板: "1"表示采样该位置, "0"表示跳过该位置)
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property mask As String

        Public Overrides Function GetSequenceData() As String
            Return seq
        End Function

        ''' <summary>
        ''' Get the hash code of this gapped kmer.
        ''' (计算当前 gapped k-mer 的哈希值: 
        ''' DNA/RNA 序列使用四进制哈希以保持与 <see cref="KSeq"/> 相同的哈希空间;
        ''' 蛋白序列等其他字母表则回退为通用的字符串哈希)
        ''' </summary>
        ''' <returns></returns>
        Public Overrides Function GetHashCode() As Integer
            If seq Is Nothing Then
                Return 0
            ElseIf IsDNA(seq) Then
                Return CInt(KSeq.CalculateDirectQuaternaryHashCode(seq))
            Else
                ' 蛋白序列等其他字母表: 回退为通用字符串哈希
                Return seq.ToUpperInvariant().GetHashCode()
            End If
        End Function

        Public Overrides Function ToString() As String
            Return If(Name, $"{GetSequenceData()} [{mask}]")
        End Function

        ''' <summary>
        ''' Get the weight of the given mask template, 
        ''' that is the number of the sampled character position. (模板中 1 的个数, 即采样的字符数量 k)
        ''' </summary>
        ''' <param name="mask"></param>
        ''' <returns></returns>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Shared Function Weight(mask As String) As Integer
            Dim count As Integer = 0

            For Each c As Char In mask
                If c = "1"c Then
                    count += 1
                End If
            Next

            Return count
        End Function

        ''' <summary>
        ''' Get the span of the given mask template. (模板的跨度 w, 即模板字符串的长度)
        ''' </summary>
        ''' <param name="mask"></param>
        ''' <returns></returns>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Shared Function Span(mask As String) As Integer
            Return mask.Length
        End Function

        ''' <summary>
        ''' Check the given mask template data is valid or not.
        ''' (mask 模板只应该包含 0/1 两种字符, 并且至少包含一个采样位点 1)
        ''' </summary>
        ''' <param name="mask"></param>
        ''' <returns></returns>
        Public Shared Function ValidateMask(mask As String) As Boolean
            If mask Is Nothing OrElse mask.Length = 0 Then
                Return False
            Else
                For Each c As Char In mask
                    If c <> "0"c AndAlso c <> "1"c Then
                        Return False
                    End If
                Next

                ' 至少需要包含一个采样位点
                Return mask.IndexOf("1"c) >= 0
            End If
        End Function

        ''' <summary>
        ''' Create a random spaced seed mask template. 
        ''' (生成一个随机的间隔种子模板, 1 的分布尽量均匀, 类似 PatternHunter 的种子形状)
        ''' </summary>
        ''' <param name="span">the mask span length. (模板跨度 w)</param>
        ''' <param name="weight">the number of sampled position. (采样权重 k, 应该满足 k &lt;= span)</param>
        ''' <param name="rng">A external random number generator.</param>
        ''' <returns></returns>
        Public Shared Function CreateSpacedSeed(span As Integer, weight As Integer, Optional rng As Random = Nothing) As String
            If rng Is Nothing Then
                rng = New Random
            End If

            If weight < 1 OrElse weight > span Then
                Throw New ArgumentException($"Invalid span/weight pair: span={span}, weight={weight}!")
            End If

            ' 均匀分布思想: 先按等间隔放置, 再随机打乱
            Dim buf As Char() = New Char(span - 1) {}
            Dim stepSize As Double = span / CDbl(weight)

            For i As Integer = 0 To weight - 1
                Dim pos As Integer = Math.Min(span - 1, CInt(Math.Floor(i * stepSize)))
                buf(pos) = "1"c
            Next

            ' 剩余的未放置位置填补为 0
            For i As Integer = 0 To span - 1
                If buf(i) = Nothing Then
                    buf(i) = "0"c
                End If
            Next

            ' Fisher-Yates shuffle: 打乱 1 的位置
            For i As Integer = span - 1 To 1 Step -1
                Dim j As Integer = rng.Next(i + 1)
                Dim tmp As Char = buf(i)
                buf(i) = buf(j)
                buf(j) = tmp
            Next

            Return New String(buf)
        End Function

        ''' <summary>
        ''' Generates the gapped k-mer from the given mask template.
        ''' (按照 0/1 模板从序列中隔位取样, 生成 gapped/spaced k-mer)
        ''' </summary>
        ''' <param name="seq_str">The target sequence context.</param>
        ''' <param name="mask">the 0/1 sampling mask template. (0/1 采样模板, 例如 "11011")</param>
        ''' <returns>
        ''' 每一个窗口的 gapped k-mer 特征字符串, 窗口数量为 ``seq_str.Length - mask.Length + 1``。
        ''' </returns>
        Public Shared Iterator Function KmerSpans(seq_str As String, mask As String) As IEnumerable(Of String)
            Dim sampleIndex As Integer() = GetSampleIndex(mask)
            Dim w As Integer = mask.Length
            Dim buffer As Char() = New Char(sampleIndex.Length - 1) {}

            For i As Integer = 0 To seq_str.Length - w
                For j As Integer = 0 To sampleIndex.Length - 1
                    buffer(j) = seq_str(i + sampleIndex(j))
                Next

                Yield New String(buffer)
            Next
        End Function

        ''' <summary>
        ''' Generates the gapped k-mer sequence model from the given mask template.
        ''' (按照 0/1 模板从序列中隔位取样, 生成 gapped/spaced k-mer 序列模型对象)
        ''' </summary>
        ''' <param name="seq_str">The target sequence context.</param>
        ''' <param name="mask">the 0/1 sampling mask template. (0/1 采样模板, 例如 "11011")</param>
        ''' <returns></returns>
        Public Shared Iterator Function Kmers(seq_str As String, mask As String) As IEnumerable(Of GappedKSeq)
            Dim sampleIndex As Integer() = GetSampleIndex(mask)
            Dim w As Integer = mask.Length
            Dim buffer As Char() = New Char(sampleIndex.Length - 1) {}

            For i As Integer = 0 To seq_str.Length - w
                For j As Integer = 0 To sampleIndex.Length - 1
                    buffer(j) = seq_str(i + sampleIndex(j))
                Next

                Yield New GappedKSeq With {
                    .seq = New String(buffer),
                    .location = i + 1,
                    .mask = mask
                }
            Next
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Shared Function Kmers(seq As ISequenceProvider, mask As String) As IEnumerable(Of GappedKSeq)
            Return Kmers(seq.GetSequenceData, mask)
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Shared Iterator Function Kmers(seq As IFastaProvider, mask As String) As IEnumerable(Of GappedKSeq)
            Dim title As String = seq.title

            For Each kmer As GappedKSeq In Kmers(seq_str:=seq.GetSequenceData, mask:=mask)
                kmer.Name = title
                Yield kmer
            Next
        End Function

        ''' <summary>
        ''' Check the given sequence context is a DNA/RNA sequence or not.
        ''' (判断输入序列是否属于 DNA/RNA 字母表: 仅包含 A, T, U, G, C 以及模糊碱基 N, R, Y 等 IUPAC 字符)
        ''' </summary>
        ''' <param name="seq_str"></param>
        ''' <returns></returns>
        ''' <remarks>
        ''' 蛋白序列等非核酸字母表将返回 False。
        ''' </remarks>
        Public Shared Function IsDNA(seq_str As String) As Boolean
            If seq_str Is Nothing OrElse seq_str.Length = 0 Then
                Return False
            End If

            For Each c As Char In seq_str.ToUpperInvariant()
                If Not NucleotideLetters.Contains(c) Then
                    Return False
                End If
            Next

            Return True
        End Function

        ' 核酸字母表(DNA/RNA + IUPAC 模糊碱基)
        Private Shared ReadOnly NucleotideLetters As Char() = {
            "A"c, "T"c, "U"c, "G"c, "C"c,
            "R"c, "Y"c, "S"c, "W"c, "K"c, "M"c,
            "B"c, "D"c, "H"c, "V"c, "N"c, "-"c
        }

        ''' <summary>
        ''' Generates the canonical form of the gapped k-mer. 
        ''' (生成 gapped k-mer 的规范化形式: 取正向形式与反向互补形式中字典序较小的那一个)
        ''' </summary>
        ''' <param name="seq_str">The target sequence context.</param>
        ''' <param name="mask">the 0/1 sampling mask template. (0/1 采样模板, 例如 "11011")</param>
        ''' <returns></returns>
        ''' <remarks>
        ''' 对于反向互补的处理: 取样自反向互补序列窗口的 gapped k-mer 恰好是正向 gapped k-mer 的反向互补串,
        ''' 因此这里只需要对取样的结果字符串做一次反向互补, 然后取字典序较小的形式作为规范化结果。
        ''' 
        ''' 注意: 本方法仅适用于 DNA/RNA 序列。蛋白序列不存在反向互补的概念,
        ''' 对蛋白序列请直接使用 <see cref="KmerSpans"/> 或者 <see cref="Kmers(String, String)"/> 方法。
        ''' </remarks>
        Public Shared Iterator Function CanonicalKmers(seq_str As String, mask As String) As IEnumerable(Of String)
            If Not IsDNA(seq_str) Then
                Throw New NotSupportedException(
                    $"CanonicalKmers is only available for DNA/RNA sequence, " &
                    $"but the given sequence context is a protein sequence or contains invalid characters. " &
                    $"For protein sequence, please use the {NameOf(KmerSpans)} or {NameOf(Kmers)} method instead!")
            End If
            Dim sampleIndex As Integer() = GetSampleIndex(mask)
            Dim w As Integer = mask.Length
            Dim buffer As Char() = New Char(sampleIndex.Length - 1) {}

            For i As Integer = 0 To seq_str.Length - w
                For j As Integer = 0 To sampleIndex.Length - 1
                    buffer(j) = seq_str(i + sampleIndex(j))
                Next

                Dim forward As String = New String(buffer)
                Dim reverse As String = ReverseComplement(forward)

                Yield If(String.Compare(forward, reverse) < 0, forward, reverse)
            Next
        End Function

        ''' <summary>
        ''' Reverse complement of the sampled gapped k-mer string.
        ''' (对取样的 gapped k-mer 字符串做反向互补, 仅适用于 DNA/RNA 序列)
        ''' </summary>
        ''' <param name="kmer"></param>
        ''' <returns></returns>
        ''' <remarks>
        ''' 蛋白序列不存在反向互补的概念: 如果输入的字符串中包含非核酸字符,
        ''' 将会抛出 <see cref="NotSupportedException"/> 异常。
        ''' </remarks>
        Public Shared Function ReverseComplement(kmer As String) As String
            If kmer Is Nothing OrElse kmer.Length = 0 Then
                Return kmer
            ElseIf Not IsDNA(kmer) Then
                Throw New NotSupportedException(
                    $"ReverseComplement is only available for DNA/RNA sequence, " &
                    $"but the given gapped kmer '{kmer}' is sampled from a protein sequence!")
            Else
                Dim buf As Char() = New Char(kmer.Length - 1) {}
                Dim n As Integer = kmer.Length

                For i As Integer = 0 To n - 1
                    buf(i) = Complement(kmer(n - i - 1))
                Next

                Return New String(buf)
            End If
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Private Shared Function Complement(base As Char) As Char
            Select Case Char.ToUpperInvariant(base)
                Case "A"c : Return "T"c
                Case "T"c, "U"c : Return "A"c
                Case "G"c : Return "C"c
                Case "C"c : Return "G"c
                Case Else
                    ' IUPAC 模糊碱基以及 gap 字符等: 返回其反向互补约定或统一返回 N
                    Return "N"c
            End Select
        End Function

        ''' <summary>
        ''' Parse the 0/1 mask template as the 0-based sampled position index array.
        ''' (将 0/1 模板解析为采样位置的 0-based 索引数组)
        ''' </summary>
        ''' <param name="mask"></param>
        ''' <returns></returns>
        Public Shared Function GetSampleIndex(mask As String) As Integer()
            If Not ValidateMask(mask) Then
                Throw New ArgumentException($"Invalid gapped kmer mask template: '{mask}'!")
            End If

            Dim sampleIndex As New List(Of Integer)

            For i As Integer = 0 To mask.Length - 1
                If mask(i) = "1"c Then
                    sampleIndex.Add(i)
                End If
            Next

            Return sampleIndex.ToArray
        End Function
    End Class
End Namespace
