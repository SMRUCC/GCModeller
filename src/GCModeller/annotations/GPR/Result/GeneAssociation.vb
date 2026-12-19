Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.Math.Statistics.Linq

''' <summary>
''' 一个基因的全部基因-反应关联结果
''' </summary>
Public Class GeneAssociation : Implements INamedValue

    Public Property GeneId As String Implements INamedValue.Key

    ''' <summary>
    ''' 反应编号 -&gt; 打分结果
    ''' </summary>
    Public Property Reactions As New Dictionary(Of String, ScoredReaction)(StringComparer.OrdinalIgnoreCase)

    ''' <summary>
    ''' 该基因携带、但在参考反应网络中找不到任何对应反应的 EC 编号。
    ''' 
    ''' 这些 EC 编号以独立字段保存，不会被伪装成反应编号写入 <see cref="Reactions"/>，
    ''' 从而保证结果表中的反应编号始终是真实的反应标识。
    ''' </summary>
    Public Property UnmappedECNumbers As String() = New String() {}

    ''' <summary>
    ''' 关联的反应条目总数
    ''' </summary>
    Public ReadOnly Property GPRLinks As Integer
        Get
            Return Reactions.Count
        End Get
    End Property

    ''' <summary>
    ''' 已映射到真实反应的关联条目数
    ''' </summary>
    Public ReadOnly Property MappedLinks As Integer
        Get
            Return Reactions.Values.Where(Function(r) Not r.Unmapped).Count()
        End Get
    End Property

    Public ReadOnly Property MeanScore As Double
        Get
            If Reactions.Count = 0 Then Return 0
            Return Reactions.Values.Average(Function(a) a.Score)
        End Get
    End Property

    Public ReadOnly Property MedianScore As Double
        Get
            If Reactions.Count = 0 Then Return 0
            Return Reactions.Values.Select(Function(a) a.Score).Median
        End Get
    End Property

    Public ReadOnly Property MaxScore As Double
        Get
            If Reactions.Count = 0 Then Return 0
            Return Reactions.Values.Max(Function(a) a.Score)
        End Get
    End Property

    ''' <summary>
    ''' 高于该基因平均分的关联（按分数降序）
    ''' </summary>
    Public ReadOnly Property TopGPRLinks As String()
        Get
            If Reactions.Count = 0 Then Return New String() {}

            Dim cutoff As Double = MeanScore

            Return Reactions.Values _
                .Where(Function(r) Not r.Unmapped AndAlso r.Score >= cutoff) _
                .OrderByDescending(Function(r) r.Score) _
                .Select(Function(r) r.Id) _
                .ToArray
        End Get
    End Property

    ''' <summary>
    ''' 该基因出现过的全部证据类型
    ''' </summary>
    Public ReadOnly Property EvidenceKinds As String()
        Get
            Return Reactions.Values _
                .SelectMany(Function(r) r.EvidenceKinds) _
                .Distinct() _
                .OrderBy(Function(x) x) _
                .ToArray
        End Get
    End Property

    Public Overrides Function ToString() As String
        Return $"{GeneId} - [{Reactions.Count}] {String.Join(", ", Reactions.Keys)}"
    End Function

End Class
