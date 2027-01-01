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

        Public Overrides Function GetHashCode() As Integer
            Return If(seq Is Nothing, 0, CInt(KSeq.CalculateDirectQuaternaryHashCode(seq)))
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
        ''' Generates the canonical form of the gapped k-mer. 
        ''' (生成 gapped k-mer 的规范化形式: 取正向形式与反向互补形式中字典序较小的那一个)
        ''' </summary>
        ''' <param name="seq_str">The target sequence context.</param>
        ''' <param name="mask">the 0/1 sampling mask template. (0/1 采样模板, 例如 "11011")</param>
        ''' <returns></returns>
        ''' <remarks>
        ''' 对于反向互补的处理: 取样自反向互补序列窗口的 gapped k-mer 恰好是正向 gapped k-mer 的反向互补串,
        ''' 因此这里只需要对取样的结果字符串做一次反向互补, 然后取字典序较小的形式作为规范化结果。
        ''' </remarks>
        Public Shared Iterator Function CanonicalKmers(seq_str As String, mask As String) As IEnumerable(Of String)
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
        ''' (对取样的 gapped k-mer 字符串做反向互补, 仅适用于 DNA 序列字符: A, T, G, C, U, N)
        ''' </summary>
        ''' <param name="kmer"></param>
        ''' <returns></returns>
        Public Shared Function ReverseComplement(kmer As String) As String
            If kmer Is Nothing OrElse kmer.Length = 0 Then
                Return kmer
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
            Select Case base
                Case "A"c : Return "T"c
                Case "T"c : Return "A"c
                Case "G"c : Return "C"c
                Case "C"c : Return "G"c
                Case "U"c : Return "A"c
                Case Else : Return "N"c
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
