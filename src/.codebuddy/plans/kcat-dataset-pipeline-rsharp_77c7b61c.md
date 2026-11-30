---
name: kcat-dataset-pipeline-rsharp
overview: 在 ProteinMatrix 中新增「BRENDA 测量 → ChEBI 名称转 SMILES → UniProt 序列补全 → 训练/测试集」的 kcat 数据集构建流程，串接现有三路 CNN 集成模型完成训练与验证；并在 molecular_kit 的 enzyme.vb 中导出 R# 脚本 API，全部验证在 R# 脚本环境中完成。
todos:
  - id: dataset-options-chebi
    content: 新增 KcatDatasetOptions 与 ChebiCompoundIndex，实现 obo 解析、两级名称匹配与 TSV 缓存
    status: completed
  - id: uniprot-provider
    content: 实现 UniProtSequenceProvider：缓存优先、并发上限、超时保护与失败重试
    status: completed
    dependencies:
      - dataset-options-chebi
  - id: dataset-pipeline
    content: 实现 KcatDatasetPipeline：候选组装、辅因子过滤、分层抽样、序列补全、切分与流失统计落盘
    status: completed
    dependencies:
      - dataset-options-chebi
      - uniprot-provider
  - id: trainer
    content: 实现 KcatModelTrainer：训练三路 CNN 集成模型并输出回归、方向与 EC 验证指标及模型落盘
    status: completed
    dependencies:
      - dataset-pipeline
  - id: project-refs
    content: 使用 [subagent:code-explorer] 核对无冲突后，为 ProteinMatrix 与 molecular_kit 补充项目引用
    status: completed
    dependencies:
      - trainer
  - id: rsharp-api
    content: 使用 [skill:scibasic-csv-serialization] 在 enzyme.vb 导出 R# API 与 dataframe 投影
    status: completed
    dependencies:
      - project-refs
  - id: rsharp-test
    content: 编译刷新程序集，编写并运行 kcat_dataset_test.R，用 DebugAudit 出报告并确认零失败
    status: completed
    dependencies:
      - rsharp-api
---

## Product Overview

在 `ProteinMatrix` 的 Kcat 模块内新增一条端到端的**训练数据集构建流水线**：从 BRENDA 的 kcat 测量记录出发，用 ChEBI 本体把底物/产物名称还原为 SMILES，再按 UniProt 登录号在线补全酶序列，按「底物+产物+序列+kcat」齐备的规则筛出可用样本，分层抽样后划分为训练/测试集；随后直接驱动现有的「酶+底物+产物」三路 CNN 集成模型完成训练，并在测试集上输出 kcat/Vmax/Km 回归、反应方向与 EC 一级分类的验证指标。整条链路以及模型训练、预测、模型存取都以 R# 脚本 API 的形式对外暴露，验证全部在 R# 脚本环境中执行。

## Core Features

- **ChEBI 化合物索引**：读取 261MB 的 `chebi.obo`，抽取每个 `[Term]` 的 `id`、`name`、`synonym` 与 `chemrof:smiles_string`，建立「名称 → SMILES」索引；支持 name/synonym 精确匹配与归一化键（希腊字母、正负号、空格、括号统一）模糊匹配；索引可落盘缓存，二次加载秒级完成。
- **UniProt 序列补全**：按 accession 在线下载 fasta，带并发上限、失败重试、单条超时保护与本地缓存目录，可断点续跑；下载失败的 accession 单独记录，不中断整体流程。
- **数据集组装**：从 BRENDA 全字段测量表中筛选 `kcat>0` 且底物、产物 SMILES 均映射成功的记录；产物名支持分号分隔的多候选，跳过 NAD+/NADH/ATP/H2O 等辅因子；KM/Vmax 允许缺失（保留为空，训练时忽略）；未命中的化合物名称导出为「待补清单」。
- **分层抽样与划分**：按 EC 号分层抽样（默认 3000 条，可关抽样走全量），固定随机种子可复现，按比例划分训练/测试集。
- **统计漏斗**：逐级记录 BRENDA 测量数 → kcat 有效数 → 底物命中数 → 产物命中数 → 抽样数 → 序列命中数，输出可核查的流失说明。
- **训练与验证**：调用现有三路 CNN + Ensemble 融合模型训练，输出连续目标 R²/RMSE/MAE、反应方向准确率与宏 F1、EC 一级分类 Top-1/Top-3 与汉明距离。
- **持久化与往返**：训练好的模型、数据集表、评估表、待补化合物清单统一落盘；模型可保存后再加载并复现同一预测结果。
- **R# 脚本 API**：把「读 BRENDA → 建 ChEBI 索引 → 取序列 → 建数据集 → 训练 → 预测 → 存取模型」逐步暴露为脚本函数，并提供 dataframe 视图，脚本里可直接检查行数、列名与指标。

## Tech Stack Selection

沿用项目现有技术栈，不引入新依赖：

- 语言/运行时：VB.NET，`net10.0`
- 数据集宿主：`ProteinMatrix.vbproj`（`AssemblyName=SMRUCC.genomics.Model.MotifGraph.ProteinStructure`，`RootNamespace=SMRUCC.genomics.Model.MotifGraph.ProteinStructure`）
- BRENDA：`SMRUCC.genomics.Data.Rhea.Brenda`（`data/Rhea/Rhea.vbproj`，net10.0）
- ChEBI：`SMRUCC.genomics.foundation.OBO_Foundry`（`foundation/OBO_Foundry/obo_foundry-netcore5.vbproj`，net10.0）
- UniProt：`SMRUCC.genomics.Assembly.Uniprot.Web.WebServices`（`core/Bio.Assembly`，已随 `biocore-netcore5.vbproj` 引用）
- 表格 IO：`dataframework-netcore5.vbproj`（`LoadCsv(Of T)` / `SaveTo` + `<Column>`）
- 模型：`KcatFusionModel`（DeepLearning.NET6 + Bootstrapping + SMILES + xgboost，均已引用）
- R# 导出：`Rsharp-netcore5.vbproj`（`<Package>` / `<ExportAPI>` / `<RApiReturn>` / `dataframe`）

## Implementation Approach

### 总体策略

把「数据来源差异」全部收敛在 **`Kcat/Dataset/` 五个文件** 内，模型层与导出层只依赖这些新类型的公开契约：

1. `ChebiCompoundIndex` 负责「名称 → SMILES」；
2. `UniProtSequenceProvider` 负责「accession → 序列」；
3. `KcatDatasetPipeline` 负责「BRENDA 测量 + SMILES + 序列 → KcatSample 训练/测试集」，并产出流失统计与待补清单；
4. `KcatModelTrainer` 负责「数据集 → 训练 → 评估 → 落盘」；
5. `enzyme.vb` 只做参数适配与 `dataframe` 投影，不含业务逻辑。

### 关键决策与理由

**决策 1：数据集以 `BrendaKcatDataset.Measurements` 为输入，而不是 `.Samples`**
`BrendaKcatSampleRow` 只保留 10 列，丢失了 `Products`（产物名全串）、`Substrate` 名称、`ProteinIndex` 等映射所需的中间信息；`BrendaKcatMeasurementRow` 才有这些字段。因此流水线消费测量表，自行完成 SMILES 映射与聚合，避免二次读文件。

**决策 2：先过滤+抽样，再拉序列**
BRENDA 全量有 40865 个带登录号的蛋白、21677 条候选样本。若先拉序列会产生数万次 HTTP。流水线先用 ChEBI 过滤（约 6 成样本会在这一步因 SMILES 缺失被淘汰）并抽样到 3000 条以内，最终只需为约 1000-2500 个 accession 取序列，把网络开销压到可接受范围。

**决策 3：ChEBI 索引两级匹配 + 归一化键**
BRENDA 的化合物命名与 ChEBI 不完全一致（`3beta,7alpha-dihydroxy...` 对应 ChEBI 的 `3beta,7alpha-...`）。索引维护两张表：

- `exact`：`name`/`synonym` 原样（仅 Trim + ToLowerInvariant）；
- `loose`：归一化键 —— 小写、`α/β/γ/δ/ω` 与 `alpha/beta/...` 互转、删除空格与连字符、`(+)`/`(−)` 与 `+`/`-` 统一、去掉成对括号、全角转半角。

先查 `exact`，未命中再查 `loose`；仍未命中则记入 `UnmatchedNames` 并由 `KcatDatasetResult` 导出待补清单。同一个名称若对应多个 ChEBI 条目，优先「有 SMILES 且 synonym 作用域为 EXACT」的那条。

**决策 4：产物选择与辅因子过滤**
`Products` 形如 `4-deoxy-L-erythro-5-hexoseulose;NADH`。按分号切分后按顺序尝试映射，**优先跳过辅因子黑名单**（NAD+/NADH/NADP+/NADPH/H+/H2O/O2/CO2/CoA/ATP/ADP/AMP/氨），第一个非辅因子且能映射到 SMILES 的作为 `product_smiles`；若只剩辅因子，仍尝试用它兜底（保留样本），但记为 `cofactor-only product` 告警。底物若命中黑名单（例如以 NAD+ 为底物的测量）直接丢弃并计数，避免把辅因子当反应骨架。

**决策 5：UniProt 并发下载要用 Task + 超时包裹**
`WebServices.DownloadProtein` 内部是同步 HTTP 且**无超时/重试/并发参数**。`UniProtSequenceProvider` 的实现：

- 先查缓存 `<cache>/<accession>.fasta`，命中直接返回（断点续跑）；
- 未命中时以 `Parallel.ForEach` + `MaxDegreeOfParallelism`（默认 8）下发任务，每个任务用 `Task.Run(...).Wait(timeoutMs)` 施加超时；超时视为一次失败；
- 失败按 `Retry`（默认 3）退避重试（200ms/500ms/1000ms），最终失败记入 `FailedAccessions` 并继续；
- 成功时把原始 fasta 文本写入缓存目录（原子写：先写 `.tmp` 再 `File.Move` 覆盖），避免半截文件污染后续运行。

**决策 6：OBO 解析用 OBO_Foundry，并立刻投影成紧凑索引**
`New OBOFile(path)` + `For Each term In GetRawTerms()`，只处理 `type = "[Term]"`；`data = term.GetData()` 取 `id`/`name`/`synonym`，SMILES 用 `TextParser.ParsePropertyValues(data("property_value"))("chemrof:smiles_string")(0).Value`（同时兼容键名以 `smiles_string` 结尾的情况）。单条 term 处理完立即释放引用，循环结束 `Dispose()`。
注意 `GetRawTerms()` 首次遍历会把全部 RawTerm 缓存在 `OBOFile` 内部（521MB 级 obo 峰值约 0.5-1GB），因此**必须**在第一次解析后把紧凑索引写入缓存 TSV，后续运行只读缓存。

**决策 7：分层抽样保证 EC 覆盖**
按 `EcNumber` 分组，组内用固定种子洗牌；采用「轮转抽取」（每轮从每个 EC 各取一条）直到达到 `SampleSize`，保证小 EC 也有样本、且结果可复现。`SampleSize<=0` 表示全量（显式开启）。

**决策 8：R# 层返回 CLR 对象 + 独立 dataframe 视图**
`kcat_build_dataset()` 返回 `KcatDatasetResult`（CLR 对象，可跨调用传递），另提供 `kcat_dataset_frame()` 返回 `dataframe`；`kcat_train()` 返回 `KcatTrainingResult`。这样既避免把 3000 条样本反复装箱成 R 列表，又能在脚本里直接断言列名与行数。

### 性能与可靠性

- **ChEBI 首次解析**：261MB 顺序读 + 逐块投影，预计 30-90 秒；缓存 TSV 后加载 < 3 秒。
- **UniProt**：并发 8、超时 15s、重试 3 次，2000 个 accession 预计 2-6 分钟（取决于网络）；缓存命中后为纯磁盘读。
- **BRENDA**：全量 JSON 11.5 秒（已实测）。
- **训练**：三路 CNN 是瓶颈，抽样 600-1000 条 + `epochs<=25` 可把 R# 测试控制在数分钟内；`KcatOptions` 的 grid 在测试中降到 20/24。
- **内存**：ChEBI 解析峰值 0.5-1GB（OBOFile 内部缓存）；数据集与索引常驻 < 500MB。
- **失败隔离**：单条 accession 下载失败、单条 term 缺 SMILES、单个样本缺产物都不抛异常，只累计到统计与待补清单。

## Architecture Design

```mermaid
flowchart TD
    A[F:/brenda/brenda_2026_1.json] --> B[BrendaDatabase.Load]
    B --> C[BrendaKcatDatasetBuilder.Build]
    C --> D[BrendaKcatMeasurementRow 测量表]
    E[F:/brenda/chebi.obo] --> F[OBOFile.GetRawTerms]
    F --> G[ChebiCompoundIndex 名称转SMILES]
    G -.缓存.-> H[chebi-smiles.tsv]
    D --> I[KcatDatasetPipeline 候选组装]
    G --> I
    I --> J[kcat大于0 且 底物与产物SMILES齐备]
    J --> K[分层抽样]
    K --> L[UniProtSequenceProvider 在线下载]
    L -.缓存.-> M[cache 每个accession一个fasta]
    L --> N[KcatSample 训练集/测试集]
    N --> O[KcatModelTrainer]
    O --> P[KcatFusionModel 三路CNN加Ensemble]
    P --> Q[KcatEvaluation 回归与方向与EC指标]
    N --> R[dataset.csv 与 statistics 与 unmatched]
    Q --> S[evaluation.txt 与 predictions.csv]
    T[enzyme.vb R# ExportAPI] --> I
    T --> O
```

分层职责：`Dataset/*` 只做数据汇聚与模型编排；`Kcat/*`（模型）保持不动；`enzyme.vb` 只做参数与 dataframe 适配。

## Directory Structure

```
GCModeller/analysis/ProteinTools/ProteinMatrix/
├── ProteinMatrix.vbproj                                  # [MODIFY] 在第159-182行的 ProjectReference 块末尾追加 data/Rhea 与 foundation/OBO_Foundry 引用
└── Kcat/
    └── Dataset/
        ├── KcatDatasetOptions.vb                         # [NEW] 全部可调参数与校验
        ├── ChebiCompoundIndex.vb                         # [NEW] obo 解析、两级名称索引、TSV 缓存、未命中记录
        ├── UniProtSequenceProvider.vb                    # [NEW] accession 到序列：缓存、并发、超时、重试、失败清单
        ├── KcatDatasetPipeline.vb                        # [NEW] 候选组装、辅因子过滤、分层抽样、序列补全、切分、落盘；含 KcatDatasetResult / KcatDatasetStatistics
        └── KcatModelTrainer.vb                           # [NEW] 训练、评估、模型与报告落盘；含 KcatTrainingResult

GCModeller/src/workbench/R#/molecular_kit/
├── molecular_kit.vbproj                                  # [MODIFY] 新增 ProteinMatrix、Rhea、OBO_Foundry 三个 ProjectReference
└── enzyme.vb                                             # [REPLACE] 空壳 Module1 改为 <Package("enzyme")> 模块，导出全部 R# API

GCModeller/test/
├── kcat_dataset_test.R                                   # [NEW] R# 端到端测试脚本（DebugAudit + 断言 + 报告）
└── kcat_report/                                          # [NEW] 运行期产物目录（数据集、模型、评估、报告）
```

## Key Code Structures

```
Namespace Kcat.Dataset

    ''' <summary>数据集构建与训练的全部可调参数。</summary>
    Public Class KcatDatasetOptions
        Public Property BrendaPath As String
        Public Property ChebiOboPath As String
        Public Property ChebiCachePath As String = "chebi-smiles.tsv"
        Public Property UniProtCacheDir As String
        Public Property UniProtConcurrency As Integer = 8
        Public Property UniProtRetry As Integer = 3
        Public Property UniProtTimeoutMs As Integer = 15000
        Public Property SampleSize As Integer = 3000        ' 小于等于 0 表示全量
        Public Property TrainRatio As Double = 0.75
        Public Property Seed As Integer = 42
        Public Property RequireAccession As Boolean = True
        Public Property Cofactors As String()               ' 辅因子黑名单，可覆盖
        Public Function Validate(ByRef [error] As String) As Boolean
    End Class

    ''' <summary>ChEBI 名称到 SMILES 的索引，带两级匹配与本地缓存。</summary>
    Public Class ChebiCompoundIndex
        Public ReadOnly Property Count As Integer
        Public ReadOnly Property Unmatched As String()       ' 查询过但未命中的名称
        Public Function TryGetSmiles(name As String, ByRef smiles As String, ByRef method As String) As Boolean
        Public Sub SaveCache(path As String)
        Public Shared Function Load(path As String, obo As String, Optional log As Action(Of String) = Nothing) As ChebiCompoundIndex
    End Class

    Public Class KcatDatasetResult
        Public Property Train As KcatSample()
        Public Property Test As KcatSample()
        Public Property Samples As KcatSample()
        Public Property Statistics As KcatDatasetStatistics
        Public Function UnmatchedCompounds() As String()
        Public Function MissingSequences() As String()
        Public Sub ExportTo(outputDir As String, ByRef datasetPath As String, ...)
    End Class

    ''' <summary>训练 + 验证结果。</summary>
    Public Class KcatTrainingResult
        Public Property Model As KcatFusionModel
        Public Property Report As KcatTrainingReport
        Public Property TestMetrics As KcatMetric()
        Public Property DirectionMetric As KcatClassificationMetric
        Public Property EcMetric As KcatEcMetric
        Public ReadOnly Property MeanR2 As Double
        Public Function FormatSummary() As String
        Public Sub Save(outputDir As String)
    End Class

End Namespace
```

R# 导出清单（`<ExportAPI>` 名称）：

```
kcat_chebi_index(obo, cache = NULL)          -> ChebiCompoundIndex
kcat_chebi_smiles(index, names)              -> character vector
kcat_brenda_measurements(json, take = 0)     -> dataframe
kcat_dataset_build(...)                      -> KcatDatasetResult
kcat_dataset_frame(dataset, part = "all")    -> dataframe
kcat_train(dataset, grid = 24, epochs = 25, ...) -> KcatTrainingResult
kcat_training_summary(result)                -> character vector
kcat_predict(model, sequence, smiles, product_smiles) -> dataframe
kcat_save_model(model, dir) / kcat_load_model(dir)   -> logical / KcatFusionModel
```

## Implementation Notes

1. **VB 参数名不得与类型名同形**：`directory`/`path`/`file`/`group` 作形参会遮蔽 `Directory`/`Path`/`File`/`Group`（VB 大小写不敏感），此前已在多个模块踩过，统一改用 `outputDir`/`folder`/`fileName`/`bucket`。
2. **`KcatSample.Validate` 要求 sequence 与 smiles 非空**：流水线必须在序列补全之后才调用它做最终校验，否则会把有效样本误判为无效。
3. **`KcatOptions.Validate` 与 `PrepareFeatures` 至少 16 条样本**：抽样参数下限要保证 `SampleSize * TrainRatio >= 32`，否则训练前抛 `ArgumentException`；在 `KcatDatasetOptions.Validate` 里提前拦截并给出可读错误。
4. **数值缺失**：`Know`/`Vmax` 缺失写 `NaN`（`KcatSample` 的 `Double` 列可被 `Double.Parse` 读回），训练侧由 `KcatTargetEncoder`/`KcatEvaluation` 自行处理；CSV 写出统一 `SaveTo(..., tsv:=False, silent:=True)`。
5. **OBO 内存**：解析完成后立刻 `Dispose()`，且**必须**写缓存 TSV；测试脚本要检查缓存文件存在，避免每次重解析 261MB。
6. **网络不可用时的降级**：UniProt 全部失败时不抛异常，返回空字典并让流水线把样本标记为 `missing sequence`，最终 `Train` 前若训练集 < 16 条则抛出明确错误。
7. **日志与可观测性**：全部入口接收 `Optional log As Action(Of String)`；每 200 个 accession、每 5 万条 obo term 输出一行进度，避免 R# 长时间无输出。
8. **破坏半径**：不改动 `Kcat/` 下现有 12 个文件、不改 `Rhea` 与 `OBO_Foundry`、不改 `runtime` 与 `R-sharp`；`molecular_kit` 只新增引用、替换空壳 `enzyme.vb`。
9. **构建与验证顺序（严格按 SKILL.md）**：`dotnet build ...molecular_kit.vbproj -c Rsharp_app_release -p:Platform=x64`（会连带构建 ProteinMatrix/Rhea/OBO_Foundry 并把 dll 复制到 `G:/GCModeller/assembly`），核对 `assembly/molecular_kit.dll` 与 `SMRUCC.genomics.Model.MotifGraph.ProteinStructure.dll` 时间戳；未改 `runtime`/`R-sharp` 故可跳过第二步 CLR 刷新；最后 `cd G:/GCModeller/src/R-sharp/App/net10.0` 执行 `R#.exe <script> --attach "G:\GCModeller" --debug=none` 并设置命令超时。

## Agent Extensions

### Skill

- **scibasic-csv-serialization**
- Purpose: 按仓库约定实现数据集 CSV 的写出与读回（`KcatSample` 的 `<Column>` 列序、`SaveTo(tsv:=False, silent:=True)`、`LoadCsv(Of T)(explicit:=True)`），并保证 CheBI 缓存 TSV 与待补清单的列名稳定。
- Expected outcome: `dataset.csv` 表头与 `KcatSample` 十列完全一致、写回再读出数值在 1e-6 内一致；CheBI 缓存可秒级加载且条目数与 obo 统计吻合。

### SubAgent

- **code-explorer**
- Purpose: 在改动 `ProteinMatrix.vbproj` 与 `molecular_kit.vbproj` 的引用、以及替换 `enzyme.vb` 前，全仓库确认 `Kcat/Dataset/` 命名空间、`enzyme` 命名空间与 `KcatDatasetResult` 等新类型不存在同名冲突，并核对相对路径层级。
- Expected outcome: 输出一份「无同名类型/无路径错误」的确认清单，避免编译期类型冲突与引用路径错位。