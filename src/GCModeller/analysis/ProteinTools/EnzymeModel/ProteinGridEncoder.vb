Imports System.Linq
Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace Kcat

    ''' <summary>
    ''' 把任意长度的蛋白质氨基酸序列编码为固定尺寸的二维「氨基酸距离矩阵」。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 编码流程：先把序列等分成 <c>GridSize</c> 个片段（片段数不超过残基数量），
    ''' 每个片段计算一个残基描述子向量（20 维氨基酸组成 + 5 维理化性质），
    ''' 再计算片段之间的欧氏距离得到距离矩阵，同时计算余弦相似度得到第二个通道。
    ''' 由于片段顺序与序列顺序一致，该矩阵保留了序列的全局排布信息，同时尺寸固定，适合 2D 卷积。
    ''' </para>
    ''' <para>
    ''' 输出为扁平 <see cref="Double"/> 数组，顺序为 <c>(row, col, channel)</c>，
    ''' 与 <c>DataBlock</c> 的 channel-last 内存布局 <c>index = (SX*y + x)*Depth + depth</c> 一致。
    ''' </para>
    ''' </remarks>
    Public Class ProteinGridEncoder

        ''' <summary>标准氨基酸字母表，与下面的理化性质表一一对应。</summary>
        Public Shared ReadOnly AminoAcids As Char() = "ARNDCQEGHILKMFPSTWYV".ToCharArray()

        ''' <summary>Kyte-Doolittle 疏水指数。</summary>
        Private Shared ReadOnly Hydrophobicity As Double() =
            New Double() {1.8, -4.5, -3.5, -3.5, 2.5, -3.5, -3.5, -0.4, -3.2, 4.5, 3.8, -3.9, 1.9, 2.8, -1.6, -0.8, -0.7, -0.9, -1.3, 4.2}

        ''' <summary>残基体积（Zamyatnin, A^3）。</summary>
        Private Shared ReadOnly ResidueVolume As Double() =
            New Double() {88.6, 173.4, 114.1, 111.1, 108.5, 143.8, 138.4, 60.1, 153.2, 166.7, 166.7, 168.6, 162.9, 189.9, 112.7, 89.0, 116.1, 227.8, 193.6, 140.0}

        ''' <summary>Grantham 极性指数。</summary>
        Private Shared ReadOnly Polarity As Double() =
            New Double() {8.1, 10.5, 11.6, 13.0, 5.5, 10.5, 12.3, 9.0, 10.4, 5.2, 4.9, 11.3, 5.7, 5.2, 8.0, 9.2, 8.6, 5.4, 6.2, 5.9}

        ''' <summary>生理 pH 下的形式电荷。</summary>
        Private Shared ReadOnly ResidueCharge As Double() =
            New Double() {0, 1, 0, -1, 0, 0, -1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0}

        ''' <summary>是否芳香族残基。</summary>
        Private Shared ReadOnly Aromaticity As Double() =
            New Double() {0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0}

        ''' <summary>理化性质描述子的维度。</summary>
        Public Const PhysChemDimension As Integer = 5

        ''' <summary>每个片段的描述子总维度：20 维组成 + 5 维理化性质。</summary>
        Public Const DescriptorDimension As Integer = 25

        ''' <summary>编码参数。</summary>
        Public ReadOnly Property Options As ProteinMatrixOptions

        ''' <summary>输出矩阵的边长。</summary>
        Public ReadOnly Property GridSize As Integer
            Get
                Return Options.GridSize
            End Get
        End Property

        ''' <summary>输出的通道数量。</summary>
        Public ReadOnly Property ChannelCount As Integer
            Get
                Return Options.ChannelCount
            End Get
        End Property

        ''' <summary>创建一个蛋白序列编码器。</summary>
        ''' <param name="options">编码参数；为空时使用默认参数。</param>
        Public Sub New(Optional options As ProteinMatrixOptions = Nothing)
            Me.Options = If(options, New ProteinMatrixOptions())
        End Sub

        ''' <summary>
        ''' 把一条蛋白质序列编码为扁平的距离矩阵张量。
        ''' </summary>
        ''' <param name="sequence">氨基酸序列，允许包含换行、空白、数字等噪声字符。</param>
        ''' <returns>长度为 <c>GridSize * GridSize * ChannelCount</c> 的扁平数组。</returns>
        Public Function Encode(sequence As String) As Double()
            Dim residues As Char() = cleanSequence(sequence)
            Dim grid As Integer = GridSize
            Dim size As Integer = grid * grid * ChannelCount
            Dim flat As Double() = New Double(size - 1) {}

            If residues.Length = 0 Then
                ' 无有效残基：距离通道填 1（最远），相似度通道填 0
                For i As Integer = 0 To size - 1
                    flat(i) = If(i Mod ChannelCount = 0, 1.0, 0.0)
                Next

                Return flat
            End If

            Dim bins As Integer = Math.Min(grid, residues.Length)
            Dim descriptors As Double()() = New Double(bins - 1)() {}

            For b As Integer = 0 To bins - 1
                Dim start As Integer = b * residues.Length \ bins
                Dim [end] As Integer = (b + 1) * residues.Length \ bins

                If [end] <= start Then [end] = start + 1

                descriptors(b) = segmentDescriptor(residues, start, Math.Min([end], residues.Length))
            Next

            Dim distance As Double(,) = New Double(bins - 1, bins - 1) {}
            Dim maxDistance As Double = 0

            For i As Integer = 0 To bins - 1
                For j As Integer = i To bins - 1
                    Dim d As Double = euclidean(descriptors(i), descriptors(j))

                    distance(i, j) = d
                    distance(j, i) = d

                    If d > maxDistance Then maxDistance = d
                Next
            Next

            Dim scale As Double = If(maxDistance > 0.000000001, 1.0 / maxDistance, 0.0)

            For row As Integer = 0 To grid - 1
                For col As Integer = 0 To grid - 1
                    Dim dval As Double
                    Dim sval As Double

                    If row < bins AndAlso col < bins Then
                        dval = distance(row, col) * scale
                        sval = cosine(descriptors(row), descriptors(col))
                    Else
                        dval = 1.0
                        sval = 0.0
                    End If

                    Dim ix As Integer = (grid * row + col) * ChannelCount

                    flat(ix) = clamp01(dval)
                    flat(ix + 1) = clamp01(sval)
                Next
            Next

            Return flat
        End Function

        ''' <summary>
        ''' 把一条蛋白质序列编码为指定通道的二维矩阵，便于调试与可视化检查。
        ''' </summary>
        ''' <param name="sequence">氨基酸序列。</param>
        ''' <param name="channel">通道下标：0 为距离通道，1 为组成相似度通道。</param>
        ''' <returns>形状为 [GridSize, GridSize] 的二维矩阵。</returns>
        Public Function EncodeMatrix(sequence As String, Optional channel As Integer = 0) As Double(,)
            Dim flat As Double() = Encode(sequence)
            Dim grid As Integer = GridSize
            Dim m As Double(,) = New Double(grid - 1, grid - 1) {}

            For row As Integer = 0 To grid - 1
                For col As Integer = 0 To grid - 1
                    m(row, col) = flat((grid * row + col) * ChannelCount + channel)
                Next
            Next

            Return m
        End Function

        ''' <summary>
        ''' 读取一个 fasta 文件并把其中的全部序列编码为距离矩阵。
        ''' </summary>
        ''' <param name="path">fasta 文件路径。</param>
        ''' <returns>以序列标题为键、编码矩阵为值的字典。</returns>
        Public Function EncodeFastaFile(path As String) As Dictionary(Of String, Double())
            Dim result As New Dictionary(Of String, Double())(StringComparer.Ordinal)
            Dim fasta As FastaFile = FastaFile.Read(path, strict:=False)

            For Each seq As FastaSeq In fasta
                If String.IsNullOrWhiteSpace(seq.Title) Then Continue For

                result(seq.Title) = Encode(seq.SequenceData)
            Next

            Return result
        End Function

        ''' <summary>
        ''' 计算一个序列片段的描述子向量。
        ''' </summary>
        ''' <param name="residues">清理之后的残基序列。</param>
        ''' <param name="start">片段起始下标（包含）。</param>
        ''' <param name="[end]">片段结束下标（不包含）。</param>
        ''' <returns>长度为 <see cref="DescriptorDimension"/> 的描述子向量。</returns>
        Private Function segmentDescriptor(residues As Char(), start As Integer, [end] As Integer) As Double()
            Dim descriptor As Double() = New Double(DescriptorDimension - 1) {}
            Dim counts As Double() = New Double(AminoAcids.Length - 1) {}
            Dim known As Integer = 0
            Dim physchem As Double() = New Double(PhysChemDimension - 1) {}

            For i As Integer = start To [end] - 1
                Dim index As Integer = Array.IndexOf(AminoAcids, residues(i))

                If index < 0 Then Continue For

                counts(index) += 1
                physchem(0) += (Hydrophobicity(index) + 4.5) / 9.0
                physchem(1) += (ResidueVolume(index) - 60.0) / 168.0
                physchem(2) += (Polarity(index) - 4.9) / 8.1
                physchem(3) += (ResidueCharge(index) + 1.0) / 2.0
                physchem(4) += Aromaticity(index)

                known += 1
            Next

            If known = 0 Then Return descriptor

            For i As Integer = 0 To counts.Length - 1
                descriptor(i) = counts(i) / known * Options.CompositionWeight
            Next

            For i As Integer = 0 To PhysChemDimension - 1
                descriptor(AminoAcids.Length + i) = physchem(i) / known * Options.PhysChemWeight
            Next

            Return descriptor
        End Function

        ''' <summary>剔除空白、数字、间隙等非字母字符，并统一转为大写。</summary>
        Private Shared Function cleanSequence(sequence As String) As Char()
            If String.IsNullOrEmpty(sequence) Then Return New Char() {}

            Dim buffer As New List(Of Char)(sequence.Length)

            For Each c As Char In sequence.ToUpperInvariant()
                If c >= "A"c AndAlso c <= "Z"c Then
                    buffer.Add(c)
                End If
            Next

            Return buffer.ToArray()
        End Function

        Private Shared Function euclidean(a As Double(), b As Double()) As Double
            Dim sum As Double = 0

            For i As Integer = 0 To a.Length - 1
                Dim d As Double = a(i) - b(i)

                sum += d * d
            Next

            Return Math.Sqrt(sum)
        End Function

        Private Shared Function cosine(a As Double(), b As Double()) As Double
            Dim dot As Double = 0
            Dim na As Double = 0
            Dim nb As Double = 0

            For i As Integer = 0 To a.Length - 1
                dot += a(i) * b(i)
                na += a(i) * a(i)
                nb += b(i) * b(i)
            Next

            If na <= 0.000000001 OrElse nb <= 0.000000001 Then Return 0

            Return dot / (Math.Sqrt(na) * Math.Sqrt(nb))
        End Function

        Private Shared Function clamp01(v As Double) As Double
            If Double.IsNaN(v) Then Return 0
            If v < 0 Then Return 0
            If v > 1 Then Return 1

            Return v
        End Function

    End Class

End Namespace
