---
name: cellularai-dose-and-relaxation-layer
overview: 为 CellularAI 虚拟扰动引擎新增剂量（dose）语义与显式松弛层，用 x(t+1)=x(t)+ω·(f(W·x(t))−x(t)) 以合成终态为 t→∞ 约束生成伪时间轨迹并填充 InterventionResult.DynamicTrajectory，同时在 R# VirtualCellular 包中导出对应 API。
todos:
  - id: dose-kernel
    content: 重构 RunBlock 为 TargetZ/PlanTotals/SynthesizeCore 三段内核，死变量 scale 改为 dose，新增 dose 重载并保持旧签名逐位一致
    status: completed
  - id: coupling-relaxation
    content: 新增 ResponseCoupling.vb（签名面板基、真均值聚合、惯性缓存）与 RelaxationLayer.vb（tanh 饱和、终态偏置锚定、ω 阻尼与收敛判据）
    status: completed
  - id: trajectory-api
    content: 新增 PerturbationTrajectory.vb 并实现 RunTrajectory：z 空间迭代、终态一次合成、焦点基因样本向量并填充 DynamicTrajectory
    status: completed
    dependencies:
      - dose-kernel
      - coupling-relaxation
  - id: trajectory-export
    content: 新增 TrajectoryExporter.vb 导出轨迹均值表、样本长表与终态单细胞矩阵，扩展 PerturbationBlock 的 Dose/Mode 与 ToString
    status: completed
    dependencies:
      - trajectory-api
  - id: r-api
    content: 扩展 R# 包：as_perturbation/perturbation.cells 加 dose 与 mode，新增 perturbation.dose_response、perturbation.trajectory、export.trajectory
    status: completed
    dependencies:
      - trajectory-api
      - trajectory-export
  - id: audit
    content: 新增 DoseAudit.vb 与 TrajectoryAudit.vb，用 DebugAudit 断言剂量单调与一致性、轨迹收敛与终态不动点，并接入 Program.vb
    status: completed
    dependencies:
      - r-api
  - id: build-verify
    content: 构建 VirtualCellular、biosystem 与测试工程，跑 pert/dose/traj 审计，确认 cellularai_build.R 无需修改可跑通
    status: completed
    dependencies:
      - audit
---

## 用户需求

在现有 CellularAI 虚拟细胞算法模块（`CellularAI` + `VirtualCellular` 工作流层，经 R# `VirtualCellular` 包导出）之上做引擎功能优化，交付两项能力，并保持已有训练脚本 `K:/hsa/20261201/cellularai_build.R` 可直接运行。

## 产品概述

现有引擎把 KO/KD/OE 映射为固定的目标 log2 强度（OE=+8、KD=−4、KO=−8），一次合成只产出单个稳态，缺少"强度可调"和"过程可看"两个维度。本次优化补上：

1. **剂量维度**：扰动强度可连续调节，支持单点剂量与剂量扫描（剂量-响应表）。
2. **时间维度**：在基因均值 log2 层引入显式松弛层，迭代产生伪时间轨迹，并把 CellularAI 的合成终态作为 `t→∞` 的收敛约束，结果写入标准结果字段 `DynamicTrajectory`。

## 核心功能

- **剂量扰动**：`CellularAIPerturbation` 新增 `Dose`，靶基因幅度与下游响应同时按剂量乘性缩放；`dose=1` 与现状逐位一致，`dose=0` 退化为无扰动，`>1` 为超生理；结果对象回带剂量便于追溯。
- **剂量分析**：R# 侧可传入剂量做单次扰动，也可给定剂量网格批量扫描，输出"剂量 × 基因"的长表（fold change / percent / z-score / 显著性），用于绘制剂量-响应曲线。
- **显式松弛层**：`x(t+1) = x(t) + ω·(f(W·x(t)+b) − x(t))`，W 由模型签名面板构造、`b` 由终态目标反解，保证"合成终态严格是不动点"；`dose=0` 或 W 为空时退化为标准一阶弛豫。
- **伪时间轨迹**：一次调用返回逐步的基因均值轨迹、每步残差、收敛信息与末态单细胞矩阵；`InterventionResult.DynamicTrajectory` 按 `[步, 基因] = 样本向量` 填充，第 0 步为干预前基线、末步与合成终态一致。
- **R# 导出**：新增/扩展 `as_perturbation(dose=)`、`perturbation.cells(mode=, dose=)`、`perturbation.dose_response(...)`、`perturbation.trajectory(...)`、`export.trajectory(...)`，全部可选参数，旧调用不变。
- **可追溯与自检**：诊断信息记录剂量、步数、残差、收敛标记与耦合面板数；控制台审计程序用 `DebugAudit` 生成报告，覆盖剂量对照、轨迹收敛与终态一致性断言。

## 技术栈

- 语言/框架：VB.NET，`net10.0`（`VirtualCellular.vbproj`、`CellularAI.vbproj`、`biosystem.vbproj` 均为 SDK 风格工程，新文件自动纳入编译）
- 数值栈：现有 `SynthesisEngine` / `CellSynthesizer` / `CsrMatrix`（`Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed`）
- R# 侧：`SMRUCC.Rsharp` 的 `<ExportAPI>` + `<RApiReturn>`；长表用 `SMRUCC.genomics.Analysis.HTS.DataFrame.dataframe`（`HTS_matrix-netcore5` 已被 `biosystem.vbproj` 引用）
- 自检：控制台工程 `VirtualCellular/test/test.vbproj` + `Microsoft.VisualBasic.ApplicationServices.Debugging.DebugAudit`（`Reset/Mark/Test/FailureCount/SaveReport`）

## 实现方案

### 总体策略

**不碰模型包、不碰合成内核**。所有新能力都在工作流层 `VirtualCellular/Perturbation` 内实现，复用已有的 `Engine`/`ResponseRows`/`Synthesize`。理由：`RunBlock` 已经是"z → 总量 → 合成 → 汇总"的完整流水线，剂量只是尺度参数，轨迹只是把同一条流水线的输入做迭代；而 `SynthesisOptions`/`CellularAiModel.Clone()`/`ModelStorage.FormatVersion` 一旦改动会导致旧模型包失效（两处 `Clone()` 是逐字段手抄，漏字段会静默丢参数），按已确认结论不动。

```mermaid
graph LR
    A[ResponseRows<br/>Effect 面板] --> B[ResponseCoupling<br/>G x P 基]
    C[TargetZ: 靶基因+下游<br/>x dose] --> D[z* 终态目标]
    B --> E[RelaxationLayer<br/>x t+1 = x t + omega f Wx+b - x t]
    D --> E
    E --> F[MeanZ 伪时间轨迹<br/>steps+1 x G]
    D --> G[CellSynthesizer<br/>仅终态一次合成]
    G --> H[DynamicTrajectory<br/>焦点基因 x 步 样本向量]
    G --> I[PerturbationTrajectory<br/>终态 PerturbationBlock]
```

### 剂量（Dose）

1. **重构 RunBlock 为三段可复用内核**（DRY，也保证轨迹末态与单次扰动数值一致）：

- `TargetZ(indices, names, mode, dose, wildtype) As Double()`：下游 `z(g) = clamp(response(g)*4.0, ±8) * dose`（先裁剪后乘，`dose=1` 逐位不变，`dose>1` 才能继续增强）；靶基因 `z(at) = magnitude * dose`，`magnitude` 仍是 KO=−8/KD=−4/其它=+8；最后整体夹到 `±12`（与 `DesignFraction` 的 `±12.5` 指数上限同量级，避免 `2^z` 溢出；`dose=1` 时 |z|≤8 不受影响）。
- `PlanTotals(z, cells) As (Totals, Targets, Grand)`：原 L293-316 的权重/取整/`Balance`。
- `SynthesizeCore(z, indices, names, mode, cells, dose) As PerturbationBlock`：原 L318-363，`job_name` 里带上剂量（种子盐含 dose，避免不同剂量的随机流相同）。

2. **签名**：保留 `RunBlock(targets, mode, nSamples)`（委托 `DefaultDose=1.0`），新增 `RunBlock(targets, mode, nSamples, dose)`（第 4 参**不带 Optional**，避免 VB 重载解析歧义）；`Run` 同样加重载；接口方法（`KnockoutGene` 等）不改签名，走 `DefaultDose`。
3. **校验**：`dose` 必须有限且 `>= 0`，否则 `ArgumentOutOfRangeException`；`Diagnostics("dose")`、`Diagnostics("z_clipped")` 计数。
4. **可追溯**：`PerturbationBlock` 增加 `Dose`、`Mode` 并在 `ToString()` 中体现。

### 松弛层与伪时间轨迹

1. **W 的低秩实现（关键设计）**：模型没有 GRN，但有签名面板：`VirtualCellModel.ResponseRows`（`view=ResponseView`）每行有 `Effect(gene × panel)` 与 `EffectPerts`（形如 `<gene>_high`）。把所有行按面板名聚合（基因轴用 `model.Index` 对齐、`NaN` 视为未测跳过），得到 `P` 个长度为 `G` 的签名向量 `u_p`。于是
`W·x = Σ_p u_p · (<u_p, x> / ||u_p||²)`，即到签名子空间的投影算子，**内存 O(G·P)、每步 O(G·P)**。hsa 模型 `response_targets` 只有 4 个基因 ⇒ P=4，18533×4×8B≈0.6MB，单步 7 万次乘加，20 步可忽略。

- 不做 `G×G` 稠密阵（18533²≈3.4 亿格，840MB）。
- `P` 设上限（默认 256），超出时按面板总效应能量取前 P 个并记诊断。

2. **f 与"终态约束"的严格实现**：取饱和激活 `f(y) = Zsat·tanh(y/Zsat)`（`Zsat=12.5`，与 z 的夹取上限一致，可逆）。令
`b = f⁻¹(z*) − W·z*`，其中 `z*` 是本次扰动的终态目标、`f⁻¹(y)=Zsat·atanh(y/Zsat)`，
迭代 `x(t+1) = x(t) + ω·(f(W·x(t)+b) − x(t))`，`x(0)=0`。

- **可证明**：`x=z*` 时 `f(W·z*+b)=f(f⁻¹(z*))=z*` ⇒ `x(t+1)=z*`，即合成终态是不动点（审计里用一条断言直接验证）。
- `b=0`（无面板、`dose=0`）时严格退化为用户给定的一阶弛豫；W 为空时 `b=f⁻¹(z*)`，轨迹是到 `z*` 的几何收敛，仍然单调可用（明确的降级路径）。
- `ω∈(0,1]`（默认 0.35），`steps` 默认 20，`tol` 默认 `1e-3`（`max|x(t+1)−x(t)|` 提前停止），记录每步残差与 `ConvergedAt`。

3. **DynamicTrajectory 填充（内存受控）**：

- 终态 `CellSynthesizer.Synthesize` **只跑一次**，得到 `cells × G` CSR；单次扫描 CSR、只对**焦点基因**（目标基因 ∪ 末态 |fold change| 前 `topN`，默认 100）收集列向量 `base(g)(c)`，其余基因不收集（`O(nnz)` 时间、O(焦点×cells) 内存）。
- `DynamicTrajectory(t, g)` 的样本向量 = `base(g)(c) · 2^(MeanZ(t,g) − zStar(g))`，即保持终态每个细胞的秩结构与离散度、只做逐基因对数平移；`t=0` 时 `MeanZ=0` ⇒ 回到对照分布（干预前基线），`t=steps` 时退化为终态本身。
- `topN=0` 表示全基因（仅建议小 `G` 时使用，文档里标注内存量级）。

4. **返回值类型** `PerturbationTrajectory`：`Context/Perturbation/Mode/Dose/Omega/StepsActual/Times(0..1)/Genes/MeanZ(step,gene)/Residual/Converged/Trajectory(step,gene)=样本向量/FocusGenes/Terminal As PerturbationBlock/Result As InterventionResult(已填 DynamicTrajectory)`。

### R# API

- `as_perturbation(model, cells=1200, seed=0, threads=0, context=NULL, dose=1.0)` → 设 `DefaultDose`（旧调用不变）。
- `perturbation.cells(experiment, genes, cells=0, mode="overexpression", dose=1.0)`：新增 `mode`/`dose`；仍默认过表达，行为兼容；`mode` 用局部 `ParseMode` 解析，非法值走 `RInternal.debug.stop`。
- `perturbation.dose_response(experiment, genes, doses=NULL, cells=0, mode="overexpression", top=50) -> dataframe`：`doses=NULL` 时用 `c(0,0.25,0.5,1,2)`；列 `dose / gene / fold_change / percent_change / z_score / significant`（对齐 `fuzzyGene.vb` 的 `doseTable` 惯例）。
- `perturbation.trajectory(experiment, genes, cells=0, mode=..., dose=1.0, steps=20, omega=0.35, tolerance=0.001, top=100) -> dataframe`：长表 `step / pseudo_time / gene / log2_z / mean_cpm / is_target`。
- `export.trajectory(trajectory, dir) -> string`：写 `trajectory.mean.csv`、`trajectory.samples.csv`（长表 step/gene/cell/value）、`terminal/` 复用 `CellMatrixExporter.Write`。
- `perturbation.info` 增补剂量/步数；新 api 全部带中文 `'''` 注释与 `<code>` 用法示例（与同包 `fuzzyGene.vb` 风格一致）。

### 性能与可靠性

- 轨迹总开销 ≈ 一次现有扰动 + `steps·G·P` 浮点运算 + `O(nnz)` 单次扫描 + `steps×焦点×cells` 缩放；不随步数重复合成（避免 steps 倍耗时）。
- 耦合基与面板聚合在实验对象内惰性构建并缓存（与 `Engine` 同思路），`ClearContext` 不清它（面板与上下文无关）。
- 线程安全：新缓存用 `SyncLock` 单例化（与 `VirtualCellModel.Engine` 一致）；不引入新并行，`MaxDegreeOfParallelism` 语义不变。
- 错误处理：剂量/步数/ω/容差入口即校验；模型无面板、目标基因不在轴上时走既有 `Undefined` 分支并返回全零轨迹而非抛错。

## 实施注意事项（易错点）

1. **不要"顺手修" `ResponsePanel` 的除零因子**：现有 `found = hits.Count * nModels` 会让下游 `z` 量级被压到 `1/nModels`（≈0），这是已刻意保留的既有语义，改了会让所有历史结论变化。但**耦合基必须用真均值**（`÷ hits.Count`），否则 W 的列近乎为零、轨迹退化成阶跃。
2. **`dose=1` 必须逐位一致**：先裁剪 `response*4` 再乘 dose；靶基因路径不新增裁剪（`dose=1` 时 |z|≤8，新增的 `±12` 夹取不会触发）。审计用 `SequenceEqual` 对比旧签名与新重载结果。
3. **VB 重载解析**：新 `RunBlock` 的第 4 参不加 `Optional`，否则 `RunBlock(g, m, n)` 三参调用可能歧义。
4. **`DynamicTrajectory` 维度**：`Dim traj(steps, G-1) As Double()`，非焦点基因位置为 `Nothing`（文档与 `perturbation.trajectory` 均说明），避免 21×18533×1200 个 double（约 890MB）的灾难性分配。
5. **种子盐含剂量**：`job_name` 拼接 dose，否则不同剂量复用同一随机流，掩盖剂量效应。同时保留 `dose=1` 时的旧盐格式（`"{genes}_{mode}"`），保证历史结果可复现。
6. **不要改动** `SynthesisOptions.vb` / `CellularAiModel.Clone()` / `SynthesisOptions.Clone()` / `ModelStorage.vb` / `FormatVersion`；GPU 后端（`CudaSynthesis`/`GpuShiftSolver`）不改（只有终态一次合成）。
7. 日志/诊断沿用现有 `Diagnostics` 字典与 `SyncLock m_diagnosticsGate`，只加标量，不打印矩阵。

## 目录结构

```
sub-system/CellularAI/
├── VirtualCellular/
│   ├── Perturbation/
│   │   ├── CellularAIPerturbation.vb   # [MODIFY] 拆出 TargetZ/PlanTotals/SynthesizeCore；删死变量 scale 改 dose；
│   │   │                               #   新增 RunBlock/Run 的 dose 重载、DefaultDose/DefaultOmega/DefaultSteps/DefaultTolerance、
│   │   │                               #   RunTrajectory(...)；新增 m_coupling 惰性缓存；Summarize 支持填入 DynamicTrajectory；诊断补 dose/steps/residual
│   │   ├── PerturbationBlock.vb        # [MODIFY] 增加 Dose、Mode 属性；ToString 体现剂量
│   │   ├── ResponseCoupling.vb         # [NEW] 由 ResponseRows 构造 G×P 签名基：模型轴对齐、面板聚合（真均值）、
│   │   │                               #   能量截断 topP、Norm 缓存；Multiply(x) 实现 W·x；PanelGene 反查面板来源基因
│   │   ├── RelaxationLayer.vb          # [NEW] 纯数值内核：Saturate(x,zsat)、InverseSaturate、Bias(coupling,zStar)、
│   │   │                               #   Solve(coupling,zStar,omega,steps,tol) → 状态矩阵+每步残差+ConvergedAt；无模型依赖，可单测
│   │   └── PerturbationTrajectory.vb   # [NEW] 轨迹结果对象：Times/MeanZ/Residual/Converged/FocusGenes/Trajectory/
│   │                                   #   Terminal(PerturbationBlock)/Result；TrackOf(gene)、ToString 摘要
│   ├── IO/
│   │   └── TrajectoryExporter.vb       # [NEW] 写 trajectory.mean.csv、trajectory.samples.csv（长表，分批 Flush）；
│   │                                   #   终态矩阵委托 CellMatrixExporter.Write(block, folder)
│   └── test/
│       ├── DoseAudit.vb                # [NEW] 剂量审计：dose=0 近似无扰动、dose=1 与旧签名逐位一致、
│       │                               #   |FC| 随 dose 单调、非法 dose 抛错；DebugAudit 记录
│       ├── TrajectoryAudit.vb          # [NEW] 轨迹审计：t=0 为基线、末步≈zStar（不动点断言）、残差单调下降、
│       │                               #   无 NaN、DynamicTrajectory 形状/样本长度、W 为空时的降级路径
│       └── Program.vb                  # [MODIFY] 增加 dose / traj 子命令分派与 usage 文本
└── (R#) workbench/R#/biosystem/
    └── virtualCellular.vb              # [MODIFY] 新增 Imports HTS.DataFrame；as_perturbation(+dose)；
                                        #   perturbation.cells(+mode,+dose)；perturbation.dose_response；
                                        #   perturbation.trajectory；export.trajectory；perturbation.info 补字段；
                                        #   私有 ParseMode / LongTable 辅助
```

## 关键代码结构

```
' ResponseCoupling：签名面板基（G×P），内存 O(G·P)
Public Function Multiply(x As Double()) As Double()          ' W·x = Σ_p u_p·(<u_p,x>/||u_p||²)
Public ReadOnly Property PanelCount As Integer
Public ReadOnly Property PanelGenes As String()

' RelaxationLayer：x(t+1) = x(t) + ω·(f(W·x(t)+b) − x(t))，z* 为不动点
Public Shared Function Bias(coupling As ResponseCoupling, zStar As Double(), zsat As Double) As Double()
Public Shared Function Solve(coupling As ResponseCoupling, zStar As Double(), x0 As Double(),
                             omega As Double, steps As Integer, tolerance As Double, zsat As Double) As RelaxationResult
' RelaxationResult: States(step, gene), Residual(step), ConvergedAt, Omega

' CellularAIPerturbation
Public Property DefaultDose As Double = 1.0
Public Function RunBlock(targets As String(), mode As InterventionMode, nSamples As Integer, dose As Double) As PerturbationBlock
Public Function RunTrajectory(targets As String(), mode As InterventionMode, nSamples As Integer,
                              Optional dose As Double = 1.0, Optional steps As Integer = 0,
                              Optional omega As Double = 0.0, Optional tolerance As Double = 0.0,
                              Optional topGenes As Integer = 100) As PerturbationTrajectory
' steps/omega/tolerance 传 0 → 用对象 DefaultSteps/DefaultOmega/DefaultTolerance（与 DefaultCells 同惯例）
```

## 测试与验收

- 运行 `dotnet build VirtualCellular.vbproj` → `VirtualCellular.test pert|dose|traj`，退出码即失败断言数；报告落 `virtualcellular-*-report.json`（`DebugAudit.SaveReport`）。
- 验收：`dose=1` 与旧签名逐位一致；`dose=0` 的靶基因 FC≈0；`|FC(target)|` 随 dose 单调；轨迹 `DynamicTrajectory(0,·)` 为基线、末步与终态一致（< tol×10）、残差单调下降、无 NaN；`cellularai_build.R` 不改一行仍可跑通。