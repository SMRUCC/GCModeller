' ============================================================================
' CrossFeedNetwork.vb
'
' 交叉喂养网络的数据模型与文本输出。
'
' 网络包含三张相互关联的表：
'   * 资源级边表（CrossFeedEdge）：producer -> consumer via resource
'   * 菌株对聚合表（CrossFeedLink）：把同一对菌株之间的多条资源边合并
'   * 节点度表（CrossFeedNode）：每个菌株的出入度与加权强度
' 以及一张诊断表（ResourceStatistic），说明哪些资源因为过于普遍而被过滤。
' ============================================================================

Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.Linq

Namespace CrossFeed

    ''' <summary>
    ''' 资源级的一条交叉喂养边：producer 能够提供 resource，consumer 需要它
    ''' </summary>
    Public Class CrossFeedEdge

        ''' <summary>提供方菌株</summary>
        Public Property producer As String
        ''' <summary>消费方菌株</summary>
        Public Property consumer As String
        ''' <summary>被交换的资源（归一化之后的底物名称）</summary>
        Public Property resource As String

        ''' <summary>
        ''' 边的权重：specificity(resource) * confidence(producer) * confidence(consumer)
        ''' </summary>
        Public Property weight As Double
        ''' <summary>该资源在群落中的稀有度，取值区间 (0,1]</summary>
        Public Property specificity As Double
        ''' <summary>提供方对该资源的预测置信度</summary>
        Public Property producer_confidence As Double
        ''' <summary>消费方对该资源的预测置信度</summary>
        Public Property consumer_confidence As Double

        ''' <summary>提供方所依据的原始表型名</summary>
        Public Property producer_trait As String
        ''' <summary>消费方所依据的原始表型名</summary>
        Public Property consumer_trait As String

        ''' <summary>
        ''' 是否属于专性交叉喂养：消费方自身不具备提供该资源的能力
        ''' </summary>
        Public Property is_obligate As Boolean

        Public Overrides Function ToString() As String
            Return $"{producer} -> {consumer} via {resource} ({weight:F4})"
        End Function

    End Class

    ''' <summary>
    ''' 菌株对之间的聚合连接：把同一对菌株之间的多条资源边合并为一条
    ''' </summary>
    Public Class CrossFeedLink

        ''' <summary>提供方菌株</summary>
        Public Property producer As String
        ''' <summary>消费方菌株</summary>
        Public Property consumer As String

        ''' <summary>该菌株对之间共享的资源数量</summary>
        Public Property n_resources As Integer
        ''' <summary>全部资源边的权重之和</summary>
        Public Property total_weight As Double
        ''' <summary>共享资源列表，使用 ``; `` 连接</summary>
        Public Property resources As String
        ''' <summary>其中属于专性交叉喂养的资源数量</summary>
        Public Property n_obligate As Integer

        Public Overrides Function ToString() As String
            Return $"{producer} -> {consumer} ({n_resources} resources, weight={total_weight:F4})"
        End Function

    End Class

    ''' <summary>
    ''' 网络节点的度信息
    ''' </summary>
    Public Class CrossFeedNode

        ''' <summary>菌株名称</summary>
        Public Property strain As String

        ''' <summary>作为提供方所连出的边数</summary>
        Public Property out_degree As Integer
        ''' <summary>作为消费方所连入的边数</summary>
        Public Property in_degree As Integer
        ''' <summary>连出边的权重之和</summary>
        Public Property out_weight As Double
        ''' <summary>连入边的权重之和</summary>
        Public Property in_weight As Double

        ''' <summary>该菌株能够提供的资源数量</summary>
        Public Property n_provides As Integer
        ''' <summary>该菌株需要消费的资源数量</summary>
        Public Property n_consumes As Integer

        Public ReadOnly Property degree As Integer
            Get
                Return out_degree + in_degree
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return $"{strain}: out={out_degree}, in={in_degree}"
        End Function

    End Class

    ''' <summary>
    ''' 某一个资源在群落中的统计信息，用于解释网络为什么被过滤
    ''' </summary>
    Public Class ResourceStatistic

        ''' <summary>资源名称</summary>
        Public Property resource As String
        ''' <summary>能够提供该资源的菌株数</summary>
        Public Property n_providers As Integer
        ''' <summary>需要该资源的菌株数</summary>
        Public Property n_consumers As Integer
        ''' <summary>该资源在群落中的出现率，取值区间 [0,1]</summary>
        Public Property prevalence As Double
        ''' <summary>稀有度，等于 ``1 - prevalence``</summary>
        Public Property specificity As Double
        ''' <summary>是否被纳入网络构建</summary>
        Public Property retained As Boolean

        Public Overrides Function ToString() As String
            Return $"{resource}: prevalence={prevalence:F3}, specificity={specificity:F3}, retained={retained}"
        End Function

    End Class

    ''' <summary>
    ''' 微生物群落的交叉喂养网络
    ''' </summary>
    Public Class CrossFeedNetwork

        ''' <summary>参与建网的菌株名称</summary>
        Public Property strains As String()
        ''' <summary>资源级边表</summary>
        Public Property edges As CrossFeedEdge()
        ''' <summary>菌株对聚合表</summary>
        Public Property links As CrossFeedLink()
        ''' <summary>节点度表</summary>
        Public Property nodes As CrossFeedNode()
        ''' <summary>资源诊断表</summary>
        Public Property resources As ResourceStatistic()

        ''' <summary>建网时使用的参数摘要</summary>
        Public Property parameters As String

        ''' <summary>
        ''' 资源级边表导出为 CSV 文本
        ''' </summary>
        Public Function ToEdgeCsv() As String
            Dim s As New StringBuilder()

            Call s.AppendLine("producer,consumer,resource,weight,specificity,producer_confidence,consumer_confidence,producer_trait,consumer_trait,is_obligate")

            For Each e As CrossFeedEdge In edges.SafeQuery
                Call s.AppendLine(String.Join(",",
                    cell(e.producer),
                    cell(e.consumer),
                    cell(e.resource),
                    number(e.weight),
                    number(e.specificity),
                    number(e.producer_confidence),
                    number(e.consumer_confidence),
                    cell(e.producer_trait),
                    cell(e.consumer_trait),
                    If(e.is_obligate, "TRUE", "FALSE")))
            Next

            Return s.ToString
        End Function

        ''' <summary>
        ''' 菌株对聚合表导出为 CSV 文本
        ''' </summary>
        Public Function ToLinkCsv() As String
            Dim s As New StringBuilder()

            Call s.AppendLine("producer,consumer,n_resources,total_weight,n_obligate,resources")

            For Each l As CrossFeedLink In links.SafeQuery
                Call s.AppendLine(String.Join(",",
                    cell(l.producer),
                    cell(l.consumer),
                    l.n_resources,
                    number(l.total_weight),
                    l.n_obligate,
                    cell(l.resources)))
            Next

            Return s.ToString
        End Function

        ''' <summary>
        ''' 节点度表导出为 CSV 文本
        ''' </summary>
        Public Function ToNodeCsv() As String
            Dim s As New StringBuilder()

            Call s.AppendLine("strain,out_degree,in_degree,degree,out_weight,in_weight,n_provides,n_consumes")

            For Each n As CrossFeedNode In nodes.SafeQuery
                Call s.AppendLine(String.Join(",",
                    cell(n.strain),
                    n.out_degree,
                    n.in_degree,
                    n.degree,
                    number(n.out_weight),
                    number(n.in_weight),
                    n.n_provides,
                    n.n_consumes))
            Next

            Return s.ToString
        End Function

        ''' <summary>
        ''' 资源诊断表导出为 CSV 文本
        ''' </summary>
        Public Function ToResourceCsv() As String
            Dim s As New StringBuilder()

            Call s.AppendLine("resource,n_providers,n_consumers,prevalence,specificity,retained")

            For Each r As ResourceStatistic In resources.SafeQuery
                Call s.AppendLine(String.Join(",",
                    cell(r.resource),
                    r.n_providers,
                    r.n_consumers,
                    number(r.prevalence),
                    number(r.specificity),
                    If(r.retained, "TRUE", "FALSE")))
            Next

            Return s.ToString
        End Function

        ''' <summary>
        ''' 把四张表写入目标目录，返回该目录
        ''' </summary>
        ''' <param name="dir">输出目录，不存在时会自动创建</param>
        Public Function Save(dir As String) As String
            If String.IsNullOrWhiteSpace(dir) Then
                Return ""
            End If

            Call Directory.CreateDirectory(dir)

            Call File.WriteAllText(Path.Combine(dir, "crossfeed_edges.csv"), ToEdgeCsv(), Encoding.UTF8)
            Call File.WriteAllText(Path.Combine(dir, "crossfeed_links.csv"), ToLinkCsv(), Encoding.UTF8)
            Call File.WriteAllText(Path.Combine(dir, "crossfeed_nodes.csv"), ToNodeCsv(), Encoding.UTF8)
            Call File.WriteAllText(Path.Combine(dir, "crossfeed_resources.csv"), ToResourceCsv(), Encoding.UTF8)

            Return dir
        End Function

        Public Overrides Function ToString() As String
            Dim title As String = $"cross-feeding network: {strains.SafeQuery.Count} strains"
            Dim detail As String = $"{edges.SafeQuery.Count} edges, {links.SafeQuery.Count} links"

            If String.IsNullOrWhiteSpace(parameters) Then
                Return $"{title}, {detail}"
            Else
                Return $"{title}, {detail} ({parameters})"
            End If
        End Function

        Private Shared Function number(x As Double) As String
            Return x.ToString("G6", Globalization.CultureInfo.InvariantCulture)
        End Function

        Private Shared Function cell(text As String) As String
            If text Is Nothing Then
                Return ""
            End If

            Dim quote As String = """"
            Dim special As Char() = {","c, """"c, ControlChars.Lf, ControlChars.Cr}

            If text.IndexOfAny(special) >= 0 Then
                Return quote & text.Replace(quote, quote & quote) & quote
            Else
                Return text
            End If
        End Function

    End Class

End Namespace
