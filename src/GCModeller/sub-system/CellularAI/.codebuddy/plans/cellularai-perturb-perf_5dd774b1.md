---
name: cellularai-perturb-perf
overview: 对 CellularAI 虚拟扰动合成路径做 CPU（SIMD+多核并行+消除 O(G×nnz) 重复扫描）与 GPU（接入 ILCudaTensor 已有 CellSynthesis 内核，含 CPU 回退）双路径性能优化，把 K:\hsa\20261130\virtualcellular_perturb.R 的 3 组扰动从约 6 小时降到 30 分钟以内，并新增计时基准测试与 R# 脚本回归验证。
todos:
  - id: audit-callsites
    content: 用 [subagent:code-explorer] 清点合成链路全部调用点与消费者，锁定改动边界并登记需保持兼容的公开签名
    status: completed
  - id: golden-snapshot
    content: 重构出 IShiftSolver 接缝（CPU 行为不变），并把小规模 fixture 的现有计数矩阵导出为金标准快照
    status: completed
    dependencies:
      - audit-callsites
  - id: control-columns
    content: 新增 ControlColumns 基因主序对照缓存，把 SortedCpm 的 O(G×nnz) 扫描降为 O(nnz)+O(m)，并把引擎缓存到 VirtualCellModel
    status: completed
    dependencies:
      - golden-snapshot
  - id: hot-kernels
    content: 用 SIMD 与零分配重写 WilcoxonKernel、QuantileBuilder、BlockSolver 热内核（基数排序+线程内缓冲+去 LINQ），并对齐金标准
    status: completed
    dependencies:
      - control-columns
  - id: parallel-solve
    content: 移除静态引擎绑定，用 SimdParallel 按基因并行改造 BlockPlacement.Solve，并把 CellSynthesizer 改为基因主序计数与分块 CSR 组装
    status: completed
    dependencies:
      - hot-kernels
  - id: perturb-cache
    content: 优化 CellularAIPerturbation.Run 的引擎/索引/签名面板缓存，并在 R# 层新增 threads、gpu 与 overexpress 并行等可选参数
    status: completed
    dependencies:
      - parallel-solve
  - id: gpu-backend
    content: 新建 CellularAI.Cuda 项目接入 ILCudaTensor 的 CellSynthesis 内核（按 r 分桶批量下发、失败回落 CPU），并注册 gpu.enable/gpu.status
    status: completed
    dependencies:
      - parallel-solve
  - id: perf-audit
    content: 新增 DebugAudit 计时与等价性审计（CellularAI 基准 + VirtualCellular 真实模型 CPU/GPU 对比），输出耗时与一致性报告
    status: completed
    dependencies:
      - perturb-cache
      - gpu-backend
  - id: rsharp-verify
    content: 按 SKILL.md 编译解决方案并运行虚拟扰动脚本与 GPU 回归脚本，确认 [PASS] 且 3 组扰动端到端耗时小于 30 分钟
    status: completed
    dependencies:
      - perf-audit
---

## 用户需求

现有 GCModeller 虚拟细胞引擎（CellularAI）在鼻咽癌模型（23450 基因）上做 3 组虚拟过表达扰动（BATF、BATF3、BATF+BATF3，每组 400 合成细胞）需要约 6 小时，需要做计算性能优化，目标降到 30 分钟以内。

## 功能内容

- 保持现有业务流程可用：打开已训练模型包 → 包装为扰动实验 → 单基因/联合过表达 → 导出差异表达表（de.csv）与 Top 变化清单（summary.csv）。
- 优化点聚焦在"虚拟扰动合成"这一段计算：合成细胞计数矩阵的生成过程，包括对照谱准备、逐基因的显著性（秩和 z）与平均表达量匹配、计数总量守恒、低表达基因的散布、最终稀疏矩阵产出。
- 提供 CPU 多核加速与 GPU 加速两条路径：GPU 可用且被启用时自动走 GPU，不可用或个别基因不收敛时自动回退 CPU，结果保持一致。
- 现有调用方式保持不变（脚本无需改写即可跑通）；同时允许新增可选开关（并行度、GPU 开关），并允许把"多个目标基因的扰动"并行执行。
- 新增计时基准能力：能输出各阶段耗时与总耗时，用于对比优化前后，并能校验 CPU 与 GPU 两条路径的差异表达结论一致。

## 视觉与结果表现

- 无界面变更；用户可感知的变化是运行脚本的耗时从数小时级降到分钟级，并在报告中新增耗时统计行。
- 输出文件（de/summary 表）的列结构、行数、显著基因集合、z 值与倍数变化与优化前一致（允许浮点末位差异）。

## 验收标准

- 3 组扰动端到端耗时小于 30 分钟，并有实测耗时记录。
- 优化前后在相同随机种子下的差异表达结论一致；CPU 与 GPU 路径结论一致。
- 优化完成后按 R# 运行时流程实际跑通扰动脚本，脚本输出 [PASS]。

## Tech Stack

沿用现有 .NET 10 / VB.NET 技术栈，不引入新语言与新框架：

- 数值与并行：`Microsoft.VisualBasic.Core\src\Math\SIMD`（`SimdParallel.ForRange/ForEachRow`、`SimdReduce`、`SimdEngine`、`SIMDIntrinsics`）
- GPU：`ILCuda`（`Runtime.CudaEngine.TryCreate`、`Runtime.DeviceBuffer`、`Kernels.KernelSources`）+ `ILCudaTensor`（已有 `GPUTensor.CellSynthesis` 模块与内嵌 `Kernels\cellsynth.cu`）
- 稀疏矩阵：`Math\Algebra\Matrix.NET\Compressed`（`CsrMatrix`/`CscMatrix`/`CompressedBuilder`）
- 测试与报告：`Microsoft.VisualBasic.Core\src\ApplicationServices\Debugger\DebugAudit.vb`（`Watch`/`Mark`/`Check`/`SaveReport`）

## 热点定位（已核实）

| 位置 | 现状 | 量级 |
| --- | --- | --- |
| `SynthesisEngine.SortedCpm(gene)`（`SynthesisEngine.vb:82-109`） | 每个基因都对整张对照 CSR 逐细胞扫描找该列 | **O(G×nnz)**，G=23450，且 `CellularAIPerturbation.Run:167` 每次 Run 重建引擎 → ×3 次 |
| `WilcoxonKernel.ZExact`（`WilcoxonKernel.vb:38-96`） | 每次调用 `New Single(n)`+`Clone()`+`Array.Sort` | 千万次级调用、每次分配 + O(n log n) |
| `QuantileBuilder.QuantilesFrom/TrimExcess`（`QuantileBuilder.vb:117-143 / 185-208`） | LINQ `OrderBy/ThenBy`、`Enumerable.Range` | 每基因每轮 7 次以上，全部走堆分配 |
| `BlockPlacement.Solve`（`BlockPlacement.vb:121-253`） | 逐基因串行，且依赖 `SynthesisEngineAccess` 静态绑定（`:295-317`）无法并行 | 全流程串行 |
| `CellSynthesizer.Synthesize`（`CellSynthesizer.vb:83,173-181`） | 两份 400×23450 稠密 `Double()()` + `FromDense` | ~75MB×2/次，另加 `J×400` 噪声 |
| `CellularAIPerturbation.SignaturePanel`（`:258-289`） | 基因 × rows × perms × targets 三重循环，最内层字符串插值 | 约 1e7 次字符串操作/Run |
| `intervention::overexpress`（`InterventionTools.vb:90-110`） | 对目标基因串行 | 2 次 Run 串行 |


结论：实测 6 小时的主因是第 1 项（O(G×nnz)）+ 第 2、3 项（分配与排序）+ 第 4 项（无并行），而非算法本身不可并行——逐基因求解之间完全独立。

## Implementation Approach

分三层递进，每层独立可验证：

**第一层：消除重复扫描（数量级收益）**

- 新增 `ControlColumns`：对 `Controls` CSR 做一次 O(nnz) 的两遍扫描（计数 → 前缀和 → 填充），得到**基因主序稀疏列**（`genePtr[G+1]`、`cellIdx[nnz]`、`nnzValues[nnz]`），与现有语义完全一致（缺失细胞取 0、CPM 经 `CSng` 往返后排序）。
- `SortedCpm(gene)` 变为 O(m) 取值 + O(m log m) 排序（m = 对照细胞数），`TieSum` 复用；**整体由 O(G×nnz) 降为 O(nnz + G·m log m)**。
- 引擎与 `ControlColumns` 按 `Controls` 实例缓存到 `VirtualCellModel`（惰性 + `SyncLock`），`Run` 不再重建（顺带消除 3 次 `ColumnSums`/`ChunkedCpmMean`/中位深度重算）。

**第二层：热内核零分配 + 按基因并行（常数级 + 线程级收益）**

- `WilcoxonKernel`：CPM 栅格映射为**保序 Int32 键**后做基数排序（O(n)，n=400），复用线程内 `Single()/Int32()` 缓冲，去掉 `Clone`；并列判定与 float32 语义不变。
- `QuantileBuilder.QuantilesFrom`：去掉 LINQ，改为预分配 `latent`/`index` 缓冲 + 索引排序；`TrimExcess` 用预分配 `order` 数组 + 缓存 `Comparer(Of Integer)`。
- `BlockSolver.SolveShift`：传入 `Workspace`，二分循环内零分配，保留"最优尝试"与稀疏回退语义。
- `BlockPlacement.Solve`：移除 `SynthesisEngineAccess` 静态绑定，改为显式只读上下文参数；基因循环用 `SimdParallel.ForEachRow/J`（每线程一个 `Workspace`，写各自基因行，无共享写）；`counts` 改为**基因主序**，消除假共享。
- `CellSynthesizer`：计数矩阵改基因主序单块存储，最终 CSR 用"按细胞分块 + 瓦片转置"两遍扫描（计数 → 前缀和 → 填充）直接构建，删掉第二份 75MB 稠密副本与 `CompressedBuilder.FromDense`。

**第三层：GPU 批量化 + 后端可插拔**

- 关键判断：**可行且已有实现**。`ILCudaTensor\GPUTensor\CellSynthesis.vb` 已提供与本流程一一对应的 5 个算子（`CopulaQuantiles` / `QuantileMass` / `WilcoxonZ` / `ShiftBisect` / `Burst`），内嵌 `cellsynth.cu`，每基因一个 block（`LaunchConfig(G,1,256,1,0)`），自带共享内存双调排序，且带 `*Cpu` 参考实现与 `CanUseGpu` 门控（低于 `MinGpuElements=1024` 自动回退）。本机 RTX A4000 16GB（驱动 597.06 / CUDA 13.2）满足要求；`ILCudaTensor` 已被 `Squiiff` 引用，R# 运行时目录已有对应程序集，接线成本低。
- 批量化策略（**保持逐基因决策不变**）：外层 r 搜索逻辑仍留在主机侧，只把"给定 r 下的 copula 分位 + 平移二分"批量化——按当前 `mid` 的**位模式分桶**，同桶基因一次 `ShiftBisect` 下发，因此每个基因经历的 r 序列与现有算法逐一相同（仅浮点末位可能不同）。修复候选扫描按候选值分桶（≤7 次下发），稀疏回退与"`|z-target|` 超容差"的基因走 CPU `SolveShift`。
- 分离架构：`CellularAI` 只定义 `IShiftSolver` 接缝并内置 CPU 实现（保持"纯 CPU 包"定位）；新增 `CellularAI.Cuda` 项目引用 `ILCuda`/`ILCudaTensor` 实现 GPU 后端并注册；`VirtualCellular` 引用它并暴露开关。GPU 初始化走 `KernelSources.Register(GetType(GPUTensor.CellSynthesis).Assembly)` + `CudaEngine.TryCreate(EngineOptions)`，**不触发 TensorFlow 依赖**，失败时记录 `options.Diagnostics` 并整体回退 CPU。
- 显存/带宽保护：`ctrl[G×m]` float32 常驻（23450×m×4B），超过阈值（默认 1.5GB）时按基因分块下发；同时校验 `CellSynthesis.CanUseGpu` 以确保"真的用上了 GPU"，避免把慢误报成"GPU 无效"。

**性能与复杂度小结**

| 环节 | 优化前 | 优化后 |
| --- | --- | --- |
| 对照谱准备 | O(G×nnz)，单线程，×3 次 Run | O(nnz) 一次 + 逐基因 O(m log m) |
| 单基因内层 | O(n log n) 分配 + 排序，40 次二分 | O(n) 基数排序、零分配；GPU 每基因 1 block |
| 基因循环 | 串行 | 24 线程并行（i9-12900） |
| 稠密副本 | 2×75MB 全量扫描 | 单遍分块组装 CSR |
| 预期 | 6 小时 | CPU 约 5~10 分钟；GPU 在内层再提速 2~4 倍 |


## Architecture Design

```mermaid
graph TD
    R["R# 脚本 virtualcellular_perturb.R"] --> API["VirtualCellular API (biosystem)"]
    API --> PERT["CellularAIPerturbation.Run"]
    PERT --> ENG["VirtualCellModel 缓存: SynthesisEngine + ControlColumns + 签名面板"]
    PERT --> SYN["CellSynthesizer.Synthesize"]
    SYN --> SOLVE["BlockPlacement.Solve (主机侧 r 搜索 + 分桶)"]
    SOLVE --> IFACE{"IShiftSolver.Current"}
    IFACE -->|默认| CPU["CpuShiftSolver: QuantileBuilder + WilcoxonKernel + BlockSolver"]
    IFACE -->|gpu.enable 且可用| GPU["GpuShiftSolver (CellularAI.Cuda): CellSynthesis.CopulaQuantiles/ShiftBisect"]
    GPU -->|内核缺失/不收敛| CPU
    SYN --> CSR["CsrAssembler: 基因主序 -> CSR (分块两遍)"]
```

分层约束：`CellularAI`（算法 + 接缝）→ `CellularAI.Cuda`（仅 GPU 适配，可缺省）→ `VirtualCellular`（工作流 + 缓存 + R# 开关）→ `biosystem`（R# 导出）。GPU 项目 target x64（对齐 `ILCudaTensor` 的 `Platforms=AnyCPU;x64` 模式），并声明 `Rsharp_app_release` 配置以保证解决方案构建一致。

## Directory Structure

```
G:\GCModeller\src\GCModeller\sub-system\CellularAI\
├── CellularAI.slnx                                   # [MODIFY] 加入 CellularAI.Cuda 项目节点（/vcc/ 文件夹）
├── CellularAI\
│   ├── CellularAI.vbproj                             # [MODIFY] 无需新增依赖；如暴露 Workspace 类型则保持 internal 可见性
│   ├── Synthesis\
│   │   ├── ControlColumns.vb                         # [NEW] 基因主序对照缓存：由 CsrMatrix 两遍扫描建 genePtr/cellIdx/values；
│   │   │                                             #        提供 SortedCpm(gene)->Single()（float32 栅格，缺失取 0）、TieSum(gene)、
│   │   │                                             #        GeneCount/CellCount/MaterializeCpm()（GPU 用的 [G*m] 单块）
│   │   ├── IShiftSolver.vb                           # [NEW] 后端接缝：IShiftSolver + ShiftBatchRequest/ShiftBatchResult +
│   │   │                                             #        SynthesisBackend（Current/Register/Reset，默认 CPU，线程安全）
│   │   ├── CpuShiftSolver.vb                         # [NEW] CPU 实现：批内按基因循环（每线程 Workspace），
│   │   │                                             #        调 QuantileBuilder + BlockSolver.SolveShift（含稀疏回退）
│   │   ├── Workspace.vb                              # [NEW] 线程内复用缓冲：grid/keys/index/latent/counts/cumulative，
│   │   │                                             #         + 基数排序与保序 float32->Int32 键映射
│   │   ├── WilcoxonKernel.vb                         # [MODIFY] ZExact 增加 Workspace 重载；基数码排序替代 Clone+Array.Sort；
│   │   │                                             #          保留原签名重载以兼容既有审计
│   │   ├── QuantileBuilder.vb                        # [MODIFY] QuantilesFrom/Build/TrimExcess 去 LINQ、去分配；
│   │   │                                             #           FillShortfall/质量守恒语义与数值不变
│   │   ├── BlockSolver.vb                            # [MODIFY] SolveShift/Probe 传入 Workspace；二分循环内零分配；
│   │   │                                             #           SparseFallback 逻辑保持
│   │   ├── BlockPlacement.vb                         # [MODIFY] 移除 SynthesisEngineAccess 静态绑定；改显式上下文；
│   │   │                                             #           基因循环 SimdParallel 并行；按 (direction,low,high) 分桶调用 IShiftSolver；
│   │   │                                             #           r 候选/过冲修复/降级判定逻辑逐条保留
│   │   ├── CellSynthesizer.vb                        # [MODIFY] counts 改基因主序；删除二次稠密副本；
│   │   │                                             #           噪声按基因主序一次生成（保持 RNG 消费顺序）；
│   │   │                                             #           ResolveDemoted 用实际库大小批量重解
│   │   └── CsrAssembler.vb                           # [NEW] 基因主序计数 -> CsrMatrix：按细胞分块瓦片转置，
│   │                                                 #        计数/前缀和/填充三遍，可并行
│   └── test\
│       ├── Program.vb                                # [MODIFY] 增加 p1（性能基准）/ p2（等价性）子命令分派
│       ├── P1PerfAudit.vb                            # [NEW] DebugAudit 计时基准：合成 fixture（G≈4000, m≈500, n=400）
│       │                                             #        记录 control.build/solve/assemble/elapsed_ms，断言 < 阈值，SaveReport
│       └── P2EquivalenceAudit.vb                     # [NEW] 与"金标准计数快照"(CSV) 逐元素比对；GPU 与 CPU 结论比对
├── CellularAI.Cuda\                                  # [NEW] 目录
│   ├── CellularAI.Cuda.vbproj                        # [NEW] net10.0，Platforms AnyCPU;x64（x64 下 PlatformTarget=x64），
│   │                                                 #        Configurations 含 Rsharp_app_release；
│   │                                                 #        ProjectReference: CellularAI + ILCuda + ILCudaTensor
│   ├── CudaSynthesis.vb                              # [NEW] 生命周期：Enable(deviceOrdinal)/Disable/IsAvailable/Describe；
│   │                                                 #        KernelSources.Register(...) + CudaEngine.TryCreate(EngineOptions)，
│   │                                                 #        失败记录 Diagnostics 并回落 CPU；注册 GpuShiftSolver 到 SynthesisBackend
│   └── GpuShiftSolver.vb                             # [NEW] IShiftSolver 实现：分组批次 -> CopulaQuantiles + ShiftBisect；
│                                                     #        ctrl 超阈值时按基因分块；z 超容差基因标记交由 CPU 重解
└── VirtualCellular\
    ├── VirtualCellular.vbproj                        # [MODIFY] 增加对 CellularAI.Cuda 的 ProjectReference
    ├── Model\VirtualCellModel.vb                     # [MODIFY] 缓存 SynthesisEngine / ControlColumns / 基因索引 /
    │                                                 #          signature 面板（惰性 + SyncLock，不进 zip 序列化）
    ├── Perturbation\CellularAIPerturbation.vb        # [MODIFY] Run 复用缓存引擎与索引；SignaturePanel 改为预计算列索引
    │                                                 #          （分母=匹配的 (row,pert) 个数，语义等价）；新增 UseGpu /
    │                                                 #          MaxDegreeOfParallelism 瞬态属性；Diagnostics 写入加锁/按基因返回
    └── test\
        ├── test.vbproj                               # [MODIFY] 需要时可加对 CellularAI.Cuda 的引用（用于 GPU 对比）
        ├── Program.vb                                # [MODIFY] 实现 model / pert 子命令（当前直接 return 1）
        └── PerturbAudit.vb                           # [NEW] 真实 npc-model.zip 上跑 2~3 组扰动：CPU vs GPU 的 de 表
                                                      #        与显著基因集比对，DebugAudit 记录各阶段 elapsed_ms 并 SaveReport

G:\GCModeller\src\workbench\R#\biosystem\
├── virtualCellular.vb                                # [MODIFY] 新增 gpu.enable(device)/gpu.status()；as_perturbation 增加
│                                                     #          可选参数 gpu / threads（默认值保持现有行为）
└── InterventionTools.vb                              # [MODIFY] overexpress/knockouts/knockdown 增加可选 parallel 参数，
                                                      #           按基因并行执行并按原顺序返回（结果对象不变）
```

## Implementation Notes

- **等价性优先**：先做"接缝重构（行为不变）"，用小规模 fixture 把现有 `Synthesize` 计数矩阵导出为金标准 CSV 入库；此后每一层优化都用 `P2EquivalenceAudit` 与之逐元素比对，避免"优化对了但结果变了"。
- **随机数消费顺序**：噪声仍按"先基因后细胞"的基因主序顺序从同一 `Pcg64` 抽取；文库置换与散布继续用克隆子流，保证同 seed 可复现且与并行度无关。
- **并行安全**：`BlockPlacement` 并行只写各自基因行；`ControlColumns` 的 `SortedCpm` 不共享可变缓存（或每线程独立 buffer），彻底移除 `SynthesisEngineAccess` 的静态单例绑定；`Diagnostics` 字典写入加锁。
- **GPU 失败可诊断**：GPU 初始化失败必须把 `EngineOptions.Diagnostics` 与 `KernelSources.CombinedSource()` 暴露到 `gpu.status()`；算子可用性用 `CellSynthesis.CanUseGpu`/`IsKernelAvailable` 判定，禁止把"CPU 回退"误报为 GPU 生效。
- **显存边界**：`ctrl = G×m×4B`，超出阈值分块；`ShiftBisect` 返回 `[G×n]` Integer，注意分批后 `Genes` 映射回全量下标的偏移正确性。
- **接口向后兼容**：`BlockSolver.SolveShift`、`CellSynthesizer.Synthesize`、`SynthesizeAll` 等既有公开签名保留重载，`M0~M7` 审计不得回归；`as_perturbation`/`overexpress` 只加可选参数，脚本 `K:\hsa\20261130\virtualcellular_perturb.R` 无需改动即可跑通。
- **日志与报告**：沿用 `VBDebugger`/`DebugAudit`，只记录阶段名与毫秒数、基因数、nnz、是否启用 GPU，不输出矩阵内容。

## Key Code Structures

```
' Synthesis\IShiftSolver.vb
Namespace Synthesis

    ''' <summary>一批基因在给定 copula 相关系数下的求解请求（基因主序）。</summary>
    Public Class ShiftBatchRequest
        Public Property Genes As Integer()          ' 基因在全量轴上的下标
        Public Property Totals As Double()          ' 逐基因目标总量
        Public Property Targets As Double()         ' 逐基因目标 z
        Public Property Correlation As Double       ' 本轮的 copula 相关系数
        Public Property Noise As Double()           ' [J*n] 基因主序独立噪声（全量，按 Genes 取行）
        Public Property LibraryRank As Double()     ' [n] 文库大小的正态得分
        Public Property Libraries As Double()       ' [n] 每细胞文库大小
        Public Property Columns As ControlColumns   ' 已排序对照 CPM（float32 栅格）
        Public Property Kernel As ShiftKernel       ' ntop / iters / tolerance / shift 区间
    End Class

    Public Class ShiftBatchResult
        Public Property Counts As Integer()()       ' 逐基因计数（长度 n）
        Public Property Z As Double()               ' 逐基因实现到的 z
    End Class

    ''' <summary>逐基因求解后端：CPU 默认实现，GPU 可选实现。</summary>
    Public Interface IShiftSolver
        ReadOnly Property Name As String
        ReadOnly Property IsAccelerated As Boolean
        Function Solve(request As ShiftBatchRequest) As ShiftBatchResult
    End Interface

    ''' <summary>后端注册表（默认 CPU；GPU 由 CellularAI.Cuda 在 gpu.enable() 时注册）。</summary>
    Public Module SynthesisBackend
        Public Property Current As IShiftSolver
        Public Sub Register(solver As IShiftSolver)
        Public Sub Reset()
    End Module

End Namespace
```

```
' Synthesis\ControlColumns.vb（仅列公共面）
Public Class ControlColumns
    Public ReadOnly Property GeneCount As Integer
    Public ReadOnly Property CellCount As Integer
    Function SortedCpm(gene As Integer) As Single()      ' 升序、float32 栅格、缺失为 0
    Function TieSum(gene As Integer) As Double           ' Σ(t³−t)
    Function MaterializeCpm() As Single()                ' [G*m] 基因主序，供 GPU 常驻
End Class
```

## Agent Extensions

### SubAgent

- **code-explorer**
- Purpose: 在动手改造前完整清点 `BlockPlacement` / `BlockSolver` / `QuantileBuilder` / `WilcoxonKernel` / `SynthesisEngine` / `SortedCpm` / `CellSynthesizer` 的全部调用点与外部消费者（含 `ContextPipeline`、M0~M7 审计、`Scoring`、R# 导出层），锁定改动边界与回归范围；改造后再用它复核新增 `CellularAI.Cuda` 的项目引用链与 R# 程序集落地是否正确。
- Expected outcome: 一份"调用点 → 影响面 → 需保持兼容的签名"清单，以及改动完成后"无遗漏调用点、解决方案可编译、新程序集进入 assembly 目录"的确认结论。