#Region "Microsoft.VisualBasic::f3441ed68e6eb3cef8f75c1519fe1cfd, annotations\Bifrost\Prodigal\RbsModel.vb"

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

    '   Total Lines: 264
    '    Code Lines: 182 (68.94%)
    ' Comment Lines: 47 (17.80%)
    '    - Xml Docs: 55.32%
    ' 
    '   Blank Lines: 35 (13.26%)
    '     File Size: 10.07 KB


    ' Class RbsModel
    ' 
    '     Function: BaseToIndex, ComputeRbsScore, ComputeSpacingScore
    ' 
    '     Sub: BuildModel, BuildRbsPwm
    ' 
    ' /********************************************************************************/

#End Region

Imports SMRUCC.genomics.SequenceModel.FASTA

' ========================================================================
' RBS（Shine-Dalgarno）检测模型
' ========================================================================

''' <summary>
''' RBS检测模型
''' 在起始密码子上游搜索Shine-Dalgarno序列（如AGGAGG、GGAGG等），
''' 并基于位置权重矩阵（PWM）和间距评分来计算RBS得分（rscore）
''' </summary>
Public Class RbsModel

    ''' <summary>RBS搜索窗口：起始密码子上游的最大距离</summary>
    Private Const UpstreamWindow As Integer = 20

    ''' <summary>RBS搜索窗口：起始密码子上游的最小距离</summary>
    Private Const MinSpacing As Integer = 4

    ''' <summary>预定义的SD模体及其权重</summary>
    Private Shared ReadOnly SdMotifs As New Dictionary(Of String, Double) From {
        {"AGGAGG", 10.0},
        {"AGGAG", 7.0},
        {"GGAGG", 7.0},
        {"GGAG", 5.0},
        {"GAGG", 5.0},
        {"AGGA", 5.0},
        {"AGG", 3.0},
        {"GAG", 3.0},
        {"GGG", 2.0},
        {"GAAGGAG", 12.0},
        {"GGAGGT", 8.0},
        {"AGGAGT", 8.0}
    }

    ''' <summary>
    ''' 从训练基因构建RBS模型
    ''' 统计起始密码子上游的SD模体频率，更新模体得分
    ''' </summary>
    Public Shared Sub BuildModel(model As TrainingModel, sequences As IEnumerable(Of FastaSeq),
                                  trainingOrfs As List(Of CandidateORF))
        ' 构建序列索引以便快速查找上游序列
        Dim seqDict As New Dictionary(Of String, String)
        For Each seq As FastaSeq In sequences
            seqDict(seq.locus_tag) = seq.SequenceData
        Next

        ' 统计各SD模体在上游出现的次数
        Dim motifCounts As New Dictionary(Of String, Integer)
        For Each motif In SdMotifs.Keys
            motifCounts(motif) = 0
        Next
        Dim totalMotifHits As Integer = 0

        ' 统计间距分布
        Dim spacingCounts(UpstreamWindow) As Integer

        For Each orf In trainingOrfs
            Dim seq As String = Nothing
            If Not seqDict.TryGetValue(orf.SeqId, seq) Then Continue For

            Dim upstream = GetUpstreamSequence(orf, seq, UpstreamWindow)
            If upstream.Length < MinSpacing Then Continue For

            Dim upstreamLen = upstream.Length

            ' 在上游序列中搜索SD模体
            Dim bestMotif As String = ""
            Dim bestSpacing As Integer = 0
            Dim bestScore As Double = 0

            For Each kv In SdMotifs
                Dim motif = kv.Key
                Dim baseScore = kv.Value
                Dim pos = upstream.LastIndexOf(motif)
                If pos >= 0 Then
                    Dim spacing = upstreamLen - pos - motif.Length
                    If spacing >= MinSpacing - 1 AndAlso spacing <= 15 Then
                        ' 间距评分：最优间距约5-10bp
                        Dim spacingScore = ComputeSpacingScore(spacing)
                        Dim totalScore = baseScore * spacingScore
                        If totalScore > bestScore Then
                            bestScore = totalScore
                            bestMotif = motif
                            bestSpacing = spacing
                        End If
                    End If
                End If
            Next

            If bestMotif <> "" Then
                If motifCounts.ContainsKey(bestMotif) Then
                    motifCounts(bestMotif) += 1
                Else
                    motifCounts(bestMotif) = 1
                End If
                totalMotifHits += 1
                If bestSpacing >= 0 AndAlso bestSpacing <= UpstreamWindow Then
                    spacingCounts(bestSpacing) += 1
                End If
            End If
        Next

        ' 更新RBS模体得分
        model.RbsMotifs = motifCounts.Keys.ToArray
        model.RbsMotifScores.Clear()
        If totalMotifHits > 0 Then
            For Each kv In motifCounts
                model.RbsMotifScores(kv.Key) = CDbl(kv.Value) / totalMotifHits
            Next
        Else
            ' 使用默认得分
            For Each kv In SdMotifs
                model.RbsMotifScores(kv.Key) = kv.Value / SdMotifs.Values.Sum()
            Next
        End If

        ' 构建RBS PWM（6个位置，4种碱基）
        BuildRbsPwm(model, trainingOrfs, seqDict)
    End Sub

    ''' <summary>
    ''' 提取ORF起始密码子上游的序列（按基因转录方向），返回大写序列。
    ''' 对于正向链基因，上游位于起始位置之前；对于反向链基因，上游位于
    ''' 原序列中基因末端(End)之后，并取其反向互补。
    ''' </summary>
    Private Shared Function GetUpstreamSequence(orf As CandidateORF, seq As String, window As Integer) As String
        If String.IsNullOrEmpty(seq) Then Return ""

        If orf.Strand = "-"c Then
            ' orf.End 为原始序列上的 1-based 末端，其下一个碱基的 0-based 下标正好等于 orf.End
            Dim afterEnd As Integer = orf.[End]
            If afterEnd >= seq.Length OrElse afterEnd < 0 Then Return ""
            Dim len = Math.Min(window, seq.Length - afterEnd)
            If len <= 0 Then Return ""
            Return SequenceUtils.ReverseComplement(seq.Substring(afterEnd, len))
        Else
            ' orf.Start 为原始序列上的 1-based 起始位置
            Dim start0 As Integer = orf.Start - 1
            If start0 <= 0 Then Return ""
            Dim from As Integer = Math.Max(0, start0 - window)
            Dim len = start0 - from
            If len <= 0 Then Return ""
            Return seq.Substring(from, len).ToUpperInvariant()
        End If
    End Function

    ''' <summary>
    ''' 构建RBS位置权重矩阵
    ''' </summary>
    Private Shared Sub BuildRbsPwm(model As TrainingModel, trainingOrfs As List(Of CandidateORF),
                                    seqDict As Dictionary(Of String, String))
        ' 初始化PWM计数
        Dim pwmCounts(5, 3) As Double  ' 6个位置，ACGT
        For i As Integer = 0 To 5
            For j As Integer = 0 To 3
                pwmCounts(i, j) = 1.0  ' 伪计数
            Next
        Next

        For Each orf In trainingOrfs
            Dim seq As String = Nothing
            If Not seqDict.TryGetValue(orf.SeqId, seq) Then Continue For

            ' 取起始密码子上游7-12bp的6个位置作为RBS窗口
            Dim upstream = GetUpstreamSequence(orf, seq, 12)
            If upstream.Length < 12 Then Continue For

            Dim offset = upstream.Length - 12

            For pos As Integer = 0 To 5
                Dim baseIdx = BaseToIndex(upstream(offset + pos))
                If baseIdx >= 0 Then
                    pwmCounts(pos, baseIdx) += 1
                End If
            Next
        Next

        ' 转换为频率
        For i As Integer = 0 To 5
            Dim total = 0.0
            For j As Integer = 0 To 3
                total += pwmCounts(i, j)
            Next
            For j As Integer = 0 To 3
                model.RbsPwm(i, j) = pwmCounts(i, j) / total
            Next
        Next
    End Sub

    ''' <summary>
    ''' 计算一个ORF的RBS得分（rscore）
    ''' 在起始密码子上游搜索SD模体，返回最佳匹配的得分
    ''' </summary>
    Public Shared Function ComputeRbsScore(orf As CandidateORF, fullSequence As String,
                                           model As TrainingModel) As Double
        If String.IsNullOrEmpty(fullSequence) Then Return 0.0

        Dim upstream = GetUpstreamSequence(orf, fullSequence, UpstreamWindow)
        If upstream.Length < MinSpacing Then
            orf.RbsMotif = "None"
            orf.RbsSpacing = 0
            Return 0.0
        End If

        Dim upstreamLen = upstream.Length

        ' 搜索最佳SD模体
        Dim bestScore As Double = 0.0
        Dim bestMotif As String = ""
        Dim bestSpacing As Integer = 0
        Dim hasTrainedMotifs As Boolean = model IsNot Nothing AndAlso model.RbsMotifScores.Count > 0

        For Each kv In SdMotifs
            Dim motif = kv.Key
            Dim baseScore = kv.Value
            Dim pos = upstream.LastIndexOf(motif)
            If pos >= 0 Then
                Dim spacing = upstreamLen - pos - motif.Length
                If spacing >= MinSpacing - 1 AndAlso spacing <= 15 Then
                    Dim spacingScore = ComputeSpacingScore(spacing)
                    ' 如果有训练好的模体频率，使用相对于均匀分布的比例作为权重
                    Dim motifFreq As Double = 1.0
                    If hasTrainedMotifs Then
                        Dim freq As Double = 0
                        If model.RbsMotifScores.TryGetValue(motif, freq) Then
                            motifFreq = freq * SdMotifs.Count
                            If motifFreq > 2.0 Then motifFreq = 2.0
                        Else
                            motifFreq = 0
                        End If
                    End If
                    Dim totalScore = baseScore * spacingScore * motifFreq
                    If totalScore > bestScore Then
                        bestScore = totalScore
                        bestMotif = motif
                        bestSpacing = spacing
                    End If
                End If
            End If
        Next

        ' 归一化得分
        Dim normalizedScore = Math.Min(bestScore / 20.0, 5.0)  ' 上限5分

        orf.RbsMotif = If(bestMotif = "", "None", bestMotif)
        orf.RbsSpacing = bestSpacing

        Return normalizedScore
    End Function

    ''' <summary>
    ''' 计算间距得分
    ''' 最优间距约5-9bp，偏离越多得分越低
    ''' </summary>
    Private Shared Function ComputeSpacingScore(spacing As Integer) As Double
        ' 使用高斯函数：最优间距=7，标准差=3
        Dim optimalSpacing As Double = 7.0
        Dim sigma As Double = 3.0
        Dim diff = spacing - optimalSpacing
        Return Math.Exp(-(diff * diff) / (2 * sigma * sigma))
    End Function

    ''' <summary>
    ''' 碱基转索引：A=0, C=1, G=2, T=3
    ''' </summary>
    Private Shared Function BaseToIndex(c As Char) As Integer
        Return SequenceUtils.BaseIndex(c)
    End Function

End Class

