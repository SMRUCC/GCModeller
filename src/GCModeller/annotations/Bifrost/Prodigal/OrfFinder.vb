#Region "Microsoft.VisualBasic::1493be44443bc9ac0702ad104322e506, annotations\Bifrost\Prodigal\OrfFinder.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 187
    '    Code Lines: 129 (68.98%)
    ' Comment Lines: 36 (19.25%)
    '    - Xml Docs: 50.00%
    ' 
    '   Blank Lines: 22 (11.76%)
    '     File Size: 8.62 KB


    ' Class OrfFinder
    ' 
    '     Constructor: (+1 Overloads) Sub New
    ' 
    '     Function: FindOrfs
    ' 
    '     Sub: ConvertReverseStrandCoords, FindOrfsOnStrand
    ' 
    ' /********************************************************************************/

#End Region


Imports SMRUCC.genomics.SequenceModel.FASTA

' ========================================================================
' ORF查找器 - 六框翻译找所有候选ORF
' ========================================================================

''' <summary>
''' 在六框翻译中查找所有候选ORF
''' 核心思路：对每个阅读框，先找所有终止密码子位置，再在每个终止-终止区间内
''' 查找所有可能的起始密码子，生成多个候选ORF（同一终止密码子，不同起始密码子）
''' </summary>
Public Class OrfFinder

    ''' <summary>最小ORF长度（核苷酸数），默认90nt=30aa</summary>
    Private _minOrfLength As Integer

    ''' <summary>允许的起始密码子列表</summary>
    Private _startCodons As String()

    Public Sub New(Optional minOrfLength As Integer = 90)
        _minOrfLength = minOrfLength
        _startCodons = {"ATG", "GTG", "TTG"}
    End Sub

    ''' <summary>
    ''' 在一条序列上查找所有候选ORF
    ''' </summary>
    Public Function FindOrfs(fastaSeq As FastaSeq) As List(Of CandidateORF)
        Dim orfs As New List(Of CandidateORF)()
        Dim seq = fastaSeq.SequenceData

        If String.IsNullOrEmpty(seq) OrElse seq.Length < 6 Then Return orfs
        Dim seqId = fastaSeq.locus_tag
        Dim upperSeq = seq.ToUpperInvariant()

        ' 正向链（阅读框0, 1, 2）
        FindOrfsOnStrand(upperSeq, seqId, "+"c, orfs)

        ' 反向链
        Dim rcSeq = SequenceUtils.ReverseComplement(upperSeq)
        FindOrfsOnStrand(rcSeq, seqId, "-"c, orfs)

        ' 转换反向链ORF的坐标到原始序列坐标系
        For Each orf In orfs
            If orf.Strand = "-"c Then
                ConvertReverseStrandCoords(orf, upperSeq.Length)
            End If
        Next

        Return orfs
    End Function

    <System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>
    Private Shared Function IsStopCodonAt(seq As String, i As Integer) As Boolean
        Dim c0 As Char = seq(i)
        Dim c1 As Char = seq(i + 1)
        Dim c2 As Char = seq(i + 2)

        If c0 <> "T"c Then Return False
        If c1 = "A"c Then Return c2 = "A"c OrElse c2 = "G"c
        If c1 = "G"c Then Return c2 = "A"c
        Return False
    End Function

    <System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)>
    Private Shared Function IsStartCodonAt(seq As String, i As Integer) As Boolean
        Dim c0 As Char = seq(i)
        Dim c1 As Char = seq(i + 1)
        Dim c2 As Char = seq(i + 2)

        If c1 <> "T"c OrElse c2 <> "G"c Then Return False
        Return c0 = "A"c OrElse c0 = "G"c OrElse c0 = "T"c
    End Function

    Private Shared Function StripTerminalStop(aa As String) As String
        If aa.Length > 0 AndAlso aa(aa.Length - 1) = "*"c Then
            Return aa.Substring(0, aa.Length - 1)
        End If
        Return aa
    End Function

    ''' <summary>
    ''' 在单条链上查找ORF
    ''' 算法：对每个阅读框，先定位所有终止密码子，再在每个终止-终止区间内
    ''' 查找所有起始密码子，为每个起始-终止对生成一个候选ORF
    ''' </summary>
    Private Sub FindOrfsOnStrand(seq As String, seqId As String, strand As Char, orfs As List(Of CandidateORF))
        Dim seqLen As Integer = seq.Length

        For frame As Integer = 0 To 2
            ' 第一步：收集该阅读框内所有终止密码子的位置
            Dim stopPositions As New List(Of Integer)

            For i As Integer = frame To seqLen - 3 Step 3
                If IsStopCodonAt(seq, i) Then
                    stopPositions.Add(i)
                End If
            Next

            ' 第二步：在每个终止-终止区间内查找起始密码子
            Dim regionStart As Integer = frame  ' 区间起始（上一个终止密码子之后，或序列开头）

            For Each stopPos In stopPositions
                ' 在 [regionStart, stopPos) 范围内查找所有起始密码子
                For i As Integer = regionStart To stopPos - 3 Step 3
                    If IsStartCodonAt(seq, i) Then
                        ' 找到一个起始密码子，生成候选ORF
                        Dim orfLen = stopPos + 3 - i
                        If orfLen >= _minOrfLength Then
                            Dim orfSeq = seq.Substring(i, orfLen)
                            Dim aaSeq = StripTerminalStop(SequenceUtils.Translate(orfSeq))

                            Dim orf As New CandidateORF With {
                                .SeqId = seqId,
                                .RawStart = i,
                                .RawEnd = stopPos + 2,
                                .Start = i + 1,  ' 暂用0-based+1，反向链后面会转换
                                .[End] = stopPos + 3,
                                .Strand = strand,
                                .Frame = frame,
                                .StartCodon = seq.Substring(i, 3),
                                .StopCodon = seq.Substring(stopPos, 3),
                                .Length = orfLen,
                                .NtSequence = orfSeq,
                                .AaSequence = aaSeq
                            }
                            orfs.Add(orf)
                        End If
                    End If
                Next

                regionStart = stopPos + 3
            Next

            ' 第三步：处理序列末尾的边缘ORF（无终止密码子）
            If regionStart <= seqLen - 3 Then
                For i As Integer = regionStart To seqLen - 3 Step 3
                    If IsStartCodonAt(seq, i) Then
                        Dim orfLen = seqLen - i
                        If orfLen >= _minOrfLength Then
                            Dim orfSeq = seq.Substring(i)
                            Dim aaSeq = StripTerminalStop(SequenceUtils.Translate(orfSeq))

                            Dim orf As New CandidateORF With {
                                .SeqId = seqId,
                                .RawStart = i,
                                .RawEnd = seqLen - 1,
                                .Start = i + 1,
                                .[End] = seqLen,
                                .Strand = strand,
                                .Frame = frame,
                                .StartCodon = seq.Substring(i, 3),
                                .StopCodon = "---",
                                .Length = orfLen,
                                .NtSequence = orfSeq,
                                .AaSequence = aaSeq,
                                .PartialType = "3'"  ' 3'端截断
                            }
                            orfs.Add(orf)
                        End If
                    End If
                Next
            End If

            ' 第四步：处理序列开头的边缘ORF（5'端截断，无起始密码子）
            ' 在第一个终止密码子之前，可能存在没有起始密码子的部分ORF
            If stopPositions.Count > 0 Then
                Dim firstStop = stopPositions(0)
                Dim partialLen = firstStop + 3 - frame
                If partialLen >= _minOrfLength Then
                    Dim partialOrfSeq = seq.Substring(frame, partialLen)
                    Dim aaSeq = StripTerminalStop(SequenceUtils.Translate(partialOrfSeq))
                    If aaSeq.Length > 10 Then  ' 至少10个氨基酸
                        Dim orf As New CandidateORF With {
                            .SeqId = seqId,
                            .RawStart = frame,
                            .RawEnd = firstStop + 2,
                            .Start = frame + 1,
                            .[End] = firstStop + 3,
                            .Strand = strand,
                            .Frame = frame,
                            .StartCodon = ">>>",  ' 边缘标记
                            .StopCodon = seq.Substring(firstStop, 3),
                            .Length = partialLen,
                            .NtSequence = partialOrfSeq,
                            .AaSequence = aaSeq,
                            .PartialType = "5'"  ' 5'端截断
                        }
                        orfs.Add(orf)
                    End If
                End If
            End If
        Next
    End Sub

    ''' <summary>
    ''' 将反向链ORF的坐标从反向互补链坐标转换为原始序列坐标
    ''' </summary>
    Private Sub ConvertReverseStrandCoords(orf As CandidateORF, seqLen As Integer)
        ' 反向链上：RawStart/RawEnd 为反向互补链中的 0-based 起止下标
        ' 原始序列 1-based 位置 = seqLen - rcIndex
        Dim origStart = seqLen - orf.RawEnd
        Dim origEnd = seqLen - orf.RawStart
        orf.Start = origStart
        orf.[End] = origEnd
    End Sub

End Class

