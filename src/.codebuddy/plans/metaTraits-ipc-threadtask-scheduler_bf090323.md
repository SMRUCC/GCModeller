---
name: metaTraits-ipc-threadtask-scheduler
overview: 把 metaTraits 的 IPC 多进程调度从 .NET BCL 的 Parallel.For 换成 Darwinism 的 ThreadTask 池：任务按「槽位空闲即补位」调度，消除批次屏障与尾部空闲，最大化利用闲置计算资源；仅改 IPC 路径，新增可配置的任务启动间隔（默认 100ms）。
todos:
  - id: add-start-interval
    content: 为 PhenotypeEnsembleTrainer 新增 IpcTaskStartInterval 属性（默认 100ms）并补充文档注释
    status: completed
  - id: thread-task-scheduler
    content: 重构 PhenotypeIpcTrainer：抽出 TraitTaskOutcome 与 runTrait，用 ThreadTask 池替换 Parallel.For
    status: completed
    dependencies:
      - add-start-interval
  - id: abort-and-telemetry
    content: 对齐探针中止语义、进度日志与调度器摘要，确认异常兜底与临时文件清理不回退
    status: completed
    dependencies:
      - thread-task-scheduler
  - id: regression-and-rsharp
    content: 用 [skill:lsp-code-analysis] 复核调用点后，编译解决方案并跑 --only ipc 与 R# 双路径回归，生成 DebugAudit 报告
    status: completed
    dependencies:
      - abort-and-telemetry
---

## 产品概述

把 metaTraits 的 IPC 多进程训练调度器从 .NET BCL 的 `Parallel.For` 换成 Darwinism 的 `ThreadTask` 线程/任务池，使「一个表型一子进程」的调度变成「任一槽位空闲即刻补位」，消除批次屏障与尾部长任务造成的资源空转，让全量（2652 表型）训练的 CPU 利用率维持在满负荷。

## 核心功能

- **无屏障调度**：所有表型任务一次性排入队列，池中只要有一个槽位空闲就立刻启动下一个任务；不再出现「其他任务都完成了、还在等批次里最慢的那一个」的空窗期。
- **并发数不变**：槽位数量仍等于 `IpcProcessCount`（默认 CPU 逻辑核数，并受内存预算与表型数量收敛），子进程仍是一表型一进程。
- **内层并行度不变**：每个子进程仍按 `核数 ÷ 并发进程数` 获得内层并行度，避免进程间线程超订。
- **乱序完成、顺序入库**：任务按完成先后回传，模型文件序号仍由主进程预定，`index.json` 的表型顺序在任意并发度下保持完全一致、可复现。
- **探针与降级不变**：连续若干任务在子进程侧直接失败且无一成功时，判定 IPC 环境不可用，中止调度并由上层回退到多线程实现；中止时未启动的排队任务直接作废，不再无谓拉起子进程。
- **可配置启动间隔**：新增训练器属性控制任务启动间隔（默认 100ms），避免子进程瞬时爆发，也能在需要时调到 0 追求最大吞吐。
- **可观测**：保持原有 `[phenotype/ipc]` 日志格式（含起始行、10% 进度、结束行），并补充调度器摘要（任务数、槽位数、启动间隔、总耗时），便于对比改造前后的吞吐差异。

## 使用与验证

- 调用方式与 R# 脚本 API 完全不变（`train.phenotype_models(dir = ..., ipc = TRUE)`），无需改脚本。
- 交付前用控制台 `--only ipc` 用例回归（结构一致性、准确率、临时文件零残留、回退、目录必填），并用 `K:\cultral_medium` 真实数据的 R# 脚本做 IPC 与多线程双路径对比，输出 DebugAudit 报告。

## 技术栈

- 语言与运行时：VB.NET / .NET 10（既有 `metaTraits.vbproj`）
- 调度框架：`Darwinism.HPC.Parallel.ThreadTask.ThreadTask(Of TOut)`（`runtime\Darwinism\src\computing\Parallel\ThreadTask\ThreadTask.vb`）
- 子进程与传输：`batch.exe` + `IpcParallel` stdio pipe + `SocketRef` 载荷（均不变）
- 模型持久化：`ModelStoreWriter` / `ModelLoader.SaveOne`（均不变）
- 测试：控制台 `DebugAudit`（`test\Program.vb`）+ R# 脚本（`devkit` 的 DebugAudit）

## 实现方案

### 总体策略

只替换「任务驱动方式」这一层：把 `PhenotypeIpcTrainer.TrainEach` 中 `Parallel.For(0, n, ParallelOptions, Sub(i) consume(i))` 换成 `ThreadTask` 池的惰性迭代驱动，其余（载荷装配、子进程协议、结果回传、落盘、探针降级、日志口径）全部保持不变。

改造后单个表型任务从 `Action(Of Integer)` 变成 `Function(i) As TraitTaskOutcome`：任务自己返回「序号 + 索引记录 + 是否失败」，由驱动线程统一回填与统计，不再在任务内部直接调用 `onIndex`。

### 关键技术决策与权衡

**决策一：用 `ThreadTask(Of TOut)` 而不是 `Parallel.For`。**
`ThreadTask` 用一个固定长度的槽位数组 + 任务队列，循环里「先找空槽补位、再找已完成槽位取结果」，天然没有批次概念；`Parallel.For` 即便动态分块，尾部仍会出现「只剩一两个 worker 忙、其余闲置」的收尾阶段，正是当前吞吐上不去的根因。代价是 `ThreadTask` 每轮硬编码 `Thread.Sleep(100)`，调度粒度约 100ms——对单个表型分钟级的训练工作量可以忽略。

**决策二：结果类型必须是非空引用类型，任务必须吞掉所有异常。**
`AsyncHandle(Of TOut)` 的后台线程体是 `handle = _Task()` 然后置 `IsCompleted = True`，**没有任何异常捕获**；`GetValue()` 在结果仍为 `Nothing` 时会在调用线程**重跑一次任务**。因此：任务返回 `Nothing` 会导致重复拉起子进程、重复写模型；任务抛异常会导致未处理异常终止进程且 `IsCompleted` 永为 False，使 `ThreadTask` 的收尾循环死锁。据此把任务体包在最外层的 `Try/Catch` 里，失败也返回一个 `Failed = True` 的实例。

**决策三：中止（abort）语义改为「驱动线程判定 + 提前退出枚举」。**
`RunParallel()` 是惰性迭代器，`Exit For` 会放弃尚未启动的排队任务，这正是环境不可用时应有的行为；已在运行的 `processCount` 个任务会自然跑完，其载荷临时文件仍由各自 `Finally` 清理。同时在任务入口保留 `abort` 检查，让「已出队但尚未执行」的任务秒退，不再无谓拉起子进程。

**决策四：`taskInterval` 显式传入，新增 `IpcTaskStartInterval`（默认 100ms）。**
`ThreadTask` 默认 1500ms，若沿用会让 2652 个任务的启动队列拖到小时级。100ms 既避免瞬时拉起大量子进程，也不会在全量训练中累积过多空转。

**决策五：`verbose` 必须传 `False`。**
`ThreadTask` 每个任务完成都会 `Console.WriteLine`，会淹没 `[phenotype/ipc]` 的进度日志并污染 R# 脚本输出；由调用方自己的进度打印承担可观测职责。

### 性能与复杂度

- 调度：任务队列 O(n) 入队 + 每轮 O(slots) 扫描空槽/已完成槽（slots ≤ CPU 核数），相对分钟级的单任务训练可忽略。
- 驱动空转：每轮固定 `Sleep(100)`，全量 2652 任务约 265s 的累计退让，但与其他任务的实际计算完全重叠，不构成墙钟瓶颈；收尾阶段只有 ≤slots 轮，可忽略。
- 吞吐收益来源：消除 `Parallel.For` 的尾部阻塞（最长任务单独占满一个 worker 时其余核闲置），并让「短表型」的空槽立刻被「下一个排队表型」填补，槽位利用率从「批末递减」变为「恒定满载」。
- 内存上界不变：仍由 `ResolveProcessCount` 的「单表型峰值内存 × 进程数」约束，同时在途载荷最多 `processCount` 份。

### 架构设计

```mermaid
graph TD
    A["TrainEachPersist (IPC 模式)"] --> B["PhenotypeIpcTrainer.TrainEach"]
    B --> C["构建 tasks: List(Of Func(Of TraitTaskOutcome))"]
    C --> D["ThreadTask(Of TraitTaskOutcome)<br/>taskInterval = IpcTaskStartInterval<br/>verbose = False"]
    D --> E["WithDegreeOfParallelism(processCount)"]
    E --> F["RunParallel() 惰性迭代"]
    F --> G{"有空闲槽位?"}
    G -->|是| H["出队一个任务 -> AsyncHandle.Run (独立线程)"]
    G -->|否| I{"有已完成槽位?"}
    H --> I
    I -->|是| J["GetValue -> TraitTaskOutcome"]
    J --> K["publish(order, record)<br/>ModelStoreWriter.SetIndex"]
    K --> F
    I -->|否| F
    H --> L["runTrait(index)<br/>buildProblem -> SocketRef -> batch 子进程<br/>-> 回传 index JSON -> 删除载荷"]
    L --> J
```

### 目录结构

```
GCModeller/src/GCModeller/analysis/metaTraits/
├── Traitar/Modules/
│   ├── PhenotypeEnsembleTrainer.vb          # [MODIFY] 新增 IpcTaskStartInterval 属性（默认 100），并把该值通过构造函数暴露给 IPC 调度器
│   └── Ipc/
│       └── PhenotypeIpcTrainer.vb           # [MODIFY] 核心改造：新增 TraitTaskOutcome 值载体、把 consume 抽成 runTrait(Function)、用 ThreadTask 池替换 Parallel.For、abort 与统计改由驱动线程处理、补充调度器摘要日志
└── test/
    └── IpcTrainingTest.vb                   # [MODIFY] 补充调度器回归断言：任务数/完成数一致、结果乱序完成但按序号入库、启动间隔生效、提前中止不留残留进程
G:\GCModeller\test\
└── metaTraits_ipc_test.R                    # [MODIFY] 保留双路径对比；补充断言 ipc 与 threads 的 index.json 完全一致（用于验证换调度器后产物不变）
```

### 关键代码结构

任务结果载体（`PhenotypeIpcTrainer` 的私有嵌套类，保证任务永不返回 `Nothing`）：

```
''' <summary>单个表型任务的结果载体（驱动线程消费，顺序由其自带的序号还原）</summary>
Private NotInheritable Class TraitTaskOutcome
    ''' <summary>该表型在本次训练序列中的序号</summary>
    Public Property Order As Integer
    ''' <summary>索引记录；失败时为 skipped 记录，永不为 Nothing</summary>
    Public Property Record As PhenotypeModelIndex
    ''' <summary>是否为子进程/传输层失败（数据不满足条件导致的 skipped 不算失败）</summary>
    Public Property Failed As Boolean
    ''' <summary>失败原因</summary>
    Public Property Message As String
End Class
```

驱动循环（替换原 `Parallel.For` 段落，注意 `WithDegreeOfParallelism` 必须在 `RunParallel` 之前调用）：

```
Dim tasks As New List(Of Func(Of TraitTaskOutcome))(traits.Length)

For i As Integer = 0 To traits.Length - 1
    Dim index As Integer = i        ' 闭包捕获：必须每轮新建局部变量
    Call tasks.Add(Function() runTrait(index))
Next

Dim pool As New ThreadTask(Of TraitTaskOutcome)(
    tasks,
    debugMode:=False,
    verbose:=False,
    taskInterval:=Math.Max(0, trainer.IpcTaskStartInterval))

For Each outcome As TraitTaskOutcome In pool.WithDegreeOfParallelism(processCount).RunParallel()
    If outcome Is Nothing Then
        Continue For
    End If

    Call publish(outcome.Order, outcome.Record)

    If outcome.Failed Then
        ' 连续 probeLimit 个任务在子进程侧直接失败、且一个都没成功 => IPC 环境不可用
        If Interlocked.Read(succeeded) = 0 AndAlso
           Interlocked.Increment(hardFailures) >= probeLimit Then

            Volatile.Write(abort, 1)
            Throw New IpcUnavailableException(
                $"the ipc parallel training was aborted because none of the first {probeLimit} " &
                $"trait task(s) could be solved by the batch slave process: {outcome.Message}")
        End If
    End If
Next
```

## 实现要点（执行细节）

- **闭包捕获**：VB 的 `For` 循环变量在闭包中是共享的，必须每轮 `Dim index As Integer = i` 再捕获，否则全部任务都会训练最后一个表型。
- **`WithDegreeOfParallelism` 必须前置**：它负责初始化 `threads` 槽位数组，若直接 `RunParallel()` 会因 `threads Is Nothing` 抛 `NullReferenceException`。
- **异常兜底**：`runTrait` 外层必须 `Try/Catch` 全包（含 `buildProblem` 与 `deletePayload` 之外的所有逻辑），异常统一转成 `Failed = True` 的 `TraitTaskOutcome`；`deletePayload` 继续放在 `Finally`。
- **数据不满足条件的表型**：`buildProblem` 返回 `Nothing` 时直接返回 `Failed = False` 的 skipped 结果（不占子进程，但同样计入完成数），保持现有行为。
- **统计线程安全**：`onIndex` 回调、`completed` 进度、`succeeded`/`hardFailures` 现在都只在驱动线程触发，可去掉锁；但 `SyncLock` 保留也无害，建议保留以防御未来多驱动线程。
- **日志契约**：必须继续输出 `[phenotype/ipc] {n} traits, processes=...`、`[phenotype/ipc] batch runtime: ...`、每 10% 一条 `[phenotype/ipc] {done}/{total} traits done (...)`、结尾 `[phenotype/ipc] done: {succeeded}/{n} traits solved by {processCount} slave process(es) in ...ms`——现有控制台用例断言依赖该串。
- **调度器摘要**：结束时追加一行 `[phenotype/ipc] scheduler: tasks=..., slots=..., startInterval=...ms, elapsed=...ms`，用于对比改造前后的吞吐。
- **不动的部分**：`PhenotypeEnsembleTrainer.trainEachPersistThreads` 与 `TrainAll` 保持 `Parallel.For`；`ThreadTask.vb` / `AsyncHandle.vb` 不做任何修改（避免影响 R#、dataMining、TRNScanner 等既有消费者）。
- **清理 `System.Threading.Tasks` 依赖**：`PhenotypeIpcTrainer` 移除 `Parallel.For` 后确认 `Imports System.Threading.Tasks` 是否仍被其它成员使用，避免留下编译警告；新增 `Imports Darwinism.HPC.Parallel.ThreadTask`。
- **格式陷阱**：VB 对象初始化器 `With { ... }` 的花括号内**不能**写整行注释（会触发 `BC30201`），新代码中所有说明性注释必须写在 `With` 语句之前。
- **大小写陷阱**：VB 不区分大小写，局部变量不得与属性同名（此前 `useIpc` 遮蔽属性 `UseIpc` 已踩过坑），本次新增局部变量统一用 `ipcTasks` / `startInterval` 等不与属性冲突的名字。

## Agent 扩展

### Skill

- **lsp-code-analysis**
- Purpose: 在替换 `Parallel.For` 前用语义检索确认 `PhenotypeIpcTrainer.TrainEach`、`consume`、`publish`、`TraitTrainingTasks.TrainTraitModel` 的全部引用点（含 `test\IpcTrainingTest.vb`、`Program.vb`、R# `annotationKit\metaTraits.vb`），确保改动签名（`Action(Of Integer)` 改为 `Function(i) As TraitTaskOutcome`）后没有遗漏调用点；改造后再复核一次 `ThreadTask(Of ...)` 与 `WithDegreeOfParallelism` 的调用链是否完整。
- Expected outcome: 得到完整的引用清单，方案一次编译通过，且没有遗留仍走 `Parallel.For` 的 IPC 调度路径。