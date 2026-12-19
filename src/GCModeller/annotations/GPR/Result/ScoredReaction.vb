Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.Linq

''' <summary>
''' 一条"基因 -&gt; 反应"关联的打分结果。
''' 
''' 除了最终分数之外，还保留了推导出该分数的全部 <see cref="Evidences"/>，
''' 因此结果表可以直接展示"评分依据"，任何异常分数都可以被追溯。
''' </summary>
Public Class ScoredReaction : Implements INamedValue

    Public Property Id As String Implements INamedValue.Key

    ''' <summary>
    ''' 聚合后的置信分数，取值 [0, <see cref="GPRParameters.ScoreCap"/>]
    ''' </summary>
    Public Property Score As Double

    ''' <summary>
    ''' 该条目是否为"未映射 EC"的占位标记
    ''' </summary>
    Public Property Unmapped As Boolean = False

    ''' <summary>
    ''' 推导出 <see cref="Score"/> 的全部证据
    ''' </summary>
    Public Property Evidences As New List(Of AssociationEvidence)

    ''' <summary>
    ''' 证据类型的去重列表
    ''' </summary>
    Public ReadOnly Property EvidenceKinds As String()
        Get
            If Evidences Is Nothing Then Return New String() {}
            Return Evidences.Select(Function(e) e.Kind.ToString).Distinct().OrderBy(Function(x) x).ToArray
        End Get
    End Property

    ''' <summary>
    ''' 证据来源摘要，例如 ``DirectEC+OperonContext``
    ''' </summary>
    Public ReadOnly Property EvidenceSummary As String
        Get
            Return Evidences.Summarize()
        End Get
    End Property

    ''' <summary>
    ''' 证据来源的详细描述，例如 ``OperonContext(1.000x0.650) &lt;- g02 (2.7.1.1)``
    ''' </summary>
    Public ReadOnly Property EvidenceDetail As String
        Get
            Return Evidences.Describe()
        End Get
    End Property

    ''' <summary>
    ''' 置信等级：high / medium / low / unmapped
    ''' </summary>
    Public ReadOnly Property ConfidenceLevel As String
        Get
            If Unmapped Then Return "unmapped"
            If Score >= 0.8 Then Return "high"
            If Score >= 0.5 Then Return "medium"
            Return "low"
        End Get
    End Property

    Public Overrides Function ToString() As String
        Return $"{Id}: {Score.ToString("F4")} [{EvidenceSummary}]"
    End Function

End Class

