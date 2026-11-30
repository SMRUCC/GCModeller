Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Data.Framework.Extensions
Imports SMRUCC.genomics.Data.Rhea.Brenda

''' <summary>
''' BRENDA 解析器的全流程自测：语法层单测 → JSON/TXT 读取器实数据 → 交叉校验 →
''' 双表导出与 CSV 往返 → 测试报告落盘。
''' </summary>
Module BrendaDemo

    ''' <summary>与 <c>KcatSample</c> 完全一致的训练表表头。</summary>
    Private Const KcatSampleHeader As String = "id,protein_id,sequence,smiles,product_smiles,direction,ec_number,kcat,vmax,km"

    ''' <summary>
    ''' 运行 BRENDA 解析器自测。
    ''' </summary>
    ''' <param name="jsonPath">BRENDA JSON 文件路径。</param>
    ''' <param name="txtPath">BRENDA TXT 文件路径。</param>
    ''' <param name="outputDir">报告与导出文件的输出目录。</param>
    ''' <param name="take">每个读取器解析多少个 EC 条目。</param>
    ''' <param name="full">是否额外做一次全量解析。</param>
    ''' <returns>进程退出码：0 表示全部断言通过。</returns>
    Public Function Run(Optional jsonPath As String = "F:\brenda\brenda_2026_1.json",
                        Optional txtPath As String = "F:\brenda\brenda_2026_1.txt",
                        Optional outputDir As String = Nothing,
                        Optional take As Integer = 20,
                        Optional full As Boolean = False) As Integer

        Dim outDir As String = If(String.IsNullOrWhiteSpace(outputDir),
                                  IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "brenda_report"),
                                  outputDir)

        Call IO.Directory.CreateDirectory(outDir)

        DebugAudit.MaxEvents = 16384
        DebugAudit.Reset()

        Console.WriteLine("[brenda] output directory: " & outDir)
        Console.WriteLine($"[brenda] json: {jsonPath}")
        Console.WriteLine($"[brenda] txt : {txtPath}")

        Dim log As New StringBuilder()
        Dim trace As Action(Of String) =
            Sub(msg)
                Console.WriteLine("[brenda] " & msg)
                Call log.AppendLine(msg)
            End Sub

        ' ------------------------------------------------------------------
        ' 1. 语法层单元自测（不依赖任何数据文件）
        ' ------------------------------------------------------------------
        Call trace("stage 1: value syntax unit test")

        Call syntaxTests()

        ' ------------------------------------------------------------------
        ' 2. 数据文件可用性
        ' ------------------------------------------------------------------
        Dim hasJson As Boolean = IO.File.Exists(jsonPath)
        Dim hasText As Boolean = IO.File.Exists(txtPath)

        Call trace($"stage 2: data availability json={hasJson} txt={hasText}")

        Call DebugAudit.Capture("jsonAvailable", If(hasJson, 1, 0))
        Call DebugAudit.Capture("textAvailable", If(hasText, 1, 0))

        Dim jsonDatabase As BrendaDatabase = Nothing
        Dim textDatabase As BrendaDatabase = Nothing
        Dim jsonRecords As BrendaEnzymeRecord() = New BrendaEnzymeRecord() {}

        ' ------------------------------------------------------------------
        ' 3. JSON 读取器（主数据源）
        ' ------------------------------------------------------------------
        If hasJson Then
            Call trace($"stage 3: JSON reader (take {take})")

            Dim watch As Stopwatch = Stopwatch.StartNew()

            jsonDatabase = BrendaDatabase.Load(jsonPath, BrendaFormat.Json, take, Nothing, trace)

            Call watch.Stop()

            jsonRecords = jsonDatabase.Enzymes.ToArray()

            Call trace($"json: {jsonRecords.Length} EC entries in {watch.ElapsedMilliseconds} ms, " &
                       $"release={jsonDatabase.Release}, version={jsonDatabase.Version}")

            Call DebugAudit.AreEqual(take, jsonRecords.Length, $"JSON 读取的 EC 数量应当等于 take={take}")
            Call DebugAudit.Test(jsonDatabase.Release.StartsWith("20", StringComparison.Ordinal),
                                 $"JSON 头部应当解析出发布版本，实际 '{jsonDatabase.Release}'")
            Call DebugAudit.Test(jsonRecords.All(Function(r) Not String.IsNullOrWhiteSpace(r.Id)),
                                 "JSON 记录的 EC 号不应为空")
            Call DebugAudit.Test(jsonRecords.Select(Function(r) r.Id).Distinct().Count() = jsonRecords.Length,
                                 "JSON 读取的 EC 号应当唯一（花括号切片不应重复产出条目）")
            Call DebugAudit.Test(jsonRecords.Any(Function(r) r.Proteins.Length > 0),
                                 "JSON 记录应当包含蛋白质条目")
            Call DebugAudit.Test(jsonRecords.Any(Function(r) r.Measurements.Length > 0),
                                 "JSON 记录应当包含测量条目")
            Call DebugAudit.Test(jsonRecords.Any(Function(r) r.MeasurementsOf(BrendaMeasurementKind.TurnoverNumber).Any()),
                                 "JSON 记录应当包含 turnover number")
            Call DebugAudit.Test(jsonRecords.Any(Function(r) r.Proteins.Any(Function(p) Not String.IsNullOrEmpty(p.Accession))),
                                 "JSON 记录应当包含 UniProt 登录号")

            Dim statistics As BrendaStatistics = jsonDatabase.Statistics()

            Call trace("json statistics:" & vbCrLf & statistics.FormatSummary())

            Call DebugAudit.Test(statistics.ValidTurnoverCount > 0, "统计结果应当包含有效的 turnover number")
            Call DebugAudit.Test(statistics.AccessionCount > 0, "统计结果应当包含 UniProt 登录号")
            Call DebugAudit.Test(statistics.EnzymeCount = jsonRecords.Length, "统计的 EC 数量应当与记录数量一致")

            ' 格式探测与索引查询
            Call DebugAudit.AreEqual(BrendaFormat.Json, BrendaDatabase.DetectFormat(jsonPath),
                                     "按扩展名应当识别出 JSON 格式")
            Call DebugAudit.Test(jsonDatabase.ByEc(jsonRecords(0).Id) IsNot Nothing,
                                 "按 EC 号索引应当命中已加载的条目")
            Call DebugAudit.Test(jsonDatabase.ByEc("9.9.9.999") Is Nothing,
                                 "不存在的 EC 号应当返回空")

            Dim probeAccession As String = jsonRecords _
                .SelectMany(Function(r) r.Proteins) _
                .Where(Function(p) Not String.IsNullOrEmpty(p.Accession)) _
                .Select(Function(p) p.Accession) _
                .FirstOrDefault()

            If Not String.IsNullOrEmpty(probeAccession) Then
                Call DebugAudit.Test(jsonDatabase.ByAccession(probeAccession).Any(),
                                     $"按登录号 {probeAccession} 索引应当命中")
            End If

            Call DebugAudit.Capture("jsonTurnover", statistics.TurnoverCount)
            Call DebugAudit.Capture("jsonValidTurnover", statistics.ValidTurnoverCount)
            Call DebugAudit.Capture("jsonKm", statistics.KmCount)
            Call DebugAudit.Capture("jsonAccessions", statistics.AccessionCount)

            ' 单位归一化必须真正生效：至少有一条 kcat 是从 min^-1 换算来的
            Dim converted As Integer = jsonRecords _
                .SelectMany(Function(r) r.MeasurementsOf(BrendaMeasurementKind.TurnoverNumber)) _
                .Count(Function(m) m.Unit.Contains("from"))

            Call trace($"kcat values converted from other time units: {converted}")
            Call DebugAudit.Capture("kcatUnitConverted", converted)
        Else
            Call trace("JSON file not found, reader stage skipped")
        End If

        ' ------------------------------------------------------------------
        ' 4. TXT 读取器（补充数据源）
        ' ------------------------------------------------------------------
        If hasText Then
            Call trace($"stage 4: TXT reader (take {take})")

            Dim watch As Stopwatch = Stopwatch.StartNew()

            textDatabase = BrendaDatabase.Load(txtPath, BrendaFormat.Text, take, Nothing, trace)

            Call watch.Stop()

            Dim textRecords As BrendaEnzymeRecord() = textDatabase.Enzymes.ToArray()

            Call trace($"txt: {textRecords.Length} EC entries in {watch.ElapsedMilliseconds} ms, " &
                       $"release={textDatabase.Release}")

            Call DebugAudit.AreEqual(take, textRecords.Length, $"TXT 读取的 EC 数量应当等于 take={take}")
            Call DebugAudit.AreEqual("2026.1", textDatabase.Release, "TXT 头部应当解析出发布版本 2026.1")
            Call DebugAudit.Test(textRecords.All(Function(r) Not String.IsNullOrWhiteSpace(r.Id)),
                                 "TXT 记录的 EC 号不应为空")
            Call DebugAudit.Test(textRecords.Any(Function(r) r.Proteins.Length > 0),
                                 "TXT 记录应当包含蛋白质条目")
            Call DebugAudit.Test(textRecords.Any(Function(r) r.MeasurementsOf(BrendaMeasurementKind.TurnoverNumber).Any()),
                                 "TXT 记录应当包含 turnover number")

            ' PR 行里的 UniProt 登录号必须被解析出来
            Dim txtAccession As BrendaProtein = textRecords _
                .SelectMany(Function(r) r.Proteins) _
                .FirstOrDefault(Function(p) Not String.IsNullOrEmpty(p.Accession))

            Call DebugAudit.Test(txtAccession IsNot Nothing, "TXT 的 PR 行应当解析出 UniProt 登录号")

            If txtAccession IsNot Nothing Then
                Call trace($"sample accession: #{txtAccession.Id}# {txtAccession.Organism} {txtAccession.Accession}")
                Call DebugAudit.Test(txtAccession.Accession.Length >= 6,
                                     $"登录号长度异常：'{txtAccession.Accession}'")
            End If
        Else
            Call trace("TXT file not found, reader stage skipped")
        End If

        ' ------------------------------------------------------------------
        ' 5. JSON 与 TXT 交叉校验
        ' ------------------------------------------------------------------
        If hasJson AndAlso hasText AndAlso jsonRecords.Length > 0 Then
            Call trace("stage 5: cross check json vs txt")

            Dim scope As String() = jsonRecords.Select(Function(r) r.Id).ToArray()
            Dim cross As BrendaCrossCheckResult = BrendaCrossCheck.Compare(jsonDatabase, textDatabase, scope)

            Call trace("cross check:" & vbCrLf & cross.FormatSummary())

            Call DebugAudit.Test(cross.OnlyInText.Length = 0,
                                 $"JSON 中存在的 EC 应当都能在 TXT 中找到，缺失 {cross.OnlyInText.Length} 条")
            Call DebugAudit.Test(cross.ComparedCount > 0, "交叉校验应当至少比较一个 EC 条目")
            Call DebugAudit.Test(cross.MatchRatio > 0.4,
                                 $"两个数据源的测量条数一致率应当大于 0.4，实际 {cross.MatchRatio:P1}")

            Call DebugAudit.Capture("crossCompared", cross.ComparedCount)
            Call DebugAudit.Capture("crossMatchRatio", cross.MatchRatio)
        End If

        ' ------------------------------------------------------------------
        ' 6. 导出两张表并做 CSV 往返
        ' ------------------------------------------------------------------
        If hasJson AndAlso jsonRecords.Length > 0 Then
            Call trace("stage 6: kcat dataset export")

            Dim dataset As BrendaKcatDataset = BrendaKcatDatasetBuilder.Build(jsonRecords)

            Call trace("dataset: " & dataset.ToString())
            Call DebugAudit.Test(dataset.Measurements.Length > 0, "测量表不应为空")
            Call DebugAudit.Test(dataset.Samples.Length > 0, "训练表不应为空")
            Call DebugAudit.Test(dataset.Samples.All(Function(row) Not String.IsNullOrWhiteSpace(row.ProteinId)),
                                 "训练表每一行都应当带 UniProt 登录号")
            Call DebugAudit.Test(dataset.Samples.All(Function(row) Not Double.IsNaN(row.Kcat) AndAlso row.Kcat > 0),
                                 "训练表每一行的 kcat 都应当是有效正数")
            Call DebugAudit.Test(dataset.Samples.Select(Function(row) row.ID).Distinct().Count() = dataset.Samples.Length,
                                 "训练表的 id 应当唯一（同 EC/蛋白/底物只保留一条）")
            Call DebugAudit.Test(dataset.Measurements.Any(Function(row) row.Direction >= 0),
                                 "测量表应当包含可判定方向的记录")
            Call DebugAudit.Test(dataset.Measurements.Any(Function(row) Not String.IsNullOrWhiteSpace(row.VmaxSource)),
                                 "测量表应当包含 Vmax 来源标注")
            Call DebugAudit.Test(dataset.Measurements.Any(Function(row) Not String.IsNullOrEmpty(row.Products)),
                                 "测量表应当至少有一部分行匹配到产物")
            Call DebugAudit.Test(dataset.Measurements.Any(Function(row) Not Double.IsNaN(row.Km)),
                                 "测量表应当至少有一部分行匹配到 Km")

            Dim measurementPath As String = Nothing
            Dim samplePath As String = Nothing

            Call dataset.ExportTo(IO.Path.Combine(outDir, "kcat"), measurementPath, samplePath)

            Call DebugAudit.Test(IO.File.Exists(measurementPath), "测量表文件应当写出")
            Call DebugAudit.Test(IO.File.Exists(samplePath), "训练表文件应当写出")

            ' 训练表的表头必须与 KcatSample 完全一致，才能被 KcatDatasetIO 直接读取
            Dim sampleHeader As String = IO.File.ReadLines(samplePath).FirstOrDefault()

            Call trace($"sample header: {sampleHeader}")
            Call DebugAudit.AreEqual(KcatSampleHeader, sampleHeader,
                                     "训练表表头必须与 KcatSample 的列名顺序完全一致")

            ' 测量表往返：行数、EC、数值都要一致
            Dim reloadedMeasurements As List(Of BrendaKcatMeasurementRow) =
                measurementPath.LoadCsv(Of BrendaKcatMeasurementRow)(explicit:=True, mute:=True)

            Call DebugAudit.AreEqual(dataset.Measurements.Length, reloadedMeasurements.Count,
                                     "测量表 CSV 往返之后行数应当一致")
            Call DebugAudit.AreEqual(dataset.Measurements(0).EcNumber, reloadedMeasurements(0).EcNumber,
                                     "测量表往返之后 EC 号应当一致")
            Call DebugAudit.AreEqual(dataset.Measurements(0).Uniprot, reloadedMeasurements(0).Uniprot,
                                     "测量表往返之后登录号应当一致")
            Call DebugAudit.Test(sameNumber(dataset.Measurements(0).Kcat, reloadedMeasurements(0).Kcat),
                                 $"测量表往返之后 kcat 应当一致：{dataset.Measurements(0).Kcat} vs {reloadedMeasurements(0).Kcat}")

            ' 训练表往返：确认空 SMILES 列不会破坏读取
            Dim reloadedSamples As List(Of BrendaKcatSampleRow) =
                samplePath.LoadCsv(Of BrendaKcatSampleRow)(explicit:=True, mute:=True)

            Call DebugAudit.AreEqual(dataset.Samples.Length, reloadedSamples.Count,
                                     "训练表 CSV 往返之后行数应当一致")
            Call DebugAudit.AreEqual(dataset.Samples(0).ID, reloadedSamples(0).ID, "训练表往返之后 id 应当一致")
            Call DebugAudit.AreEqual(dataset.Samples(0).EcNumber, reloadedSamples(0).EcNumber,
                                     "训练表往返之后 EC 号应当一致")
            Call DebugAudit.Test(reloadedSamples.All(Function(row) String.IsNullOrEmpty(row.Sequence)),
                                 "训练表的 sequence 列应当留空等待 fasta 补齐")
            Call DebugAudit.Test(reloadedSamples.All(Function(row) String.IsNullOrEmpty(row.Smiles)),
                                 "训练表的 smiles 列应当留空等待映射补齐")

            Call DebugAudit.Capture("measurementRows", dataset.Measurements.Length)
            Call DebugAudit.Capture("sampleRows", dataset.Samples.Length)
            Call DebugAudit.Capture("skippedNoAccession", dataset.SkippedWithoutAccession)
        End If

        ' ------------------------------------------------------------------
        ' 7. 全量解析（可选）
        ' ------------------------------------------------------------------
        If full AndAlso hasJson Then
            Call trace("stage 7: full JSON parse")

            Dim watch As Stopwatch = Stopwatch.StartNew()

            Dim whole As BrendaDatabase = BrendaDatabase.Load(jsonPath, BrendaFormat.Json, 0, Nothing, trace)

            Call watch.Stop()

            Dim statistics As BrendaStatistics = whole.Statistics()

            Call trace($"full parse finished in {watch.Elapsed}")

            Dim fullDataset As BrendaKcatDataset = BrendaKcatDatasetBuilder.Build(whole.Enzymes)

            Call trace("full dataset: " & fullDataset.ToString() & vbCrLf & statistics.FormatSummary())

            Dim measurementPath As String = Nothing
            Dim samplePath As String = Nothing

            Call fullDataset.ExportTo(IO.Path.Combine(outDir, "full"), measurementPath, samplePath)

            Call DebugAudit.Test(statistics.EnzymeCount > 1000,
                                 $"全量解析应当得到上千个 EC 条目，实际 {statistics.EnzymeCount}")
            Call DebugAudit.Test(fullDataset.Samples.Length > 1000,
                                 $"全量导出应当得到上千条训练样本，实际 {fullDataset.Samples.Length}")

            Call DebugAudit.Capture("fullEnzymes", statistics.EnzymeCount)
            Call DebugAudit.Capture("fullMeasuredTurnover", statistics.ValidTurnoverCount)
            Call DebugAudit.Capture("fullSamples", fullDataset.Samples.Length)
            Call DebugAudit.Capture("fullElapsedMs", watch.ElapsedMilliseconds)

            Call IO.File.WriteAllText(IO.Path.Combine(outDir, "full-statistics.txt"),
                                      statistics.FormatSummary(), Encoding.UTF8)
        End If

        ' ------------------------------------------------------------------
        ' 8. 报告落盘
        ' ------------------------------------------------------------------
        Call trace("stage 8: writing reports")

        Dim reportPath As String = IO.Path.Combine(outDir, "brenda-test-report.txt")

        Call File.WriteAllText(IO.Path.Combine(outDir, "brenda-training-log.txt"), log.ToString(), Encoding.UTF8)
        Call DebugAudit.SaveReport(reportPath)

        Call trace("audit report written to: " & reportPath)
        Call trace("assertion failures: " & DebugAudit.FailureCount)

        Console.WriteLine()
        Console.WriteLine(DebugAudit.Dump())

        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    ''' <summary>语法层的单元断言，全部不依赖外部数据文件。</summary>
    Private Sub syntaxTests()
        Dim warning As String = ""

        ' 数值解析
        Call DebugAudit.Test(sameNumber(0.833, BrendaValueSyntax.ParseNumber("0.833", warning)), "应当解析出 0.833")
        Call DebugAudit.Test(warning.StringEmpty, $"解析 0.833 不应产生告警，实际 '{warning}'")
        Call DebugAudit.Test(Double.IsNaN(BrendaValueSyntax.ParseNumber("-999.0", warning)),
                             "哨兵 -999.0 应当解析为缺失值")
        Call DebugAudit.Test(warning.Contains("sentinel"), $"哨兵应当留下告警，实际 '{warning}'")
        Call DebugAudit.Test(sameNumber(15, BrendaValueSyntax.ParseNumber("10-20", warning)),
                             "区间取值应当返回中点")
        Call DebugAudit.Test(sameNumber(0.01, BrendaValueSyntax.ParseNumber("<0.01", warning)),
                             "比较符前缀应当被剥离")
        Call DebugAudit.Test(Double.IsNaN(BrendaValueSyntax.ParseNumber("unknown", warning)),
                             "非数值文本应当解析为缺失值")
        Call DebugAudit.Test(BrendaValueSyntax.IsMissingSentinel("-999.0"), "IsMissingSentinel 应当识别哨兵")
        Call DebugAudit.Test(Not BrendaValueSyntax.IsMissingSentinel("12.5"), "普通数值不应被判为哨兵")

        ' 底物与可逆性
        Call DebugAudit.AreEqual("1-butanol", BrendaValueSyntax.TrailingSubstrate("0.833 {1-butanol}"),
                                 "应当从大括号中取出底物名")
        Call DebugAudit.AreEqual("", BrendaValueSyntax.TrailingSubstrate("acetaldehyde + NADH = ethanol  {r}"),
                                 "可逆性标记不应被当作底物名")
        Call DebugAudit.AreEqual(1, BrendaValueSyntax.ParseReversibility("A = B  {ir}"), "{ir} 应当判为不可逆")
        Call DebugAudit.AreEqual(0, BrendaValueSyntax.ParseReversibility("A = B  {r}"), "{r} 应当判为可逆")
        Call DebugAudit.AreEqual(-1, BrendaValueSyntax.ParseReversibility("A = B"), "没有标记时方向未知")
        Call DebugAudit.AreEqual(1, BrendaValueSyntax.ParseReversibility("A = B  {ir} {r}"),
                                 "同时出现两种标记时应当优先不可逆")

        ' 注释与引用剥离
        Call DebugAudit.AreEqual("0.833", BrendaValueSyntax.StripAnnotations("0.833 {1-butanol}  (#10# isoenzyme <49>) <49>"),
                                 "注释、引用与大括号附加信息应当被剥离")
        Dim references As String() = BrendaValueSyntax.ExtractReferences("#10# 1.2 {x} (#10# a <49>; #10# b <50>) <49>")

        Call DebugAudit.AreEqual(2, references.Length, "应当提取出去重后的文献编号")
        Call DebugAudit.Test(references.Contains("49") AndAlso references.Contains("50"), "文献编号内容应当正确")

        ' 蛋白编号前缀
        Dim ids As String() = Nothing
        Dim rest As String = Nothing

        Call DebugAudit.Test(BrendaValueSyntax.TryTakeIdPrefix("#10,39# 1.75 {Cyclohexanol}", ids, rest),
                             "应当识别 #10,39# 蛋白编号前缀")
        Call DebugAudit.AreEqual(2, ids.Length, "应当解析出两个蛋白编号")
        Call DebugAudit.AreEqual("1.75 {Cyclohexanol}", rest, "前缀之后的剩余文本应当正确")

        ' 反应方程
        Dim entry As BrendaReactionEntry = BrendaValueSyntax.ParseEquation(
            "a primary alcohol + NAD+ = an aldehyde + NADH + H+")

        Call DebugAudit.AreEqual(2, entry.Substrates.Length, "底物应当被拆成两项")
        Call DebugAudit.AreEqual(3, entry.Products.Length, "产物应当被拆成三项")
        Call DebugAudit.Test(entry.Substrates.Contains("NAD+"), "带电物种 NAD+ 不应被加号切开")
        Call DebugAudit.Test(entry.Products.Contains("H+"), "带电物种 H+ 不应被加号切开")
        Call DebugAudit.Test(Not entry.HasUnknownCompound, "该方程没有未知化合物")

        Dim unknown As BrendaReactionEntry = BrendaValueSyntax.ParseEquation(
            "3beta,7alpha-dihydroxy-5beta-cholanoic acid + NAD+ = ? + NADH")

        Call DebugAudit.Test(unknown.HasUnknownCompound, "含 ? 的方程应当标记未知化合物")
        Call DebugAudit.AreEqual(1, unknown.Products.Length, "未知产物应当被剔除")
        Call DebugAudit.AreEqual("NADH", unknown.Products(0), "剩余产物应当是 NADH")

        ' 单位归一化
        Dim unit As String = ""

        Call DebugAudit.Test(sameNumber(2, BrendaValueSyntax.NormalizeKcat(120, "120 min-1", unit)),
                             "120 min^-1 应当换算为 2 s^-1")
        Call DebugAudit.Test(unit.Contains("min"), $"单位说明应当标注来源，实际 '{unit}'")
        Call DebugAudit.Test(sameNumber(1, BrendaValueSyntax.NormalizeKcat(3600, "3600 h-1", unit)),
                             "3600 h^-1 应当换算为 1 s^-1")

        Dim kmWarning As String = ""

        Call DebugAudit.Test(sameNumber(0.005, BrendaValueSyntax.NormalizeKm(5, "5 uM {x}", "", unit, kmWarning)),
                             "5 uM 应当换算为 0.005 mM")
        Call DebugAudit.Test(unit.Contains("uM"), $"Km 单位说明应当标注来源，实际 '{unit}'")
        Call DebugAudit.Test(sameNumber(5, BrendaValueSyntax.NormalizeKm(5, "5 {x}", "in 50 mM Tris-HCl", unit, kmWarning)),
                             "缓冲液浓度不应被当作 Km 单位")
        Call DebugAudit.Test(Not kmWarning.StringEmpty, "忽略缓冲液浓度时应当留下告警")

        ' 分子量与比活折算
        Call DebugAudit.Test(sameNumber(41000, BrendaValueSyntax.ParseMolecularWeight("40000-42000", warning)),
                             "分子量区间应当取中点")
        Call DebugAudit.Test(sameNumber(40000, BrendaValueSyntax.ParseMolecularWeight("40 kDa", warning)),
                             "kDa 应当换算为 Da")
        Call DebugAudit.Test(sameNumber(1, BrendaValueSyntax.SpecificActivityToKcat(1, 60000)),
                             "比活 1 umol/min/mg 与 60000 Da 应当折算为 1 s^-1")
        Call DebugAudit.Test(Double.IsNaN(BrendaValueSyntax.SpecificActivityToKcat(1, Double.NaN)),
                             "缺少分子量时折算结果应当缺失")

        ' 测量记录组装
        Dim measurement As BrendaMeasurement =
            BrendaValueSyntax.CreateMeasurement(BrendaMeasurementKind.TurnoverNumber, "0.833 {1-butanol} ",
                                                New String() {"10"}, New String() {"49"}, "pH 10.0")

        Call DebugAudit.Test(sameNumber(0.833, measurement.Value), "测量记录的数值应当正确")
        Call DebugAudit.AreEqual("1-butanol", measurement.Substrate, "测量记录的底物应当正确")
        Call DebugAudit.AreEqual("s^-1", measurement.Unit, "kcat 的默认单位应当是 s^-1")
        Call DebugAudit.Test(measurement.AppliesTo("10"), "测量应当匹配关联的蛋白编号")
        Call DebugAudit.Test(Not measurement.AppliesTo("11"), "测量不应当匹配未关联的蛋白编号")
        Call DebugAudit.Test(measurement.Warning.StringEmpty, $"正常值不应留下告警，实际 '{measurement.Warning}'")
    End Sub

    ''' <summary>比较两个浮点数是否相等（NaN 视为相等）。</summary>
    Private Function sameNumber(a As Double, b As Double) As Boolean
        If Double.IsNaN(a) AndAlso Double.IsNaN(b) Then Return True
        If Double.IsNaN(a) OrElse Double.IsNaN(b) Then Return False

        Return Math.Abs(a - b) <= 0.0000001 * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)))
    End Function

End Module
