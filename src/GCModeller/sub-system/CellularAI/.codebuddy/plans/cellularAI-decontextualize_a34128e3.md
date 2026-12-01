---
name: cellularAI-decontextualize
overview: 对 CellularAI 虚拟细胞算法做"去场景语义"重构：把 patient_id / stage / type / BATF 等特定语境词条从适配层与 R# API 中彻底移除，改为通用的"分组维度 + 参考组选择器 + 对比组表达式"模型，算法核心统一到 cell_line / view / perturbation 等中性词条，模型包升级到 v2。
todos:
  - id: selection-core
    content: 新建 Selection.vb 与 ContrastSpec.vb，改造 CellMetadata 删除 stage/type/patient 专属 API 并新增通用列访问
    status: completed
  - id: stream-generic
    content: 改造 ExpressionStream 为 filter/group_by/limit_per_group，删除罗马数字与字段名特判，LoadContexts 接选择器数组
    status: completed
    dependencies:
      - selection-core
  - id: assembly-generic
    content: 重写 SummaryAssembly 与 AssemblyOptions 为分组列+参考组+对比组+应答目标，视图改 contrast/group/response
    status: completed
    dependencies:
      - selection-core
  - id: package-v2
    content: 升级模型清单与包格式到 v2，动态元数据列全量往返，扰动层改用响应视图与 panel 常量，同步 Pooling.Views [skill:scibasic-csv-serialization]
    status: completed
    dependencies:
      - stream-generic
      - assembly-generic
  - id: rsharp-api
    content: 重写 virtualCellular.vb 的 load_expr/load_contexts/model.build，新增 as_selection 与 assembly_options 及 model.groups
    status: completed
    dependencies:
      - package-v2
  - id: audits
    content: 新增 SelectionAudit，重写 Meta/Context/Perturb/Model 审计并用 DebugAudit 输出测试报告
    status: completed
    dependencies:
      - rsharp-api
  - id: residual-scan
    content: 用 [subagent:code-explorer] 与 [skill:lsp-code-analysis] 扫残留语义词条、校验引用完整性并编译验证两个解决方案工程
    status: completed
    dependencies:
      - audits
---

## 用户需求

对 CellularAI 虚拟细胞算法模块（`CellularAI.slnx` 下的 `CellularAI` 核心项目 + `VirtualCellular` 适配层 + `workbench/R#/biosystem/virtualCellular.vb` 的 R# API 表层）做出审查评估，并将 `patient_id` / `stage` / `type` / `BATF` 等特定场景语义彻底消除，把算法词条改造为通用场景下的表达。已确认的四项决策：全栈改造（含核心）、R# API 直接改名不做兼容、参考组用显式选择器表达式（算法不再自动推断）、模型包破坏性升级到 v2。

## 产品概述

一个与具体生物学语境解耦的通用虚拟细胞建模与虚拟扰动算法库：任意单细胞表达矩阵 + 任意列名的样本元数据，即可装配"参考组 / 分组 / 对比组 / 应答分层"四类摘要视图，进而合成虚拟扰动后的单细胞计数矩阵。算法的语义只依赖"样本单元、元数据列、分组、对比"这些中性概念，具体含义（分期、病人、组织类型、目标基因）全部由调用方通过选择器声明。

## 核心功能

- **通用元数据访问**：以 `SampleInfo` 为唯一载体，提供列枚举、取值去重、按任意列取值分组、按任意列做交叉统计；删除硬编码的分期/组织类型访问器与"正常对照"自动判定启发式。
- **显式选择器表达式**：新增统一选择器语法（等值、不等、集合、缺失、通配前缀），选择器文本即模型清单中的可追溯记录；算法层不存在任何内建字段名。
- **通用摘要装配**：由调用方声明"记录维度列（分组列）+ 参考组选择器 + 对比组列表 + 应答分层目标基因 + 视图名"，生成 `contrast` / `group` / `response` 三个视图，无任何场景默认值。
- **上下文抽取**：单趟扫描表达矩阵，按任意选择器集合切分出多个可独立使用的对照上下文，支持按任意列等距抽样限流。
- **中性模型包**：清单记录分组列、参考选择器原文、过滤选择器、视图名与主视图，元数据列完整往返（不丢失未知列）；旧 v1 包明确报错并提示重建。
- **R# API 重塑**：`load_expr` / `load_contexts` / `model.build` 全部改为通用参数名，新增选择器与装配选项构造入口；扰动、导出、GPU 相关 API 签名保持稳定。
- **审计与报告**：新增选择器纯逻辑审计，重写元数据/上下文/扰动/模型往返审计，全部输出 JSON 测试报告。

## 技术栈

- 语言与运行时：VB.NET / .NET 10（`net10.0`），SDK 风格工程（`Compile Remove="test\**"` 通配，新增文件自动纳入编译）
- 工程结构（不动 `CellularAI.slnx` 组织）：
- `CellularAI/CellularAI.vbproj` — 算法核心（池化/计划/残差/总量设计/合成/评分/门控）
- `VirtualCellular/VirtualCellular.vbproj` — 适配层（元数据、流式装配、模型包、扰动实现、CUDA）
- `VirtualCellular/test/test.vbproj` — 独立 console 自检工程（`StartupObject = ...Test.Program`，按子命令分派）
- `workbench/R#/biosystem/biosystem.vbproj` — R# 脚本 API 包
- 依赖复用：`ExperimentDesigner`（`SampleInfo`，`LoadCsv(Of T)` 反射式反序列化）、`HTS_matrix`（`Document.StreamRows` / `MatrixBuilder.AsCsrMatrix`）、`Microsoft.VisualBasic.Core`（`DebugAudit` 测试报告）、`CellularAI.*`（`CsrMatrix`、`SummaryBundle`、`SynthesisEngine`、`CellularAiModel`）
- 测试约定：console 审计模块使用 `DebugAudit.Reset/Test/Mark/AreEqual/SaveReport` 记录并生成 JSON 报告，退出码 = 失败断言数

## 审查结论（改造依据）

1. **算法核心已通用，不需要结构性重命名**：`Summary/SummaryRow.vb`（`CellLine` / `View` / `Role` / `PairGroup` / `EffectPerts`）、`Summary/SummaryCatalog.vb`（`PrimaryView` 默认 `"view_0"`）、`Model/PoolingOptions.vb`（`Views = {"view_0","view_1"}`、因子表达式 `inv:mad:dl` / `sef*kd` / `auxiliary*sim*pair`）、`Evidence/MetaPooling.vb`、`ContextPipeline.vb` 全部为中性词条；Python 原版同样是 `cell_line` / `view` / `perturbations`。**场景语义是移植期引入的适配层债。**
2. **唯一不能改的 "stage"**：`Model/GuardOptions.vb` 的 `ShareMaxFor(stage)` / `NeffMinFor(stage)` 指的是**池化管线阶段名**（pooling / design），属算法自有序号，必须保留。
3. **新发现缺陷（本次一并修）**：`BuildModel` 直接把 `CellularAiModel.Default` 赋给 `Options`，其 `Pooling.Views` 为 `view_0/view_1`，而装配视图名为 `stage/patient/signature`；一旦走 `ContextPipeline.Predict` → `MetaPooling.Pool` → `SummaryBundle.TrainingRows(model.Pooling.Views)`，训练行为空。改造后由装配层显式同步 `Pooling.Views`。
4. **新发现缺陷（本次一并修）**：`ModelStorage.CellsCsv` 只回写 `ID, sample_name, patient_id, stage, type` 五列，save→load 往返丢失其余元数据列。v2 改为动态表头全列回写。

## 目标词条映射

| 现语义 | 通用词条 | 作用 |
| --- | --- | --- |
| `patient_id` | `GroupField`（调用方指定列名） | 一条训练记录的标识（写入 `SummaryRow.CellLine`） |
| `stage="NA"` / `type="normal"` 启发式 | `Reference As Selection`（调用方显式） | 参考对照组 |
| `StageChain = {"NA&gt;II", ...}` | `Contrasts As ContrastSpec()`（调用方显式） | case/control 对比对 |
| `BATF` / `BATF3` | `ResponseTargets As String()`（可为空） | 应答分层目标基因 |
| view `stage` / `patient` / `signature` | view `contrast` / `group` / `response` | 三类摘要视图 |
| `stageFilter` / `limitPerStage` | `Filter As Selection()` / `GroupBy + LimitPerGroup` | 细胞筛选与按列限流抽样 |
| `NormalSelector` / `StageFilter`（manifest） | `Reference` / `Filter`（选择器原文） | 可追溯的模型清单 |


## 选择器语法（新增，算法零内建字段）

```
field==value            等值（忽略大小写与首尾空白）
field!=value            不等（缺失值视为不等成立）
field in (a,b,c)        集合命中（预编译为 HashSet，避免逐细胞拆分）
field!=&lt;missing&gt;        仅保留该列有值的细胞
field==&lt;missing&gt;        仅保留该列为空/NA/NULL 的细胞
field~IV*               通配前缀（替代原罗马数字亚期硬编码，语义由调用方给出）
```

`field:value` 作为 `field==value` 的等价别名保留（语法糖，无任何按字段名的特判）；上下文/视图命名规则统一为显式 `name`，缺省时派生 `{field}_{value}`（文件名安全化）。全部分组逻辑由调用方声明，算法不再做任何推断。

## 实现方案

**总体策略**：先在适配层引入 `Selection` 抽象并把"场景调用点"逐个替换为"选择器参数"，再让装配选项全部必填化（去掉场景默认值），最后升级模型包格式与 R# API。核心 `CellularAI` 仅做"由装配层显式赋值 `Pooling.Views`"这一处对齐，不做无意义改名（YAGNI）。

**关键决策与权衡**

- *选择器文本 vs 结构化对象*：对外接受字符串（R# 脚本友好、manifest 可追溯），对内编译成 `Selection` 对象缓存 `HashSet` 与匹配器，保证 `O(N_cells × N_selectors)` 的线性复杂度不退化。
- *保留 `_high` 后缀*：`response` 视图的面板名 `{target}_high` 是"高表达分层"的算法定义（不是场景语义），集中为 `SummaryAssembly.ResponseSuffix` 常量，并把"响应视图名"写进 manifest，使加载后仍能定位面板。
- *删除而非兼容*：`StageOf/TissueOf/BarcodesOfStage/NormalSelector/NormalBarcodes/MatchStage/ParseSelector` 直接移除；R# 参数 `stages` / `groups` 直接消失，避免"表层仍残留语义词条"。
- *元数据载体不变*：仍是 `SampleInfo` + `metadata` 字典，不引入第二套元数据类型（反射式 CSV 解析依赖它）。

**性能与可靠性**

- 保留 `ExpressionStream` 现有"单趟扫描 + 透传迭代器 + CSR 行切片 `O(nnz)`"设计，不做二次遍历；选择器匹配在细胞轴循环内完成，不额外构造中间集合。
- `cells.csv` 改为流式 `TextWriter` 写出（避免大 `StringBuilder`），列集来自 `Columns` 并集，写/读保持同序以支持逐位一致断言。
- 池化顺序 = `SummaryCatalog.Rows` 顺序的约束不变（浮点累加不可交换），所有新代码不得重排行集合。
- 失败快：选择器命中 0 个细胞、必填参数缺失、v1 包读取，均在入口抛异常并给出可操作提示。

## 架构设计

```mermaid
graph LR
  A["expression.csv + sampleinfo.csv"] --> B["CellMetadata<br/>Columns / DistinctValues / BarcodesWhere"]
  S["Selection / ContrastSpec<br/>（调用方声明）"] --> B
  A --> C["ExpressionStream<br/>filter / group_by / limit"]
  S --> C
  C --> D["SummaryAssembly<br/>contrast / group / response views"]
  S --> D
  D --> E["SummaryBundle + SummaryCatalog<br/>（核心，中性）"]
  C --> F["VirtualCellModel + ModelStorage v2"]
  E --> F
  F --> G["CellularAIPerturbation<br/>ResponseRows / 合成引擎"]
  F --> H["R# API: load_expr / load_contexts / model.build"]
```

数据流保持单向：元数据 + 选择器 → 细胞子集 → 摘要视图 → 模型包 → 扰动合成。选择器对象在装配期一次性编译，跨阶段复用，不进入算法核心。

## 目录结构

```
CellularAI/                                   # 工作区根
├── CellularAI/                               # 算法核心（几乎不动）
│   ├── Model/PoolingOptions.vb               # [不动] Views 默认值保留；由装配层显式赋值
│   ├── Model/GuardOptions.vb                 # [不动] ShareMaxFor/NeffMinFor 的 stage = 管线阶段名
│   └── Summary/SummaryCatalog.vb             # [不动] PrimaryView 已默认 view_0
├── VirtualCellular/
│   ├── Data/
│   │   ├── Selection.vb                      # [NEW] 通用选择器模型与解析器。定义 SelectionOperator 枚举
│   │   │                                     #   （Equals/NotEquals/Glob/In/NotIn/Missing/Present）、Selection
│   │   │                                     #   类（Field/Operator/Values/Raw/Name/Matches/Apply）、
│   │   │                                     #   Parse/ParseAll 静态入口、字符串与集合预编译缓存、
│   │   │                                     #   缺省命名规则 {field}_{value} 且做文件名安全化。
│   │   │                                     #   不得包含任何具体字段名或场景词汇。
│   │   ├── ContrastSpec.vb                   # [NEW] 对比对声明与解析。Name + Case(Selection) +
│   │   │                                     #   Control(Selection，可空=用 AssemblyOptions.Reference)；
│   │   │                                     #   Parse 支持 "name=case;control" 与 "case>control" 两种写法。
│   │   ├── CellMetadata.vb                   # [MODIFY] 删除 StageOf/TissueOf/BarcodesOfStage/
│   │   │                                     #   NormalSelector/NormalBarcodes/固定列 CrossTab；
│   │   │                                     #   IsMissingStage 改名 IsMissingValue（白名单保留）；
│   │   │                                     #   新增 Columns（ID/sample_name/sample_info + metadata 键并集，
│   │   │                                     #   首次出现顺序）、DistinctValues(field)、
│   │   │                                     #   BarcodesWhere(Selection)、GroupMembers(field)、
│   │   │                                     #   CrossTab(fields As String())。保留 Find/Field/ValueOf/
│   │   │                                     #   MissingBarcodes/Count 与索引构建逻辑。
│   │   ├── ExpressionStream.vb               # [MODIFY] StageFilter→Filter As Selection()；
│   │   │                                     #   limitPerStage→GroupBy+LimitPerGroup；
│   │   │                                     #   Load 两个重载改签名；LoadContexts 接 Selection()；
│   │   │                                     #   删除 ParseSelector/Matches/MatchStage 与罗马数字逻辑，
│   │   │                                     #   统一走 Selection.Matches；保留单趟扫描、Trace 透传、
│   │   │                                     #   SliceRows、Stride 与"空组 fail-fast"。
│   │   ├── SummaryAssembly.vb                # [MODIFY] AssemblyOptions 改为 GroupField(必填) + Reference
│   │   │                                     #   (必填) + Contrasts + ResponseTargets(可空) + StratifyQuantile
│   │   │                                     #   + MinCells + 三个 view 名(默认 contrast/group/response)；
│   │   │                                     #   删除 StageChain/GeneTargets 默认值与 StageMembers 的
│   │   │                                     #   IV 展开；Build 全部由参数驱动，patient_id 硬编码清零；
│   │   │                                     #   MakeRow 参数名改 group；保留 JointSignature、
│   │   │                                     #   MakeOffset、Probability NaN→0.5 等数值行为不变；
│   │   │                                     #   新增 ResponseSuffix 常量与 panel 命名函数。
│   │   └── DifferentialPanel.vb              # [不动] Contrast/GeneExpression/Stratify 已是通用实现
│   ├── Model/
│   │   ├── VirtualCellModel.vb               # [MODIFY] ModelManifest 升 v2：FormatVersion=2、
│   │   │                                     #   GroupField/Reference/Filter/PrimaryView/ResponseView/
│   │   │                                     #   Groups，删除 NormalSelector/StageFilter；
│   │   │                                     #   SignatureRows→ResponseRows（按 manifest.ResponseView 过滤，
│   │   │                                     #   兼容旧调用的重载或显式常量）；新增 ResponsePanelName。
│   │   └── ModelStorage.vb                   # [MODIFY] manifest 键改 group_field/reference/filter/
│   │   │                                     #   primary_view/response_view/views/perts；PrimaryView 兜底
│   │   │                                     #   改读 manifest 而非硬编码 "stage"；CellsCsv 改动态表头全列
│   │   │                                     #   流式回写，ReadMetadata 用同列集解析；v1 包抛
│   │   │                                     #   InvalidDataException 并提示重建；基因轴指纹校验保留。
│   ├── Perturbation/CellularAIPerturbation.vb # [MODIFY] SignaturePanel→ResponsePanel，改用
│   │   │                                     #   model.ResponseRows + ResponseSuffix 前缀匹配，
│   │   │                                     #   分母沿用 found = hits.Count * nModels 的既有语义（不修"bug"）；
│   │   │                                     #   ContextName 兜底、MakeBarcodes、z/总量/平衡逻辑保持逐位一致。
│   ├── NamespaceDoc.vb                       # [MODIFY] 模块说明去场景化，改为通用流程描述
│   └── test/
│       ├── Program.vb                        # [MODIFY] 新增 sel 子命令分派，usage 文案同步
│       ├── SelectionAudit.vb                 # [NEW] 选择器纯逻辑审计（无 IO）：解析各算子、忽略大小写、
│       │                                     #   集合/缺失/通配、非法语法报错、缺省命名、确定性。
│       ├── MetaAudit.vb                      # [MODIFY] 删除 NormalSelector/IsMissingStage/BarcodesOfStage
│       │                                     #   断言，改为 Columns/DistinctValues/BarcodesWhere/
│       │                                     #   CrossTab(fields) 断言；fixture 中 stage/type 仅作为
│       │                                     #   "用户数据"出现，用于证明算法不认识它们。
│       ├── ContextAudit.vb                   # [MODIFY] 选择器改 "type==normal"/"stage~IV*"/
│       │                                     #   "stage in (II,III)"，断言 "stage==II" 不再命中 III、
│       │                                     #   显式 name 生效、限流抽样按 group_by 生效。
│       ├── PerturbAudit.vb                   # [MODIFY] 改用 model.ResponseRows 与 ResponseSuffix，
│       │                                     #   其余数值断言与耗时/后端诊断标记保持不变。
│       └── ModelAudit.vb                     # [MODIFY] 增加 v2 往返断言：全部元数据列一致、
│                                             #   Reference/Views/PrimaryView 恢复、v1 包必须报错。
└── ../../workbench/R#/biosystem/virtualCellular.vb  # [MODIFY] load_expr(expr, meta, filter=, group_by=,
                                                     #   limit=)；load_contexts(expr, meta, selectors=, limit=)
                                                     #   支持命名向量作 context 名；model.build 增加
                                                     #   assembly 参数；新增 as_selection(...) 与
                                                     #   assembly_options(...) 构造 API；新增 model.groups；
                                                     #   全部 XML 注释去场景化；as_perturbation/perturbation.*/
                                                     #   export.*/gpu.*/context.* 签名不动。
```

## 关键代码结构

```
' VirtualCellular/Data/Selection.vb
Public Enum SelectionOperator
    Equals
    NotEquals
    Glob
    In
    NotIn
    Missing
    Present
End Enum

Public Class Selection
    Public Property Field As String
    Public Property [Operator] As SelectionOperator
    Public Property Values As String()
    Public Property Raw As String
    Public Property Name As String

    Public Shared Function Parse(text As String, Optional name As String = Nothing) As Selection
    Public Shared Function ParseAll(texts As String()) As Selection()
    Public Function Matches(value As String) As Boolean
    Public Function Apply(metadata As CellMetadata, cells As String()) As String()
End Class
```

```
' VirtualCellular/Data/SummaryAssembly.vb
Public Class AssemblyOptions
    Public Property GroupField As String              ' 必填
    Public Property Reference As Selection            ' 必填
    Public Property Contrasts As ContrastSpec() = {}
    Public Property ResponseTargets As String() = {}
    Public Property StratifyQuantile As Double = 0.25
    Public Property MinCells As Integer = 10
    Public Property ViewContrast As String = "contrast"
    Public Property ViewGroup As String = "group"
    Public Property ViewResponse As String = "response"
End Class
```

## 实现要点与风险控制

- **改动范围**：仅 3 个工程；全库检索确认无其它 `.vb` 或 `.R` 调用者依赖被改名的 API，`CellularAI/test/*`（M0–M7、P0–P2）仍使用 `view_0/view_1`，核心重命名不得触碰其断言。
- **必须保留**：`GuardOptions` 的 `stage` 参数名、CSR 行序/列序不变、`found = hits.Count * nModels` 分母语义、`Missing` 用 `NaN` 表示未测、`Probability` NaN→0.5、空组 fail-fast。
- **可观测性**：`ExpressionStream` 的 `verbose` 诊断（nnz/稀疏率/耗时）保留；模型清单新增 `reference=` / `group_field=` 原文，便于回溯"这个模型是按什么分组契约训练的"；错误信息包含选择器原文与可用列名列表（便于脚本作者自查列名拼写）。
- **文档**：`NamespaceDoc.vb`、R# 模块 remarks、manifest 键说明同步更新；示例中出现的 `stage`/`patient` 一律以"用户数据列"身份出现并标注为示例。

## Agent 扩展

### Skill

- **scibasic-csv-serialization**
- 用途：在模型包 v2 的动态列回写/读取（`ModelStorage.CellsCsv` / `ReadMetadata`）与元数据列枚举中，按该 skill 的规范使用 `LoadCsv(Of SampleInfo)`、`SampleInfo.metadata` 字典承接任意列与 `SaveTo` 写出，确保反射式列映射不丢失未知列、空值处理一致。
- 预期结果：`save → load → save` 后 `Columns` 与每列取值逐条一致，往返审计断言为 0 失败。

### Skill

- **lsp-code-analysis**
- 用途：在删除 `StageOf` / `TissueOf` / `BarcodesOfStage` / `NormalSelector` / `NormalBarcodes` / `MatchStage` / `StageFilter` / `SignatureRows` 等符号前做 find references 影响面分析，确认无遗漏调用点；重命名后校验无悬挂引用。
- 预期结果：给出完整引用清单，符号删除后编译无 CS 未解析引用，且无残留语义词条调用。

### SubAgent

- **code-explorer**
- 用途：在改造收尾阶段以 "very thorough" 力度跨 `CellularAI`、`VirtualCellular`、`workbench/R#/biosystem` 三处扫描残留的 `patient` / `stage` / `tumor` / `BATF` 词条（排除 `GuardOptions` 的管线阶段名与 `StandardNormal` 等数学词汇），并核对 `Z:\CellularAI-main` 的对应关系是否已完全对齐。
- 预期结果：一份"必须修改 / 允许保留（附理由）"的残留清单，确认语义消除无遗漏。