' ============================================================================
' TraitProblemBuilder.vb
'
' 数据装配层：把 Pfam 归一化丰度嵌入（特征）与 TraitAnnotation 数据集（标签）
' 装配为 LibSVM 的 ProblemTable。
'
'   ProblemTable 的每一行 = 一个微生物基因组样本
'   ProblemTable 的每一个 topic（labels 的 key） = 一种生物表型
'
' 因此每一个 topic 都可以直接通过 ProblemTable.GetProblem(topic) 取出一个
' 独立的 Problem 用于训练该表型所对应的 SVM 模型实例。
' ============================================================================

Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.ProteinModel

Namespace Traitar.Modules

    ''' <summary>
    ''' 一个完整的表型训练数据集：嵌入配置 + ProblemTable + 表型元数据
    ''' </summary>
    Public Class TraitTrainingSet

        ''' <summary>Pfam 词表与编码配置</summary>
        Public Property embedding As PfamEmbedding
        ''' <summary>行=基因组样本，topic=表型名的训练数据集</summary>
        Public Property problems As ProblemTable
        ''' <summary>参与训练的表型元数据列表</summary>
        Public Property traits As PhenotypeTrait()

        ''' <summary>样本（基因组）数量</summary>
        Public Function SampleCount() As Integer
            If problems Is Nothing OrElse problems.vectors Is Nothing Then
                Return 0
            End If

            Return problems.vectors.Length
        End Function

        ''' <summary>
        ''' 获取指定表型在训练集之中的有效标签样本数量
        ''' </summary>
        Public Function LabelCount(trait_name As String) As Integer
            If problems Is Nothing OrElse problems.vectors Is Nothing Then
                Return 0
            End If

            Return problems.vectors.Count(Function(v) v.labels.ContainsKey(trait_name))
        End Function

        Public Overrides Function ToString() As String
            Return $"{SampleCount()} genomes, {If(traits Is Nothing, 0, traits.Length)} traits, {embedding}"
        End Function

    End Class

    ''' <summary>
    ''' 把 Pfam 嵌入结果与 TraitAnnotation 标签装配为 ProblemTable
    ''' </summary>
    Public Module TraitProblemBuilder

        ''' <summary>
        ''' 通过前缀回退匹配物种键时，允许接受的最短物种键长度。
        ''' </summary>
        ''' <remarks>
        ''' 物种学名规范化之后（只保留小写字母与数字）通常远长于此值；
        ''' 设置下界是为了避免过短的键把不相关的样本「吸」过去。
        ''' </remarks>
        Public Const MIN_SPECIES_KEY_LENGTH As Integer = 6

        ''' <summary>
        ''' 从一组基因组的 Pfam 注释之中构建嵌入配置（词表 + 编码方式）
        ''' </summary>
        ''' <param name="pfams">基因组名 -> 该基因组的蛋白质组 Pfam 注释</param>
        ''' <param name="minGenomes">词表剪枝阈值，默认为 1（不剪枝）</param>
        ''' <param name="encoding">编码方式，默认为 per-genome 归一化计数</param>
        Public Function CreateEmbedding(pfams As IDictionary(Of String, PfamString()),
                                        Optional minGenomes As Integer = 1,
                                        Optional encoding As PfamEncoding = PfamEncoding.NormalizedCount) As PfamEmbedding

            Return PfamEmbedding.BuildVocabulary(pfams, minGenomes, encoding)
        End Function

        ''' <summary>
        ''' 从「基因组名 -&gt; PF 命中计数」构建嵌入配置
        ''' </summary>
        ''' <param name="counts">基因组名 -> （PF 编号 -> 命中次数）</param>
        ''' <param name="minGenomes">词表剪枝阈值，默认为 1（不剪枝）</param>
        ''' <param name="encoding">编码方式，默认为 per-genome 归一化计数</param>
        Public Function CreateEmbedding(counts As ProfileMatrix,
                                        Optional minGenomes As Integer = 1,
                                        Optional encoding As PfamEncoding = PfamEncoding.NormalizedCount) As PfamEmbedding

            Return PfamEmbedding.BuildVocabularyFromCounts(counts, minGenomes, encoding)
        End Function

        ''' <summary>
        ''' 装配训练数据集
        ''' </summary>
        ''' <param name="annotations">
        ''' TraitAnnotation 训练数据集（GTDB + NCBI 的 species summary 表）
        ''' </param>
        ''' <param name="pfams">基因组名 -> 该基因组的蛋白质组 Pfam 注释</param>
        ''' <param name="traits">表型元数据（决定需要提取哪些表型的标签）</param>
        ''' <param name="embedding">Pfam 嵌入配置</param>
        ''' <returns>
        ''' 一个 <see cref="ProblemTable"/>，其 topic 即表型名称
        ''' </returns>
        Public Function Build(annotations As IEnumerable(Of TraitAnnotation),
                              pfams As IDictionary(Of String, PfamString()),
                              traits As IEnumerable(Of PhenotypeTrait),
                              embedding As PfamEmbedding) As TraitTrainingSet

            ' 先一次性把蛋白质组折算成计数，后面装配训练集时就不再需要蛋白质组对象
            Dim counts As New ProfileMatrix()

            If pfams IsNot Nothing Then
                For Each genome As KeyValuePair(Of String, PfamString()) In pfams
                    If genome.Value Is Nothing Then
                        Continue For
                    End If

                    Call counts.Add(genome.Key, PfamEmbedding.CountDomains(genome.Value))
                Next
            End If

            Return Build(annotations, counts, traits, embedding)
        End Function

        ''' <summary>
        ''' 装配训练数据集（以 PF 命中计数作为特征来源）
        ''' </summary>
        ''' <remarks>
        ''' 相比 <see cref="Build(IEnumerable(Of TraitAnnotation), IDictionary(Of String, PfamString()), IEnumerable(Of PhenotypeTrait), PfamEmbedding)"/>，
        ''' 本重载不需要保留任意一份蛋白质组注释，因此可以配合
        ''' <see cref="PfamEmbedding.LoadCounts"/> 做流式特征准备。
        ''' </remarks>
        ''' <param name="annotations">TraitAnnotation 训练数据集</param>
        ''' <param name="counts">基因组名 -> （PF 编号 -> 命中次数）</param>
        ''' <param name="traits">表型元数据</param>
        ''' <param name="embedding">Pfam 嵌入配置</param>
        Public Function Build(annotations As IEnumerable(Of TraitAnnotation),
                              counts As ProfileMatrix,
                              traits As IEnumerable(Of PhenotypeTrait),
                              embedding As PfamEmbedding) As TraitTrainingSet

            Dim traitList As PhenotypeTrait() = traits.ToArray
            ' 基因组目录名规范化之后作为索引：
            ' "Carnobacterium_divergens" <-> "Carnobacterium divergens"
            ' 目录名一侧还要兼容上游添加的数字流水号前缀：
            ' "0920_Lactobacillus_jensenii" <-> "Lactobacillus jensenii"
            Dim genomes As New Dictionary(Of String, String)

            If counts IsNot Nothing Then
                For Each genome As String In counts.names
                    Dim key As String = PfamEmbedding.NormalizeGenomeName(genome)

                    If key.Length = 0 OrElse genomes.ContainsKey(key) Then
                        Continue For
                    End If

                    genomes(key) = genome
                Next
            End If

            ' 物种名 -> (表型名 -> 标签值)
            Dim labels As New Dictionary(Of String, Dictionary(Of String, String))
            ' 只保留在表型定义表之中出现过的表型
            Dim traitTypes As New Dictionary(Of String, TraitDataType)

            For Each trait As PhenotypeTrait In traitList
                traitTypes(trait.trait_name) = trait.GetDataType()
            Next

            Call "make trait annotation labeling".debug

            ' 注意：这里不再要求「该物种在 genomes 之中存在同名行」。
            ' 菌株级样本的行名是「物种名 + 菌株编号」，需要在装配样本行的时候
            ' 用前缀匹配把它归属到物种上（见 resolveTaxonKey）。
            For Each anno As TraitAnnotation In annotations
                If anno Is Nothing OrElse anno.trait_name Is Nothing Then
                    Continue For
                End If
                If Not traitTypes.ContainsKey(anno.trait_name) Then
                    Continue For
                End If

                Dim taxonKey As String = PfamEmbedding.NormalizeSpeciesName(anno.taxon_name)

                If taxonKey.Length = 0 Then
                    Continue For
                End If

                Dim label As String = anno.GetLabelValue(traitTypes(anno.trait_name))

                If label Is Nothing Then
                    Continue For
                End If

                Dim profile As Dictionary(Of String, String) = Nothing

                If Not labels.TryGetValue(taxonKey, profile) Then
                    profile = New Dictionary(Of String, String)
                    labels(taxonKey) = profile
                End If

                If Not profile.ContainsKey(anno.trait_name) Then
                    profile(anno.trait_name) = label
                End If
            Next

            ' 只保留同时具备 Pfam 特征与至少一个表型标签的基因组
            Dim vectors As New List(Of SupportVector)
            ' 前缀匹配的搜索上界：标注键的最大长度（避免对每一行都从全长开始试）
            Dim maxTaxonKey As Integer = If(labels.Count = 0, 0, labels.Keys.Max(Function(k) k.Length))

            Call "make support vectors".debug

            For Each genome As KeyValuePair(Of String, String) In TqdmWrapper.Wrap(genomes)
                Dim taxonKey As String = resolveTaxonKey(labels, genome.Key, maxTaxonKey)

                If taxonKey Is Nothing Then
                    Continue For
                End If

                Dim hits As Dictionary(Of String, Integer) = Nothing

                If counts Is Nothing OrElse Not counts.TryGetValue(genome.Value, hits) Then
                    Continue For
                End If
                If hits.Count = 0 Then
                    ' 没有任何 Pfam 结构域注释的基因组不参与训练
                    Continue For
                End If

                vectors.Add(New SupportVector With {
                    .id = genome.Value,
                    .Properties = embedding.Embed(hits),
                    .labels = labels(taxonKey)
                })
            Next

            Dim table As New ProblemTable With {
                .dimensionNames = embedding.dimensionNames,
                .vectors = vectors.ToArray
            }

            Return New TraitTrainingSet With {
                .embedding = embedding,
                .problems = table,
                .traits = traitList
            }
        End Function

        ''' <summary>
        ''' 把基因组行名（物种名或菌株名）解析为表型标注表里的物种键。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 先做精确匹配；失败时按「最长前缀」回退。菌株级样本的行名是
        ''' 「物种名 + 菌株编号」，规范化之后物种键正好是行名的前缀，例如
        ''' ``acetilactobacillusjinshanensisbj01`` →
        ''' ``acetilactobacillusjinshanensis``。
        ''' </para>
        ''' <para>
        ''' 从最长的候选开始向下试探，因此天然优先选区最具体的物种键；
        ''' 只接受长度不小于 <see cref="MIN_SPECIES_KEY_LENGTH"/> 的前缀。
        ''' 每个菌株仍然是独立样本，不合并。
        ''' </para>
        ''' </remarks>
        ''' <param name="labels">物种键 -> 该物种的表型标签</param>
        ''' <param name="genomeKey">已经规范化的基因组行名</param>
        ''' <param name="maxKeyLength">标注键的最大长度（用于收窄搜索上界）</param>
        ''' <returns>命中的物种键；无法归属时返回 <c>Nothing</c></returns>
        Private Function resolveTaxonKey(labels As IDictionary(Of String, Dictionary(Of String, String)),
                                         genomeKey As String,
                                         maxKeyLength As Integer) As String
            If String.IsNullOrEmpty(genomeKey) OrElse labels.Count = 0 Then
                Return Nothing
            End If

            Dim [stop] As Integer = Math.Min(genomeKey.Length, maxKeyLength)

            If [stop] < MIN_SPECIES_KEY_LENGTH Then
                Return Nothing
            End If

            For len As Integer = [stop] To MIN_SPECIES_KEY_LENGTH Step -1
                Dim candidate As String = genomeKey.Substring(0, len)

                If labels.ContainsKey(candidate) Then
                    Return candidate
                End If
            Next

            Return Nothing
        End Function

    End Module
End Namespace
