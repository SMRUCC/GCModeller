Imports System.IO
Imports System.Linq
Imports System.Text
Imports SMRUCC.genomics.Data.Rhea.Brenda

Namespace Kcat.Dataset

    ''' <summary>
    ''' 数据集构建过程中每一级的样本数量统计，用于解释「为什么最后只剩下这么多样本」。
    ''' </summary>
    Public Class KcatDatasetStatistics

        ''' <summary>BRENDA 导出的测量行数（已按登录号过滤）。</summary>
        Public Property BrendaMeasurements As Integer

        ''' <summary>kcat 有效（正数）的测量行数。</summary>
        Public Property ValidKcat As Integer

        ''' <summary>因为底物是辅因子而丢弃的行数。</summary>
        Public Property CofactorSubstrateSkipped As Integer

        ''' <summary>底物名称无法映射到 SMILES 的行数。</summary>
        Public Property SubstrateMissing As Integer

        ''' <summary>通过归一化（非精确）匹配到底物 SMILES 的行数。</summary>
        Public Property SubstrateLooseMatched As Integer

        ''' <summary>产物名称无法映射到 SMILES 的行数。</summary>
        Public Property ProductMissing As Integer

        ''' <summary>缺少 Vmax（比活或分子量缺失）而剔除的候选数量。</summary>
        Public Property VmaxMissing As Integer

        ''' <summary>Km 缺失并按同 EC 中位数插补的数量。</summary>
        Public Property KmImputed As Integer

        ''' <summary>Km 完全缺失且无法插补而剔除的候选数量。</summary>
        Public Property KmMissing As Integer

        ''' <summary>只有辅因子产物、但仍被保留的行数。</summary>
        Public Property CofactorOnlyProduct As Integer

        ''' <summary>候选样本数量（底物与产物 SMILES 都齐备）。</summary>
        Public Property Candidates As Integer

        ''' <summary>分层抽样之后的样本数量。</summary>
        Public Property Sampled As Integer

        ''' <summary>序列下载失败/缺失而被剔除的样本数量。</summary>
        Public Property SequenceMissing As Integer

        ''' <summary>拿到序列但标签或字段不合法而被剔除的样本数量。</summary>
        Public Property Rejected As Integer

        ''' <summary>最终训练集样本数量。</summary>
        Public Property TrainCount As Integer

        ''' <summary>最终测试集样本数量。</summary>
        Public Property TestCount As Integer

        ''' <summary>样本覆盖的 EC 数量。</summary>
        Public Property UniqueEc As Integer

        ''' <summary>样本覆盖的 UniProt 登录号数量。</summary>
        Public Property UniqueAccession As Integer

        ''' <summary>ChEBI 索引的条目数量。</summary>
        Public Property ChebiEntries As Integer

        ''' <summary>UniProt 缓存命中的条数。</summary>
        Public Property SequenceCacheHits As Integer

        ''' <summary>UniProt 实际下载的条数。</summary>
        Public Property SequenceDownloaded As Integer

        ''' <summary>把统计渲染为多行文本。</summary>
        ''' <returns>按流程顺序排列的漏斗文本。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"chebi index entries    : {ChebiEntries}")
            Call sb.AppendLine($"brenda measurements    : {BrendaMeasurements}")
            Call sb.AppendLine($"valid kcat             : {ValidKcat}")
            Call sb.AppendLine($"cofactor substrate skip: {CofactorSubstrateSkipped}")
            Call sb.AppendLine($"substrate not mapped   : {SubstrateMissing}")
            Call sb.AppendLine($"substrate loose matched: {SubstrateLooseMatched}")
            Call sb.AppendLine($"product not mapped     : {ProductMissing}")
            Call sb.AppendLine($"cofactor-only product  : {CofactorOnlyProduct}")
            Call sb.AppendLine($"vmax missing (dropped) : {VmaxMissing}")
            Call sb.AppendLine($"km imputed             : {KmImputed}")
            Call sb.AppendLine($"km missing (dropped)   : {KmMissing}")
            Call sb.AppendLine($"candidates             : {Candidates}")
            Call sb.AppendLine($"sampled                : {Sampled}")
            Call sb.AppendLine($"sequence downloaded    : {SequenceDownloaded}")
            Call sb.AppendLine($"sequence cache hits    : {SequenceCacheHits}")
            Call sb.AppendLine($"sequence missing       : {SequenceMissing}")
            Call sb.AppendLine($"rejected by validate   : {Rejected}")
            Call sb.AppendLine($"train / test           : {TrainCount} / {TestCount}")
            Call sb.AppendLine($"unique EC / accession  : {UniqueEc} / {UniqueAccession}")

            Return sb.ToString()
        End Function

        ''' <summary>返回单行摘要。</summary>
        ''' <returns>包含候选、训练与测试数量的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"candidates={Candidates} sampled={Sampled} train={TrainCount} test={TestCount} EC={UniqueEc}"
        End Function

    End Class

    ''' <summary>
    ''' 数据集构建结果：训练集、测试集、统计与各类待补清单。
    ''' </summary>
    Public Class KcatDatasetResult

        ''' <summary>构建时使用的参数。</summary>
        Public Property Options As KcatDatasetOptions

        ''' <summary>训练集样本。</summary>
        Public Property Train As KcatSample() = New KcatSample() {}

        ''' <summary>测试集样本。</summary>
        Public Property Test As KcatSample() = New KcatSample() {}

        ''' <summary>逐级统计。</summary>
        Public Property Statistics As New KcatDatasetStatistics

        ''' <summary>ChEBI 中查不到 SMILES 的化合物名称（待补清单）。</summary>
        Public Property UnmatchedCompounds As String() = New String() {}

        ''' <summary>无法取得序列的 UniProt 登录号。</summary>
        Public Property MissingSequences As String() = New String() {}

        ''' <summary>训练集与测试集的合集。</summary>
        Public ReadOnly Property Samples As KcatSample()
            Get
                Return If(Train, New KcatSample() {}).Concat(If(Test, New KcatSample() {})).ToArray()
            End Get
        End Property

        ''' <summary>
        ''' 把数据集与统计写入目录。
        ''' </summary>
        ''' <param name="outputDir">输出目录，不存在时创建。</param>
        ''' <param name="datasetPath">写出的完整数据集路径。</param>
        ''' <param name="trainPath">写出的训练集路径。</param>
        ''' <param name="testPath">写出的测试集路径。</param>
        ''' <param name="statisticsPath">写出的统计文本路径。</param>
        ''' <param name="unmatchedPath">写出的待补化合物清单路径。</param>
        Public Sub ExportTo(outputDir As String, ByRef datasetPath As String, ByRef trainPath As String,
                            ByRef testPath As String, ByRef statisticsPath As String, ByRef unmatchedPath As String)
            If String.IsNullOrWhiteSpace(outputDir) Then
                Throw New ArgumentException("输出目录不能为空", NameOf(outputDir))
            End If

            Call Directory.CreateDirectory(outputDir)

            datasetPath = Path.Combine(outputDir, "kcat-dataset.csv")
            trainPath = Path.Combine(outputDir, "kcat-dataset-train.csv")
            testPath = Path.Combine(outputDir, "kcat-dataset-test.csv")
            statisticsPath = Path.Combine(outputDir, "kcat-dataset-statistics.txt")
            unmatchedPath = Path.Combine(outputDir, "kcat-unmatched-compounds.txt")

            Call KcatDatasetIO.SaveSamples(Samples, datasetPath)
            Call KcatDatasetIO.SaveSamples(Train, trainPath)
            Call KcatDatasetIO.SaveSamples(Test, testPath)

            Call File.WriteAllText(statisticsPath, Statistics.FormatSummary(), Encoding.UTF8)

            Dim unmatched As New List(Of String)

            Call unmatched.Add("# compound names without a ChEBI SMILES match")

            If UnmatchedCompounds IsNot Nothing Then
                Call unmatched.AddRange(UnmatchedCompounds)
            End If

            Call File.WriteAllText(unmatchedPath, String.Join(ControlChars.Lf, unmatched), Encoding.UTF8)
        End Sub

        ''' <summary>返回数据集的可读摘要。</summary>
        ''' <returns>包含训练/测试数量与候选漏斗的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"kcat dataset: train={Train.Length} test={Test.Length} [{Statistics}]"
        End Function

    End Class

    ''' <summary>内部使用的候选样本（尚未补全序列）。</summary>
    Friend Class KcatCandidate

        Public Property ID As String
        Public Property EcNumber As String
        Public Property Accession As String
        Public Property ProteinIndex As String
        Public Property Substrate As String
        Public Property SubstrateSmiles As String
        Public Property Product As String
        Public Property ProductSmiles As String
        Public Property Organism As String
        Public Property Kcat As Double
        Public Property Km As Double
        Public Property Vmax As Double
        Public Property Direction As Integer = -1

    End Class

    ''' <summary>
    ''' 端到端数据集构建：BRENDA 测量 → ChEBI 名称转 SMILES → 分层抽样 → UniProt 序列 → 训练/测试集。
    ''' </summary>
    ''' <remarks>
    ''' 顺序刻意设计为「先过滤与抽样，再取序列」：BRENDA 全量有数万个登录号，
    ''' 若先补序列会产生数万次 HTTP 请求；先按 SMILES 齐备性过滤并抽样，
    ''' 可以把网络开销压到抽样规模以内。
    ''' </remarks>
    Public Module KcatDatasetPipeline

        ''' <summary>
        ''' 构建 kcat 训练数据集。
        ''' </summary>
        ''' <param name="options">构建参数。</param>
        ''' <param name="index">可复用的 ChEBI 索引；为空时按参数装载。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>包含训练集、测试集与统计的数据集结果。</returns>
        Public Function Build(options As KcatDatasetOptions,
                              Optional index As ChebiCompoundIndex = Nothing,
                              Optional log As Action(Of String) = Nothing) As KcatDatasetResult
            If options Is Nothing Then Throw New ArgumentNullException(NameOf(options))

            Dim [error] As String = Nothing

            If Not options.Validate([error]) Then
                Throw New ArgumentException([error])
            End If

            Dim statistics As New KcatDatasetStatistics()
            Dim result As New KcatDatasetResult With {.Options = options, .Statistics = statistics}

            ' 1) BRENDA 测量表
            Call log?.Invoke("step 1/6: loading BRENDA measurements")

            Dim db As BrendaDatabase = BrendaDatabase.Load(options.BrendaPath, BrendaFormat.Auto,
                                                          options.BrendaTake, Nothing, log)
            Dim exported As BrendaKcatDataset = BrendaKcatDatasetBuilder.Build(db.Enzymes, New BrendaKcatOptions With {
                .Aggregate = False,
                .RequireAccession = options.RequireAccession,
                .MaxWarnings = 0
            })

            Dim rows As BrendaKcatMeasurementRow() = exported.Measurements

            statistics.BrendaMeasurements = rows.Length

            Call log?.Invoke($"brenda measurements: {rows.Length} (skipped without accession {exported.SkippedWithoutAccession})")

            ' 2) ChEBI 索引
            Call log?.Invoke("step 2/6: loading chebi compound index")

            Dim chebi As ChebiCompoundIndex = If(index,
                                                 ChebiCompoundIndex.Load(options.ChebiOboPath,
                                                                         options.ChebiCachePath,
                                                                         options.RebuildChebiCache,
                                                                         log))

            statistics.ChebiEntries = chebi.Count

            ' 3) 候选样本
            Call log?.Invoke("step 3/6: assembling candidates")

            Dim ecKm As Dictionary(Of String, Double) = buildEcKmMedians(rows)
            Dim candidates As List(Of KcatCandidate) = collectCandidates(rows, options, chebi, ecKm, statistics)

            statistics.Candidates = candidates.Count

            Call log?.Invoke($"candidates: {candidates.Count}")

            If candidates.Count = 0 Then
                Throw New InvalidOperationException(
                    "没有可用的候选样本：底物与产物的 SMILES 都没有映射成功。" & ControlChars.CrLf &
                    statistics.FormatSummary())
            End If

            ' 4) 分层抽样
            Call log?.Invoke("step 4/6: stratified sampling")

            Dim sampled As List(Of KcatCandidate) = stratifiedSample(candidates, options.SampleSize, options.Seed)

            statistics.Sampled = sampled.Count

            Call log?.Invoke($"sampled: {sampled.Count} (target {options.SampleSize})")

            ' 5) UniProt 序列
            Call log?.Invoke("step 5/6: resolving uniprot sequences")

            Dim provider As New UniProtSequenceProvider(options.UniProtCacheDir) With {
                .Concurrency = options.UniProtConcurrency,
                .Retry = options.UniProtRetry,
                .TimeoutMs = options.UniProtTimeoutMs
            }

            Dim accessions As String() = sampled _
                .Select(Function(item) item.Accession) _
                .Where(Function(item) Not String.IsNullOrWhiteSpace(item)) _
                .Distinct(StringComparer.OrdinalIgnoreCase) _
                .ToArray()

            Dim sequences As Dictionary(Of String, String) = provider.Fetch(accessions, log)

            statistics.SequenceCacheHits = provider.CacheHits
            statistics.SequenceDownloaded = provider.Downloaded
            result.MissingSequences = provider.Failed

            ' 6) 组装 KcatSample 并划分
            Call log?.Invoke("step 6/6: building samples and splitting")

            Dim samples As New List(Of KcatSample)(sampled.Count)

            For Each item As KcatCandidate In sampled
                Dim sequence As String = Nothing

                If String.IsNullOrWhiteSpace(item.Accession) OrElse
                   Not sequences.TryGetValue(item.Accession, sequence) OrElse
                   String.IsNullOrWhiteSpace(sequence) Then
                    statistics.SequenceMissing += 1
                    Continue For
                End If

                Dim sample As New KcatSample With {
                    .ID = item.ID,
                    .ProteinId = item.Accession,
                    .Sequence = sequence,
                    .Smiles = item.SubstrateSmiles,
                    .ProductSmiles = item.ProductSmiles,
                    .Direction = item.Direction,
                    .EcNumber = item.EcNumber,
                    .Kcat = item.Kcat,
                    .Vmax = item.Vmax,
                    .Km = item.Km
                }

                Dim reason As String = Nothing

                If Not sample.Validate(requireLabel:=True, [error]:=reason) Then
                    statistics.Rejected += 1
                    Call log?.Invoke($"reject sample {item.ID}: {reason}")
                    Continue For
                End If

                Call samples.Add(sample)
            Next

            statistics.SequenceMissing += 0

            If samples.Count < 16 Then
                Throw New InvalidOperationException(
                    $"最终只得到 {samples.Count} 条可用样本，至少需要 16 条才能训练。" & ControlChars.CrLf &
                    statistics.FormatSummary())
            End If

            Dim train As KcatSample() = Nothing
            Dim test As KcatSample() = Nothing

            Call splitSamples(samples, options.TrainRatio, options.Seed, train, test)

            result.Train = train
            result.Test = test

            statistics.TrainCount = train.Length
            statistics.TestCount = test.Length
            statistics.UniqueEc = samples.Select(Function(item) item.EcNumber).
                Where(Function(item) Not String.IsNullOrWhiteSpace(item)).
                Distinct(StringComparer.Ordinal).
                Count()
            statistics.UniqueAccession = samples.Select(Function(item) item.ProteinId).
                Where(Function(item) Not String.IsNullOrWhiteSpace(item)).
                Distinct(StringComparer.OrdinalIgnoreCase).
                Count()
            result.UnmatchedCompounds = chebi.Unmatched

            Call log?.Invoke("dataset built:" & ControlChars.CrLf & statistics.FormatSummary())

            Return result
        End Function

        ''' <summary>
        ''' 统计每个 EC 下 Km 的中位数，用于在单条测量缺 Km 时插补。
        ''' </summary>
        Private Function buildEcKmMedians(rows As BrendaKcatMeasurementRow()) As Dictionary(Of String, Double)
            Dim buckets As New Dictionary(Of String, List(Of Double))(StringComparer.Ordinal)

            For Each row As BrendaKcatMeasurementRow In rows
                If row Is Nothing OrElse Double.IsNaN(row.Km) OrElse row.Km <= 0 Then Continue For

                Dim key As String = If(row.EcNumber, "")

                If Not buckets.ContainsKey(key) Then
                    buckets(key) = New List(Of Double)
                End If

                Call buckets(key).Add(row.Km)
            Next

            Dim result As New Dictionary(Of String, Double)(StringComparer.Ordinal)

            For Each item As KeyValuePair(Of String, List(Of Double)) In buckets
                Dim values As List(Of Double) = item.Value.OrderBy(Function(v) v).ToList()

                result(item.Key) = If(values.Count Mod 2 = 1,
                                      values(values.Count \ 2),
                                      (values(values.Count \ 2 - 1) + values(values.Count \ 2)) / 2)
            Next

            Return result
        End Function

        ''' <summary>把 BRENDA 测量行投影成候选样本。</summary>
        Private Function collectCandidates(rows As BrendaKcatMeasurementRow(), options As KcatDatasetOptions,
                                           index As ChebiCompoundIndex, ecKm As Dictionary(Of String, Double),
                                           statistics As KcatDatasetStatistics) As List(Of KcatCandidate)
            Dim list As New List(Of KcatCandidate)(rows.Length)

            For Each row As BrendaKcatMeasurementRow In rows
                If row Is Nothing Then Continue For
                If Double.IsNaN(row.Kcat) OrElse row.Kcat <= 0 Then Continue For

                statistics.ValidKcat += 1

                Dim substrate As String = If(row.Substrate, "").Trim()

                If options.IsCofactor(substrate) Then
                    statistics.CofactorSubstrateSkipped += 1
                    Continue For
                End If

                Dim substrateSmiles As String = Nothing
                Dim method As String = Nothing

                If substrate.Length = 0 OrElse Not index.TryGetSmiles(substrate, substrateSmiles, method) Then
                    statistics.SubstrateMissing += 1
                    Continue For
                End If

                If String.Equals(method, "loose", StringComparison.OrdinalIgnoreCase) Then
                    statistics.SubstrateLooseMatched += 1
                End If

                Dim product As String = Nothing
                Dim productSmiles As String = Nothing
                Dim cofactorOnly As Boolean = False

                If Not selectProduct(row.Products, options, index, productSmiles, product, cofactorOnly) Then
                    statistics.ProductMissing += 1
                    Continue For
                End If

                If cofactorOnly Then
                    statistics.CofactorOnlyProduct += 1
                End If

                ' 连续标签必须齐备才能训练：Vmax 不用 kcat 冒充，缺失即剔除
                Dim vmax As Double = row.Vmax

                If Double.IsNaN(vmax) OrElse vmax <= 0 Then
                    statistics.VmaxMissing += 1
                    Continue For
                End If

                Dim km As Double = row.Km

                If Double.IsNaN(km) OrElse km <= 0 Then
                    Dim fallback As Double = Double.NaN

                    If options.ImputeKm Then
                        Call ecKm.TryGetValue(If(row.EcNumber, ""), fallback)
                    End If

                    If Double.IsNaN(fallback) OrElse fallback <= 0 Then
                        statistics.KmMissing += 1
                        Continue For
                    End If

                    km = fallback
                    statistics.KmImputed += 1
                End If

                Call list.Add(New KcatCandidate With {
                    .ID = row.ID,
                    .EcNumber = row.EcNumber,
                    .Accession = row.Uniprot,
                    .ProteinIndex = row.ProteinIndex,
                    .Substrate = substrate,
                    .SubstrateSmiles = substrateSmiles,
                    .Product = product,
                    .ProductSmiles = productSmiles,
                    .Organism = row.Organism,
                    .Kcat = row.Kcat,
                    .Km = km,
                    .Vmax = vmax,
                    .Direction = row.Direction
                })
            Next

            Return list
        End Function

        ''' <summary>
        ''' 从分号分隔的产物名称中挑出真正的反应产物，优先跳过辅因子。
        ''' </summary>
        Private Function selectProduct(products As String, options As KcatDatasetOptions, index As ChebiCompoundIndex,
                                       ByRef smiles As String, ByRef name As String,
                                       ByRef cofactorOnly As Boolean) As Boolean
            smiles = Nothing
            name = Nothing
            cofactorOnly = False

            If String.IsNullOrWhiteSpace(products) Then Return False

            Dim fallbackName As String = Nothing
            Dim fallbackSmiles As String = Nothing

            For Each part As String In products.Split(";"c)
                Dim item As String = part.Trim()

                If item.Length = 0 Then Continue For

                Dim mapped As String = Nothing
                Dim method As String = Nothing

                If Not index.TryGetSmiles(item, mapped, method) Then Continue For

                If options.IsCofactor(item) Then
                    If fallbackSmiles Is Nothing Then
                        fallbackSmiles = mapped
                        fallbackName = item
                    End If
                Else
                    smiles = mapped
                    name = item

                    Return True
                End If
            Next

            If fallbackSmiles IsNot Nothing Then
                smiles = fallbackSmiles
                name = fallbackName
                cofactorOnly = True

                Return True
            End If

            Return False
        End Function

        ''' <summary>
        ''' 按 EC 分层抽样：每个 EC 组内洗牌之后轮转抽取，保证小 EC 也有样本且结果可复现。
        ''' </summary>
        Private Function stratifiedSample(candidates As List(Of KcatCandidate), size As Integer,
                                          seed As Integer) As List(Of KcatCandidate)
            If size <= 0 OrElse candidates.Count <= size Then Return candidates

            Dim ordered As List(Of KcatCandidate) = candidates _
                .OrderBy(Function(item) item.EcNumber, StringComparer.Ordinal) _
                .ThenBy(Function(item) item.ID, StringComparer.Ordinal) _
                .ToList()

            Dim groups As New Dictionary(Of String, List(Of KcatCandidate))(StringComparer.Ordinal)
            Dim groupOrder As New List(Of String)

            For Each item As KcatCandidate In ordered
                Dim key As String = If(item.EcNumber, "")

                If Not groups.ContainsKey(key) Then
                    groups(key) = New List(Of KcatCandidate)
                    Call groupOrder.Add(key)
                End If

                Call groups(key).Add(item)
            Next

            Dim random As New Random(seed)

            For Each key As String In groupOrder
                Call shuffle(groups(key), random)
            Next

            Dim result As New List(Of KcatCandidate)(size)
            Dim round As Integer = 0

            While result.Count < size
                Dim added As Integer = 0

                For Each key As String In groupOrder
                    Dim items As List(Of KcatCandidate) = groups(key)

                    If round >= items.Count Then Continue For

                    Call result.Add(items(round))
                    added += 1

                    If result.Count >= size Then Exit For
                Next

                If added = 0 Then Exit While

                round += 1
            End While

            Return result
        End Function

        ''' <summary>Fisher-Yates 洗牌。</summary>
        Private Sub shuffle(Of T)(items As List(Of T), random As Random)
            For i As Integer = items.Count - 1 To 1 Step -1
                Dim j As Integer = random.Next(i + 1)
                Dim temp As T = items(i)

                items(i) = items(j)
                items(j) = temp
            Next
        End Sub

        ''' <summary>按比例划分训练集与测试集（固定种子可复现）。</summary>
        Private Sub splitSamples(samples As List(Of KcatSample), ratio As Double, seed As Integer,
                                 ByRef train As KcatSample(), ByRef test As KcatSample())
            Dim ordered As List(Of KcatSample) = samples _
                .OrderBy(Function(item) item.ID, StringComparer.Ordinal) _
                .ToList()

            Call shuffle(ordered, New Random(seed))

            Dim trainCount As Integer = CInt(Math.Floor(ordered.Count * ratio))

            If trainCount < 1 Then trainCount = 1
            If trainCount >= ordered.Count Then trainCount = ordered.Count - 1

            train = ordered.Take(trainCount).ToArray()
            test = ordered.Skip(trainCount).ToArray()
        End Sub

    End Module

End Namespace
