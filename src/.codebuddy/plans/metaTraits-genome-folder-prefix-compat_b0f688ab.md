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

metaTraits 的训练输入已重构为 `ProfileMatrix`（CSR 稀疏计数矩阵）+ `Glob` 目录扫描，R# 侧 `pfam.embedding` / `phenotype.problem` 的入参也从「目录路径」改成了矩阵对象。同时上游新增了 `K:\cultral_medium\bacterial_strains`（每菌株一个 csv，共 26196 个样本）这种扁平布局。本次改动让训练链路同时支持「一物种一目录」与「一菌株一文件」两种输入，并保证菌株是**独立样本**、不按物种合并。

## 核心功能

- **两种输入布局自动识别**：`bacterials`（子目录 + 统一注释文件名）与 `bacterial_strains`（顶层扁平 csv，文件名即菌株名）都能被同一个加载入口读取，无需在脚本里手工指定文件名。
- **菌株继承物种标注**：菌株行名（`Acetilactobacillus jinshanensis BJ01`）通过「最长前缀匹配」继承物种级标注（`Acetilactobacillus jinshanensis`）的表型标签；每个菌株保留为独立训练样本，不做任何合并。
- **原物种级行为不变**：`bacterials` 布局仍走精确匹配，样本数、样本 ID、标签与改动前完全一致。
- **可裁剪的规模控制**：脚本提供 `max_strains`（按行名排序取前 N 个菌株）与 `max_traits`（表型 topN）两个旋钮，默认先小批量校准再放量；读取阶段即完成截断，避免为不需要的样本做 CSV 解析。
- **脚本全量适配新 API**：`pfam_profile` → `pfam.embedding(matrix)` → `phenotype.problem(traits, annotations, matrix, embedding)` → `train.phenotype_models(...)`，并保留 IPC 多进程训练与 DebugAudit 报告。

## 使用与验证

- 只改脚本中的一个变量即可在 `bacterials` 与 `bacterial_strains` 之间切换，其余步骤完全一致。
- 交付前用控制台用例验证「菌株行 × 物种标注」的装配结果（样本数、标签、ID），并跑全量 7 个测试套件确认无回归；最后用 R# 以 `max_traits = 4`、`max_strains = 200` 实跑一次校准，再给出全量参数。


## 技术栈

- 语言与运行时：VB.NET / .NET 10（`metaTraits.vbproj`，`TargetFramework=net10.0`）
- 数据载体：`Microsoft.VisualBasic.Core` 的 `ProfileMatrix`（CSR 稀疏「样本 × 术语」计数矩阵）、`Glob`（`GlobFiles` / `GlobTopFiles` 两种扫描模式）
- R# 脚本：`annotationKit` 的 `metaTraits` 模块 + `devkit` 的 `DebugAudit`
- 构建配置：`Rsharp_app_release` + `Platform=x64`（必须解决方案级构建才会刷新 `G:\GCModeller\assembly\net10.0`）

## 实现方案

### 总体策略

把「行名 → 标签桶」的解析抽成一个独立步骤，其余数据流不动：

1. `TraitProblemBuilder.Build(annotations, counts As ProfileMatrix, traits, embedding)` 里，`labels` 仍以**物种规范化键**为键；注释循环去掉「`Not genomes.ContainsKey(taxonKey)` 就丢弃」的提前过滤（这正是菌株模式下物种标注被全部丢弃的原因），只保留 `taxonKey.Length > 0` 与标签有效性校验。
2. 装配行时用一个解析函数把「行键」映射到标签桶：先精确命中，失败则按 `key.Substring(0, n)` 从长到短探测 `labels`，取第一个命中（即最长前缀）。
3. `PfamEmbedding.LoadCounts` 增加 `maxGenomes`：在 `ResolvePfamFiles` 之后、`ParseParallel` / `ParseSequential` 之前，按行名 `Ordinal` 排序取前 N 个，保证「先截断再解析」。
4. 重写训练脚本，改用 `pfam_profile` 产出矩阵的新链路。

### 关键技术决策与权衡

**决策一：最长前缀匹配代替「物种名包含判断」。**
菌株名形如 `<物种名> <菌株编号>`，且 `expand_pfam_to_strains.R` 会做 Windows 文件名净化（`:`→`_`、`,`→`_`），因此不能用原始字符串比较，只能用规范化后的键做前缀判断（`NormalizeGenomeName` 已去掉所有非字母数字字符）。

**决策二：用「按长度递减的哈希探测」而不是遍历全部物种键。**
朴素做法是 O(行数 × 物种数) 的 `StartsWith` 扫描（26k × 2.6k ≈ 6800 万次），太慢。改为对行键做 `n` 从 `min(len-1, maxSpeciesKeyLength)` 递减到 1 的 `labels.TryGetValue(key.Substring(0, n))`：每行最多约 60 次 O(1) 哈希探测，全部行合计约 150 万次，且 `bacterials` 布局在精确命中分支就直接返回，**零额外开销**。

**决策三：标签桶的键空间与基因组键空间分离。**
现在 `genomes`（行键 → 原始行名）与 `labels`（物种键 → 标签字典）都参与同一套比较，改动后两者仍然独立：`genomes` 只用于去重与拿原始行名，`labels` 只用于按前缀检索。这样 `SupportVector.id` 仍然是原始行名（菌株名/目录名），可追溯性不变。

**决策四：`maxGenomes` 放在解析之前。**
26k 个 csv 全量解析需要数分钟；校准阶段只需要前 200 个。先排序再截断，可让 `max_strains` 真正起到「快速试跑」的作用，而不是跑完再丢。

**决策五：脚本不再传 `filename`。**
`ResolvePfamFiles` 的候选链（显式 filename → `pfam_annotation.csv` → `Pfam.csv` → `pfam.csv` → `GlobTopFiles("*.csv")`）已能覆盖两种布局；显式传 `filename` 反而会让 `bacterials` 走 `GlobFiles` 而 `bacterial_strains` 落空。脚本把它降级为可选覆盖项（默认 `Nothing`）。

### 性能与复杂度

- 装配阶段：`genomes` 构建 O(行数)；标签桶构建 O(注释行数)；行装配 O(行数 × 平均键长) 次哈希探测。相对后续 `embedding.Embed(hits)` 的 O(样本 × 词表维度) 可忽略。
- 内存：`ProfileMatrix` 为 CSR（非零元 8 字节），26k × 数千非零元仍在百 MB 量级；装配出的 `SupportVector` 每行一个稠密 `Dictionary` 向量，是主要开销，`max_strains` 是唯一有效闸门。
- 训练：2652 表型 × 26k 样本的 IPC 全量训练属于小时级任务，脚本默认先小批量校准。

### 架构设计

```mermaid
graph TD
    A["pfam_profile(dir, maxGenomes)"] --> B["PfamEmbedding.LoadCounts"]
    B --> C["ResolvePfamFiles: Glob 自动识别两种布局"]
    C -->|"子目录 + pfam_annotation.csv"| D["bacterials: 行名 = 物种目录名"]
    C -->|"顶层 *.csv"| E["bacterial_strains: 行名 = 菌株文件名"]
    D --> F["截断 maxGenomes 后并行解析为 ProfileMatrix"]
    E --> F
    F --> G["pfam.embedding(matrix, minGenomes)"]
    G --> H["phenotype.problem(traits, annotations, matrix, embedding)"]
    H --> I["TraitProblemBuilder.Build"]
    I --> J["labels: 物种键 → 标签"]
    I --> K["genomes: 行键 → 原始行名"]
    J --> L{"行键精确命中?"}
    L -->|是| M["取该物种标签"]
    L -->|否| N["按长度递减探测最长前缀物种"]
    N --> M
    M --> O["SupportVector{ id = 原始行名, labels }"]
    O --> P["train.phenotype_models(dir, ipc = TRUE)"]
```

### 目录结构

```
GCModeller/src/GCModeller/analysis/metaTraits/
├── Traitar/
│   ├── PfamEmbedding.vb                     # [MODIFY] LoadCounts 新增 maxGenomes（排序后、解析前截断），XML 注释补充扁平文件布局说明
│   └── Modules/
│       └── TraitProblemBuilder.vb           # [MODIFY] Build(annotations, counts As ProfileMatrix, ...)：去掉物种键的提前丢弃；行装配改为「精确 + 最长前缀」解析
└── test/
    └── EnsembleTrainingTest.vb              # [MODIFY] 新增 strain-level 子用例：3 个菌株行 + 1 个物种标注 → 3 个独立样本、标签一致、id 为菌株名；并断言 bacterials 精确匹配行为不变

GCModeller/src/workbench/R#/annotationKit/
└── metaTraits.vb                            # [MODIFY] pfam_profile 增加 Optional maxGenomes As Integer = 0 并透传

K:\cultral_medium\
└── metaTraits_train_bacterials.R            # [REWRITE] 新 API 链路 + 两种布局切换 + max_traits / max_strains + DebugAudit 报告
```

### 关键代码结构

行键 → 标签桶的解析规则（`TraitProblemBuilder` 私有辅助，签名示意）：

```
''' 把基因组行键解析为标注表里的物种键：
''' 先精确命中（bacterials / 带数字前缀的目录名），
''' 失败则按长度递减探测「是行键前缀」的最长物种键（bacterial_strains 的菌株行）。
Private Shared Function resolveLabelKey(labels As IDictionary(Of String, Dictionary(Of String, String)),
                                        rowKey As String,
                                        maxKeyLength As Integer) As String
```

脚本主干（`metaTraits_train_bacterials.R`）：

```r
let pfam_dir = here("bacterials");          # 或 here("bacterial_strains")
let max_strains = 200;                       # 0 = 全部
let max_traits = 4;                          # 0 = 全部

let matrix = metaTraits::pfam_profile(pfam_dir, maxGenomes = max_strains);
let embedding = metaTraits::pfam.embedding(matrix, minGenomes = 10);
let dataset = trait_info |> phenotype.problem(traits, matrix, embedding);
let svm = train.phenotype_models(dataset, dir = repo, topN = max_traits,
                                 nrfold = 5, compact = TRUE, ipc = TRUE,
                                 threads = 24, verbose = TRUE);
```

## 实现要点

- **不要动 `Embed` / `CountDomains` / `EnumerateDomains` / `PfamString` 类型**：用户已把菌株 csv 的表头对齐为 `Pfam-string` / `Domain.Ids`，解析路径保持不变。
- **精确匹配优先**：`bacterials` 布局的 `rowKey` 与 `speciesKey` 完全相等，必须先走 `TryGetValue` 精确分支，避免被某个更长的物种键误吞。
- **`maxKeyLength` 预计算**：在构建 `labels` 时同步记录物种键的最大长度，行装配时用它封顶 `Substring` 循环上界，避免无意义的探测。
- **去掉提前丢弃**：注释循环里的 `Not genomes.ContainsKey(taxonKey)` 必须移除（否则菌株模式下所有物种标注在第一步就被扔掉）；改为只保留 `taxonKey.Length > 0`，是否命中推迟到行装配阶段判定。
- **空行保护**：`hits.Count = 0` 的跳过逻辑保留（没有 Pfam 命中的菌株不参与训练）。
- **VB 语法陷阱**：局部变量名不得与属性同名（VB 大小写不敏感）；对象初始化器 `With { ... }` 花括号内不能写整行注释（`BC30201`）。
- **R# 脚本陷阱**：`file.exists` 对目录返回 FALSE、`list.files` 返回 0，断言请用 `readLines` / `strsplit` / `DebugAudit::test`；`train.phenotype_models(ipc = TRUE)` 且 `dir` 必填。
- **日志与可观测**：脚本在 `pfam_profile` 之后打印矩阵规模（`print(matrix)` 走 `ProfileMatrix.ToString()`）、在 `phenotype.problem` 之后打印 `dataset`（`TraitTrainingSet.ToString()` 含样本数/表型数/词表维度），并用 `DebugAudit::mark` 记录 `max_strains` / `max_traits` / 样本数，便于对照两种布局的装配结果。
- **不动的范围**：`PhenotypePredictor`、`make_predicts`、`ModelLoader`（文件名净化）、IPC 调度器、`PfamEmbedding.NormalizeGenomeName` / `StripNumericPrefix` 全部保持现状。

## 验证方式

1. 构建解决方案与测试工程，`dotnet test.dll --only=synthetic` 验证新增 `strain-level` 用例。
2. `dotnet test.dll` 全量 7 个套件必须保持全绿（基线 7/7 PASS）。
3. R# 校准运行：`max_traits = 4`、`max_strains = 200`、`bacterial_strains` 目录，确认样本数 > 0、表型能被装配、IPC 子进程启动、`index.json` 写出；再用同一脚本切到 `bacterials` 跑一次，确认物种级行为不变。
4. 校准通过后再给出全量参数（`max_traits = 0`、`max_strains = 0`）的运行说明。


### Skill

- **lsp-code-analysis**
  - Purpose: 在改动 `ProfileMatrix` 版 `Build` 的装配逻辑、以及 `LoadCounts` / `pfam_profile` 增加 `maxGenomes` 参数时，用语义级引用查找确认全部调用点（`metaTraits.vb` 的 R# 导出、`test\` 下的训练用例、`PhenotypePredictor` / `make_predicts` 等），避免遗漏调用方导致编译断裂或参数语义不一致。
  - Expected outcome: 得到 `TraitProblemBuilder.Build`、`PfamEmbedding.LoadCounts`、`pfam_profile` 的完整引用清单；若 LSP 对 VB 无 provider 则回退到 `search_content`，同样产出可核对的清单，并保证解决方案一次编译通过。
