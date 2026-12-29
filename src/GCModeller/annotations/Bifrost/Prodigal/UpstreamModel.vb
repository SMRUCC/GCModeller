#Region "Microsoft.VisualBasic::4e293d982d116b1860afe08841ce1a53, annotations\Bifrost\Prodigal\UpstreamModel.vb"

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

    '   Total Lines: 53
    '    Code Lines: 30 (56.60%)
    ' Comment Lines: 13 (24.53%)
    '    - Xml Docs: 61.54%
    ' 
    '   Blank Lines: 10 (18.87%)
    '     File Size: 1.93 KB


    ' Class UpstreamModel
    ' 
    '     Function: ComputeUpstreamScore
    ' 
    ' /********************************************************************************/

#End Region


' ========================================================================
' 上游序列评分
' ========================================================================

''' <summary>
''' 上游序列评分（uscore）
''' 评估起始密码子上游的序列特征，如A/T丰富度（典型原核启动子区域）
''' </summary>
Public Class UpstreamModel

    ''' <summary>
    ''' 计算上游序列得分
    ''' 原核生物启动子上游通常有A/T丰富的-10区和-35区
    ''' </summary>
    Public Shared Function ComputeUpstreamScore(orf As CandidateORF, fullSequence As String) As Double
        If String.IsNullOrEmpty(fullSequence) Then Return 0.0

        Dim upstream As String

        If orf.Strand = "-"c Then
            ' 反向链：上游位于原始序列中基因末端(End)之后，取其反向互补
            Dim afterEnd As Integer = orf.[End]
            If afterEnd < 0 OrElse afterEnd >= fullSequence.Length Then Return 0.0
            Dim len = Math.Min(30, fullSequence.Length - afterEnd)
            If len < 5 Then Return 0.0
            upstream = SequenceUtils.ReverseComplement(fullSequence.Substring(afterEnd, len))
        Else
            Dim start0 As Integer = orf.Start - 1
            Dim from As Integer = Math.Max(0, start0 - 30)
            Dim len = start0 - from
            If len < 5 Then Return 0.0
            upstream = fullSequence.Substring(from, len)
        End If

        ' 计算A/T含量（启动子区域通常A/T丰富）
        Dim atCount As Integer = 0
        For i As Integer = 0 To upstream.Length - 1
            Dim b As Integer = SequenceUtils.BaseIndex(upstream(i))
            If b = 0 OrElse b = 3 Then atCount += 1
        Next
        Dim atFreq = CDbl(atCount) / upstream.Length

        ' A/T丰富度得分：AT频率>0.6时给正分
        Dim uscore As Double = (atFreq - 0.5) * 4.0
        Return Math.Max(-2.0, Math.Min(2.0, uscore))
    End Function

End Class

