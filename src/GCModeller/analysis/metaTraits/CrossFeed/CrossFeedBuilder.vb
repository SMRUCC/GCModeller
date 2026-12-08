' ============================================================================
' CrossFeedBuilder.vb
'
' 交叉喂养网络的组装算法。
'
' 建模粒度是「底物级」：若菌株 A 能够处理底物 S（水解 / 降解 / 产酸 / 发酵），
' 而菌株 B 需要 S（生长 / 同化 / 利用 / 碳源）但自身并不具备处理 S 的能力，
' 则生成一条有向边 A -> B，标签为 S。
'
' 边权按底物稀有度加权：
'
'     weight = specificity(S) * confidence(A, S) * confidence(B, S)
'     specificity(S) = 1 - |providers(S) ∪ consumers(S)| / N
'
' 稀有度加权是必需的：像 glucose 这种几乎所有菌株都能利用、也几乎都能释放的
' 资源，如果不过滤会让网络退化为完全图。
' ============================================================================

Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar

Namespace CrossFeed

    ''' <summary>
    ''' 交叉喂养网络的组装参数
    ''' </summary>
    Public Class CrossFeedOptions

        ''' <summary>
        ''' 资源稀有度下限，低于该值的资源会被丢弃。
        ''' 默认 0.3，相当于排除在群落中出现率高于 70% 的底物。
        ''' </summary>
        Public Property minSpecificity As Double = 0.3

        ''' <summary>
        ''' 提供方与消费方的预测置信度下限，默认 0.5
        ''' </summary>
        Public Property minConfidence As Double = 0.5

        ''' <summary>
        ''' 是否只保留专性交叉喂养（消费方自身不能提供该资源），默认 TRUE
        ''' </summary>
        Public Property obligateOnly As Boolean = True

        ''' <summary>
        ''' 是否按照水解 / 降解底物的产物表扩展提供方能力，默认 TRUE
        ''' </summary>
        Public Property expandProducts As Boolean = True

        ''' <summary>
        ''' 是否去掉自环（producer = consumer），默认 TRUE
        ''' </summary>
        Public Property excludeSelf As Boolean = True

        Public Overrides Function ToString() As String
            Return $"minSpecificity={minSpecificity}, minConfidence={minConfidence}, " &
                   $"obligateOnly={obligateOnly}, expandProducts={expandProducts}"
        End Function

    End Class

    ''' <summary>
    ''' 某一个菌株对某一个资源的一次使用记录
    ''' </summary>
    Friend Class ResourceUse

        Public Property strain As String
        Public Property confidence As Double
        Public Property trait As String

    End Class

    ''' <summary>
    ''' 交叉喂养网络的组装算法
    ''' </summary>
    Public Module CrossFeedBuilder

        ''' <summary>
        ''' 从多株菌的表型预测报告组装交叉喂养网络
        ''' </summary>
        ''' <param name="reports">菌株名称到其表型预测报告的映射</param>
        ''' <param name="rules">判定规则集，默认使用 <see cref="CrossFeedRules.Default"/></param>
        ''' <param name="options">组装参数，默认使用 <see cref="CrossFeedOptions"/></param>
        Public Function Build(reports As Dictionary(Of String, ReportJSON()),
                              Optional rules As CrossFeedRules = Nothing,
                              Optional options As CrossFeedOptions = Nothing) As CrossFeedNetwork

            If rules Is Nothing Then
                rules = CrossFeedRules.Default
            End If
            If options Is Nothing Then
                options = New CrossFeedOptions
            End If

            Dim profiles As StrainResourceProfile() = reports _
                .SafeQuery _
                .Select(Function(a)
                            Return StrainResourceProfile.FromReport(a.Key, a.Value, rules, options.expandProducts)
                        End Function) _
                .ToArray

            Return BuildFromProfiles(profiles, options)
        End Function

        ''' <summary>
        ''' 从已经构建好的资源画像组装交叉喂养网络
        ''' </summary>
        Public Function BuildFromProfiles(profiles As IEnumerable(Of StrainResourceProfile),
                                          Optional options As CrossFeedOptions = Nothing) As CrossFeedNetwork

            If options Is Nothing Then
                options = New CrossFeedOptions
            End If

            Dim list As StrainResourceProfile() = profiles _
                .SafeQuery _
                .Where(Function(a) a IsNot Nothing AndAlso Not String.IsNullOrEmpty(a.strain)) _
                .GroupBy(Function(a) a.strain) _
                .Select(Function(g) g.First) _
                .ToArray

            Dim providerTable As Dictionary(Of String, Dictionary(Of String, ResourceUse)) =
                invert(list, Function(p) p.provides)
            Dim consumerTable As Dictionary(Of String, Dictionary(Of String, ResourceUse)) =
                invert(list, Function(p) p.consumes)

            Dim resources As ResourceStatistic() = statistics(list, providerTable, consumerTable, options)
            Dim edges As CrossFeedEdge() = link(providerTable, consumerTable, resources, options)
            Dim links As CrossFeedLink() = aggregate(edges)
            Dim nodes As CrossFeedNode() = degrees(list, edges)

            Return New CrossFeedNetwork With {
                .strains = list.Select(Function(a) a.strain).ToArray,
                .edges = edges,
                .links = links,
                .nodes = nodes,
                .resources = resources,
                .parameters = options.ToString
            }
        End Function

        ''' <summary>
        ''' 把「菌株 -> 资源」的表翻转为「资源 -> 菌株」，便于按资源配对
        ''' </summary>
        Private Function invert(profiles As StrainResourceProfile(),
                                [select] As Func(Of StrainResourceProfile, Dictionary(Of String, Double))) _
                                As Dictionary(Of String, Dictionary(Of String, ResourceUse))
            Dim out As New Dictionary(Of String, Dictionary(Of String, ResourceUse))

            For Each profile As StrainResourceProfile In profiles
                Dim source As Dictionary(Of String, Double) = [select](profile)

                If source.IsNullOrEmpty Then
                    Continue For
                End If

                For Each item As KeyValuePair(Of String, Double) In source
                    If Not out.ContainsKey(item.Key) Then
                        out(item.Key) = New Dictionary(Of String, ResourceUse)
                    End If

                    out(item.Key)(profile.strain) = New ResourceUse With {
                        .strain = profile.strain,
                        .confidence = item.Value,
                        .trait = evidenceOf(profile, item.Key)
                    }
                Next
            Next

            Return out
        End Function

        Private Function evidenceOf(profile As StrainResourceProfile, resource As String) As String
            If profile.evidence.IsNullOrEmpty OrElse Not profile.evidence.ContainsKey(resource) Then
                Return ""
            End If

            Return profile.evidence(resource).SafeQuery.JoinBy("; ")
        End Function

        ''' <summary>
        ''' 统计每一个资源在群落中的出现率与稀有度
        ''' </summary>
        Private Function statistics(profiles As StrainResourceProfile(),
                                    providerTable As Dictionary(Of String, Dictionary(Of String, ResourceUse)),
                                    consumerTable As Dictionary(Of String, Dictionary(Of String, ResourceUse)),
                                    options As CrossFeedOptions) As ResourceStatistic()

            Dim total As Integer = profiles.Length
            Dim names As String() = providerTable.Keys _
                .SafeQuery _
                .Union(consumerTable.Keys.SafeQuery) _
                .ToArray
            Dim out As New List(Of ResourceStatistic)

            For Each name As String In names
                Dim providers As Dictionary(Of String, ResourceUse) = Nothing
                Dim consumers As Dictionary(Of String, ResourceUse) = Nothing

                Call providerTable.TryGetValue(name, providers)
                Call consumerTable.TryGetValue(name, consumers)

                Dim np As Integer = If(providers Is Nothing, 0, providers.Count)
                Dim nc As Integer = If(consumers Is Nothing, 0, consumers.Count)
                Dim union As Integer = np + nc

                If total > 0 Then
                    Dim overlap As Integer = 0

                    If np > 0 AndAlso nc > 0 Then
                        For Each strain As String In providers.Keys
                            If consumers.ContainsKey(strain) Then
                                overlap += 1
                            End If
                        Next
                    End If

                    union = np + nc - overlap
                End If

                Dim prevalence As Double = If(total > 0, union / CDbl(total), 0)
                Dim specificity As Double = 1 - prevalence

                Call out.Add(New ResourceStatistic With {
                    .resource = name,
                    .n_providers = np,
                    .n_consumers = nc,
                    .prevalence = prevalence,
                    .specificity = specificity,
                    .retained = np > 0 AndAlso nc > 0 AndAlso specificity >= options.minSpecificity
                })
            Next

            Return out _
                .OrderByDescending(Function(a) a.specificity) _
                .ThenBy(Function(a) a.resource) _
                .ToArray
        End Function

        ''' <summary>
        ''' 对每一个保留下来的资源，把提供方与消费方两两配对生成资源级边
        ''' </summary>
        Private Function link(providerTable As Dictionary(Of String, Dictionary(Of String, ResourceUse)),
                              consumerTable As Dictionary(Of String, Dictionary(Of String, ResourceUse)),
                              resources As ResourceStatistic(),
                              options As CrossFeedOptions) As CrossFeedEdge()

            Dim out As New List(Of CrossFeedEdge)

            For Each statistic As ResourceStatistic In resources
                If Not statistic.retained Then
                    Continue For
                End If

                Dim providers As Dictionary(Of String, ResourceUse) = providerTable(statistic.resource)
                Dim consumers As Dictionary(Of String, ResourceUse) = consumerTable(statistic.resource)

                For Each a As ResourceUse In providers.Values
                    For Each b As ResourceUse In consumers.Values
                        If options.excludeSelf AndAlso a.strain = b.strain Then
                            Continue For
                        End If
                        If options.obligateOnly AndAlso providers.ContainsKey(b.strain) Then
                            Continue For
                        End If
                        If Math.Min(a.confidence, b.confidence) < options.minConfidence Then
                            Continue For
                        End If

                        Call out.Add(New CrossFeedEdge With {
                            .producer = a.strain,
                            .consumer = b.strain,
                            .resource = statistic.resource,
                            .specificity = statistic.specificity,
                            .producer_confidence = a.confidence,
                            .consumer_confidence = b.confidence,
                            .weight = statistic.specificity * a.confidence * b.confidence,
                            .producer_trait = a.trait,
                            .consumer_trait = b.trait,
                            .is_obligate = Not providers.ContainsKey(b.strain)
                        })
                    Next
                Next
            Next

            Return out _
                .OrderByDescending(Function(a) a.weight) _
                .ThenBy(Function(a) a.producer) _
                .ThenBy(Function(a) a.consumer) _
                .ToArray
        End Function

        ''' <summary>
        ''' 把资源级边按菌株对聚合
        ''' </summary>
        Private Function aggregate(edges As CrossFeedEdge()) As CrossFeedLink()
            Return edges _
                .SafeQuery _
                .GroupBy(Function(e) New With {Key .producer = e.producer, Key .consumer = e.consumer}) _
                .Select(Function(g)
                            Dim items As CrossFeedEdge() = g.ToArray

                            Return New CrossFeedLink With {
                                .producer = g.Key.producer,
                                .consumer = g.Key.consumer,
                                .n_resources = items.Length,
                                .total_weight = items.Sum(Function(e) e.weight),
                                .n_obligate = items.Count(Function(e) e.is_obligate),
                                .resources = items _
                                    .Select(Function(e) e.resource) _
                                    .Distinct _
                                    .OrderBy(Function(r) r) _
                                    .JoinBy("; ")
                            }
                        End Function) _
                .OrderByDescending(Function(a) a.total_weight) _
                .ToArray
        End Function

        ''' <summary>
        ''' 计算每个菌株的出入度与加权强度
        ''' </summary>
        Private Function degrees(profiles As StrainResourceProfile(), edges As CrossFeedEdge()) As CrossFeedNode()
            Dim out As New Dictionary(Of String, CrossFeedNode)

            For Each profile As StrainResourceProfile In profiles
                out(profile.strain) = New CrossFeedNode With {
                    .strain = profile.strain,
                    .n_provides = If(profile.provides Is Nothing, 0, profile.provides.Count),
                    .n_consumes = If(profile.consumes Is Nothing, 0, profile.consumes.Count)
                }
            Next

            For Each edge As CrossFeedEdge In edges.SafeQuery
                Dim a As CrossFeedNode = Nothing
                Dim b As CrossFeedNode = Nothing

                If out.TryGetValue(edge.producer, a) Then
                    a.out_degree += 1
                    a.out_weight += edge.weight
                End If
                If out.TryGetValue(edge.consumer, b) Then
                    b.in_degree += 1
                    b.in_weight += edge.weight
                End If
            Next

            Return out.Values _
                .OrderByDescending(Function(a) a.degree) _
                .ThenBy(Function(a) a.strain) _
                .ToArray
        End Function

    End Module

End Namespace
