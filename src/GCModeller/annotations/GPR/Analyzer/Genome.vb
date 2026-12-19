
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.ContextModel

''' <summary>
''' 基因组上下文 + 基因-反应关联结果的统一容器。
''' 
''' <see cref="MetabolicNetwork"/>、反应到基因的反向索引以及直接证据种子集合，
''' 全部由 <see cref="RebuildNetwork"/> / <see cref="SetSeedReactions"/> 这两个统一入口维护，
''' 避免出现"算法内部使用一份数据、对外输出另一份数据"的不一致问题。
''' </summary>
Public Class Genome : Inherits GenomeContext(Of GeneTable)

    ''' <summary>
    ''' 基因编号 -&gt; 关联结果
    ''' </summary>
    Public Property MetabolicNetwork As New Dictionary(Of String, GeneAssociation)(StringComparer.OrdinalIgnoreCase)

    ''' <summary>
    ''' 反应编号 -&gt; 支持该反应的基因编号（O(1) 反向索引）
    ''' </summary>
    Private ReadOnly reaction2genes As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)

    ''' <summary>
    ''' 基因编号 -&gt; 该基因的直接证据反应编号
    ''' </summary>
    Private ReadOnly gene2seed As New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)

    ''' <summary>
    ''' 
    ''' </summary>
    ''' <param name="genome"></param>
    ''' <param name="name"></param>
    ''' <remarks>
    ''' impute <paramref name="genome"/> context data has been sorted by left in asc order
    ''' </remarks>
    Public Sub New(genome As IEnumerable(Of GeneTable), Optional name As String = "unnamed")
        MyBase.New(genome, name)
    End Sub

    ''' <summary>
    ''' 登记每个基因的"直接证据"反应集合，供后续阶段（共表达推断等）查询使用。
    ''' 
    ''' 必须在阶段 1 结束之后立即调用，否则共表达等跨基因证据会因为网络为空而完全失效。
    ''' </summary>
    Public Sub SetSeedReactions(seeds As Dictionary(Of String, String()))
        gene2seed.Clear()

        If seeds Is Nothing Then Return

        For Each item As KeyValuePair(Of String, String()) In seeds
            gene2seed(item.Key) = If(item.Value, New String() {})
        Next
    End Sub

    ''' <summary>
    ''' 获取某个基因的直接证据反应集合
    ''' </summary>
    Public Function GetSeedReactions(geneId As String) As String()
        Dim seeds As String() = Nothing
        If String.IsNullOrEmpty(geneId) Then Return New String() {}
        If gene2seed.TryGetValue(geneId, seeds) Then Return seeds

        Return New String() {}
    End Function

    ''' <summary>
    ''' 统一物化入口：同时重建正向关联表与"反应 -&gt; 基因"的反向索引
    ''' </summary>
    Public Sub RebuildNetwork(associations As IEnumerable(Of GeneAssociation))
        MetabolicNetwork.Clear()
        reaction2genes.Clear()

        If associations Is Nothing Then Return

        For Each association As GeneAssociation In associations
            If association Is Nothing OrElse String.IsNullOrEmpty(association.GeneId) Then Continue For

            MetabolicNetwork(association.GeneId) = association

            For Each reaction As ScoredReaction In association.Reactions.Values
                If reaction.Unmapped Then Continue For

                If Not reaction2genes.ContainsKey(reaction.Id) Then
                    reaction2genes(reaction.Id) = New List(Of String)
                End If

                Dim owners As List(Of String) = reaction2genes(reaction.Id)
                If Not owners.Contains(association.GeneId) Then owners.Add(association.GeneId)
            Next
        Next
    End Sub

    ''' <summary>
    ''' 获取某个基因的关联结果
    ''' </summary>
    Public Function GetGeneAssociation(geneId As String) As GeneAssociation
        Dim result As GeneAssociation = Nothing
        If String.IsNullOrEmpty(geneId) Then Return Nothing
        If MetabolicNetwork.TryGetValue(geneId, result) Then Return result

        Return Nothing
    End Function

    ''' <summary>
    ''' 获取某个基因关联的反应打分结果
    ''' </summary>
    Public Function GetGeneReactions(geneId As String) As IEnumerable(Of ScoredReaction)
        Dim association As GeneAssociation = GetGeneAssociation(geneId)
        If association Is Nothing Then Return New ScoredReaction() {}

        Return association.Reactions.Values
    End Function

    ''' <summary>
    ''' 获取支持某个反应的全部基因（基于反向索引，O(1) 命中）
    ''' </summary>
    Public Iterator Function GetGenesForReaction(id As String) As IEnumerable(Of GeneTable)
        Dim owners As List(Of String) = Nothing
        If String.IsNullOrEmpty(id) Then Return
        If Not reaction2genes.TryGetValue(id, owners) Then Return

        For Each geneId As String In owners
            Dim gene As GeneTable = Me(geneId)
            If gene IsNot Nothing Then Yield gene
        Next
    End Function

End Class
