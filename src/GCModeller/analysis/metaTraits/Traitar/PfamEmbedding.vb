' ============================================================================
' PfamEmbedding.vb
'
' Pfam 嵌入层：把微生物基因组所预测的蛋白质组 Pfam 结构域组成嵌入为定长的
' 数值特征向量。
'
' 计数粒度：遍历该基因组所有蛋白的 Pfam-string 数组的每一个条目累加，同一
'           蛋白内出现在不同位置的同一个 PF 结构域会被重复计数。
'
' 归一化：  value(pfam_i) = count(pfam_i) / max(count(*) over genome)
'           即除以该基因组内的最大出现次数，结果落在 [0,1] 区间。
'           这样相比单纯的 0/1 one-hot，能够保留结构域拷贝数（重复出现）
'           所带来的细节信息。
'
' 注意：词表与编码模式必须随模型一并持久化，训练端与预测端必须使用完全相同
'       的嵌入配置，否则预测结果无意义。
' ============================================================================

Imports System.Collections.Concurrent
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Data.Framework
Imports Microsoft.VisualBasic.FileIO
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.MachineLearning.SVM
Imports Microsoft.VisualBasic.Serialization.JSON
Imports SMRUCC.genomics.ProteinModel

Namespace Traitar

    ''' <summary>
    ''' Pfam 结构域组成向量的编码方式
    ''' </summary>
    Public Enum PfamEncoding
        ''' <summary>
        ''' 默认：以该基因组内的最大出现次数做归一化，
        ''' ``value = count / maxCount``，取值区间 [0,1]
        ''' </summary>
        <EnumNames("normalized")> NormalizedCount = 0
        ''' <summary>
        ''' 对照实验用：仅使用存在/缺失信息，
        ''' ``value = If(count > 0, 1.0, 0.0)``
        ''' </summary>
        <EnumNames("binary", "onehot", "one-hot", "0/1")> Binary = 1
    End Enum

    ''' <summary>
    ''' Pfam 词表与嵌入配置（可 JSON 序列化，随模型一同落盘）
    ''' </summary>
    Public Class PfamEmbedding

        ''' <summary>PF 结构域词表，排序之后作为固定顺序的特征维度</summary>
        Public Property dimensionNames As String()
        ''' <summary>编码方式，默认为 per-genome 归一化计数</summary>
        Public Property encoding As PfamEncoding = PfamEncoding.NormalizedCount
        ''' <summary>
        ''' 词表剪枝阈值：PF 至少在 N 个基因组之中出现才会被保留，
        ''' 1 表示不做任何剪枝
        ''' </summary>
        Public Property minGenomes As Integer = 1

        ''' <summary>
        ''' 特征向量的维度数量
        ''' </summary>
        Public Function GetDimensionCount() As Integer
            If dimensionNames Is Nothing Then
                Return 0
            Else
                Return dimensionNames.Length
            End If
        End Function

        Public Overrides Function ToString() As String
            Return $"{GetDimensionCount()} pfam dims, encoding={encoding}, minGenomes={minGenomes}"
        End Function

        Private Shared ReadOnly pfamIdPattern As New Regex("^[Pp][Ff]\d+$", RegexOptions.Compiled)

        ''' <summary>
        ''' 从 Pfam-string 之中的一个条目之中解析出 PF 结构域编号
        ''' </summary>
        ''' <param name="token">
        ''' Pfam-string 数组之中的单个元素，格式形如
        ''' ``PF00044:Gp_dh_N(3|103)``
        ''' </param>
        ''' <returns>解析成功的 PF 编号（不含版本号），失败时返回 Nothing</returns>
        Public Shared Function ParsePfamId(token As String) As String
            If token Is Nothing Then
                Return Nothing
            End If

            Dim id As String = token.Split(":"c)(0).Trim

            If id.Length = 0 Then
                Return Nothing
            End If
            ' 去掉版本号：PF25078.2 -> PF25078
            If id.IndexOf("."c) > -1 Then
                id = id.Split("."c)(0)
            End If

            If Not pfamIdPattern.IsMatch(id) Then
                Return Nothing
            End If

            Return id.ToUpper
        End Function

        ''' <summary>
        ''' 枚举一个基因组蛋白质组之中出现的全部 PF 结构域编号
        ''' （同一蛋白内重复出现的编号会被重复枚举，用于计数）
        ''' </summary>
        Public Shared Iterator Function EnumerateDomains(proteins As IEnumerable(Of PfamString)) As IEnumerable(Of String)
            If proteins Is Nothing Then
                Return
            End If

            For Each protein As PfamString In proteins
                If protein Is Nothing OrElse protein.PfamString Is Nothing Then
                    Continue For
                End If

                For Each token As String In protein.PfamString
                    Dim id As String = ParsePfamId(token)

                    If id IsNot Nothing Then
                        Yield id
                    End If
                Next
            Next
        End Function

        ''' <summary>
        ''' 统计单个基因组之中每一个 PF 结构域的命中总次数
        ''' </summary>
        ''' <param name="proteins">该基因组所预测出来的蛋白质组 Pfam 注释</param>
        ''' <returns>PF 编号 -> 命中总次数</returns>
        Public Shared Function CountDomains(proteins As IEnumerable(Of PfamString)) As Dictionary(Of String, Integer)
            Dim counts As New Dictionary(Of String, Integer)

            For Each id As String In EnumerateDomains(proteins)
                If counts.ContainsKey(id) Then
                    counts(id) = counts(id) + 1
                Else
                    counts(id) = 1
                End If
            Next

            Return counts
        End Function

        ''' <summary>
        ''' 从一组基因组之中构建全局的 PF 词表
        ''' </summary>
        ''' <param name="pfams">基因组名 -> 该基因组的蛋白质组 Pfam 注释</param>
        ''' <param name="minGenomes">词表剪枝阈值，默认为 1（不剪枝）</param>
        ''' <param name="encoding">编码方式</param>
        Public Shared Function BuildVocabulary(pfams As IDictionary(Of String, PfamString()),
                                               Optional minGenomes As Integer = 1,
                                               Optional encoding As PfamEncoding = PfamEncoding.NormalizedCount) As PfamEmbedding

            Dim counts As New ProfileMatrix

            If pfams IsNot Nothing Then
                For Each genome As KeyValuePair(Of String, PfamString()) In pfams
                    If genome.Value Is Nothing Then
                        Continue For
                    End If

                    Call counts.Add(genome.Key, CountDomains(genome.Value))
                Next
            End If

            Return BuildVocabularyFromCounts(counts, minGenomes, encoding)
        End Function

        ''' <summary>
        ''' 从「基因组名 -&gt; PF 命中计数」构建全局词表。
        ''' </summary>
        ''' <remarks>
        ''' 与 <see cref="BuildVocabulary"/> 等价，但是以计数作为输入，因此调用方
        ''' 可以在构造词表之后直接复用计数去装配训练集，不必保留蛋白质组级别的对象。
        ''' </remarks>
        ''' <param name="counts">基因组名 -> （PF 编号 -> 命中次数）</param>
        ''' <param name="minGenomes">词表剪枝阈值，默认为 1（不剪枝）</param>
        ''' <param name="encoding">编码方式</param>
        Public Shared Function BuildVocabularyFromCounts(counts As ProfileMatrix, Optional minGenomes As Integer = 1, Optional encoding As PfamEncoding = PfamEncoding.NormalizedCount) As PfamEmbedding
            ' 文档频率：某一个 PF 在多少个基因组之中出现过
            Dim df As New Dictionary(Of String, Integer)

            If minGenomes < 1 Then
                minGenomes = 1
            End If

            If counts IsNot Nothing Then
                Call "make pfam hits embedding...".info

                For Each genomeName As String In TqdmWrapper.Wrap(counts.names.ToArray)
                    Dim genome As Dictionary(Of String, Integer) = counts(genomeName)

                    If genome Is Nothing Then
                        Continue For
                    End If

                    For Each id As String In genome.Keys
                        Dim n As Integer = 0

                        If df.TryGetValue(id, n) Then
                            df(id) = n + 1
                        Else
                            df(id) = 1
                        End If
                    Next
                Next
            End If

            Dim dims As String() = df _
                .Where(Function(kv) kv.Value >= minGenomes) _
                .Select(Function(kv) kv.Key) _
                .OrderBy(Function(id) id) _
                .ToArray

            Return New PfamEmbedding With {
                .dimensionNames = dims,
                .encoding = encoding,
                .minGenomes = minGenomes
            }
        End Function

        ''' <summary>
        ''' 流式读取一个目录下全部基因组的 Pfam 注释，直接聚合为命中计数表。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 每个基因组的 Pfam 注释表（通常 5000+ 行）只在该基因组的迭代过程中存在，
        ''' 统计完成即被释放。对比 <c>LoadPfamSets</c> 那样把 1000+ 份蛋白质组
        ''' 全部常驻内存（约 2~4GB），这一步把特征准备阶段的内存降到约 200MB。
        ''' </para>
        ''' </remarks>
        ''' <param name="dir">
        ''' 基因组 Pfam 注释所在的根目录：既可以是一级子目录各放一份注释文件
        ''' （``bacterials`` 布局），也可以是根目录下直接平铺多个 csv
        ''' （``bacterial_strains`` 布局，文件名即菌株名）
        ''' </param>
        ''' <param name="filename">
        ''' 注释文件名。留空时自动探测
        ''' （优先 ``pfam_annotation.csv``、``Pfam.csv``、``pfam.csv``，
        ''' 最后回退到根目录下的 ``*.csv`` 平铺布局）
        ''' </param>
        ''' <param name="threads">解析并发度，小于等于 0 时自动取 CPU 核数</param>
        ''' <param name="maxGenomes">
        ''' 只解析按名字排序之后的前 N 个基因组；小于等于 0 表示不限制。
        ''' 用于在上万份样本（如 26196 个菌株）上做小批量校准，
        ''' 截断发生在**解析之前**，因此不会白读被裁掉的注释表。
        ''' </param>
        ''' <param name="perSpecies">
        ''' 每个物种（属名 + 种加词，见 <see cref="SpeciesKey"/>）最多保留多少个样本，
        ''' 小于等于 0 表示不抽样。抽样同样发生在**解析之前**：菌株级数据里同一个物种
        ''' 可能有几十上百个菌株，只留几个代表样本可以显著降低训练耗时与内存。
        ''' </param>
        ''' <param name="sampleSeed">抽样用的随机种子（固定种子保证结果可复现）</param>
        Public Shared Function LoadCounts(dir As String,
                                          Optional filename As String = Nothing,
                                          Optional threads As Integer = 0,
                                          Optional maxGenomes As Integer = 0,
                                          Optional perSpecies As Integer = 0,
                                          Optional sampleSeed As Integer = 1234) As ProfileMatrix

            Dim result As New ProfileMatrix

            If dir Is Nothing OrElse Not System.IO.Directory.Exists(dir) Then
                Return result
            End If

            Dim genomes As Dictionary(Of String, String) = ResolvePfamFiles(dir, filename)
            Dim degree As Integer = If(threads > 0, Math.Min(threads, Environment.ProcessorCount), Environment.ProcessorCount)
            Dim parsed As ConcurrentDictionary(Of String, Dictionary(Of String, Integer))

            If genomes.IsNullOrEmpty Then
                Return result
            Else
                Call $"there are {genomes.Count} genome was resolved!".debug
            End If

            If perSpecies > 0 AndAlso genomes.Count > perSpecies Then
                ' 每个物种抽固定数量：被裁掉的注释表根本不会被解析
                Dim keep As HashSet(Of String) = SamplePerSpecies(genomes.Keys, perSpecies, sampleSeed)
                Dim sampled As New Dictionary(Of String, String)(StringComparer.Ordinal)

                For Each name As String In genomes.Keys
                    If keep.Contains(name) Then
                        sampled(name) = genomes(name)
                    End If
                Next

                genomes = sampled

                Call $"{genomes.Count} genomes was sampled from the raw source input.".info
            End If

            If maxGenomes > 0 AndAlso genomes.Count > maxGenomes Then
                ' 按行名排序之后再截断：保证多次运行、不同并发度下取到的样本完全一致
                Dim selected As New Dictionary(Of String, String)(StringComparer.Ordinal)

                For Each name As String In genomes.Keys _
                    .OrderBy(Function(n) n, StringComparer.Ordinal) _
                    .Take(maxGenomes)

                    selected(name) = genomes(name)
                Next

                genomes = selected
            End If

            ' CSV 解析（反射 + 字符串拆分）是纯 CPU 操作，按基因组并行可以把
            ' 1000+ 个文件的准备时间从分钟级压到十几秒；每个并发槽位只驻留
            ' 一个基因组的蛋白质组（约 2~3MB）
            If degree > 1 AndAlso genomes.Count > 1 Then
                parsed = ParseParallel(genomes, degree)
            Else
                parsed = ParseSequential(genomes)
            End If

            ' 并行读取之后按基因组名排序重建，保证下游的训练集行顺序（以及
            ' 交叉验证的折划分）与串行读取完全一致，结果可复现
            For Each name As String In parsed.Keys.OrderBy(Function(n) n, StringComparer.Ordinal)
                result.Add(name, parsed(name))
            Next

            Return result
        End Function

        Private Shared Function ParseParallel(genomes As Dictionary(Of String, String), degree As Integer) As ConcurrentDictionary(Of String, Dictionary(Of String, Integer))
            Dim parsed As New ConcurrentDictionary(Of String, Dictionary(Of String, Integer))
            Dim options As New ParallelOptions With {.MaxDegreeOfParallelism = degree}
            ' CSV 读取器在第一次解析某个类型时会填充「字段映射」的静态缓存，
            ' 该缓存不是并发安全的：多个线程同时首次解析会抛出
            ' 「A concurrent update was performed on this collection」。
            ' 这里让第一个线程串行预热，其余线程等待预热完成后再并行解析。
            Dim warmup As New ManualResetEventSlim(initialState:=False)
            Dim warming As Integer = 0

            Call Parallel.ForEach(genomes, options,
                 body:=Sub(genomeFile)
                           Dim name As String = genomeFile.Key
                           Dim proteins As List(Of PfamString)

                           Call $"load pfam annotation: {genomeFile.Key}".debug

                           If Interlocked.CompareExchange(warming, 1, 0) = 0 Then
                               Try
                                   proteins = genomeFile.Value.LoadCsv(Of PfamString)(mute:=True)
                               Finally
                                   Call warmup.Set()
                               End Try
                           Else
                               Call warmup.Wait()
                               proteins = genomeFile.Value.LoadCsv(Of PfamString)(mute:=True)
                           End If

                           parsed(name) = CountDomains(proteins)
                       End Sub)

            Return parsed
        End Function

        Private Shared Function ParseSequential(genomes As Dictionary(Of String, String)) As ConcurrentDictionary(Of String, Dictionary(Of String, Integer))
            Dim parsed As New ConcurrentDictionary(Of String, Dictionary(Of String, Integer))
            Dim bar As ProgressBar = Nothing

            For Each genomeFile As KeyValuePair(Of String, String) In TqdmWrapper.Wrap(genomes, bar:=bar)
                Dim name As String = genomeFile.Key
                Dim proteins As List(Of PfamString) = genomeFile.Value.LoadCsv(Of PfamString)(mute:=True)

                Call parsed.TryAdd(name, CountDomains(proteins))
                Call bar.SetLabel(genomeFile.Key)
            Next

            Return parsed
        End Function

        ''' <summary>
        ''' 在基因组目录下定位 Pfam 注释文件；<paramref name="filename"/> 为空时按
        ''' "pfamFileCandidates" 依次探测。
        ''' </summary>
        ''' <remarks>
        ''' 上游数据处理流程输出的注释文件名可能是 ``pfam_annotation.csv``，
        ''' 也可能仍是 ``Pfam.csv``，因此对外也开放这个方法供其它目录装配入口复用。
        ''' </remarks>
        ''' <param name="genomeDir">单个基因组的目录</param>
        ''' <param name="filename">显式指定的注释文件名；为空时自动探测</param>
        ''' <returns>注释文件的完整路径；找不到时返回 <c>Nothing</c></returns>
        Public Shared Function ResolvePfamFiles(genomeDir As String, Optional filename As String = Nothing) As Dictionary(Of String, String)
            Dim files As Dictionary(Of String, String)
            Dim glob As New Glob(genomeDir)

            ' 候选的 Pfam 注释文件名（按优先级）
            Static pfamFileCandidates As String() = {"pfam_annotation.csv", "Pfam.csv", "pfam.csv"}

            If Not String.IsNullOrEmpty(filename) Then
                files = glob.GlobFiles(filename)

                If files.Any Then
                    Return files
                End If
            End If

            For Each candidate As String In pfamFileCandidates
                files = glob.GlobFiles(candidate)

                If files.Any Then
                    Return files
                End If
            Next

            files = glob.GlobTopFiles("*.csv")

            If files.Any Then
                Return files
            End If

            Return Nothing
        End Function

        ''' <summary>
        ''' 把单个基因组的 PF 命中计数嵌入为定长特征向量
        ''' </summary>
        ''' <param name="counts">PF 编号 -> 命中总次数</param>
        ''' <returns>
        ''' 长度等于 <see cref="dimensionNames"/> 的向量，取值区间为 [0,1]
        ''' </returns>
        Public Function Embed(counts As Dictionary(Of String, Integer)) As Dictionary(Of String, Double)
            Dim vector As New Dictionary(Of String, Double)
            Dim maxCount As Integer = 0

            If counts IsNot Nothing Then
                For Each n As Integer In counts.Values
                    If n > maxCount Then
                        maxCount = n
                    End If
                Next
            End If

            If dimensionNames Is Nothing Then
                Return vector
            End If

            For Each id As String In dimensionNames
                Dim n As Integer = 0

                If counts Is Nothing OrElse Not counts.TryGetValue(id, n) OrElse n <= 0 Then
                    vector(id) = 0.0
                    Continue For
                End If

                If encoding = PfamEncoding.Binary Then
                    vector(id) = 1.0
                ElseIf maxCount > 0 Then
                    ' 除以该基因组内的最大出现次数做归一化
                    vector(id) = n / maxCount
                Else
                    ' maxCount = 0 的保护：不应该发生，因为 n > 0 意味着 maxCount >= n
                    vector(id) = 0.0
                End If
            Next

            Return vector
        End Function

        ''' <summary>
        ''' 直接从一个基因组的蛋白质组 Pfam 注释嵌入为定长特征向量
        ''' </summary>
        Public Function EmbedProteins(proteins As IEnumerable(Of PfamString)) As Dictionary(Of String, Double)
            Return Embed(CountDomains(proteins))
        End Function

        ''' <summary>
        ''' 把嵌入向量转换为 LibSVM 所需要的 1-based 稠密特征向量
        ''' </summary>
        ''' <remarks>
        ''' 必须是稠密的：RangeTransform 会把最小值映射为 -1，如果稀疏地
        ''' 省略掉 0 值位，预测时会被当作 0 而计算出错误的结果。
        ''' </remarks>
        Public Function ToNodes(profile As IDictionary(Of String, Double)) As Node()
            Dim n As Integer = GetDimensionCount()
            Dim vector As Node() = New Node(n - 1) {}

            For i As Integer = 0 To n - 1
                Dim value As Double = 0

                If profile IsNot Nothing Then
                    profile.TryGetValue(dimensionNames(i), value)
                End If

                vector(i) = New Node(i + 1, value)
            Next

            Return vector
        End Function

        ''' <summary>
        ''' 剥离上游数据处理流程添加的数字序列号前缀。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 上游会把每个基因组的 Pfam 注释结果目录命名为
        ''' ``0920_Lactobacillus_jensenii`` 这种形式（流水号 + 分隔符 + 物种学名），
        ''' 而表型标注表里的 <c>taxon_name</c> 是 ``Lactobacillus jensenii``。
        ''' 两者要做匹配就必须先去掉这个流水号。
        ''' </para>
        ''' <para>
        ''' 兼容的写法：``0920_Lactobacillus``、``0920-Lactobacillus``、
        ''' ``0920 Lactobacillus``（数字 + 任意个分隔符），以及
        ''' ``0920Lactobacillus``（数字后**紧跟大写字母**）。
        ''' </para>
        ''' <para>
        ''' 不满足条件时原样返回：没有前缀的正常物种名、纯数字目录名，
        ''' 以及 ``2fold`` / ``3utr`` 这类「数字紧贴小写字母」的普通标识都不会被误改。
        ''' </para>
        ''' </remarks>
        ''' <param name="name">原始目录名或基因组标识</param>
        ''' <returns>去掉流水号前缀之后的文本</returns>
        Public Shared Function StripNumericPrefix(name As String) As String
            If String.IsNullOrWhiteSpace(name) Then
                Return If(name, "")
            End If

            Dim text As String = name.Trim()
            Dim digits As Integer = 0

            While digits < text.Length AndAlso Char.IsDigit(text(digits))
                digits += 1
            End While

            If digits = 0 OrElse digits >= text.Length Then
                ' 没有数字前缀，或者整段都是数字
                Return text
            End If

            Dim start As Integer = digits

            ' 流水号与名字之间通常有分隔符（_、-、. 或空白），可能有多个
            While start < text.Length AndAlso IsNameSeparator(text(start))
                start += 1
            End While

            If start >= text.Length Then
                ' 只有「数字 + 分隔符」，后面没有名字
                Return text
            End If
            If Not Char.IsLetter(text(start)) Then
                Return text
            End If
            If start = digits AndAlso Not Char.IsUpper(text(start)) Then
                ' 数字紧贴小写字母（例如 2fold）：不是「流水号 + 学名」的写法，保守地不改动
                Return text
            End If

            Return text.Substring(start)
        End Function

        ''' <summary>判断字符是否是流水号与名字之间的分隔符</summary>
        Private Shared Function IsNameSeparator(c As Char) As Boolean
            Return c = "_"c OrElse c = "-"c OrElse c = "."c OrElse Char.IsWhiteSpace(c)
        End Function

        ''' <summary>
        ''' 从基因组名（目录名 / 文件名）解析出「属名 + 种加词」形式的物种键。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' ``Acetilactobacillus jinshanensis BJ01`` → ``Acetilactobacillus jinshanensis``；
        ''' ``0920_Lactobacillus_jensenii`` → ``Lactobacillus jensenii``。
        ''' </para>
        ''' <para>
        ''' 只取前两段：菌株编号、血清型等后缀都不参与分组。这个规则与
        ''' <see cref="NormalizeGenomeName"/> 的前缀匹配保持一致，因此按它分组抽样
        ''' 不会把不同物种混到一起。
        ''' </para>
        ''' </remarks>
        ''' <param name="genomeName">原始目录名或文件名（可带数字流水号前缀）</param>
        Public Shared Function SpeciesKey(genomeName As String) As String
            Dim text As String = StripNumericPrefix(genomeName)

            If String.IsNullOrWhiteSpace(text) Then
                Return ""
            End If

            Dim tokens As New List(Of String)(4)
            Dim buffer As New StringBuilder()

            For Each c As Char In text
                If c = "_"c OrElse c = "-"c OrElse Char.IsWhiteSpace(c) Then
                    If buffer.Length > 0 Then
                        Call tokens.Add(buffer.ToString())
                        Call buffer.Clear()
                    End If
                Else
                    Call buffer.Append(c)
                End If
            Next

            If buffer.Length > 0 Then
                Call tokens.Add(buffer.ToString())
            End If

            If tokens.Count = 0 Then
                Return ""
            ElseIf tokens.Count = 1 Then
                Return tokens(0)
            Else
                Return tokens(0) & " " & tokens(1)
            End If
        End Function

        ''' <summary>
        ''' 每个物种随机抽取最多 <paramref name="perSpecies"/> 个样本（结果完全可复现）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 先在物种内按名字排序、再用「固定种子 + 物种序号」洗牌，因此抽到哪几个样本
        ''' 与输入顺序、并发度、机器都无关；物种不足 <paramref name="perSpecies"/> 个时
        ''' 全取。
        ''' </para>
        ''' <para>
        ''' 上游的菌株级数据里同一个物种可能有几十上百个菌株，全量训练既慢又占内存；
        ''' 每个物种留几个代表样本即可覆盖物种内的表型多样性。
        ''' </para>
        ''' </remarks>
        ''' <param name="names">全部基因组名</param>
        ''' <param name="perSpecies">每个物种保留的样本数，小于等于 0 表示不抽样</param>
        ''' <param name="seed">随机种子</param>
        ''' <returns>被选中的名字集合</returns>
        Public Shared Function SamplePerSpecies(names As IEnumerable(Of String), perSpecies As Integer, Optional seed As Integer = 1234) As HashSet(Of String)
            Dim selected As New HashSet(Of String)(StringComparer.Ordinal)

            If names Is Nothing OrElse perSpecies <= 0 Then
                Return selected
            Else
                Call "make genomes sampling...".info
            End If

            ' 先按物种分桶，桶内按名字排序：保证结果与输入顺序无关
            Dim groups As New Dictionary(Of String, List(Of String))(StringComparer.Ordinal)

            Call "make species buckets".debug

            For Each name As String In TqdmWrapper.Wrap(names.ToArray)
                Dim key As String = SpeciesKey(name)

                If key.Length = 0 Then
                    key = name
                End If

                Dim bucket As List(Of String) = Nothing

                If Not groups.TryGetValue(key, bucket) Then
                    bucket = New List(Of String)()
                    groups(key) = bucket
                End If

                Call bucket.Add(name)
            Next

            Dim species As String() = groups.Keys.ToArray
            Dim bar As ProgressBar = Nothing

            Call Array.Sort(species, StringComparer.Ordinal)
            Call $"parsed {species.Length} species data".debug

            For Each i As Integer In TqdmWrapper.Range(0, species.Length, bar:=bar)
                Dim bucket As List(Of String) = groups(species(i))

                Call bucket.Sort(StringComparer.Ordinal)
                Call bar.SetLabel(species(i))

                If bucket.Count <= perSpecies Then
                    For Each name As String In bucket
                        Call selected.Add(name)
                    Next
                    Continue For
                End If

                ' 「种子 + 物种序号」作为随机源：物种列表已排序，因此结果稳定可复现
                Dim rnd As New Random(seed + i * 7919)

                For k As Integer = bucket.Count - 1 To 1 Step -1
                    Dim j As Integer = rnd.Next(k + 1)
                    Dim swap As String = bucket(k)

                    bucket(k) = bucket(j)
                    bucket(j) = swap
                Next

                For k As Integer = 0 To perSpecies - 1
                    Call selected.Add(bucket(k))
                Next
            Next

            Return selected
        End Function

        ''' <summary>
        ''' 把基因组目录名规范化为可与表型标注表比较的匹配键。
        ''' </summary>
        ''' <remarks>
        ''' 与 <see cref="NormalizeSpeciesName"/> 的区别：目录名侧需要额外剥离上游添加的
        ''' 数字流水号前缀（见 <see cref="StripNumericPrefix"/>），而标注表里的
        ''' <c>taxon_name</c> 不需要。二者规范化之后都只剩小写字母与数字。
        ''' 这里返回的只是**比较用的键**，样本 ID / 预测输出仍然使用原始目录名。
        ''' </remarks>
        ''' <param name="name">基因组目录名（可能带数字流水号前缀）</param>
        Public Shared Function NormalizeGenomeName(name As String) As String
            If name Is Nothing Then
                Return ""
            End If

            Return NormalizeSpeciesName(StripNumericPrefix(name))
        End Function

        ''' <summary>
        ''' 物种名规范化，用于把 pfam 目录名（``Carnobacterium_divergens``）
        ''' 与表型表之中的 ``taxon_name``（``Carnobacterium divergens``）
        ''' 匹配起来
        ''' </summary>
        ''' <remarks>
        ''' 这里**不**剥离数字前缀：本方法同时用于标注表一侧，前缀容错只在
        ''' <see cref="NormalizeGenomeName"/>（目录名一侧）处理。
        ''' </remarks>
        Public Shared Function NormalizeSpeciesName(name As String) As String
            If name Is Nothing Then
                Return ""
            End If

            Dim sb As New StringBuilder()

            For Each c As Char In name.ToLower
                If Char.IsLetterOrDigit(c) Then
                    Call sb.Append(c)
                End If
            Next

            Return sb.ToString
        End Function

        ''' <summary>
        ''' 把词表与编码配置写入 json 文件
        ''' </summary>
        ''' <remarks>
        ''' 原子写：训练开始时就会落盘一次，用户可能同时在读仓库，不能暴露半截 json。
        ''' </remarks>
        Public Sub Save(file As String)
            Call ModelLoader.WriteAtomic(file, Me.GetJson)
        End Sub

        ''' <summary>
        ''' 从 json 文件之中还原词表与编码配置
        ''' </summary>
        Public Shared Function Load(file As String) As PfamEmbedding
            Return System.IO.File.ReadAllText(file).LoadJSON(Of PfamEmbedding)()
        End Function

        ''' <summary>
        ''' 判断两份词表是否描述同一个特征空间（编码方式与维度顺序必须完全一致）。
        ''' </summary>
        ''' <remarks>
        ''' 维度顺序就是特征列号，因此只比较长度不够，必须逐项比较名字。
        ''' 续训时用这个判断阻止「新旧词表混用」这种会静默产出错误模型的情况。
        ''' </remarks>
        Public Function SameVocabulary(other As PfamEmbedding) As Boolean
            If other Is Nothing Then
                Return False
            End If
            If encoding <> other.encoding Then
                Return False
            End If

            Dim mine As String() = If(dimensionNames, New String() {})
            Dim theirs As String() = If(other.dimensionNames, New String() {})

            If mine.Length <> theirs.Length Then
                Return False
            End If

            For i As Integer = 0 To mine.Length - 1
                If Not String.Equals(mine(i), theirs(i), StringComparison.Ordinal) Then
                    Return False
                End If
            Next

            Return True
        End Function

    End Class
End Namespace
