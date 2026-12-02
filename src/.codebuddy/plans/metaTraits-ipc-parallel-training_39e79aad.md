---
name: metaTraits-ipc-parallel-training
overview: 将 metaTraits 的表型集成学习训练从「单进程多线程 Parallel.For」改造为「IPC 多进程（batch.exe 子进程，一表型一进程）」，主进程按表型展开特征矩阵并以自定义二进制 IEmitStream 传入子进程，子进程训练并直接落盘模型、回传 index 记录；保留原多线程路径作为自动回退。
todos:
  - id: ipc-payload
    content: 新增 TraitTrainingProblem 载荷类型、IEmitStream 二进制编解码与子进程任务函数 TrainTraitModel
    status: completed
  - id: model-writer
    content: 改造 ModelStoreWriter 支持按预定序号回填模型索引，并在 Complete 时按序稳定输出 index.json
    status: completed
  - id: ipc-trainer
    content: 实现 PhenotypeIpcTrainer：批量并发建子进程、SocketRef 生命周期管理、探针探测与 IpcUnavailableException 降级信号
    status: completed
    dependencies:
      - ipc-payload
  - id: trainer-refactor
    content: 重构 PhenotypeEnsembleTrainer：抽出 TrainMatrix、新增 UseIpc/IpcProcessCount/IpcBatchPath 与 TrainEachPersist
    status: completed
    dependencies:
      - ipc-trainer
      - model-writer
  - id: project-refs
    content: 为 metaTraits.vbproj 添加 batch/parallel 项目引用，并确认 batch.dll 与 runtimeconfig 的输出定位
    status: completed
    dependencies:
      - trainer-refactor
  - id: r-api
    content: train.phenotype_models 新增 ipc 参数、dir 强制校验，落盘路径切换到 TrainEachPersist
    status: completed
    dependencies:
      - project-refs
  - id: test-suite
    content: 用 [skill:lsp-code-analysis] 核对调用点后，编写 DebugAudit 控制台用例与 R# 子集/全量脚本测试并生成报告
    status: completed
    dependencies:
      - r-api
---

## 产品概述

将 metaTraits 项目的生物表型集成学习训练任务，从「单进程多线程」升级为「IPC 多进程」：每一种生物表型由一个独立的 batch 子进程完成集成学习建模，主进程只负责准备数据、调度进程与汇总模型索引，从而让服务器的全部 CPU 核心与 NUMA 节点被真正吃满，显著提升全量（2652 表型 × 1195 基因组）训练的吞吐量。

## 核心功能

- **表型级多进程训练**：主进程按表型抽取样本、对齐 Pfam 特征矩阵后，把单表型的训练载荷（特征矩阵 + 标签 + 训练超参）传给子进程；每个子进程只训练一个表型，训练完成后由子进程自己把模型写入模型仓库目录，并回传该表型的索引记录（状态、CV 得分、样本数、模型文件名）。
- **并发进程数可控**：并发子进程数默认取 CPU 逻辑核数，并同时受内存预算（单表型峰值内存 × 进程数）约束；R# 的 `threads` 参数在 IPC 模式下表示「并发子进程数」。
- **子进程内层并行度自动分配**：由主进程按「核数 ÷ 并发进程数」计算并下发给子进程，避免多进程之间线程超订。
- **保留原多线程路径并自动回退**：新增 IPC 开关（默认开启）；当找不到可用的 batch 运行时（batch.dll 或 batch.runtimeconfig.json 缺失）、探针任务启动失败、待训练表型过少时，自动降级为现有 `Parallel.For` 多线程实现，行为与改造前一致。
- **单表型失败隔离**：某个表型的子进程异常时，只把该表型记为 skipped 并记录错误原因，不中断整体训练；只有首个探针任务失败（环境不可用）才整体回退。
- **强制落盘约束**：IPC 模式下模型只能由子进程写入磁盘，因此必须在调用时指定模型仓库目录；未指定时抛出明确错误，提示「指定 dir 或改用 ipc = FALSE」。
- **R# 脚本 API 扩展**：`train.phenotype_models` 新增 `ipc` 开关；其余参数语义保持不变，原有脚本在指定 `dir` 的情况下无需改动即可获得多进程加速。
- **模型仓库一致性**：子进程写入的模型文件名序号由主进程预先确定，最终 `index.json` 按表型顺序稳定排列，保证不同并发度下产物可复现、可对比。

## 使用与验证

- 通过 R# 脚本 `train.phenotype_models(dir = ..., ipc = TRUE)` 触发多进程训练，训练结束后可照常 `load.trait_models(lazy = TRUE)` 懒加载并 `make_predicts` 预测。
- 交付前先在子集数据上做多进程 / 多线程双路径对比验证（模型数量、索引结构、预测结果一致性、耗时对比），再在 `K:\cultral_medium\trait.R` 的全量数据上做端到端脚本测试并输出测试报告。

## 技术栈

- 语言与运行时：VB.NET / .NET 10（现有 `metaTraits.vbproj` 目标框架 net10.0）
- 并行框架：`Darwinism.HPC.Parallel`（`parallel-netcore5.vbproj`）+ `batch` 宿主（`batch.vbproj`，作为子进程可执行体）
- 传输与序列化：`IpcParallel` 的 stdio pipe 传输 + `SocketRef` 临时文件 + 自定义 `IEmitStream` 二进制编解码
- 模型持久化：现有 `ModelLoader` / `ModelStoreWriter` / `EnsembleModelStore`
- 构建配置：`Rsharp_app_release` + `x64`
- 测试：控制台 `DebugAudit`（`test\Program.vb` 既有体系）+ R# 脚本（`devkit` 的 `DebugAudit`）

## 实现方案

### 总体策略

采用「主进程装配、子进程计算、子进程落盘、主进程汇总索引」的四段式流程，替换 `TrainEach` 中第 251-264 行的 `Parallel.For` 主体：

1. **装配（主进程）**：`FilterTraits` 得到有序表型列表；对每个表型按 `labels.ContainsKey(trait_name)` 抽行，用 `EnsembleFeatureMatrix.ToMatrix(rows, embedding.dimensionNames)` 构造稠密矩阵，得到 `TraitTrainingProblem`（矩阵 + 标签 + 该表型的超参快照 + 仓库目录 + 序号 + 内层并行度）。
2. **分发（主进程）**：用自定义二进制 `IEmitStream` 把载荷写入 `SocketRef` 临时文件，再用 `Parallel.For(0, n, New ParallelOptions With {.MaxDegreeOfParallelism = processCount}, ...)` 控制并发，每次迭代内 `batch.Argument.CreateHost()` 新建一个 `SlaveTask`，`RunTask(Of String)(task, payloadRef)` 触发一个子进程。
3. **计算与落盘（子进程）**：任务函数在子进程内还原 `PhenotypeTrait`，构造 `PhenotypeEnsembleTrainer`（内层并行度用主进程下发的值），调用抽出的 `TrainMatrix` 训练，然后 `ModelLoader.SaveOne(repository, trait_name, index, model)` 落盘，最后把 `PhenotypeModelIndex.GetJson` 作为字符串返回（`String` 属内置基元处理器，跨进程零风险）。
4. **汇总（主进程）**：解析返回的 JSON 得到 `PhenotypeModelIndex`，按预留的表型序号写入 `ModelStoreWriter`，全部完成后 `Complete()` 生成 `index.json` 与 `pfam_vocabulary.json`。

### 关键技术决策与权衡

**决策一：数据传「展开后的矩阵」而不是「原始 Pfam 路径」。**

- 理由：每个子进程若自行 `LoadCounts` + `Build`，要对全部 1195 个基因组的 Pfam 计数做一次完整扫描与解析，代价为 O(基因组数 × 注释条数)，乘以进程数后 IO 与内存都会爆炸；而单表型的矩阵只有该表型有标注的样本行（通常远小于 1195）× 词表维度，几十 MB 以内。
- 代价：主进程多一次特征展开（O(Σsamples_t × dims)），且需要新写一个二进制编解码器；但它可复用到多线程路径（`TrainMatrix` 供两边共享），属于一次性投资。

**决策二：结果只回传索引 JSON，模型由子进程落盘。**

- `IClassifier` / `IRegressor` 是纯运行时对象（`PhenotypeEnsemble.Classifier` 明确不参与 JSON 序列化），跨进程传输必须自建序列化器且容易与 `EnsembleModelStore` 的包格式不一致。
- 直接复用 `ModelLoader.SaveOne` 让子进程写盘，主进程只收轻量索引，既零风险又与既有仓库格式完全兼容。

**决策三：序号由主进程预定，`ModelStoreWriter` 改为可回填 + 排序。**

- 现有 `Write` 用 `records.Count` 作文件名序号，在并发下不确定。改为按 trait 在 `FilterTraits` 结果中的位置（同时也是多线程路径下的写入顺序）作为序号，`Complete()` 按序号排序，保证「并发度 1 和并发度 32 产出的文件名、index.json 顺序完全一致」。

**决策四：内层并行度由主进程下发。**

- 每个子进程内 `LearnerLanes.gate`（`SemaphoreSlim`）与 `SimdParallel.Enable` 都是进程级状态，一个子进程独占一个表型时，它应只使用「核数 ÷ 并发进程数」个线程，否则 N 进程 × 核数线程会造成严重的上下文切换与缓存抖动。
- 逻辑与原 `TrainingParallelism.Plan` 的「外层优先」策略一致：`innerDegree = max(1, cores \ processCount)`；`processCount = cores` 时内层退化为 1。

**决策五：三级自动回退，保证不劣化现状。**

- `PhenotypeIpcTrainer.IsAvailable()` 检查候选目录中存在 `batch.dll` 与 `batch.runtimeconfig.json`；不满足直接走多线程。
- 启动前先跑一个「探针」表型；若子进程在 `MaxAttempts` 次内仍失败（典型原因是子进程找不到 `SMRUCC.genomics.Analysis.metaTraits.dll` 或 `dotnet` 不可用），抛 `IpcUnavailableException`，由 `TrainEachPersist` 捕获后清理已产物并整体改用多线程重跑。
- 探针通过后，单个表型失败只降级该表型为 skipped。

### 性能与复杂度

- 矩阵展开：O(Σ_t samples_t × dims)，与训练本身的 O(samples × dims × 学习器数 × 折数) 相比可忽略。
- 载荷序列化：每表型写一次 `n × dims × 8` 字节的临时文件（Windows 落系统 temp、Linux 落 `/dev/shm`），总量随表型数线性增长，但每个文件在任务结束后立即删除，磁盘占用上界为「并发进程数 × 单表型载荷」。
- 进程冷启动：`dotnet` 冷启动约数百毫秒；全量 2652 表型 / 32 并发 ≈ 83 批，额外开销在分钟以内，相对每个表型分钟级的训练时间可忽略。
- 内存上界：`processCount × (矩阵 + 稀疏节点 + libsvm 核缓存 100MB + 固定开销 40MB)`，用现有 `TrainingParallelism.Resolve(requested, perTraitMB, budgetMB)` 收敛。
- 吞吐收益来源：绕开了原实现中「单一 `SyncLock` 串行 sink」「`LearnerLanes` 阻塞式信号量导致的线程池饥饿」「LOH 上大量大数组造成的 Full GC 与内存碎片」三个串行瓶颈。

### 架构设计

```mermaid
graph TD
    A[R# 脚本 train.phenotype_models] --> B[PhenotypeEnsembleTrainer.TrainEachPersist]
    B --> C{IPC 可用?}
    C -->|是| D[PhenotypeIpcTrainer]
    C -->|否/探针失败| E[原 Parallel.For 多线程路径]
    D --> F[主进程: 按表型构建 TraitTrainingProblem]
    F --> G[SocketRef 临时文件 + 自定义 IEmitStream]
    G --> H[batch 子进程 1..N: TraitTrainingTasks.TrainTraitModel]
    H --> I[子进程: TrainMatrix 训练集成模型]
    I --> J[子进程: ModelLoader.SaveOne 落盘]
    J --> K[回传 PhenotypeModelIndex JSON]
    K --> L[主进程: ModelStoreWriter.SetIndex + 按序号排序]
    L --> M[Complete: index.json + pfam_vocabulary.json]
    E --> L
```

### 关键代码结构

新增的载荷类型与子进程任务签名（其余为实现细节）：

```
Namespace Traitar.Modules.Ipc

    ' 主进程装配、跨进程传输的单表型训练载荷
    Public Class TraitTrainingProblem
        Public Property Repository As String      ' 模型仓库目录（子进程直接落盘）
        Public Property Index As Integer          ' 该表型在 FilterTraits 结果中的序号
        Public Property TraitJson As String       ' PhenotypeTrait 的 JSON 快照
        Public Property Dims As Integer
        Public Property X As Double()()           ' 行对齐 dimensionNames 的稠密矩阵
        Public Property Labels As String()
        Public Property Folds As Integer
        Public Property Seed As Integer
        Public Property AutoWeight As Boolean
        Public Property ManualWeights As Double()
        Public Property MinSamples As Integer
        Public Property Compact As Boolean
        Public Property Verbose As Boolean
        Public Property InnerDegree As Integer
    End Class

    Public Module TraitTrainingTasks
        ' 在 batch 子进程内执行：训练单个表型 -> 落盘 -> 返回 PhenotypeModelIndex 的 JSON
        Public Function TrainTraitModel(problem As TraitTrainingProblem) As String
    End Module

End Namespace
```

`PhenotypeEnsembleTrainer` 新增的公开面：

```
Public Property UseIpc As Boolean = True          ' IPC 开关，默认开启
Public Property IpcProcessCount As Integer = 0    ' 并发子进程数，0 = 自动
Public Property IpcBatchPath As String            ' batch.dll 所在目录，Nothing = 自动探测

' 矩阵 -> 模型（供子进程与多线程路径共用）
Public Function TrainMatrix(trait As PhenotypeTrait, x As Double()(), labels As String(),
                            dims As Integer, Optional innerDegree As Integer = 1,
                            Optional result As Models.PhenotypeModel = Nothing) As Models.PhenotypeModel

' 支持 IPC 的流式落盘入口
Public Function TrainEachPersist(dataset As TraitTrainingSet, repository As String,
                                 Optional onIndex As Action(Of PhenotypeModelIndex) = Nothing) As ModelLoader
```

## 实现要点（执行细节）

- **载荷编解码**：`TraitTrainingProblem` 用类级 `EmitStream` 特性绑定 `TraitTrainingProblemFile`（实现 `IEmitStream`）。`StreamEmit.handleSerialize` / `handleCreate` 会在 `method = Auto` 分支读取类级特性，因此主进程写、子进程读都自动走自定义二进制，**无需手写 `slave.Emit(...)` 注册**（参照 `Parallel\test\ipc-transport-test\ComputeFunctions.vb` 的 `PayloadData` 写法）。二进制格式自带魔数与版本号，便于未来演进。
- **临时文件清理**：`SocketRef` 创建的临时文件框架不会回收，必须在自己创建的那份载荷文件用完后 `File.Delete`（放在 `Try/Finally`），否则 2652 个表型会留下上百 GB 垃圾。框架自动生成的外层小包装文件可忽略。
- **子进程 stdout**：`StdioTaskServer` 会把子进程 stdout 重定向到 stderr（stdout 只承载二进制帧协议），因此子进程内的 `Console.WriteLine` 日志会经 `IpcPipeHost` 的 stderr pump 排空；`Verbose` 传给子进程时保持可控，避免全量训练时刷爆日志。
- **batch 运行时定位**：`Host.GetCurrentThread(libpath)` 会把 `libpath` 当作「包含 batch.dll 的目录」，而 `Host.SlaveTaskPipe` 并不会把 `--libpath` 透传给子进程。因此 `IpcBatchPath` 的语义定为「batch 运行时目录」，按优先级探测：显式属性 → `App.HOME`（R# 运行目录，通常已有 `batch.dll` + `batch.runtimeconfig.json`）→ `GetType(Host).Assembly.Location` 的父目录；只有同时命中两个文件才算可用。
- **子进程程序集探测**：`AssemblyProbe.GetProbePaths` 会使用主进程发来的 `IDelegate.filepath` 的父目录，同机场景下即 `assembly\net10.0`，可直接找到 `SMRUCC.genomics.Analysis.metaTraits.dll`；若将来跨机部署，再通过 `IpcBatchPath`/`DarwinismEnvironment.SetLibPath` 显式指定。
- **错误信息可诊断**：子进程失败时，`SlaveTask.RunTask` 抛出的异常已包含退出码与 stderr 尾部（`IpcPipeHost.LastError` 缓存 8KB）。降级日志需原样透出这段 stderr，便于定位「找不到 dll」还是「训练本身异常」。
- **不改变的范围**：`TrainAll`（内存模式）、`PhenotypeSVMTrainer` 旧路径、`EnsembleLearnerFactory` / `EnsembleWeighting` / 学习器实现全部不动；`TrainEach(dataset, sink)` 保留原签名与原语义，供现有测试使用。
- **回退时的产物一致性**：探针失败后降级重跑前，需删除该次 IPC 尝试已写入的模型文件与目录状态，避免 index.json 中残留孤儿记录。

## 目录结构

```
GCModeller/src/GCModeller/analysis/metaTraits/
├── metaTraits.vbproj                                  # [MODIFY] 增加 batch 与 parallel 的 ProjectReference
├── Traitar/
│   ├── ModelStoreWriter.vb                            # [MODIFY] 支持按预定序号回填索引（SetIndex），Complete 按序号排序
│   ├── Modules/
│   │   ├── PhenotypeEnsembleTrainer.vb                # [MODIFY] 抽出 TrainMatrix；TrainOne 改为调用它；新增 UseIpc/IpcProcessCount/IpcBatchPath 与 TrainEachPersist；TrainEach/TrainAll 内部改走 TrainMatrix
│   │   └── Ipc/
│   │       ├── TraitTrainingProblem.vb                # [NEW] 单表型训练载荷定义 + 类级 EmitStream 特性绑定
│   │       ├── TraitTrainingProblemFile.vb            # [NEW] IEmitStream 二进制编解码实现（魔数/版本/维度/矩阵/标签/超参）
│   │       ├── TraitTrainingTasks.vb                  # [NEW] 子进程任务函数 TrainTraitModel：还原 trait、构造 trainer、TrainMatrix、SaveOne、返回索引 JSON
│   │       └── PhenotypeIpcTrainer.vb                 # [NEW] 多进程编排：可用性探测、并发 Parallel.For、CreateHost/RunTask、SocketRef 生命周期、异常降级信号 IpcUnavailableException
└── test/
    ├── Program.vb                                     # [MODIFY] 注册新套件 ipc（--only ipc），接入 DebugAudit 报告
    └── IpcTrainingTest.vb                             # [NEW] 控制台用例：IPC 与多线程双路径的模型数量/索引结构/耗时对比

GCModeller/src/workbench/R#/annotationKit/
└── metaTraits.vb                                      # [MODIFY] train_phenotype_models 新增 ipc 参数；dir 缺失时按 ipc 报错或回退内存模式；落盘路径改走 TrainEachPersist

GCModeller/test/
└── metaTraits_ipc_test.R                              # [NEW] R# 脚本测试：DebugAudit 断言 + [PASS]/[FAIL] + 报告落盘，先子集后全量
```

## 验证流程

1. 编译：`dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64`，确认 `SMRUCC.genomics.Analysis.metaTraits.dll`、`batch.dll`、`batch.runtimeconfig.json`、`Darwinism.HPC.Parallel.dll` 时间戳均已刷新。
2. 控制台用例：运行 `test` 工程 `--only ipc`，用 `DebugAudit` 记录「相同表型集合在 IPC 与多线程两种模式下的模型数量一致、索引条目一致、状态分布一致」以及两种模式的耗时对比，生成测试报告。
3. R# 子集脚本：在 `K:\cultral_medium` 上用 `topN` / `filter` 缩小表型数量（如 8 个表型）跑 `ipc = TRUE` 与 `ipc = FALSE`，比对模型仓库结构；`DebugAudit::check/are_equal` 断言，`save_report` 落盘，末行 `[PASS]`。
4. R# 全量脚本：`cd G:\GCModeller\src\R-sharp\App\net10.0` 后执行 `& ".\R#.exe" "K:\cultral_medium\trait.R" --attach "G:\GCModeller" --debug=none`，注意该脚本无内置超时，需自行控制等待时间；以脚本内 `[PASS]` 与 `test_result.json` 产物为最终判据。

## Agent 扩展

### Skill

- **lsp-code-analysis**
- Purpose: 在重构 `PhenotypeEnsembleTrainer.TrainOne` 抽离 `TrainMatrix`、以及修改 `ModelStoreWriter`/`Render` 调用契约时，用语义级引用查找确认全部调用点（含 `test\` 下的 5 个测试文件与 R# workbench 导出），避免遗漏签名变更导致的编译断裂。
- Expected outcome: 得到 `TrainOne`/`Write`/`Complete` 的完整引用清单，重构后无遗漏调用点，解决方案一次编译通过。