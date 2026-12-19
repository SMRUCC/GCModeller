Imports System.Diagnostics
Imports System.Globalization
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Data.Trinity
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.ComponentModel.EquaionModel.DefaultTypes
Imports SMRUCC.genomics.MetabolicModel

''' <summary>
''' 一条"反应 -> 直接下游反应"的邻接关系
''' </summary>
Public Class ReactionLink

    ''' <summary>
    ''' 下游反应编号
    ''' </summary>
    Public Property ReactionID As String

    ''' <summary>
    ''' 上下游之间的化学覆盖率，即共享化合物数目 / max(上游产物数, 下游底物数)，取值 (0, 1]
    ''' </summary>
    Public Property Coverage As Double

    Public Overrides Function ToString() As String
        Return $"{ReactionID} ({Coverage.ToString("F2")})"
    End Function

End Class

''' <summary>
''' 参考代谢网络的倒排索引。
''' 
''' 该对象在构造时一次性完成全部索引构建，之后下游算法不再需要线性扫描：
''' 
''' + <see cref="ECtoReactions"/>：EC 编号 -&gt; 反应
''' + <see cref="ReactionIndex"/>：反应编号 -&gt; 反应（覆盖全部反应，包含没有 EC 编号的反应）
''' + <see cref="ReactionToPathways"/> / <see cref="PathwayReactions"/>：反应与通路的双向映射
''' + <see cref="SubstrateToReactions"/> / <see cref="ProductToReactions"/>：化合物 -&gt; 反应
''' + <see cref="ReactionNeighbours"/>：反应 -&gt; 化学上直接相邻的下游反应
''' </summary>
Public Class ContextIndices

    ''' <summary>
    ''' EC 编号 -&gt; 携带该 EC 编号的反应集合
    ''' </summary>
    Public Property ECtoReactions As Dictionary(Of String, List(Of MetabolicReaction))
    ''' <summary>
    ''' 反应编号 -&gt; 该反应所属的通路集合
    ''' </summary>
    Public Property ReactionToPathways As Dictionary(Of String, List(Of Pathway))
    ''' <summary>
    ''' 通路编号 -&gt; 该通路的反应集合
    ''' </summary>
    Public Property PathwayReactions As Dictionary(Of String, List(Of MetabolicReaction))
    ''' <summary>
    ''' 反应编号 -&gt; 反应对象（覆盖全部反应）
    ''' </summary>
    Public Property ReactionIndex As Dictionary(Of String, MetabolicReaction)
    ''' <summary>
    ''' 通路编号 -&gt; 通路对象
    ''' </summary>
    Public Property PathwayIndex As Dictionary(Of String, Pathway)
    ''' <summary>
    ''' 化合物编号 -&gt; 以该化合物为底物的反应集合
    ''' </summary>
    Public Property SubstrateToReactions As Dictionary(Of String, List(Of MetabolicReaction))
    ''' <summary>
    ''' 化合物编号 -&gt; 以该化合物为产物的反应集合
    ''' </summary>
    Public Property ProductToReactions As Dictionary(Of String, List(Of MetabolicReaction))
    ''' <summary>
    ''' 反应编号 -&gt; 化学上直接相邻的下游反应集合
    ''' </summary>
    Public Property ReactionNeighbours As Dictionary(Of String, List(Of ReactionLink))

    ''' <summary>
    ''' 参考通路集合（去重后）
    ''' </summary>
    Public Property Pathways As Pathway()

    Private ReadOnly compoundsByReaction As New Dictionary(Of String, ReactionCompounds)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly pathwayMemberSets As New Dictionary(Of String, HashSet(Of String))(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly pathwayAdjacency As New Dictionary(Of String, Dictionary(Of String, String()))(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly reachability As New Dictionary(Of String, Dictionary(Of String, Integer))(StringComparer.OrdinalIgnoreCase)

    Private NotInheritable Class ReactionCompounds
        Friend ReadOnly Substrates As String()
        Friend ReadOnly Products As String()
        Friend ReadOnly SubstrateSet As HashSet(Of String)
        Friend ReadOnly ProductSet As HashSet(Of String)

        Sub New(reaction As MetabolicReaction)
            Substrates = SafeCompounds(reaction.left)
            Products = SafeCompounds(reaction.right)
            SubstrateSet = New HashSet(Of String)(Substrates, StringComparer.OrdinalIgnoreCase)
            ProductSet = New HashSet(Of String)(Products, StringComparer.OrdinalIgnoreCase)
        End Sub
    End Class

    Public Sub New(pathways As IEnumerable(Of Pathway))
        Me.ECtoReactions = New Dictionary(Of String, List(Of MetabolicReaction))(StringComparer.OrdinalIgnoreCase)
        Me.ReactionToPathways = New Dictionary(Of String, List(Of Pathway))(StringComparer.OrdinalIgnoreCase)
        Me.PathwayReactions = New Dictionary(Of String, List(Of MetabolicReaction))(StringComparer.OrdinalIgnoreCase)
        Me.ReactionIndex = New Dictionary(Of String, MetabolicReaction)(StringComparer.OrdinalIgnoreCase)
        Me.PathwayIndex = New Dictionary(Of String, Pathway)(StringComparer.OrdinalIgnoreCase)
        Me.SubstrateToReactions = New Dictionary(Of String, List(Of MetabolicReaction))(StringComparer.OrdinalIgnoreCase)
        Me.ProductToReactions = New Dictionary(Of String, List(Of MetabolicReaction))(StringComparer.OrdinalIgnoreCase)
        Me.ReactionNeighbours = New Dictionary(Of String, List(Of ReactionLink))(StringComparer.OrdinalIgnoreCase)

        Me.Pathways = BuildIndices(pathways)

        Call $"accept {Me.Pathways.TryCount} metabolic pathway models!".debug
        Call Me.Pathways.Keys.Concatenate.info
    End Sub

    Private Function BuildIndices(pathways As IEnumerable(Of Pathway)) As Pathway()
        Dim watch As Stopwatch = Stopwatch.StartNew()
        Dim accepted As New List(Of Pathway)
        Dim keys As New List(Of String)
        Dim seenPathways As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

        If pathways IsNot Nothing Then
            Call "make pathway index".debug

            For Each pathway As Pathway In pathways
                If pathway Is Nothing Then Continue For

                ' 同一键的通路只登记一次，所有映射都引用同一批规范化反应对象
                Dim key As String = PathwayKey(pathway)
                If String.IsNullOrEmpty(key) Then Continue For
                If Not seenPathways.Add(key) Then Continue For

                Dim rxns As MetabolicReaction() = If(pathway.metabolicNetwork, New MetabolicReaction() {})
                Dim members As New List(Of MetabolicReaction)
                Dim memberIds As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

                For Each rxn As MetabolicReaction In rxns
                    If rxn Is Nothing OrElse String.IsNullOrEmpty(rxn.id) Then Continue For
                    If Not memberIds.Add(rxn.id) Then Continue For

                    Dim canonical As MetabolicReaction = Nothing
                    If Not ReactionIndex.TryGetValue(rxn.id, canonical) Then
                        canonical = rxn
                        ReactionIndex(rxn.id) = canonical
                    End If

                    members.Add(canonical)
                Next

                PathwayIndex(key) = pathway
                PathwayReactions(key) = members
                pathwayMemberSets(key) = memberIds
                accepted.Add(pathway)
                keys.Add(key)
            Next
        End If

        ' 全局倒排索引只遍历唯一反应，避免同一反应随所属通路数重复登记
        For Each reaction As MetabolicReaction In ReactionIndex.Values
            For Each ec As String In SafeECNumbers(reaction)
                Dim bucket As List(Of MetabolicReaction) = Nothing
                If Not ECtoReactions.TryGetValue(ec, bucket) Then
                    bucket = New List(Of MetabolicReaction)
                    ECtoReactions(ec) = bucket
                End If
                bucket.Add(reaction)
            Next

            Dim compounds As ReactionCompounds = CompoundsOf(reaction)

            For Each substrate As String In compounds.Substrates
                Dim bucket As List(Of MetabolicReaction) = Nothing
                If Not SubstrateToReactions.TryGetValue(substrate, bucket) Then
                    bucket = New List(Of MetabolicReaction)
                    SubstrateToReactions(substrate) = bucket
                End If
                bucket.Add(reaction)
            Next

            For Each product As String In compounds.Products
                Dim bucket As List(Of MetabolicReaction) = Nothing
                If Not ProductToReactions.TryGetValue(product, bucket) Then
                    bucket = New List(Of MetabolicReaction)
                    ProductToReactions(product) = bucket
                End If
                bucket.Add(reaction)
            Next
        Next

        For Each key As String In keys
            Dim pathway As Pathway = PathwayIndex(key)

            For Each reaction As MetabolicReaction In PathwayReactions(key)
                Dim pathwaysOfReaction As List(Of Pathway) = Nothing
                If Not ReactionToPathways.TryGetValue(reaction.id, pathwaysOfReaction) Then
                    pathwaysOfReaction = New List(Of Pathway)
                    ReactionToPathways(reaction.id) = pathwaysOfReaction
                End If
                pathwaysOfReaction.Add(pathway)
            Next
        Next

        Call $"pathway index built in {watch.ElapsedMilliseconds} ms.".debug
        Call BuildReactionAdjacency()

        Return accepted.ToArray
    End Function

    Friend Shared Function PathwayKey(pathway As Pathway) As String
        Return If(String.IsNullOrEmpty(pathway.ID), pathway.name, pathway.ID)
    End Function

    Private Function CompoundsOf(reaction As MetabolicReaction) As ReactionCompounds
        Dim compounds As ReactionCompounds = Nothing
        If compoundsByReaction.TryGetValue(reaction.id, compounds) Then Return compounds

        compounds = New ReactionCompounds(reaction)
        compoundsByReaction(reaction.id) = compounds
        Return compounds
    End Function

    ''' <summary>
    ''' 构建"产物即下游底物"的一步反应邻接索引。
    ''' 
    ''' 先按唯一反应预计算底物/产物集合与产物的上游索引，再只枚举共享化合物的候选反应对；
    ''' 同一反应对只计算一次覆盖度，并以字典完成常时间去重。
    ''' </summary>
    Private Sub BuildReactionAdjacency()
        Dim watch As Stopwatch = Stopwatch.StartNew()

        Call "build reaction adjacency.".debug

        Dim linksByUpstream As New Dictionary(Of String, Dictionary(Of String, ReactionLink))(StringComparer.OrdinalIgnoreCase)

        For Each downstream As MetabolicReaction In ReactionIndex.Values
            Dim downCompounds As ReactionCompounds = CompoundsOf(downstream)
            If downCompounds.Substrates.Length = 0 Then Continue For

            ' 多个共享化合物可能指向同一上游，候选集合保证上游只考察一次
            Dim candidates As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For Each substrate As String In downCompounds.Substrates
                Dim producers As List(Of MetabolicReaction) = Nothing
                If Not ProductToReactions.TryGetValue(substrate, producers) Then Continue For

                For Each upstream As MetabolicReaction In producers
                    If String.Equals(upstream.id, downstream.id, StringComparison.OrdinalIgnoreCase) Then Continue For
                    candidates.Add(upstream.id)
                Next
            Next

            For Each upstreamId As String In candidates
                Dim upstream As MetabolicReaction = Nothing
                If Not ReactionIndex.TryGetValue(upstreamId, upstream) Then Continue For

                Dim upCompounds As ReactionCompounds = CompoundsOf(upstream)
                Dim overlapCount As Integer = SharedCompoundCount(upCompounds, downCompounds)
                If overlapCount = 0 Then Continue For

                Dim denominator As Integer = Math.Max(upCompounds.Products.Length, downCompounds.Substrates.Length)
                Dim coverage As Double = If(denominator = 0, 0, CDbl(overlapCount) / denominator)

                Dim links As Dictionary(Of String, ReactionLink) = Nothing
                If Not linksByUpstream.TryGetValue(upstreamId, links) Then
                    links = New Dictionary(Of String, ReactionLink)(StringComparer.OrdinalIgnoreCase)
                    linksByUpstream(upstreamId) = links
                End If

                Dim existing As ReactionLink = Nothing
                If links.TryGetValue(downstream.id, existing) Then
                    If coverage > existing.Coverage Then existing.Coverage = coverage
                Else
                    links(downstream.id) = New ReactionLink With {
                        .ReactionID = downstream.id,
                        .Coverage = coverage
                    }
                End If
            Next
        Next

        For Each item As KeyValuePair(Of String, Dictionary(Of String, ReactionLink)) In linksByUpstream
            ReactionNeighbours(item.Key) = item.Value.Values _
                .OrderBy(Function(link) link.ReactionID, StringComparer.OrdinalIgnoreCase) _
                .ToList()
        Next

        Call $"reaction adjacency built in {watch.ElapsedMilliseconds} ms.".debug
    End Sub

    Private Shared Function SharedCompoundCount(upstream As ReactionCompounds, downstream As ReactionCompounds) As Integer
        Dim count As Integer = 0

        If upstream.Products.Length <= downstream.Substrates.Length Then
            For Each product As String In upstream.Products
                If downstream.SubstrateSet.Contains(product) Then count += 1
            Next
        Else
            For Each substrate As String In downstream.Substrates
                If upstream.ProductSet.Contains(substrate) Then count += 1
            Next
        End If

        Return count
    End Function

    Friend Shared Function SafeECNumbers(rxn As MetabolicReaction) As String()
        If rxn Is Nothing OrElse rxn.ECNumbers Is Nothing Then Return New String() {}
        Return rxn.ECNumbers _
            .Where(Function(ec) Not String.IsNullOrEmpty(ec)) _
            .Select(Function(ec) ec.Trim) _
            .Distinct(StringComparer.OrdinalIgnoreCase) _
            .ToArray
    End Function

    Friend Shared Function SafeCompounds(species As IEnumerable(Of CompoundSpecieReference)) As String()
        If species Is Nothing Then Return New String() {}

        Return species _
            .Where(Function(item) item IsNot Nothing) _
            .Select(Function(item) item.ID) _
            .Where(Function(id) Not String.IsNullOrEmpty(id)) _
            .Distinct(StringComparer.OrdinalIgnoreCase) _
            .ToArray
    End Function

#Region "查询"

    ''' <summary>
    ''' 按 EC 编号查询反应，未命中时返回空集合（不会返回 Nothing）
    ''' </summary>
    Public Function GetReactionsByEC(ec As String) As List(Of MetabolicReaction)
        If String.IsNullOrEmpty(ec) Then Return New List(Of MetabolicReaction)()

        Dim result As List(Of MetabolicReaction) = Nothing
        If ECtoReactions.TryGetValue(ec.Trim, result) Then Return result

        Return New List(Of MetabolicReaction)()
    End Function

    ''' <summary>
    ''' 查询某个反应所属的全部通路
    ''' </summary>
    Public Function GetPathwayForReaction(reaction As MetabolicReaction) As IEnumerable(Of Pathway)
        If reaction Is Nothing Then Return New Pathway() {}
        Return GetPathwaysByReaction(reaction.id)
    End Function

    ''' <summary>
    ''' 按反应编号查询所属通路
    ''' </summary>
    Public Function GetPathwaysByReaction(reactionId As String) As IEnumerable(Of Pathway)
        Dim result As List(Of Pathway) = Nothing
        If String.IsNullOrEmpty(reactionId) Then Return New Pathway() {}
        If ReactionToPathways.TryGetValue(reactionId, result) Then Return result

        Return New Pathway() {}
    End Function

    ''' <summary>
    ''' 按通路编号查询通路对象
    ''' </summary>
    Public Function GetPathwayById(pathwayId As String) As Pathway
        Dim result As Pathway = Nothing
        If String.IsNullOrEmpty(pathwayId) Then Return Nothing
        If PathwayIndex.TryGetValue(pathwayId, result) Then Return result

        Return Nothing
    End Function

    ''' <summary>
    ''' 判断反应是否属于指定的通路
    ''' </summary>
    Public Function IsReactionInPathway(pathwayId As String, reactionId As String) As Boolean
        If String.IsNullOrEmpty(pathwayId) OrElse String.IsNullOrEmpty(reactionId) Then Return False

        Dim scope As HashSet(Of String) = Nothing
        If Not pathwayMemberSets.TryGetValue(pathwayId, scope) Then Return False

        Return scope.Contains(reactionId)
    End Function

    ''' <summary>
    ''' 查找覆盖了输入 EC 集合中"全部" EC 编号的通路。
    ''' 输入为空时不会返回任何通路。
    ''' </summary>
    Public Iterator Function FindCommonPathways(ecNumbers As IEnumerable(Of String)) As IEnumerable(Of Pathway)
        If ecNumbers Is Nothing Then Return

        Dim query As String() = ecNumbers _
            .Where(Function(ec) Not String.IsNullOrEmpty(ec)) _
            .Distinct(StringComparer.OrdinalIgnoreCase) _
            .ToArray

        If query.Length = 0 Then Return

        For Each pathway As Pathway In Pathways
            Dim members As List(Of MetabolicReaction) = Nothing
            Dim key As String = PathwayKey(pathway)

            If Not PathwayReactions.TryGetValue(key, members) Then Continue For

            Dim covered As Boolean = query.All(
                Function(ec)
                    Return members.Any(Function(rxn) SafeECNumbers(rxn).Contains(ec, StringComparer.OrdinalIgnoreCase))
                End Function)

            If covered Then Yield pathway
        Next
    End Function

    ''' <summary>
    ''' 在指定通路内部计算两个反应之间的最短间隔步数（基于"产物即下游底物"的有向邻接）。
    ''' 
    ''' 返回 <c>-1</c> 表示在 <paramref name="maxDepth"/> 步以内不可达。
    ''' </summary>
    Public Function GetReactionGap(pathwayId As String, fromId As String, toId As String, maxDepth As Integer) As Integer
        If String.IsNullOrEmpty(fromId) OrElse String.IsNullOrEmpty(toId) Then Return -1
        If String.Equals(fromId, toId, StringComparison.OrdinalIgnoreCase) Then Return 0
        If maxDepth <= 0 Then Return -1

        Dim scope As HashSet(Of String) = Nothing
        If Not pathwayMemberSets.TryGetValue(pathwayId, scope) Then Return -1
        If Not scope.Contains(fromId) OrElse Not scope.Contains(toId) Then Return -1

        Dim reachable As Dictionary(Of String, Integer) = GetReachability(pathwayId, fromId, maxDepth)
        Dim gap As Integer = 0

        If reachable.TryGetValue(toId, gap) Then Return gap
        Return -1
    End Function

    Private Function GetPathwayAdjacency(pathwayId As String) As Dictionary(Of String, String())
        Dim local As Dictionary(Of String, String()) = Nothing
        If pathwayAdjacency.TryGetValue(pathwayId, local) Then Return local

        local = New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)

        Dim scope As HashSet(Of String) = Nothing
        Dim members As List(Of MetabolicReaction) = Nothing
        If pathwayMemberSets.TryGetValue(pathwayId, scope) AndAlso PathwayReactions.TryGetValue(pathwayId, members) Then
            For Each reaction As MetabolicReaction In members
                Dim links As List(Of ReactionLink) = Nothing
                If Not ReactionNeighbours.TryGetValue(reaction.id, links) Then Continue For

                Dim targets As String() = links _
                    .Where(Function(link) scope.Contains(link.ReactionID)) _
                    .Select(Function(link) link.ReactionID) _
                    .Distinct(StringComparer.OrdinalIgnoreCase) _
                    .ToArray()

                If targets.Length > 0 Then local(reaction.id) = targets
            Next
        End If

        pathwayAdjacency(pathwayId) = local
        Return local
    End Function

    Private Function GetReachability(pathwayId As String, fromId As String, maxDepth As Integer) As Dictionary(Of String, Integer)
        Dim cacheKey As String = pathwayId & vbLf & fromId & vbLf & maxDepth.ToString(CultureInfo.InvariantCulture)
        Dim reachable As Dictionary(Of String, Integer) = Nothing
        If reachability.TryGetValue(cacheKey, reachable) Then Return reachable

        reachable = New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Dim local As Dictionary(Of String, String()) = GetPathwayAdjacency(pathwayId)
        Dim visited As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {fromId}
        Dim frontier As New List(Of String) From {fromId}

        For depth As Integer = 1 To maxDepth
            Dim pending As New List(Of String)

            For Each current As String In frontier
                Dim targets As String() = Nothing
                If Not local.TryGetValue(current, targets) Then Continue For

                For Each target As String In targets
                    If Not visited.Add(target) Then Continue For

                    reachable(target) = depth
                    pending.Add(target)
                Next
            Next

            If pending.Count = 0 Then Exit For
            frontier = pending
        Next

        reachability(cacheKey) = reachable
        Return reachable
    End Function

#End Region

End Class
