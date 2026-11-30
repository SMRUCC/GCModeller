---
name: brenda-parser-kcat-export
overview: 在 GCModeller/data/Rhea/Brenda 中实现 BRENDA 2026.1 数据库解析器：以 677MB JSON 为权威数据源流式解析，辅以 277MB TXT 解析器做交叉校验与回退；统一为内存模型后导出「富信息 kcat 测量表」与「列名与 KcatSample 完全一致的训练数据表」，并完成单位归一化、缺失值告警与 Demo 自测。
todos:
  - id: fix-dto-model
    content: 修正 BRENDA JSON DTO 的数字类型与缺失字段，并新增统一领域模型（酶记录/测量/蛋白/文献/反应条目）
    status: completed
  - id: value-syntax
    content: 实现 BrendaValueSyntax 数值、底物、可逆性、文献与单位归一化工具，覆盖 SA 折算与 -999 哨兵
    status: completed
    dependencies:
      - fix-dto-model
  - id: json-reader
    content: 实现 JSON 流式读取器：字符串感知花括号配平切片、单条反序列化、失败降级为告警
    status: completed
    dependencies:
      - fix-dto-model
      - value-syntax
  - id: text-reader
    content: 实现 TXT 行式解析器：/// 分块、TAG 字段与续行合并，复用同一套语法工具输出同样的记录
    status: completed
    dependencies:
      - fix-dto-model
      - value-syntax
  - id: database-crosscheck
    content: 实现 BrendaDatabase 聚合索引与 JSON/TXT 交叉校验报告（条目集合与测量条数比对）
    status: completed
    dependencies:
      - json-reader
      - text-reader
  - id: csv-export
    content: 使用 [skill:scibasic-csv-serialization] 实现导出层：全字段测量表与 KcatSample 兼容表，含拼接、中位数聚合与 CSV 写出
    status: completed
    dependencies:
      - database-crosscheck
  - id: demo-audit
    content: 提升 test 项目到 net10.0，编写 BrendaDemo 全流程自测并用 DebugAudit 生成测试报告（含 --take 与 --full）
    status: completed
    dependencies:
      - csv-export
---

## 产品概述

在 `GCModeller/data/Rhea/Brenda` 中新增一套完整的 BRENDA 2026.1 数据库解析能力：以 677MB 的 JSON 为权威数据源做流式解析，同时提供 277MB TXT 格式解析器用于交叉校验与缺字段回退；两者统一为同一套领域模型后，导出「富信息 kcat 测量表」与「列名与 KcatSample 完全一致的训练数据表」，为后续生成 Kcat 预测模型训练数据铺路。

## 核心功能

- **双格式解析**：JSON 流式读取（不整份载入内存，单条 EC 条目最大约 10MB，解析时内存峰值等于单条大小）；TXT 按 `TAG\t` 行式解析并支持续行、`#id#` 蛋白引用、`{...}` 字段专用信息、`(...)` 注释、`<...>` 文献。
- **统一领域模型**：EC 条目 → 酶记录（名称、官方反应方程、蛋白列表、测量值列表、底物产物反应、文献、告警），两种格式汇聚到同一个记录类型。
- **蛋白与 UniProt 关联**：从 `protein`/`PR` 中提取 `#N#` 编号、organism、`{P08319; source: UniProt}` 登录号，供后续按登录号拼接蛋白序列。
- **测量值解析与单位归一化**：turnover number 统一到 s^-1（识别 min^-1、h^-1），KM 统一到 mM（识别 nM、µM、mM），`-999.0` 哨兵值识别为缺失，无法解析的原始串写入告警列而不丢数据。
- **反应方向判定**：从底物/产物条目的 `{r}` 与 `{ir}` 标记按（EC，蛋白）聚合，冲突时 `{ir}` 优先，均无标记则记为未标注。
- **Vmax 代理值**：用 specific activity 结合蛋白分子量折算为与 kcat 同量纲的代理值，并在输出列标注来源；缺失时留空标记。
- **两个表格产物**：一张全字段测量表（EC、UniProt、organism、底物、产物、kcat、Km、Vmax 及其来源与原始串、方向、反应式、文献、告警），一张列名顺序与 KcatSample 完全一致的表（`sequence`、`smiles`、`product_smiles` 留空待补）。
- **重复测量聚合**：同一（EC、登录号、底物）下的多条条件差异记录可折叠为中位数，保证训练表一行一条可用样本。
- **交叉校验报告**：同一批 EC 上比对 JSON 与 TXT 的条目集合与测量条数，输出差异清单与统计摘要。
- **自测与报告**：语法层单元自测、两种读取器实数据自测、交叉校验、CSV 往返校验，全部断言与指标写入测试报告。

## 使用效果

调用方可按 EC 号或数量上限增量解析，也可全量解析后导出两张 CSV；导出的训练表可直接被现有 Kcat 数据加载器读取，随后用 fasta 补齐序列、用外部映射补齐 SMILES 即可进入训练流程。

## 技术栈

沿用项目既有栈，不引入新依赖：

- 语言/运行时：VB.NET，`net10.0`（`Rhea.vbproj` 已是 net10.0）
- JSON 反序列化：`System.Text.Json`（仓库 `JsonContract` 层即基于它），仅对单条 EC 片段调用
- CSV 读写：`dataframework-netcore5.vbproj`（`LoadCsv(Of T)` / `SaveTo` + `<Column>`，与仓库约定一致）
- 测试与报告：`Microsoft.VisualBasic.ApplicationServices.Debugging.DebugAudit`

`Rhea.vbproj` 现有引用为 `Core`、`rdf_xml`、`xml`、`biocore`，需新增 `..\..\..\runtime\sciBASIC#\Data\DataFrame\dataframework-netcore5.vbproj`。

## 实施方案

### 总体策略

分三层：**语法层**（纯字符串解析，可独立单测）→ **读取层**（JSON 流式 / TXT 行式，各自产出同一种领域模型）→ **导出层**（聚合、拼接、写表）。语法层被两个读取器共用，保证两种数据源对同一段文本（如 `"0.833 {1-butanol}"`、`"A + B = C  {ir}"`）给出完全一致的解析结果，这也是交叉校验可信的前提。

### 关键决策与理由

**决策 1：JSON 走「花括号配平切片 + 单条反序列化」，不用 `JsonDocument`**

`JsonDocument.Parse` 对 677MB 需数 GB 内存，不可接受。改为 `FileStream(SequentialScan)` + 1MB 字符缓冲扫描，维护「是否在字符串内 / 转义 / 花括号深度」状态机：当深度进入 `data` 的子对象值时开始累积该条目的原文，深度回落到同级时切出片段，交由 `JsonSerializer.Deserialize(Of BrendaEnzymeData)` 处理。状态机必须跳过字符串内的 `{`/`}`（BRENDA 的 value 大量含 `{1-butanol}`、`{ir}`），这是正确性的关键。切片不依赖缩进，因此对压缩后的 JSON 同样有效。

**决策 2：修正 DTO 的数字类型**

仓库 JSON 层使用 `System.Text.Json` 且 `NumberHandling` 仅设 `AllowNamedFloatingPointLiterals`，而 `reference.year`、`reference.pmid` 在文件中是裸数字（`1981`、`6794566`），现有 DTO 声明为 `String` 会直接抛异常。必须改为 `Integer`（`pmid` 用 `Integer?`）。同时补齐 JSON 中存在但 DTO 缺少的字段：`source_tissue`、`pi_value`、`kcat_km_value`、`organic_solvent_stability`、`oxidation_stability`、`ph_stability`、`storage_stability`、`history`。

**决策 3：单位识别保持保守，避免把缓冲液浓度当单位**

BRENDA 数值不带单位，单位只可能出现在注释里，而注释中大量出现 `0.1 M glycine-NaOH`、`50 mM Tris` 这类缓冲液浓度。因此单位识别只接受紧邻的强特征记号：KM 只认 `nM`、`µM`/`μM`/`uM`、`mM`，**不接受孤立的 `M`**；kcat 只认 `min-1`/`min^-1`/`/min`、`h-1`、`s-1`。无法判定时按 BRENDA 默认（kcat = s^-1、KM = mM）并置单位列说明，避免静默错算。

**决策 4：Vmax 采用 specific activity 折算，且必须过滤 `-999.0`**

`specific_activity` 中 `-999.0` 是「无数值」哨兵，占比很高，直接参与计算会污染 Vmax。折算公式按 BRENDA 的 µmol/min/mg 定义推导：每毫克酶含 `1e-3/MW` mol，故 kcat 代理值 = `SA × MW / 60000`（MW 取 `molecular_weight`，支持 `"40000-42000"` 取中值）。缺分子量或缺 SA 时 Vmax 置为缺失并写 `vmax_source` 列，绝不臆造。

**决策 5：方向按（EC，蛋白）聚合，冲突优先不可逆**

同一 EC 的 `substrates_products` 可能同时出现 `{r}` 与 `{ir}`，逐条判定会自相矛盾。先按蛋白编号分组，组内存在 `{ir}` 即判为 1（不可逆），否则存在 `{r}` 判为 0，两者皆无判 -1（未标注），与 KcatSample 的方向语义一致。

**决策 6：训练表与测量表分离，训练表做中位数聚合**

富信息表保留每条原始测量（含条件注释与文献），一行一条、不做聚合，用于溯源；训练表按（EC、登录号、底物）折叠，kcat/Km/Vmax 各取中位数并只在具备 UniProt 登录号的记录上生成，因为后续要靠登录号拼序列。两者用同一个 `id` 前缀关联。

### 性能与可靠性

- JSON 全量扫描为 O(文件字符数)，实测约数十秒级 IO + 单条反序列化；TXT 全量按行流式，O(行数)。两处均提供 `take`/`filter` 以便增量运行。
- 单条 EC 反序列化失败不中断整体解析：捕获异常、记录告警、继续下一条，保证 9000+ 条目里个别脏数据不会毁掉整次运行。
- 读取器不持有 `StreamReader` 之外的状态，`Iterator` 函数保证调用方可以 `Take(n)` 提前终止并释放文件句柄。
- 交叉校验只比对同一批 EC 的测量条数与数值集合，不做全量重解析，避免双倍 IO。

## 架构设计

```mermaid
flowchart LR
    A[brenda_2026_1.json] --> B[BrendaJsonStreamReader<br/>花括号配平切片]
    C[brenda_2026_1.txt] --> D[BrendaTextReader<br/>TAG 行式解析]
    B --> E[BrendaValueSyntax<br/>数值/底物/可逆性/单位]
    D --> E
    E --> F[BrendaEnzymeRecord<br/>统一领域模型]
    F --> G[BrendaDatabase<br/>索引与统计]
    G --> H[BrendaCrossCheck<br/>JSON vs TXT]
    G --> I[BrendaKcatDatasetBuilder<br/>拼接与中位数聚合]
    I --> J[测量表 CSV]
    I --> K[KcatSample 兼容表 CSV]
```

分层职责：`Parsing/*` 只做格式到模型的转换；`BrendaDatabase` 只做聚合与索引；`Export/*` 只做模型到表格的投影，不回头读文件。

## 目录结构

```
GCModeller/data/Rhea/
├── Rhea.vbproj                                    # [MODIFY] 新增 dataframework 项目引用
├── Brenda/
│   ├── BrendaJSON.vb                              # [MODIFY] 收敛到 SMRUCC.genomics.Data.Rhea.Brenda 命名空间；reference.year/pmid 改 Integer；补齐 source_tissue/pi_value/kcat_km_value/organic_solvent_stability/oxidation_stability/ph_stability/storage_stability/history
│   ├── Model/
│   │   ├── BrendaEnzymeRecord.vb                  # [NEW] 统一酶记录：Id/名称/反应方程/Proteins/Measurements/SubstrateProducts/References/Warnings；提供 GetProtein、DirectionOf、MolecularWeightOf 等索引方法
│   │   └── BrendaMeasurement.vb                   # [NEW] BrendaMeasurementKind 枚举、BrendaMeasurement（Kind/Value/Unit/RawValue/Substrate/ProteinIds/References/Comment/Warning）、BrendaProtein、BrendaReference、BrendaReactionEntry
│   ├── Parsing/
│   │   ├── BrendaValueSyntax.vb                   # [NEW] 纯字符串语法工具：ParseValueData、ParseEquation、ParseProteinIds、ParseReferences、NormalizeTurnoverNumber、NormalizeKm、ParseMolecularWeight、SpecificActivityToKcat、哨兵过滤；全部 Shared 且无 IO，便于单测
│   │   ├── BrendaJsonStreamReader.vb              # [NEW] 流式读取：字符缓冲 + 字符串感知的花括号配平；ReadHeader、ReadRaw(take/filter/log)、ReadRecords；单条失败降级为告警
│   │   └── BrendaTextReader.vb                    # [NEW] TXT 行式读取：/// 分块、TAG\t 字段、续行合并、#id#/{}//()/<> 拆分；产出与 JSON 相同的记录
│   ├── BrendaDatabase.vb                          # [NEW] 聚合容器：Release/Version/Enzymes、Load(path, format, take, filter, log)、ByEc/ByAccession、Statistics；并承载 CrossValidate 入口
│   ├── BrendaCrossCheck.vb                        # [NEW] JSON 与 TXT 的条目集合与测量条数比对，产出差异报告对象
│   └── Export/
│       ├── BrendaCsvRows.vb                       # [NEW] 行模型：BrendaKcatMeasurementRow（全字段）、BrendaKcatSampleRow（10 列对齐 KcatSample），全部用 <Column> 标注
│       └── BrendaKcatDatasetBuilder.vb            # [NEW] 由记录生成两张表：底物→产物匹配、Km 按底物配对、Vmax 折算、方向继承、按（EC, 登录号, 底物）取中位数；提供 ExportTo 两个 CSV
└── test/
    ├── test.vbproj                                # [MODIFY] TargetFramework 提到 net10.0（当前 net8.0 无法引用 net10.0 的库）；新增 dataframework 引用以做 CSV 往返校验
    ├── Program.vb                                 # [MODIFY] 增加命令行参数分发：识别 brenda 子命令与数据目录参数，保留原有 RDF 分支
    └── BrendaDemo.vb                              # [NEW] 全流程自测：语法单测 → 两读取器实数据 → 交叉校验 → 双表导出与 CSV 往返 → DebugAudit 报告；支持 --take 与 --full
```

## 关键代码结构

统一模型的对外契约（读取器与导出层唯一依赖）：

```
Namespace Brenda
    Public Class BrendaEnzymeRecord
        Public Property Id As String
        Public Property RecommendedName As String
        Public Property SystematicName As String
        Public Property Reactions As String()
        Public Property Proteins As BrendaProtein()
        Public Property Measurements As BrendaMeasurement()
        Public Property SubstrateProducts As BrendaReactionEntry()
        Public Property References As BrendaReference()
        Public Property Warnings As String()

        Public Function GetProtein(id As String) As BrendaProtein
        Public Function DirectionOf(proteinId As String) As Integer      ' 1 不可逆 / 0 可逆 / -1 未标注
        Public Function MolecularWeightOf(proteinId As String) As Double ' NaN 表示缺失
    End Class

    Public Enum BrendaMeasurementKind
        TurnoverNumber
        Km
        SpecificActivity
        KcatKm
    End Enum

    Public Class BrendaMeasurement
        Public Property Kind As BrendaMeasurementKind
        Public Property Value As Double          ' 归一化后的数值；NaN 表示无法解析或哨兵
        Public Property Unit As String           ' s^-1 / mM / umol/min/mg
        Public Property RawValue As String
        Public Property Substrate As String
        Public Property ProteinIds As String()
        Public Property References As String()
        Public Property Comment As String
        Public Property Warning As String
    End Class
End Namespace
```

导出层与训练表的列契约（必须与 `KcatSample` 的 `ColumnAttribute` 逐一对应，顺序一致）：

```
Public Class BrendaKcatSampleRow
    <Column("id")> Public Property ID As String
    <Column("protein_id")> Public Property ProteinId As String        ' UniProt 登录号
    <Column("sequence")> Public Property Sequence As String           ' 空，待 fasta 补齐
    <Column("smiles")> Public Property Smiles As String               ' 空，待映射
    <Column("product_smiles")> Public Property ProductSmiles As String ' 空，待映射
    <Column("direction")> Public Property Direction As Integer        ' 0/1/-1
    <Column("ec_number")> Public Property EcNumber As String
    <Column("kcat")> Public Property Kcat As Double
    <Column("vmax")> Public Property Vmax As Double
    <Column("km")> Public Property Km As Double
End Class
```

## 实施注意

1. **花括号配平必须字符串感知**：value 内 `{1-butanol}`、`{ir}`、`{r}` 会让朴素计数错切，导致片段非法 JSON。状态机需处理 `"` 与 `\"` 转义。
2. **`-999.0` 是全局哨兵**：除 `specific_activity` 外，`ph_optimum`、`temperature_optimum` 等字段同样用该值表示缺失，语法层统一在数值解析入口判定为 NaN。
3. **`?` 产物**：`"... = ? + NADH"` 表示产物未知，导出时产物列表应跳过 `?` 且不视为解析失败。
4. **命名空间收敛的破坏半径**：`BrendaJSON` 等类型当前无命名空间，全仓库仅自身定义引用，收敛到 `SMRUCC.genomics.Data.Rhea.Brenda` 是安全的；`TextParser.vb`、`RDF/*` 一律不动。
5. **TXT 续行**：行首为空白或 TAB 的行是上一条字段的续行，必须先拼接再解析，否则 `PR #4#` 这类跨行文献列表会被截断。
6. **CSV 写出**：`sequence`/`smiles` 列写空字符串而不是 `NaN`，否则会被下游当作非法数值；数值缺失统一写空串。
7. **日志与告警**：沿用 `Action(Of String)` 日志回调；每 N 条 EC 输出一行进度；告警按类别聚合计数后输出，避免逐条刷屏。
8. **测试规模控制**：默认 `--take 20`，全量解析通过 `--full` 显式开启并在报告中记录耗时，避免常规自测跑数分钟。

## Agent Extensions

### Skill

- **scibasic-csv-serialization**
- Purpose: 按项目既有约定实现两张导出表的 CSV 写出与往返读取校验，包括 `<Column>` 表头映射、`SaveTo` 参数选择（`tsv`/`silent`/`strict`）、空值写空串而非 `NaN`，以及 `LoadCsv(Of T)(explicit:=True)` 的往返断言。
- Expected outcome: 测量表与 KcatSample 兼容表都能正确写出，表头列名与声明顺序一致，写回再读出的数值在 1e-6 内一致，且空序列/空 SMILES 不会破坏读取。