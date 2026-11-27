---
name: metagenome-assembly-mags-workflow
overview: 在 Metagenome.NET5.vbproj 内基于现有 DeBruijn 图组装算法构建宏基因组组装流程：读取已 QC 的 FastQ → 组装 contigs → 按序列组成/聚类分箱 → 导出 MAGs FASTA 集合（仅库项目 API，不涉及 R# CLI）。
todos:
  - id: verify-apis
    content: 使用 [subagent:code-explorer] 核实 DeBruijnGraph 调用点与聚类、FASTA API 签名
    status: completed
  - id: fix-debruijn
    content: 修正 DeBruijnGraph 构造函数 k 赋值顺序，保持公共 API 不变
    status: completed
    dependencies:
      - verify-apis
  - id: create-models
    content: 新建 Assembly 目录，定义 AssemblyOptions 与 MAGs、AssemblyResult 模型
    status: completed
    dependencies:
      - verify-apis
  - id: implement-binning
    content: 实现四核苷酸特征向量与 K-Medoids 分箱 ContigBinning
    status: completed
    dependencies:
      - create-models
  - id: implement-pipeline
    content: 实现主流程、gzip FastQ 读取与 MAGs FASTA 汇总导出
    status: completed
    dependencies:
      - fix-debruijn
      - implement-binning
  - id: validate
    content: 用小型合成 reads 端到端验证 contigs、分箱与 FASTA 输出
    status: completed
    dependencies:
      - implement-pipeline
---

## 产品概述

在宏基因组分析库内新增一条序列组装流程：以 QC 质控后过滤干净的宏基因组测序 reads（FastQ）为输入，复用现有基于图的组装算法重建 contigs，再按序列组成特征将 contigs 聚类分箱，输出多个 MAGs（宏基因组组装基因组）候选序列集合及统计汇总。仅提供库项目 API，不涉及命令行界面。

## 核心功能

- 读取已质控的 FastQ reads（支持纯文本与 gzip 压缩），保留可选 QC 参数接口，但默认不重复过滤。
- 基于 De Bruijn 图从 reads 组装 contigs，支持按 k-mer 长度、最低 k-mer 频次、最短 contig 长度调参。
- 基于四核苷酸（4-mer）相对频率向量对 contigs 做组成特征分箱（K-Medoids / PAM），并自动把分箱数收敛到可用 contig 数。
- 每个分箱独立导出 MAGs FASTA 文件，并生成含分箱编号、contig 数、总长度、GC 含量、N50 等指标的汇总表。
- 提供流程结果对象，包含 contigs、分箱结果与组装统计，便于后续分析复用。

## 技术栈

- 语言/运行时：Visual Basic .NET，SDK 风格项目，目标框架 net10.0。
- 目标项目：`/Users/xieguigang/Documents/GitHub/GCModeller/src/GCModeller/analysis/Metagenome/Metagenome/Metagenome.NET5.vbproj`（RootNamespace 为 `SMRUCC.genomics.Analysis.Metagenome`）。
- 现有依赖已足够：RNA-seq.Data（图组装器与 FastQ）、graph-netcore5（NetworkGraph）、biocore（FastaSeq / KSeq / NucleicAcid）、DataMining（K-Medoids）。
- 不新增项目引用，不修改 vbproj（SDK 默认隐式编译所有 .vb 文件）。

## 实现思路

分两步：先修正并复用现有 DeBruijnGraph 组装器，再在 Metagenome 项目新增 Assembly 模块，完成"reads → contigs → 组成特征 → 分箱 → MAGs FASTA"流水线。

关键决策与理由：

1. **复用而非重写组装器**：用户明确要求基于该算法。现有 `DeBruijnGraph.AssembleContigs()` 已能返回 contig 列表。但必须先修复其构造函数缺陷：`MyBase.New(reads)` 在前、`Me.k = k` 在后，基类会调用 `ProcessReads`，导致实际 k=0、k-mer 切分失效。VB.NET 允许在 `MyBase.New` 之前书写语句，将 `Me.k = k` 提前即可，公共 API 不变，回归面最小。OverlapGraph 与 SimilarityGraph 无 contig 输出方法，不采用。
2. **分箱采用组成特征而非覆盖度**：DeBruijnGraph 不保留 reads 到 contig 的比对/覆盖信息，无法获得 coverage；四核苷酸相对频率是经典的组成型分箱信号，可由现有 `KSeq.KmerSpans` 与 `NucleicAcid.Canonical` 低成本计算。向量固定 256 维（4 的 4 次方），另加 GC 含量作为辅助维度。
3. **聚类复用现成实现**：使用 `Microsoft.VisualBasic.DataMining.KMeans.Kmedoids.DoKMedoids(source As IEnumerable(Of ClusterEntity), k As Integer, Optional maxSteps% = 1000) As ClusterEntity()`（`ClusterEntity` 位于 `Microsoft.VisualBasic.DataMining.ComponentModel.EntityModels`），按 `Enterotype.PAMclustering` 的既有模式构造 `ClusterEntity`（uid + entityVector）并按 `.cluster` 分组。UPGMATree.BuildTree 仅接受 OTUTable，不适合 contig，故不采用。
4. **容错边界**：contig 数小于请求分箱数时把 k 收敛到 contig 数；过滤短 contig（默认 1000 bp）避免噪点污染特征；空输入返回空结果而非抛错；reads 短于 k 时 `KmerSpans` 产出 0 个 k-mer，需给出明确提示。
5. **输出方式**：每个 bin 一个 FASTA（`FastaSeq` / `FastaFile.Save`），头部含 bin 标识与 contig 长度；另出 TSV 汇总表。参考 `OTUTable/OTU.vb:101` 的 contig 到 FASTA 写出流程。

性能说明：

- 组装阶段 k-mer 计数时间 O(总碱基数)，空间 O(唯一 k-mer 数)，是主要瓶颈与内存风险；暴露 minKmerCount 提前过滤低频 k-mer，并提示大规模数据需分块处理。
- 分箱阶段复杂度 O(n × k × d × iterations)，d=256，n 为 contig 数；特征向量只计算一次并缓存，避免重复遍历序列。

## 实施注意事项

- 保持 DeBruijnGraph 公共签名不变，仅调整构造赋值顺序；修改前确认无其他调用点，避免回归。
- 遵循项目既有风格：GPL3 头注释、`#Region "Microsoft.VisualBasic::<guid>..."` 块、XML docs、`Public Module` 与 `Iterator` / `<Extension>`。
- 进度提示复用 `TqdmWrapper.Wrap`（与 OverlapGraph 一致），不引入新日志框架。
- gzip 读取复用 `UnGzipStream` + `IterateAllLines` + 4 行分组 + `FastQ.FastQParser`，与 `FastQFile.LoadStream` 的纯文本路径分开封装。
- 不改动 R# workbench、不新增 ExportAPI、不修改任何项目文件。
- 注意重复 SEQ_ID 可能造成的 contig/bin 标识冲突，需在生成标识时去重。

## 架构设计

```mermaid
flowchart LR
    A[已质控 FastQ] --> B[Clean reads 读取]
    B --> C[DeBruijnGraph 组装]
    C --> D[contigs 列表]
    D --> E[长度过滤与 FastaSeq 构建]
    E --> F[四核苷酸频率向量化]
    F --> G[K-Medoids 分箱]
    G --> H[MAGsBin 集合]
    H --> I[每 bin 独立 FASTA]
    H --> J[汇总统计 TSV]
```

## 目录结构

```text
/Users/xieguigang/Documents/GitHub/GCModeller/src/
├── interops/RNA-Seq/RNA-seq.Data/Graph/
│   └── DeBruijnGraph.vb      # [MODIFY] 将 Me.k = k 调整到 MyBase.New(reads) 之前，修复 ProcessReads 使用 k=0 的缺陷；其余组装逻辑与公共签名保持不变。
└── GCModeller/analysis/Metagenome/Metagenome/Assembly/
    ├── AssemblyOptions.vb    # [NEW] 流程参数对象：k、minKmerCount、minContigLength、featureK、binCount、maxIterations、enableGzip 等，提供合理默认值与参数校验。
    ├── MAGsModel.vb          # [NEW] 结果模型：MAGsBin（BinID、Contigs、TotalLength、GCContent、N50）、AssemblyResult（Contigs、Bins、统计信息）及 N50/GC 计算辅助函数。
    ├── ContigBinning.vb      # [NEW] 组成特征分箱：canonical 4-mer 相对频率向量构建、ClusterEntity 映射、调用 DoKMedoids 聚类、按 cluster 分组为 MAGsBin，处理 k 收敛与空输入。
    └── MetagenomeAssembly.vb # [NEW] 主流程模块：FastQ 读取（纯文本与 gzip）、DeBruijnGraph 组装调用、contig 过滤与 FastaSeq 构建、分箱编排、每个 bin 的 FASTA 导出与汇总表写出，提供可选 QC 参数接口。
```

## Agent 扩展

### SubAgent

- **code-explorer**
- Purpose：核实 DeBruijnGraph 在全仓的调用点以确认修改构造函数顺序无回归风险，并精确定认 ClusterEntity、DoKMedoids 与 FastaFile.Save 的命名空间和签名。
- Expected outcome：输出受影响调用点清单与已确认的 API 签名，避免实现阶段依赖猜测。