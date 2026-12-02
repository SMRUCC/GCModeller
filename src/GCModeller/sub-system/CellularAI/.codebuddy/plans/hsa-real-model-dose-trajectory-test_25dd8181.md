---
name: hsa-real-model-dose-trajectory-test
overview: 针对已训练的真实模型 cellularai-model.zip，编写并运行 R# 脚本：对 marker_genes.md 中精选的 10 个经典癌症基因按文档语义选择 OE/KO，导出 5 点剂量-响应曲线与伪时间轨迹（含末态单细胞矩阵、收敛诊断），产物落到 K:\hsa\20261201\result\full30409\dose_traj\。
todos:
  - id: script-skeleton
    content: 新建 hsa_dose_trajectory_test.R：参数块、10 基因模式表、model.open 与轴校验
    status: completed
  - id: dose-export
    content: 实现逐基因 dose_response 导出与 dose_summary（单调性与饱和判定）
    status: completed
    dependencies:
      - script-skeleton
  - id: traj-export
    content: 实现 as_trajectory 与 export.trajectory 导出，生成 trajectory_summary
    status: completed
    dependencies:
      - script-skeleton
  - id: assert-report
    content: 加入软硬断言、tryCatch 容错、逐基因耗时与 ETA、结果 txt 与 DebugAudit 报告
    status: completed
    dependencies:
      - dose-export
      - traj-export
  - id: run-verify
    content: 核对程序集时间戳，先用单基因试跑测速，再全量实跑 10 基因并汇总产物与结论
    status: completed
    dependencies:
      - assert-report
---

## 需求概述

用已训练好的真实模型，对 `marker_genes.md` 中的经典癌症基因做一次**端到端导出测试**：既要验证剂量（dose）语义在真实数据上的表现，也要把伪时间（pseudotime）序列数据落成可分析的文件。

## 核心功能

- **加载真实模型**：`cellularai-model.zip`（约 1.02 GB）→ 校验基因轴 18,533、10 个靶基因全部在轴上、打印模型自带的伪扰动轴（应答分层面板）。
- **按文档语义分类干预**：癌基因（EGFR / ERBB2 / KRAS / MYC）走 `overexpression`；抑癌基因与 DNA 修复基因（TP53 / PTEN / APC / VHL / CDKN2A / BRCA1）走 `knockout`，一次跑通两种 mode。
- **剂量效应导出**：每个基因在 `dose = 0 / 0.25 / 0.5 / 1 / 2` 五点各合成 300 个细胞，导出"剂量 × 基因"长表（fold change / percent / z-score / 显著性），并给出靶基因的单调性、饱和位置判定。
- **伪时间轴数据导出**：每个基因在标称剂量（dose = 1）上跑 40 帧松弛，导出逐步均值表（`log2_z` / `mean_cpm` / 残差）、单细胞长表（帧 × 基因 × 细胞）与末态单细胞计数矩阵。
- **汇总与自检**：`dose_summary.csv` / `trajectory_summary.csv` 一基因一行（含 mode、收敛帧号、耦合增益、末态一致性偏差、靶基因 CPM 起止），`test_result.txt` 记录逐条 `[PASS]/[FAIL]`，`DebugAudit` 生成 JSON 报告。
- **容错**：单基因失败不中断整批；逐基因打印耗时，并在首个基因结束后外推总耗时。

## 边界与已确认限制

- 训练时 `response_targets` 只声明了 `CD3D / MS4A1 / LYZ / COL1A1`，模型的应答分层面板只有这 4 个 `<gene>_high`。因此对 TP53 等 10 个靶基因，下游响应项为 0，松弛层的耦合算子和靶基因无关，轨迹接近一阶弛豫。**断言只覆盖"靶基因自身剂量单调 / 轨迹收敛到合成终态 / 末态矩阵与末帧一致"，不断言下游基因传播**，脚本头部会显式说明这一点。
- 计算预算固定为 `cells = 300`（与训练脚本 `SYNTH_CELLS = 300` 一致），共约 60 次全基因组合成（10 基因 × 5 剂量 + 10 条轨迹）。
- 不修改引擎与 R# 包的任何代码，只新增测试脚本。

## 交付物

脚本 `G:\GCModeller\test\virtualcellular\hsa_dose_trajectory_test.R`，产物全部落 `K:\hsa\20261201\result\full30409\dose_traj\`（与已有 `model\`、`perturb\` 并列）。

## 技术栈

- 脚本语言：R#（`R#.exe` 解释执行 `*.R`），通过 `--attach "G:\GCModeller"` 挂载 `biosystem` 包的 `VirtualCellular` 命名空间。
- 被测 API（上一轮已实现并验证）：`model.open` / `model.genes` / `model.perturbations` / `as_perturbation` / `perturbation.dose_response` / `as_trajectory` / `perturbation.trajectory` / `export.trajectory` / `perturbation.info`。
- 断言与报告：`DebugAudit`（devkit）+ 脚本自维护的 `passes/failures` 计数（后者为权威判定，因为 devkit 在 Release 下只稳定记录 `Mark` 事件）。
- 运行环境：`G:\GCModeller\src\R-sharp\App\net10.0`（必须先 `cd`，原生库与 `runtimeconfig` 相对该目录解析）。

## 实现方案

**总体策略**：只写一个自包含脚本，把"参数 / 基因表 / 导出 / 断言 / 报告"全部集中在文件里，不做任何 C# / VB 侧改动。脚本按"先验证轴、再逐基因流式导出"的顺序组织，每个基因的 Dose 段与 Trajectory 段用 `tryCatch` 隔离，保证单点失败不会毁掉整批产物。

**关键决策与理由**

| 决策 | 选择 | 理由 |
| --- | --- | --- |
| 剂量表的基因宽度 | `top = 200`（而非全基因组） | `dose_response` 的 `top` 排名跨剂量统一计算，靶基因必然入选；200 × 5 = 1000 行/基因，10 个基因约 1 万行（~1 MB），足够画曲线又不产生 100 MB 冗余。脚本保留 `DOSAGE_TOP = 0`（全基因组）的开关与磁盘估算注释 |
| 轨迹焦点基因数 | `top = 20` | 样本长表行数 = (steps+1) × 焦点 × 细胞 = 41 × 20 × 300 ≈ 24.6 万行/基因（~10 MB），10 个基因约 100 MB，可接受；`top = 0`（全基因组）会到 8 GB，脚本注释里明确禁止 |
| 是否导出单细胞长表 | `samples = TRUE` | 本次任务的核心诉求就是"伪时间轴数据的导出"，关掉就失去意义；用 `top = 20` 控制体积 |
| 轨迹迭代参数 | `steps = 40`、`omega = 0.5`、`tolerance = 1e-3` | 与引擎默认值一致；耦合增益已按 `α = 0.25/ρ(W)` 归一，衰减率约 0.62/步，40 帧必然进容差 |
| 剂量扫描与轨迹分开跑 | 轨迹固定在 `dose = 1` | 剂量维已由 `dose_response` 覆盖；轨迹再乘 5 个剂量会让合成次数涨到 50 次且收益递减 |
| 单基因先试跑 | 第一个基因（TP53）跑完即打印 ETA | 真实模型单次合成耗时未知（18,533 基因 × 300 细胞），用首个基因实测值线性外推，超预算可及时调 `CELLS` |


**性能与复杂度**

- 模型加载：解压 `controls.bin` 2.86 GB → 内存占用数 GB、耗时数分钟，属一次性开销；脚本单独计时并 `mark` 到报告。
- 耦合算子首次构建：两遍扫描 `panel.response.bin`（约 1192 个面板条目、2 × 7.7M 次读取），秒级到十几秒；由于按面板**名**聚合，实际只保留 4 个 `<gene>_high` 面板，常驻内存 < 1 MB。
- 合成：60 次 × (18,533 基因 × 300 细胞)；单次耗时受 `CellSynthesizer` 的秩和二分影响，脚本按首个基因的实测值决定是否提示用户降 `CELLS`。
- 轨迹迭代：40 帧 × 4 面板 × 18,533 ≈ 300 万次乘加/基因，可忽略；真正的成本仍是那一次终端合成。

**可靠性**

- 硬断言（违反即 `stop`）：模型基因轴长度、10 个靶基因在轴、剂量表行数、轨迹表形状（41 × 20）、帧轴 0..40、伪时间 0..1、`[0, ·]` 的 `log2_z` 恒为 0、无 `NaN`、末帧与合成细胞相对偏差 ≤ `2^(tol/ω) − 1`。
- 软断言（只记录 + 计数，不中断）：`converged == TRUE`、靶基因的剂量单调性、末态方向（OE 上行 / KO 下行）。真实模型上这些指标是"结论"，不是"合同"，失败也要把数据交出来。
- 每个基因包 `tryCatch({...}, error = function(e) {...})`，异常写入结果文件后继续下一个。

## 架构设计

```mermaid
graph LR
    A[cellularai-model.zip<br/>1.02 GB] -->|model.open| B[VirtualCellModel<br/>18533 gene]
    B -->|model.genes / model.perturbations| C[轴校验 + 面板清单]
    C -->|as_perturbation cells=300| D[CellularAIPerturbation]
    D -->|dose_response x5 dose| E[dose/&lt;GENE&gt;.&lt;mode&gt;.dose.csv]
    D -->|as_trajectory dose=1| F[PerturbationTrajectory]
    F -->|perturbation.trajectory| G[traj/&lt;GENE&gt;.&lt;mode&gt;/trajectory.mean.csv]
    F -->|export.trajectory| H[traj/&lt;GENE&gt;.&lt;mode&gt;/trajectory.samples.csv<br/>+ terminal/]
    E --> I[dose_summary.csv]
    F --> J[trajectory_summary.csv]
    I --> K[test_result.txt + debug_audit_report.json]
    J --> K
```

## 目录结构

```
G:\GCModeller\test\virtualcellular\
└── hsa_dose_trajectory_test.R                # [NEW] 本次交付的唯一代码文件

K:\hsa\20261201\result\full30409\dose_traj\   # [OUT] 全部产物
├── dose\
│   ├── TP53.knockout.dose.csv                # 剂量 × 基因长表（top=200 -> 1000 行）
│   ├── EGFR.overexpression.dose.csv
│   ├── ...（10 个基因各一份）
│   └── dose_response_all.csv                 # 由 rbind 合并（失败则跳过，不影响单基因文件）
├── traj\
│   └── TP53.knockout\
│       ├── trajectory.mean.csv               # 41 帧 × 20 焦点基因 = 820 行
│       ├── trajectory.samples.csv            # 41 × 20 × 300 ≈ 24.6 万行
│       └── terminal\{matrix.csv, barcodes.tsv, genes.tsv}
├── dose_summary.csv                          # 一基因一行：mode / 最大 |FC| / 单调位点 / 饱和判定
├── trajectory_summary.csv                    # 一基因一行：gain / converged_at / 残差 / 末态偏差 / CPM 起止
├── test_result.txt                           # 逐条 [PASS]/[FAIL] + 总耗时 + ETA
└── debug_audit_report.json                   # DebugAudit::save_report
```

脚本内需精确定义的配置契约（集中参数块，用户改规模只动这里）：

```
# ---- 路径 ----
let MODEL_ZIP = "K:/hsa/20261201/result/full30409/model/cellularai-model.zip";
let OUT_DIR   = "K:/hsa/20261201/result/full30409/dose_traj";

# ---- 计算预算 ----
let CELLS     = 300;                      # 与训练脚本 SYNTH_CELLS 一致
let DOSES     = c(0, 0.25, 0.5, 1, 2);    # 5 点剂量网格
let DOSAGE_TOP = 200;                     # 0 = 全基因组（会写出 ~8 MB/基因）
let TRAJ_STEPS = 40;
let TRAJ_OMEGA = 0.5;
let TRAJ_TOL   = 0.001;
let TRAJ_TOP   = 20;                      # 0 = 全基因组（会产生 ~8 GB 单细胞表）
let EXPORT_SAMPLES = TRUE;
let SEED      = 20261201;                 # 与训练脚本一致，保证可复现

# ---- 基因表：名称 + 文档分类 + 干预模式 ----
#    癌基因 -> overexpression；抑癌 / DNA 修复 -> knockout
let GENES  = c("EGFR","ERBB2","KRAS","MYC","TP53","PTEN","APC","VHL","CDKN2A","BRCA1");
let MODES  = c("overexpression","overexpression","overexpression","overexpression",
               "knockout","knockout","knockout","knockout","knockout","knockout");
let CLASSES = c("oncogene","oncogene","oncogene","oncogene",
                "TSG","TSG","TSG","TSG","TSG","DNA-repair");
```

## 实施注意事项

1. **不要重复编译**：引擎与 R# 包上一轮已定稿，`assembly\net10.0\SMRUCC.genomics.Analysis.VirtualCelllular.dll` 时间戳应为 2026-12-02 03:27:52；开跑前核对一次时间戳，若被回退则按 SKILL.md 步骤 1 重新 `dotnet build biosystem.vbproj -c Rsharp_app_release -p:Platform=x64`。
2. **内存**：模型加载后常驻数 GB，`R#.exe` 无内置超时，实跑需保证机器有足够空闲内存并人工设置命令超时（单基因试跑后再决定全量超时值）。
3. **R# 语法陷阱**（上一轮已踩过）：无 `Call` 关键字；`namespace::api(...) != TRUE` 会触发解析错误，需先赋值再比较；`&&` 未验证，一律用嵌套 `if`；`write.csv` 会在首列写入 `"[1, ]"` 形式的行名，读回时必须 `TrimStart(",")`。
4. **`tolerance` 的数值语义**：末帧与合成细胞的偏差上界是 `2^(tol/ω) − 1`（log2 → CPM 的相对误差），断言要用这个公式而不是写死的常数。
5. **软/硬断言分离**：结构性错误（行数、NaN、轴缺失）用 `stop`；生物学结论（单调性、收敛、方向）只记录。这样即使真实模型表现不如预期，10 个基因的数据仍然完整落盘。
6. **日志节制**：`load_expr`、`model.build` 等 API 自身会打印大量信息，脚本只在自己的进度点打印，避免 60 次合成刷屏；单基因内部不打印矩阵。