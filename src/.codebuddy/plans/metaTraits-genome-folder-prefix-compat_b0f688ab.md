---
name: metaTraits-genome-folder-prefix-compat
overview: 让 metaTraits 训练阶段的「Pfam 目录名 ↔ 表型标注 taxon_name」匹配兼容上游新增的数字序列号前缀（如 0920_Lactobacillus_jensenii），仅规范化匹配键，预测输出与落盘文件名保持使用原始目录名。
todos:
  - id: prefix-strip-helper
    content: 在 PfamEmbedding 新增 StripNumericPrefix 与 NormalizeGenomeName，并将 ResolvePfamFile 提升为 Public
    status: completed
  - id: match-key-switch
    content: TraitProblemBuilder.Build 中 counts 键改用 NormalizeGenomeName，标注侧保持 NormalizeSpeciesName
    status: completed
    dependencies:
      - prefix-strip-helper
  - id: dataset-builder-reuse
    content: PhenotypeDatasetBuilder 复用 ResolvePfamFile 的候选文件名探测，移除硬编码 Pfam.csv
    status: completed
    dependencies:
      - prefix-strip-helper
  - id: test-coverage
    content: 用 [skill:lsp-code-analysis] 复核调用点后，为前缀剥离规则与带前缀目录名的训练集装配补充控制台用例
    status: completed
    dependencies:
      - match-key-switch
  - id: regression-verify
    content: 构建解决方案与测试工程，跑 --only=synthetic 与全量 7 个套件确认全绿并生成 DebugAudit 报告
    status: completed
    dependencies:
      - test-coverage
      - dataset-builder-reuse
---

## 产品概述

metaTraits 的训练流程需要把「Pfam 注释结果目录」与「表型标注表中的物种学名」对应起来。上游数据处理流程现在会在输出目录名前加一个数字序列号前缀（如 `0920_Lactobacillus_jensenii`），而表型标注表里仍是 `Lactobacillus jensenii`，导致目录名无法匹配到任何物种、训练集样本数变成 0 或大幅减少。本次改动让训练阶段的名称匹配兼容该前缀。

## 核心功能

- **目录名匹配兼容数字前缀**：训练装配训练集时，把目录名 `0920_Lactobacillus_jensenii` 规范化为与标注表可比较的键，从而能命中 `Lactobacillus jensenii`。
- **兼容多种前缀写法**：`0920_Lactobacillus`（下划线）、`0920-Lactobacillus`（连字符）、`0920 Lactobacillus`（空格）、`0920Lactobacillus`（数字紧贴大写字母）均可识别。
- **不影响正常数据**：没有前缀的物种名（含现有的 `Carnobacterium_divergens` / `Acinetobacter baumannii` 等）、纯数字目录名一律保持原样。
- **保留样本可追溯性**：只有「匹配键」被规范化，训练样本的 ID 仍然是原始目录名（带序号）；预测阶段输出的基因组行名也仍然是原始目录名，与上游序号对应关系不变。
- **同名去重行为保持**：若前缀不同但物种名相同的多个目录同时存在，仍按既有规则只取第一个（不新增合并逻辑）。
- **附带修复同源的路径兼容缺口**：目录扫描装配训练集的那条辅助路径硬编码了 `Pfam.csv`，无法识别上游输出的 `pfam_annotation.csv`，改为复用既有的候选文件名探测逻辑。

## 使用与验证

- 调用方式与 R# API 完全不变（`pfam.embedding(dir)` / `phenotype.problem(...)` / `train.phenotype_models(...)`），无需修改任何 R 脚本。
- 交付前用控制台用例验证：前缀目录名能匹配到标注表、`SupportVector.id` 保留原始目录名；并跑全量套件（7 个套件）确认没有回归。

## 技术栈

- 语言与运行时：VB.NET / .NET 10（现有 `metaTraits.vbproj`，`TargetFramework=net10.0`）
- 依赖：无新增。仅使用既有 `System.Text.StringBuilder`、`System.IO`（`PfamEmbedding.vb` 已 `Imports System.Text`）
- 测试：现有控制台测试工程（`test\test.vbproj`）+ `DebugAudit` 报告
- 构建配置：`Rsharp_app_release` + `Platform=x64`

## 实现方案

### 总体策略

只在「名称规范化」这一层做加法，不动数据流：

1. 在 `PfamEmbedding` 里新增一个纯函数 `StripNumericPrefix`，剥离上游添加的数字序列号前缀；
2. 新增 `NormalizeGenomeName`（= `NormalizeSpeciesName(StripNumericPrefix(name))`），语义是「基因组标识（目录名）→ 匹配键」；
3. 把 `TraitProblemBuilder.Build` 中 `counts` 键的规范化从 `NormalizeSpeciesName` 换成 `NormalizeGenomeName`；标注侧的 `NormalizeSpeciesName(anno.taxon_name)` 保持不变；
4. 顺带让 `PhenotypeDatasetBuilder.LoadSetsFromDirectory` 复用 `PfamEmbedding.ResolvePfamFile` 的候选文件名探测，修复上游换成 `pfam_annotation.csv` 时静默得到空集合的缺口。

这样 `counts` 的键（原始目录名）、`SupportVector.id`、预测输出行名全部保持原样，只有比较用的哈希键变化。

### 关键技术决策与权衡

**决策一：新增 `NormalizeGenomeName` 而不是直接改 `NormalizeSpeciesName`。**

`NormalizeSpeciesName` 同时作用于「目录名」和「标注表 taxon_name」两侧。若在前者内部剥数字，标注侧也会被剥——虽然真实物种名不会以数字开头，但这会让函数语义变模糊，且未来若有人传入带数字的合法标识（如菌株编号）会产生误伤。用独立的 `NormalizeGenomeName` 明确表达「这是目录名侧特有的容错」，标注侧保持严格。代价是多一个公开方法，收益是语义清晰、可单独测试。

**决策二：前缀识别采用「数字 + 可选分隔符 + 字母」的判定，并保留原串作为兜底。**

剥离条件：

- 必须从字符串开头就是数字；
- 数字之后允许任意个分隔符（`_`、`-`、`.`、空白）；
- 剥离后剩余部分必须以字母开头；
- 若数字与字母之间**没有**分隔符，则要求紧跟的是大写字母（对应 `0920Lactobacillus` 这种写法），避免把 `2fold`、`3utr` 这类小写紧贴的普通标识误判。

不满足条件时返回原串（含纯数字目录、空串），因此对既有数据零影响。

**决策三：不改 `LoadCounts` 的键，也不改预测路径。**

`LoadCounts` 的键是原始目录名，直接构成 `SupportVector.id` 和预测结果的行名；这两处需要保留上游序号以便回溯（已与用户确认）。因此只在比较时规范化，落盘/输出侧不动。风险是「同一物种、不同序号」的两个目录会被去重成一条样本——这与现有去重规则一致，不引入新行为。

**决策四：`PhenotypeDatasetBuilder` 的候选文件名改为复用 `ResolvePfamFile`。**

该模块只在 `RealDataTrainingTest` 中被间接使用，但它是「目录 → 训练集」的另一条入口，硬编码 `Pfam.csv` 会让上游改用 `pfam_annotation.csv` 时静默得到空集合、且没有任何日志。把 `PfamEmbedding.ResolvePfamFile` 从 `Private Shared` 提升为 `Public Shared` 后复用，实现 DRY，同时让这条路径与主路径行为一致。

### 性能与复杂度

- `StripNumericPrefix` / `NormalizeGenomeName` 都是 O(名字长度) 的单次线性扫描，仅在装配训练集时对「基因组数 × 1」次调用（1195 次量级），相对后续 O(samples × dims) 的矩阵展开可忽略。
- 不引入额外分配：`SanitizeFileName` 已在别处使用 `StringBuilder`，这里沿用同样写法；`StripNumericPrefix` 只做 `Substring`。
- 内存与并发行为不变：`Build` 仍是单线程装配，无共享状态。

### 架构设计

改动集中在「数据装配层」的名称解析，属于工具方法扩展，不改变现有分层：

```mermaid
graph LR
    A["PfamEmbedding.LoadCounts(dir)"] -->|"键 = 原始目录名<br/>0920_Lactobacillus_jensenii"| B["TraitProblemBuilder.Build"]
    A2["TraitAnnotation.ParseTable<br/>taxon_name = Lactobacillus jensenii"] --> B
    B --> C["NormalizeGenomeName(目录名)"]
    B --> D["NormalizeSpeciesName(标注名)"]
    C --> E["匹配键 = lactobacillusjensenii"]
    D --> E
    E --> F["genomes(key) = 原始目录名"]
    F --> G["SupportVector.id = 原始目录名"]
```

### 目录结构

```
GCModeller/src/GCModeller/analysis/metaTraits/
├── Traitar/
│   ├── PfamEmbedding.vb                    # [MODIFY] 新增 StripNumericPrefix / NormalizeGenomeName；ResolvePfamFile 提升为 Public
│   └── Modules/
│       ├── TraitProblemBuilder.vb          # [MODIFY] counts 键改用 NormalizeGenomeName（标注侧不变）
│       └── PhenotypeDatasetBuilder.vb      # [MODIFY] LoadSetsFromDirectory 复用 ResolvePfamFile 的候选文件名探测
└── test/
    ├── EnsembleTrainingTest.vb             # [MODIFY] 新增 species-name 子用例：前缀剥离规则 + Build 装配集成断言
    └── StreamingPipelineTest.vb            # [MODIFY] 基因组目录名加数字前缀，覆盖「目录 → LoadCounts → Build」全链路
```

### 关键代码结构

新增的公开方法与语义（仅签名与职责，实现细节按上述规则落地）：

```
' PfamEmbedding.vb

''' 剥离上游流程添加的数字序列号前缀：
''' "0920_Lactobacillus_jensenii" -> "Lactobacillus_jensenii"
''' 不满足「数字 + 可选分隔符 + 字母」条件时原样返回（含纯数字、无前缀）
Public Shared Function StripNumericPrefix(name As String) As String

''' 基因组目录名 -> 匹配键（= NormalizeSpeciesName(StripNumericPrefix(name))）
''' 仅用于训练集的物种匹配，不改变样本 ID
Public Shared Function NormalizeGenomeName(name As String) As String

' 由 Private 改为 Public（供 PhenotypeDatasetBuilder 复用）
Public Shared Function ResolvePfamFile(genomeDir As String, Optional filename As String = Nothing) As String
```

## 实现要点（执行细节）

- **只改一处调用点**：`TraitProblemBuilder.vb:145` 的 `NormalizeSpeciesName(genome.Key)` 改为 `NormalizeGenomeName(genome.Key)`；第 172 行的 `NormalizeSpeciesName(anno.taxon_name)` 保持不动。改动面最小，回归风险最低。
- **`ResolvePfamFile` 可见性变更**：`PfamEmbedding.vb` 中该方法当前是 `Private Shared`，改为 `Public Shared`；`pfamFileCandidates` 保持 `Private`，外部只通过该方法探测，避免候选列表被外部耦合。
- **`PhenotypeDatasetBuilder.LoadSetsFromDirectory`**：把 `Path.Combine(folder, "Pfam.csv")` + `File.Exists` 换成 `PfamEmbedding.ResolvePfamFile(folder, Nothing)`，`Nothing` 时返回空则跳过。键仍是 `Path.GetFileName(folder)`（原始目录名），因为下游 `Build` 会做规范化。
- **VB 语法陷阱**（本项目已踩过，必须规避）：
- 局部变量名不得与同名属性冲突（VB 大小写不敏感）；
- 对象初始化器 `With { ... }` 花括号内不能写整行注释（会报 `BC30201`）；
- 静态调用若被同名局部变量遮蔽，需要写全名（如 `System.Buffer.BlockCopy`）。
- **日志**：`LoadCounts` 已有 `$"load pfam annotation: {genomeDir.BaseName}".debug` 的逐目录日志（`PfamEmbedding.vb:283`），不新增日志，避免全量 1195 个目录刷屏；匹配失败的统计仍由 `Build` 现有的「跳过」逻辑承担。
- **向后兼容**：`StripNumericPrefix` 对无前缀输入返回原串，`NormalizeGenomeName` 在无前缀时与 `NormalizeSpeciesName` 完全等价，因此不带前缀的既有数据集（`K:\cultral_medium\pfam`、`K:\cultral_medium\bacterials`）行为不变。
- **不动的范围**：`LoadCounts`、`PfamEmbedding.Embed` / `EmbedProteins`、`PhenotypePredictor`、`make_predicts` / `phenotype_result`、`ModelLoader`（文件名净化）、IPC 调度器全部保持现状。

## 验证方式

1. 构建：`dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64`（必须走解决方案级构建，`G:\GCModeller\assembly\net10.0` 才会刷新），再构建测试工程 `test\test.vbproj`。
2. `dotnet test.dll --only=synthetic`：验证新增的 `species-name` 子用例（前缀剥离规则矩阵 + `TraitProblemBuilder.Build` 用带前缀的 counts 键装配出正确的样本数，且 `SupportVector.id` 为原始目录名）。
3. `dotnet test.dll`：全量 7 个套件必须全绿（基线是 7/7 PASS），确认 `StreamingPipelineTest` 改造后仍然通过。
4. R# 端到端（可选回归）：`cd G:\GCModeller\src\R-sharp\App\net10.0` 后 `& ".\R#.exe" "G:\GCModeller\test\metaTraits_ipc_test.R" --attach "G:\GCModeller" --debug=none`，确认 `pfam.embedding` / `phenotype.problem` / `train.phenotype_models` 链路未受影响。

## Agent Extensions

### Skill

- **lsp-code-analysis**
- Purpose: 在修改 `PfamEmbedding.NormalizeSpeciesName` / `ResolvePfamFile` 的调用契约（新增 `NormalizeGenomeName`、把 `ResolvePfamFile` 由 Private 提升为 Public）之前与之后，用语义级引用查找确认 `TraitProblemBuilder`、`PhenotypeDatasetBuilder`、`test\` 与 R# workbench 里的全部调用点，避免遗漏或误改标注侧的名称规范化。
- Expected outcome: 得到 `NormalizeSpeciesName` / `ResolvePfamFile` / `LoadSetsFromDirectory` 的完整引用清单，确认只有 `TraitProblemBuilder` 的两处匹配调用与 `RealDataTrainingTest` 一条装配路径受影响，改动后解决方案一次编译通过、全量套件保持 7/7 PASS。

### SubAgent

- **code-explorer**
- Purpose: 在实现前快速核对测试工程中 `StreamingPipelineTest` 生成基因组目录名的具体代码路径（第 73-110 行区间）与 `EnsembleTrainingTest` 可插入新用例的位置，确认改造点不会破坏既有断言。
- Expected outcome: 明确需要修改的行区间与断言依赖，避免改坏 `streaming` 套件既有检查项。