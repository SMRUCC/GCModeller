---
name: ProteinMatrix_Kcat_FusionNet
overview: 在 ProteinMatrix 类库内新增 Kcat 模块：蛋白序列→氨基酸距离二维矩阵、SMILES→分子二维网格矩阵，分别用两路 2D CNN 提取特征向量，拼接后由 MLP 或 XGBoost 融合回归输出 kcat/Vmax/Km，并附带合成数据自测。
todos:
  - id: project-refs
    content: 更新 ProteinMatrix.vbproj，新增 SMILES、xgboost、XGBoostDataSet 三条项目引用
    status: completed
  - id: kcat-core-encoders
    content: 实现 Kcat 类型契约、目标变换与标准化，及蛋白距离矩阵、分子网格矩阵两个编码器
    status: completed
    dependencies:
      - project-refs
  - id: cnn-branch
    content: 用 [skill:lsp-code-analysis] 确认 CNN 接口，实现 CnnBranch 的三层卷积池化、训练、嵌入导出与模型存取
    status: completed
    dependencies:
      - kcat-core-encoders
  - id: fusion-models
    content: 实现 IKcatFusion 抽象及 MLP 融合、三目标 XGBoost 融合两种后端
    status: completed
    dependencies:
      - cnn-branch
  - id: fusion-pipeline
    content: 实现 KcatFusionModel 端到端训练/预测/持久化编排，并加入评估指标与合成数据生成器
    status: completed
    dependencies:
      - fusion-models
  - id: dataset-io
    content: 用 [skill:scibasic-csv-serialization] 实现 KcatSample 的 CSV/TSV 读写，支持真实数据接入
    status: completed
    dependencies:
      - kcat-core-encoders
  - id: kcat-demo
    content: 编写 test/KcatDemo.vb 合成数据训练与评估，用 DebugAudit 断言并 SaveReport，接入 Program.vb
    status: completed
    dependencies:
      - fusion-pipeline
      - dataset-io
---

## 用户需求

在 `G:\GCModeller\src\GCModeller\analysis\ProteinTools\ProteinMatrix\ProteinMatrix.vbproj`（类库）中新增一套**酶催化常数 kcat 的融合预测模型**，复用仓库已有能力完成蛋白分支、代谢物分支与融合回归。

## 产品概述

给定「蛋白质序列 + 代谢物 SMILES」一对输入，模型回归输出三个连续的酶动力学参数：**kcat、Vmax、Km**。模型由两条并行的 2D CNN 特征提取子网络与一个融合回归头组成，属于后期融合（late fusion）结构。

## 核心功能

### 1. 蛋白分支：序列 → 氨基酸距离二维矩阵 → 2D CNN

- 支持通过 `FastaFile` 读取蛋白 fasta 文件，按 `Title`/`locus_tag` 关联序列；也支持直接传序列字符串。
- 把序列切分为固定数量的片段（默认 32 段），每段计算氨基酸理化/组成描述子向量，再计算段间距离，得到固定尺寸的**氨基酸距离二维矩阵**（默认 32×32）。
- 该矩阵与叠加的组成相似度通道一起（约 2 通道）送入 2D CNN：3 层「卷积 + ReLU + 池化」，展平后接全连接层，输出蛋白特征向量。

### 2. 代谢物分支：SMILES → 分子二维矩阵 → 2D CNN

- 通过 `MoleculeIO.ParseSmiles` 解析 SMILES 得到分子图，生成 2D 布局坐标，归一化后栅格化为固定尺寸（默认 32×32）的分子图像矩阵。
- 通道包含元素类别（C/N/O/S/P/卤素/其它）、形式电荷、芳香性、原子度、局部键级密度等（约 10 通道）。
- 布局失败时自动回退为键级邻接矩阵缩放，保证任何可解析分子都能产出矩阵。
- 同样送入 3 层卷积+池化的 2D CNN，输出代谢物特征向量。

### 3. 融合与回归

- 两路特征向量拼接后，可选择 **MLP 融合**（多输出回归，一次输出 3 维）或 **XGBoost 融合**（对 kcat/Vmax/Km 各训练一个回归器）两种后端。
- kcat、Km 先做 log10 再标准化，Vmax 直接标准化；预测后自动逆变换回原始物理量纲，变换参数随模型一并保存。

### 4. 训练 / 预测 / 持久化

- 提供一站式「编码 → 分行训练 → 提取特征 → 训练融合头」的模型训练流程，以及单条/批量预测接口。
- 模型可保存到目录并从目录重新加载，支持后续用真实数据继续训练。

### 5. 合成数据自测

- 内置可复现的合成数据生成器：随机蛋白序列（植入可学习 motif）+ 固定 SMILES 小分子库，标签由 motif 计数与官能团统计的线性组合加噪声生成，使模型确实能学到信号。
- 输出测试报告（R²、RMSE、MAE、逐目标预测对照），以 DebugAudit 记录并落盘为报告文件。

### 6. 数据接入

- 支持从 CSV/TSV 表格读取真实酶催化样本（列：序列或序列 ID、SMILES、kcat、Vmax、Km），便于后续生产测试替换合成数据。

## 视觉/交付效果

无图形界面；交付物为可编译的类库模块、可运行的 console 测试程序，以及一份包含指标与断言的文本测试报告。

## 技术栈选型

- 语言/框架：**VB.NET / .NET 10**（与 `ProteinMatrix.vbproj` 的 `TargetFrameworks=net10.0` 一致）
- 卷积网络：`DeepLearning.NET6.vbproj` → `Microsoft.VisualBasic.MachineLearning.CNN`（`LayerBuilder` + `ConvolutionalNN` + `AdamTrainer`）
- 融合回归：`machine_learning-netcore5.vbproj` → `Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron`；以及 `xgboost.vbproj` 的 `GBM`
- 分子解析：`SMILES.vbproj` → `MoleculeIO` / `MoleculeGraph`
- 序列读取：`biocore-netcore5.vbproj` → `FastaFile` / `FastaSeq`
- 表格 IO：`dataframework-netcore5.vbproj`（`LoadCsv(Of T)` / `DataFrame.read_csv`）
- 测试审计：`Core.vbproj` → `Microsoft.VisualBasic.ApplicationServices.Debugging.DebugAudit`

## 实现思路

采用**二阶段后期融合（late fusion）**，原因是现有 CNN 库只支持单路图层链，没有多输入/Concat 图结构，无法在一次反向传播中联合训练两个卷积分支。

**阶段一（分支有监督训练）**：把蛋白分支与分子分支各建成「输入矩阵 → conv×3(+pool) → FC(embDim) → ReLU → FC(3) → RegressionLayer」的回归网络，各自独立回归 3 个已标准化的目标。这一步让卷积核学到与动力学参数相关的局部模式。

**阶段二（特征抽取）**：训练完成后，沿图层链逐层 `forward` 到 `FC(embDim)+ReLU` 层，得到该分支的嵌入向量（蛋白 64 维、分子 32 维）。CNN 库的 `Layer.forward(db, training)` 是公开接口，可安全用于推理期截断。

**阶段三（融合头训练）**：把两段嵌入按块分别标准化后拼接成 96 维向量，训练 MLP（`MlpTask.Regression`, `outputSize=3`）或训练 3 个 XGBoost `GBM`（`loss:="squareloss"`, `eval_metric:=Metrics.mse`, `maximize:=False`）。

**关键决策与理由**

1. *二维矩阵尺度固定*：CNN 要求固定输入尺寸，故蛋白用「分段描述子 + 段间距离」把任意长度序列压成固定 32×32，而不是 one-hot 定长截断（后者会丢失远端残基信息，且长度 512 时显存/算力开销大）。这同时满足用户「氨基酸距离二维矩阵」的表述。
2. *分子用 2D 布局栅格化*：这是让 2D 卷积有真实空间语义的唯一方式（邻接矩阵的卷积感受野无坐标含义）。`Layout2D(RandomSeed 固定)` 保证同一 SMILES 每次产出相同矩阵，避免输入抖动。
3. *先标准化标签再训练分支*：`DataBlock.addImageData` 只处理输入（`x/max-0.5`，且要求输入已在 [0,1]），标签不做归一化，因此 kcat（常跨 3~6 个数量级）会直接主导平方损失。统一先变换再训练，分支与融合头共享同一目标空间，逆变换只需做一次。
4. *一次性预编码 + 复用 DataBlock*：编码代价高（SMILES 解析 + 力导向布局），但训练会反复遍历样本。因此先把全部样本编码为内存数组，训练循环内只做 `addImageData`，避免每 epoch 重复解析。复杂度从 O(epochs×n×encode) 降为 O(n×encode + epochs×n×conv)。
5. *XGBoost 三目标拆成三个 GBM*：库里 `TrainData` 的 `label` 是单值 `Double()`，`predict` 返回长度等于样本数的一维数组，原生不支持多输出。
6. *新增子目录而非改造现有文件*：`Kcat/` 与 `FamilyCluster/`、`Linclust/` 保持同构，`RootNamespace` 下声明 `Namespace Kcat`，零侵入现有聚类/嵌入代码。

## 系统架构

```mermaid
flowchart LR
    subgraph Input
        FASTA[蛋白序列 FASTA]
        SMILES[代谢物 SMILES]
    end

    FASTA --> PE[ProteinGridEncoder]
    SMILES --> ME[MoleculeGridEncoder]

    PE -->|32x32x2 距离矩阵| PCNN[Protein CNN 分支]
    ME -->|32x32xC 网格矩阵| MCNN[Molecule CNN 分支]

    PCNN -->|embed 64| CAT[特征拼接]
    MCNN -->|embed 32| CAT

    CAT --> FUSE{融合后端}
    FUSE -->|MLP Regression| OUT[kcat / Vmax / Km]
    FUSE -->|3 x XGBoost GBM| OUT
    OUT --> INV[目标逆变换]
    INV --> RES[KcatPrediction]
```

## 性能与可靠性

- 训练主成本为卷积前后向：约为 `epochs × n × Σ(filters×kernelArea×featureMap)`。默认规模（32×32 输入、卷积核 3×3、通道 16/32/32、样本数百、epochs 数十）在 CPU 上为分钟级，可通过 `ConvolutionalNN.SetThreads(n)` 提升并行度。
- 默认把 `num_thread` 设为单线程用于 XGBoost（若外层已并行），避免嵌套并行过订阅。
- 所有数值入口做有限性校验：SMILES 解析失败、布局失败、标签非有限值的样本被跳过并计数，不中断整体训练。
- 编码阶段对距离矩阵做 `[0,1]` 归一化，避免 `addImageData` 的 `-0.5` 平移把异常值放大。

## 实施注意点

- 新增 `ProjectReference` 时必须保持路径层级约定：本文件在 `analysis\ProteinTools\ProteinMatrix`，故 `..\..\..\` 指向 `GCModeller`，`..\..\..\..\` 指向 `src`。SMILES 用 `..\..\..\data\MoleculeKit\SMILES\SMILES\SMILES.vbproj`，xgboost 与 XGBoostDataSet 用 `..\..\..\..\runtime\sciBASIC#\...`。
- `TrainerAlgorithm.train(db, y, Nothing)` 中若 `y.Length = 1` 会走 `CInt(y(0))` 分类分支并截断浮点，**分支输出必须恒为 3 维**。
- `DataBlock` 为 channel-last，`index = (SX*y + x)*Depth + depth`；编码器输出的扁平数组必须按 `(row, col, channel)` 的顺序展开，否则特征会被错位。
- `ConvolutionalNN.take(n)` 返回的是浅拷贝图层引用（末尾追加原 `RegressionLayer`），仅用于推理期取嵌入，不要用于继续训练。
- `MoleculeGraph` 的 `Embed3D` 默认会加氢并改变 `AtomCount`，本方案只用 `Layout2D` 且始终在 `Clone()` 上操作。
- `ProteinMatrix.vbproj` 开启 `GenerateDocumentationFile`，新增公开类型需写 XML 注释。
- 不改动现有任何 `.vb` 文件；`test\Program.vb` 仅追加一次调用。

## 目录结构

```
GCModeller/analysis/ProteinTools/ProteinMatrix/
├── ProteinMatrix.vbproj                    # [MODIFY] 新增 3 条 ProjectReference（SMILES / xgboost / XGBoostDataSet）
├── Kcat/                                   # [NEW] kcat 融合预测模块（Namespace Kcat）
│   ├── KcatOptions.vb                      # [NEW] 配置与数值工具：KcatOptions、ProteinMatrixOptions、MoleculeMatrixOptions、
│   │                                       #        TargetTransform（log10+zscore 及其逆变换）、FeatureScaler（分块标准化与持久化）
│   ├── KcatSample.vb                       # [NEW] 数据契约：KcatSample（ProteinId/Sequence/Smiles/Kcat/Vmax/Km）、KcatPrediction、KcatTarget
│   ├── ProteinGridEncoder.vb               # [NEW] 蛋白编码器：序列分段→残基描述子→段间距离矩阵+组成相似度通道→32x32x2；
│   │                                       #        提供 Encode(seq As String) 与 EncodeFasta(path) 辅助；处理短序列/空序列/非标准残基
│   ├── MoleculeGridEncoder.vb              # [NEW] 分子编码器：MoleculeIO.ParseSmiles → Clone → Layout2D(RandomSeed) → 坐标归一化 →
│   │                                       #        32x32 多通道栅格化；布局失败回退键级邻接矩阵；暴露通道名列表
│   ├── CnnBranch.vb                        # [NEW] 卷积分支封装：按配置构建 LayerBuilder（3 层 conv+relu+pool → FC(emb)+ReLU → FC(3)+Regression）、
│   │                                       #        Train(预编码特征, 标准化标签)、Encode(特征)→嵌入向量、Save/Load（SaveModelCNN/ReadModelCNN）
│   ├── IKcatFusion.vb                      # [NEW] 融合抽象：Name、Fit(x Double()(), y Double()())、Predict(x Double()())、Save/Load
│   ├── MlpFusion.vb                        # [NEW] MLP 融合：MultilayerPerceptron + TrainingOptions(Adam, Tolerance 调小避免早停)，
│   │                                       #        用 NumericMatrix 训练与推理
│   ├── XGBoostFusion.vb                    # [NEW] XGBoost 融合：3 个 GBM，经 Conversion.ToTrainingSet 构造数据，
│   │                                       #        squareloss + Metrics.mse，ModelSerializer 存取
│   ├── KcatFusionModel.vb                  # [NEW] 编排器：Train(samples, options) 执行预编码→分支训练→嵌入抽取→融合头训练；
│   │                                       #        Predict(seq, smiles) 端到端推理；SaveModel/LoadModel 持久化目录（含 scaler 与 transform）
│   ├── SyntheticKcatData.vb                # [NEW] 合成数据：植入 motif 的随机蛋白序列 + 固定 SMILES 库，
│   │                                       #        标签由 motif/官能团线性组合+噪声生成，输出训练集与独立测试集
│   ├── KcatEvaluation.vb                   # [NEW] 评估：R²、RMSE、MAE（支持逐目标与整体），以及预测对照表
│   └── KcatDatasetIO.vb                    # [NEW] 表格 IO：从 CSV/TSV 读取 KcatSample（LoadCsv(Of KcatSample)/DataFrame.read_csv），
│                                           #        以及写出合成数据集与预测结果，供后续真实数据接入
└── test/
    ├── Program.vb                          # [MODIFY] 在 Sub Main 中追加 Call KcatDemo.Run()（保留原有 CDHitDemo 调用或改为注释）
    └── KcatDemo.vb                         # [NEW] 测试驱动：生成合成数据 → 训练 MLP 融合与 XGBoost 融合 → 测试集评估 →
                                            #        用 DebugAudit.Check/AreEqual/Mark 断言形状、有限性、R² 阈值，最后 SaveReport
```

## 关键代码结构

融合后端统一抽象（决定模块可扩展性，两种实现与未来新增实现都依赖此契约）：

```
Namespace Kcat

    ''' <summary>kcat 融合回归后端：输入为蛋白嵌入与代谢物嵌入拼接后的特征矩阵。</summary>
    Public Interface IKcatFusion
        ReadOnly Property Name As String
        ''' <summary>x 形状 [样本数, 特征维]，y 形状 [样本数, 3]（kcat/Vmax/Km，已变换空间）。</summary>
        Sub Fit(x As Double()(), y As Double()())
        ''' <summary>返回形状 [样本数, 3] 的预测值（仍处于变换空间）。</summary>
        Function Predict(x As Double()()) As Double()()
        Sub Save(directory As String)
    End Interface

End Namespace
```

矩阵内存约定（贯穿两个编码器与 CNN 输入，写错会静默产生错位特征）：
`DataBlock` 为 channel-last，扁平索引 `i = (SX * y + x) * Depth + channel`，其中 `SX` 为宽（列数）、`SY` 为高（行数）。

## Agent Extensions

### Skill

- **scibasic-csv-serialization**
- Purpose: 实现 `KcatDatasetIO` 中 `KcatSample` 的 CSV/TSV 表格读写，使用项目既有的 `LoadCsv(Of T)`、`SaveTo`、`ColumnAttribute` 与 `DataFrame.read_csv` 能力，而不是手写解析器。
- Expected outcome: 能从真实酶催化数据表格直接构造训练样本集合，并把合成数据集与预测结果导出为 CSV，供后续生产测试替换数据源。

- **lsp-code-analysis**
- Purpose: 在实现 CNN 分支与融合头时，用语义导航确认 `ConvolutionalNN`、`Layer.forward`、`AdamTrainer.train`、`MultilayerPerceptron.Fit`、`GBM.fit`、`Conversion.ToTrainingSet` 的准确签名与重载，避免凭记忆写错参数顺序。
- Expected outcome: 所有跨项目 API 调用一次编译通过，不出现参数不匹配或缺失引用导致的返工。