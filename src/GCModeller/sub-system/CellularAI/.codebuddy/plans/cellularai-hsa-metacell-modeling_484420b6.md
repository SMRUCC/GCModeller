---
name: cellularai-hsa-metacell-modeling
overview: 在 K:\hsa\20261201 下编写 R# 建模脚本：读取 cell_pseudotime_mapping.csv 用 sampleInfo() 建样本元数据 → as_cellmeta() → load_expr() 加载 18533基因×30409细胞表达矩阵 → assembly_options(group_field="dataset", reference="cluster==37") → model.build/save → as_perturbation 做虚拟扰动与导出，并按 SKILL.md 先抽样验证再全量运行。
todos:
  - id: write-build-script
    content: 编写 K:\hsa\20261201\cellularai_build.R：read.csv 元数据 → sampleInfo → as_cellmeta → load_expr（含 CELL_LIMIT 开关）
    status: completed
  - id: assembly-and-model
    content: 脚本内装配 assembly_options(dataset / cluster==37 / late、mid 对比 / CD3D 等靶点) 并 model.build + model.save + 分组基因扰动轴断言
    status: completed
    dependencies:
      - write-build-script
  - id: perturb-and-export
    content: 加入 as_perturbation 与 CD3D+MS4A1、LYZ 虚拟扰动，导出 de/summary/cells，并用 DebugAudit 生成文本与 JSON 报告
    status: completed
    dependencies:
      - assembly-and-model
  - id: smoke-run
    content: 按 SKILL.md 以 CELL_LIMIT=25 抽样轮运行 R#.exe --attach G:\GCModeller，确认输出 [PASS]
    status: completed
    dependencies:
      - perturb-and-export
  - id: full-run
    content: 切换 CELL_LIMIT=0 跑全量 30409 细胞，核对模型包、导出产物、报告文件与 failure_count 为 0
    status: completed
    dependencies:
      - smoke-run
---

## 产品概述

在目标目录 `K:\hsa\20261201` 新增一个可直接执行的 R# 建模脚本，把 `GRN_expression_matrix_metacell30k_18533genes_x_30409cells.csv`（18533 基因 × 30409 细胞，4.7 GB）与 `cell_pseudotime_mapping.csv`（30409 行细胞元数据）装配成 CellularAI 虚拟细胞模型，并把模型与虚拟扰动结果落盘到同一目录，全流程可复现、可自检。

## 核心功能

- **细胞元数据装配**：读取伪时间映射表，以 `cell` 作为样本 ID，`cluster` 作为样本分组标签，其余列（pseudotime、partition、principal_node、dataset、UMAP/PC 坐标、nUMI、nGene）作为附加元数据，构造样本元数据对象；随后转换为脚本可用的细胞元数据对象。
- **表达数据集加载**：用上一步的元数据对象 + 表达矩阵创建模型训练用数据集；支持按 `cluster` 分层限流抽样，使「先抽样验证、后全量建模」共用同一份脚本。
- **模型装配与保存**：显式声明建模契约——训练记录按 `dataset`（102 个 GEO 数据集）分组，参考对照为 `cluster==37`（平均伪时间 0.59 的轨迹根，211 细胞），并声明两个轨迹全局面板（late/mid 相对轨迹根）与四个分层签名靶基因 `CD3D / MS4A1 / LYZ / COL1A1`；固定随机种子，装配后保存为模型包。
- **模型自检输出**：打印并校验分组数量、基因轴长度、伪扰动轴内容（应包含 late/mid、`CD3D_high` 等面板），异常即中止。
- **虚拟扰动与导出**：基于模型做虚拟过表达（`CD3D+MS4A1` 联合、`LYZ` 单基因），导出差异表达表、Top 变化摘要、单细胞结果矩阵。
- **可审计运行**：脚本内累积断言与变量快照，产出纯文本测试报告与结构化 JSON 审计报告；同一脚本支持抽样轮与全量轮两种规模，输出分别落到不同子目录，互不覆盖。

## 技术栈

- 脚本语言：R#（`G:\GCModeller\src\R-sharp\App\net10.0\R#.exe`），不改动任何 VB.NET 源码
- 建模 API：`biosystem` 包 `VirtualCellular` 命名空间（`load_expr` / `as_cellmeta` / `assembly_options` / `model.build` / `model.save` / `model.groups` / `model.genes` / `model.perturbations` / `as_perturbation` / `overexpress_genes` / `export.de` / `export.summary` / `export.cells`）
- 元数据 API：`phenotype_kit` 包 `sampleInfo` 命名空间的 `sampleInfo()`
- 测试留痕：`devkit` 包的 `DebugAudit`（`check` / `test` / `are_equal` / `capture` / `save_report` / `failure_count`）
- 运行环境：128 GB RAM / 24 核 / K 盘 339 GB 空闲；`biosystem.dll`、`phenotype_kit.dll`、`R#.exe` 均为 2026-12-01 20:18 新构建，且已确认 `biosystem.dll` 内含 `as_cellmeta`/`load_expr`/`model.build`/`as_perturbation`/`assembly_options`、`VirtualCellular` 等符号 → **本次无需编译步骤**

## 实现方案

脚本按「装配 → 加载 → 建模 → 保存 → 扰动 → 导出 → 报告」单向流水，每一段都以断言收尾，任何一步失败立即 `stop()` 使退出码为 500。

关键设计决策：

1. **训练记录用 `dataset`、参考组用 `cluster==37`**（用户已确认）。`dataset` 每条约 290~320 细胞，最贴近 CellularAI 的「context」语义；参考组只有 211 细胞，因为 `DifferentialPanel.Contrast` 是「逐基因 `Array.Sort(controlCells)`」的算法，参考组细胞数直接决定耗时（若用 `partition==1` 的 10381 细胞会慢数个数量级）。
2. **对比统一写成 `name=case;control`**。`ContrastSpec.Parse` 先切 `;` 再切 `>`，两种写法不能混用；且选择器无「数值比较」算子，因此 late/mid 只能用 `cluster in (...)` 的集合形式表达，不能用 `pseudotime > X`。
3. **抽样与全量共用一份脚本**：`load_expr(group_by="cluster", limit=CELL_LIMIT)`，验证轮 `CELL_LIMIT=25`（≈1200 细胞），全量轮 `CELL_LIMIT=0`；输出目录随 `OUT_TAG` 切换，两轮产物互不覆盖。注意抽样只减少列，不减少行解析，两轮各自都要完整扫一遍 4.7 GB 文本。
4. **不传 `opt` 参数给 `model.build`**：装配出的视图名（contrast/group/response）由 API 自动写入 `opt.Pooling.Views`，手工传 `CellularAiModel` 会丢失该同步导致池化取不到训练行；`opt` 保持默认。
5. **`min_cells=10`** 下 `dataset` 中三个 <22 细胞的数据集（GSE220939/GSE279086 各 13、GSE164985 21）会被自动跳过，属于预期行为，脚本在断言中按「分组数 ≥ 90」而非「等于 102」判定。
6. **`cluster==37` 的细胞全部来自 `dataset==GSE338788`**，即该训练记录的 case 与 control 存在重叠（`group` 视图该行为自比）。这是数据本身的属性，脚本注释写明，不做规避。

## 性能与可靠性

- 解析：`ExpressionStream.Load` 单趟流式扫描（并行读行 + CSR 转置），4.7 GB 预计数分钟；内存峰值由 nnz 决定（CsrMatrix + GeneMajor 双份），128 GB 充足。
- 建模：102 条记录 × (1 个 group 对比 + 2 个全局面板 + 4 个签名面板) 的逐基因秩和计算，参考组固定 211 细胞 → 分钟级；`SummaryRow` 的 effect/probability 按 基因 × 面板 存储，模型包体积预计百 MB 级。
- 合成：`as_perturbation(cells=300)` 只合成 300 个细胞，`threads=0` 用满 24 核，避免长尾。
- 失败兜底：抽样轮失败先排错不动全量；若 `as_cellmeta`/`load_expr` 报 `MissingMethodException` 或找不到符号，再按 SKILL.md 步骤 1/2 编译 `GCModeller.slnx` 与 `R_system.NET5.slnx`。
- 运行命令固定为：先 `cd G:\GCModeller\src\R-sharp\App\net10.0`，再 `& ".\R#.exe" "<script>" --attach "G:\GCModeller" --debug=none`，并自行设置命令超时（`R#.exe` 无内置超时）。

## 架构设计

```mermaid
graph LR
A[cell_pseudotime_mapping.csv] --> B[read.csv 元数据表]
B --> C["sampleInfo() 样本元数据对象"]
C --> D["as_cellmeta() 细胞元数据"]
E[GRN 表达矩阵 4.7GB] --> F["load_expr(group_by, limit)"]
D --> F
F --> G["assembly_options(dataset / cluster==37)"]
G --> H["model.build(seed)"]
H --> I["model.save 模型包"]
H --> J["as_perturbation(cells=300)"]
J --> K["overexpress_genes / perturbation.cells"]
K --> L["export.de / export.summary / export.cells"]
H --> M["model.groups / genes / perturbations 断言"]
```

## 目录结构

本次不改动仓库任何源文件，全部交付物落在数据目录：

```
K:\hsa\20261201\
├── cellularai_build.R                     # [NEW] 主建模脚本。顶部集中定义输入路径、CELL_LIMIT(25/0)、OUT_TAG、seed=20261201；
│                                          #   流程：read.csv 元数据 → sampleInfo(ID=cell, sample_info=cluster, metadata=data.frame(row.names=cell,
│                                          #   pseudotime/cluster/partition/principal_node/dataset/UMAP_1/UMAP_2/PC1/PC2/nUMI/nGene))
│                                          #   → as_cellmeta → load_expr(group_by="cluster", limit=CELL_LIMIT)
│                                          #   → assembly_options(group_field="dataset", reference="cluster==37",
│                                          #        contrasts=c("late=cluster in (9,14,17,22,31,33,36,40,44,48);cluster==37",
│                                          #                    "mid=cluster in (1,2,3,4,5,6,7,8);cluster==37"),
│                                          #        response_targets=c("CD3D","MS4A1","LYZ","COL1A1"), min_cells=10)
│                                          #   → model.build(seed) → model.save → model.groups/genes/perturbations 断言
│                                          #   → as_perturbation(cells=300, threads=0) → overexpress_genes(c("CD3D","MS4A1")) 与 c("LYZ")
│                                          #   → export.de/export.summary/export.cells → writeLines 报告
│                                          #   DebugAudit::check/test/capture 留痕，结尾 save_report + failure_count 判定
└── result\
    ├── sample25\                           # [NEW] 抽样验证轮产物（运行期自动创建）
    │   ├── model\cellularai-model.zip      # 模型包
    │   ├── perturb\de-*.csv / summary-*.csv
    │   ├── perturb\cells-*\ (mtx + barcodes + genes)
    │   ├── cellularai_build_report.txt     # [PASS]/[FAIL] 逐条记录 + 关键数值
    │   └── debug_audit_report.json         # DebugAudit 结构化审计报告
    └── full30409\                          # [NEW] 全量轮产物（同结构）
```

## 关键脚本骨架

```
imports ["VirtualCellular"] from "biosystem";
imports "sampleInfo" from "phenotype_kit";
imports "DebugAudit" from "devkit";

let m = read.csv("K:/hsa/20261201/cell_pseudotime_mapping.csv");
let samples = sampleInfo(
    m$cell, m$cluster,
    sample_name = m$cell,
    metadata = data.frame(
        row.names = m$cell,
        pseudotime = m$pseudotime,
        cluster = m$cluster,
        partition = m$partition,
        principal_node = m$principal_node,
        dataset = m$dataset,
        nUMI = m$nUMI,
        nGene = m$nGene));

let cells = VirtualCellular::as_cellmeta(samples);
let exp = VirtualCellular::load_expr(expr, cells, group_by = "cluster", limit = CELL_LIMIT);
let assembly = VirtualCellular::assembly_options(
    group_field = "dataset", reference = "cluster==37",
    contrasts = c("late=cluster in (9,14,17,22,31,33,36,40,44,48);cluster==37",
                  "mid=cluster in (1,2,3,4,5,6,7,8);cluster==37"),
    response_targets = c("CD3D","MS4A1","LYZ","COL1A1"), min_cells = 10);
let model = VirtualCellular::model.build(exp, assembly, seed = 20261201);
```

## 执行注意

- `sampleInfo()` 的 `metadata` 必须带 `row.names` 且严格覆盖全部 ID（内部 `sliceByRow(..., strict:=True)`），barcode 已核实与矩阵细胞轴 1:1、无重复。
- SELECT 语法只用 `field==value` / `field in (a,b,c)`；对比只用 `name=case;control`。
- R# 陷阱规避：脚本中没有 `Call`；`DebugAudit::require(...) != TRUE` 这类写法会解析失败，先把返回值赋给局部变量再比较；CLR 对象不用 `dim()/nrow()` 取形状，改用 API 返回的字符串/向量长度。
- CSV 表头带 BOM，脚本只按列名取用所需列，不依赖首列名。
- 退出码 0 不代表通过，以脚本输出的 `[PASS]` 与 `failure_count() == 0` 为判定。