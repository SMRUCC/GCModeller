---
name: metaTraits-ipc-sparse-payload
overview: 把单表型 IPC 载荷从「稠密 double 矩阵」改为「稀疏 (维度索引, float32 值) + 一次性预计算」，消除 2 GB MemoryStream 上限导致的 Stream was too long；同时把载荷过大从「环境不可用」中区分出来，给出可执行的报错，并在训练脚本里提高 minGenomes 剪枝词表以降低全量训练的维度与内存。
todos:
  - id: sparse-codec
    content: 用 [subagent:code-explorer] 核对 IEmitStream 契约后，实现 TraitTrainingProblemFile v2 稀疏+float32 编解码、v1 兼容读与 PayloadTooLargeException 体积守卫
    status: completed
  - id: sparse-builder
    content: 在 EnsembleFeatureMatrix 新增 CreateDimensionIndex 与 ToSparseRow，并在 TraitTrainingProblem 增加 SparseFeatureRow 与 Sparse 字段
    status: completed
  - id: trainer-precompute
    content: PhenotypeIpcTrainer 在 TrainEach 一次性预计算稀疏行并透传，buildProblem 去掉稠密物化，abort 文案与载荷体积日志
    status: completed
    dependencies:
      - sparse-codec
      - sparse-builder
  - id: tests
    content: 用 [skill:lsp-code-analysis] 复核调用点后，为 IpcTrainingTest 增加稀疏往返一致性与体积守卫用例，并跑全量 7 套件回归
    status: completed
    dependencies:
      - trainer-precompute
  - id: script-tune
    content: 把训练脚本 min_genomes 提到 300 并补注释，先小批量再全量验证 IPC 载荷不再超限
    status: completed
    dependencies:
      - tests
---

## 产品概述

metaTraits 全量训练（26089 个菌株样本 × 13220 维 Pfam 特征 × 2652 个表型）在 IPC 多进程路径上无法启动：每个表型的跨进程载荷是一个稠密 `Double` 矩阵，单份即达 2.76 GB，超过 `MemoryStream` / `Byte()` 的 2 GB 上限，序列化时抛 `IOException: Stream was too long.`，随后被误判为「IPC 环境不可用」而整轮中止。

本次改造要让 IPC 载荷在上万样本、上万维度的规模下也能正常传输，并把真实的失败原因准确地报给使用者。

## 核心功能

- **载荷瘦身**：跨进程传输改为「稀疏（维度索引 + float32 值）」，只写每行的非零项，同一份数据的传输体积从 2.76 GB 降到数百 MB 量级；子进程读到后原地展开成稠密矩阵，训练内核接口不变。
- **主进程不再物化稠密矩阵**：稀疏行在全部表型开跑前**只计算一次**并复用，避免每个表型各自展开一份 2.7 GB 的稠密矩阵（24 路并发下原本需要几十 GB）。
- **写入前体积守卫**：序列化前先按行统计载荷字节数，超阈值立即抛出语义明确的「载荷过大」错误，并给出可执行的处置建议（提高词表剪枝阈值、降低并发进程数），不再产生难以理解的 `Stream was too long`。
- **报错语义精确化**：仍保持「连续若干个表型失败即中止整轮」的既有策略，但中止信息会明确标出是载荷过大而不是环境不可用。
- **规模收敛**：训练脚本把 Pfam 词表剪枝阈值从 10 提到 300 量级，维度由 13220 降到数千，进一步降低载荷与内存。
- **兼容性**：编解码器升级到新版本后仍能读取旧的稠密载荷格式；旧的表型模型仓库、预测链路、多线程回退路径都不受影响。

## 技术栈

- 语言与运行时：VB.NET / .NET 10，既有 `metaTraits.vbproj`
- 序列化：`Darwinism.HPC.Parallel` 的 `IEmitStream` + `SocketRef`（`SocketRef` 会自动回收，本方案不新增框架代码）
- 数值容器：现行 `Double()()` 稠密矩阵（训练侧不变）、新增 `Integer() + Single()` 稀疏行（传输侧）
- 测试：控制台 `DebugAudit`（`test\Program.vb`，基线 7/7 PASS）+ R# 脚本

## 实现方案

### 总体策略

只改「载荷编解码 + 主进程装配」两处，训练内核（`PhenotypeEnsembleTrainer.TrainMatrix`）、子进程任务（`TraitTrainingTasks.TrainModel`）、模型落盘与索引回收全部不动：

1. 载荷对象 `TraitTrainingProblem` 增加稀疏表示 `Sparse As SparseFeatureRow()`，与既有 `X As Double()()` 并存——**`Sparse` 只用于传输，`X` 只存在于子进程**；
2. 主进程在 `TrainEach` 入口按 `dimensionNames` 建立一次「PF → 列号」索引，把全部样本一次性转成稀疏行并缓存；`buildProblem` 只按行号取用，不再调用 `EnsembleFeatureMatrix.ToMatrix`；
3. 编解码器升级到 v2：布局标记 + 逐行 `Int32 nnz / Int32[nnz] 索引 / Single[nnz] 值`；读端直接展开成稠密 `Double()()` 交给 `TrainMatrix`；
4. 写端增加体积守卫，超限抛新增的 `PayloadTooLargeException`（含样本数、维度、估算字节数与处置建议）；
5. 驱动循环在 abort 时识别该异常并输出针对性文案；`verbose` 下打印每个表型的实际载荷体积，便于定位。

### 关键技术决策与权衡

**决策一：稀疏用「每行 nnz + 索引 + float32 值」，而不是全局 CSR 或增量编码。**
逐行自描述格式让读端可以一行一行地分配稠密行（峰值内存 = 1 行），不需要把整份稀疏数据与稠密矩阵同时驻留；同时省掉了全局偏移表的往返校验。索引按升序写，既便于断言也天然适合后续加 Deflate。

**决策二：值用 `Single`（float32）。**
Pfam 丰度值是 `命中次数 / 本基因组最大命中次数`，落在 [0,1]，float32 的 7 位有效数字远高于该量纲所需精度，且直接把传输量再减半。稠密矩阵仍以 `Double` 交给训练内核，不改变模型数值语义。

**决策三：稀疏行在 `TrainEach` 里一次性预计算并缓存。**
`SupportVector.Properties` 是**稠密字典**（`PfamEmbedding.Embed` 对每个维度都写值，缺失写 0），因此逐表型现场筛选会退化成 2652 × 26089 × 13220 次查表。预计算一次后，每个表型只需按行号索引，代价降到 2652 × 26089 次；缓存量约为「样本数 × 2 × nnz × 4 字节」，本例约 400 MB，替代了原本 24 份 × 2.7 GB 的稠密矩阵。

**决策四：体积守卫用「估算」而非「先写完再看」。**
估算只需要每行 nnz，是纯算术（`Σ(4 + nnz×8)` + 标签与头部），毫秒级完成；先写再判断意味着已经分配了 GB 级 `MemoryStream` 才失败，容易触发 OOM 而不是可读报错。

**决策五：不改 `PfamEmbedding.Embed` 的稠密返回。**
它同时服务训练与预测两条链路，改成稀疏会波及 `PhenotypePredictor`；本次只在载荷侧按值筛掉 0。

**决策六：保留中止策略，只改文案。**
按既定策略，连续 `probeLimit`（3）个表型失败且无任何成功仍中止整轮；但 abort 消息会带上 `PayloadTooLargeException` 标记与建议，避免再把数据问题读成环境问题。

### 性能与复杂度

- 稀疏预计算：`O(样本数 × 维度数)` 一次性（约 3.45 亿次字典查表，秒级到几十秒），之后每个表型 `O(行数)` 取用。
- 载荷体积：`Σ(nnz × 8 字节)`。本例每基因组约 2000 个非零维度 → 26089 × 2000 × 8 ≈ 417 MB；词表剪枝到 300 后 nnz 进一步下降，约 200–300 MB，安全落在 2 GB 上限内。
- 主进程内存：由「每表型 2.7 GB × 并发数」降为「稀疏缓存 ~400 MB + 单个正在序列化的载荷」。
- 子进程内存：仍需一份稠密矩阵（2.7 GB），因此并发进程数应按机器内存收敛；`verbose` 下打印载荷体积便于评估 `threads` 取值。
- 注意 `SocketRef` 在 Linux 走 `/dev/shm`：N 个并发任务会同时在该目录驻留 N 份载荷文件，需确认 `/dev/shm` 容量足够，否则降低 `threads`。

### 架构设计

```mermaid
graph TD
    A["TrainEach（主进程）"] --> B["一次性建立 PF -> 列号 索引"]
    B --> C["全部样本转稀疏行 SparseFeatureRow[] 并缓存"]
    C --> D["runTrait(i)：按行号取稀疏行（不再物化稠密矩阵）"]
    D --> E["TraitTrainingProblemFile.WriteBuffer"]
    E --> F{"估算载荷体积超限?"}
    F -->|是| G["PayloadTooLargeException -> Failed 结果 -> abort 文案"]
    F -->|否| H["v2 稀疏编码写入 SocketRef 临时文件"]
    H --> I["batch 子进程 ReadBuffer"]
    I --> J["稀疏行展开为稠密 Double()()"]
    J --> K["TrainMatrix（接口不变）-> SaveOne 落盘 -> 回传 index JSON"]
```

### 目录结构

```
GCModeller/src/GCModeller/analysis/metaTraits/
├── Traitar/Modules/
│   ├── EnsembleFeatureMatrix.vb                     # [MODIFY] 新增 CreateDimensionIndex / ToSparseRow
│   └── Ipc/
│       ├── TraitTrainingProblem.vb                  # [MODIFY] 新增 SparseFeatureRow 结构与 Sparse 属性，明确 X 仅存在于子进程
│       ├── TraitTrainingProblemFile.vb              # [MODIFY] v2 稀疏编码 + v1 兼容读 + 体积守卫 + PayloadTooLargeException
│       └── PhenotypeIpcTrainer.vb                   # [MODIFY] TrainEach 预计算稀疏行并透传；buildProblem 去稠密化；abort 文案与体积日志
└── test/
    └── IpcTrainingTest.vb                           # [MODIFY] 稀疏往返一致性 + 体积守卫用例

K:\cultral_medium/
└── metaTraits_train_bacterials.R                    # [MODIFY] min_genomes 10 -> 300，补充全量训练说明
```

### 关键代码结构

载荷格式 v2（全部小端序）：

```
Int32   magic      = 0x4D545042 ("MTPB")
Int32   version    = 2
string  Repository / TraitName / DataType / Unit / Group1 / Group2
Int32   Index / Dims / Samples
Int32   Folds / Seed / MinSamples / InnerDegree
Byte    AutoWeight / Compact / Verbose
Int32   weightCount (-1 表示 Nothing) + Double[weightCount]
Byte    layout     (0 = dense double 旧格式，1 = sparse 索引+float32)
-- layout = 1 --
  重复 Samples 次：
      Int32   nnz
      Int32[nnz]   indices（升序，0-based）
      Single[nnz]  values
-- layout = 0 --
  重复 Samples 次：Byte[Dims * 8]
string[Samples]  Labels
```

新增传输类型（放在 `TraitTrainingProblem.vb`，与载荷同文件便于发现）：

```
''' 单行的稀疏特征：只保存非零维度的列号与取值
Public Structure SparseFeatureRow
    Public Indices As Integer()
    Public Values As Single()
End Structure
```

## Agent 扩展

### Skill

- **lsp-code-analysis**
- 用途：在改动 `TraitTrainingProblemFile`（编解码契约）与 `TraitTrainingProblem`（载荷字段）之前，用语义引用查找确认 `X`、`Sparse`、`WriteBuffer`/`ReadBuffer`、`TraitTrainingProblem` 的全部引用点，确保新增稀疏字段后没有遗漏的构造点与消费点；改造后再复核一次 `PhenotypeIpcTrainer` → `TraitTrainingTasks` → `TrainMatrix` 的完整调用链。
- 预期结果：得到 `TraitTrainingProblem` / `TraitTrainingProblemFile` / `EnsembleFeatureMatrix.ToMatrix` 的完整引用清单，解决方案一次编译通过，且没有残留仍走稠密载荷的 IPC 路径。

### SubAgent

- **code-explorer**
- 用途：在实现编解码器之前，核对 `IEmitStream` 的四个成员契约、`StreamEmit.handleSerialize/handleCreate` 的分派顺序，以及 `SocketRef.WriteBuffer` 的 `compress` / `inline` / `maxInlineBytes` 对非 inline 路径的实际行为，确认「返回 `MemoryStream` 且体积 < 2 GB」仍是必须遵守的约束。
- 预期结果：确认新版编解码器只需实现 `BufferInMemory / WriteBuffer(obj) / WriteBuffer(obj, stream) / ReadBuffer(stream)`，且稀疏载荷经 `SocketRef` 临时文件通道传输无需改动框架。