#Region "Microsoft.VisualBasic::b042084b208256c6c06d88f844c742ab, annotations\Bifrost\Prodigal\TrainingEngine.vb"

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

    '   Total Lines: 130
    '    Code Lines: 63 (48.46%)
    ' Comment Lines: 39 (30.00%)
    '    - Xml Docs: 51.28%
    ' 
    '   Blank Lines: 28 (21.54%)
    '     File Size: 5.25 KB


    ' Class TrainingEngine
    ' 
    '     Function: SelectTrainingGenes, Train
    ' 
    ' /********************************************************************************/

#End Region


' ========================================================================
' 无监督训练引擎
' ========================================================================

Imports SMRUCC.genomics.SequenceModel.FASTA

''' <summary>
''' 无监督训练引擎
''' 从输入序列本身学习统计特征，不需要外接训练集。
''' 
''' 训练流程：
''' 1. 使用默认参数做一次快速预测
''' 2. 根据预测到的"高置信度"基因，估计编码区/非编码区统计量
''' 3. 重新构建编码模型和起始位点模型
''' 4. 用新模型重新打分和预测
''' 5. 迭代直到模型参数和基因预测结果稳定
''' </summary>
Public Class TrainingEngine

    ''' <summary>最大训练迭代次数</summary>
    Private Const MaxIterations As Integer = 5

    ''' <summary>收敛阈值（基因数量变化）</summary>
    Private Const ConvergenceThreshold As Integer = 5

    ''' <summary>训练用最小基因数</summary>
    Private Const MinTrainingGenes As Integer = 20

    ''' <summary>
    ''' 执行无监督训练，生成训练模型
    ''' </summary>
    Public Shared Function Train(sequences As IReadOnlyCollection(Of FastaSeq)) As TrainingModel
        Return ProdigalPort.TrainFromSequences(sequences)
    End Function

    ''' <summary>
    ''' 选择用于训练的高置信度基因
    ''' 策略：选择得分在上半部分的基因，且长度>120bp
    ''' </summary>
    Private Shared Function SelectTrainingGenes(genes As List(Of CandidateORF),
                                                  sequences As IReadOnlyCollection(Of FastaSeq)) As List(Of CandidateORF)
        ' 按总得分降序排序
        Dim sorted = genes.OrderByDescending(Function(g) g.TotalScore).ToList()

        ' 选择上半部分且长度>120bp的基因
        Dim cutoff = Math.Max(MinTrainingGenes, sorted.Count \ 2)
        Dim trainingGenes = sorted.Take(cutoff).Where(Function(g) g.Length >= 120).ToList()

        ' 如果还不够，降低标准
        If trainingGenes.Count < MinTrainingGenes Then
            trainingGenes = sorted.Where(Function(g) g.Length >= 90).Take(MinTrainingGenes).ToList()
        End If

        Return trainingGenes
    End Function

End Class

