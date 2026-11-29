---
name: kcat-triplet-ensemble-upgrade
overview: 将现有「酶序列 + 底物 SMILES」双路 CNN + MLP/XGBoost 融合的 kcat/Vmax/Km 回归模型，升级为「酶 + 底物 + 产物」三路 CNN 特征提取 + Bootstrapping Ensemble 融合的完整酶催化骨架预测模型，输出扩展为 kcat/Vmax/Km 回归、direction 二分类、EC 一级分类 7 维 one-hot，并完善模型持久化与往返测试、构建合成数据 demo。
todos:
  - id: target-layout
    content: 重构 11 列目标布局与 KcatTargetEncoder，扩展 KcatOptions 与清单配置
    status: completed
  - id: data-schema
    content: 使用 [skill:scibasic-csv-serialization] 扩展样本与数据集 IO 的产物 SMILES、方向、EC 号列
    status: completed
    dependencies:
      - target-layout
  - id: cnn-branches
    content: 参数化 CnnBranch 目标维度并实现产物矩阵编码与空 SMILES 降级
    status: completed
    dependencies:
      - target-layout
  - id: ensemble-fusion
    content: 实现 EnsembleKcatFusion：三回归器与方向、EC 两个投票分类器
    status: completed
    dependencies:
      - target-layout
  - id: model-orchestration
    content: 改造 KcatFusionModel 三路编排与目录式持久化，移除旧融合后端
    status: completed
    dependencies:
      - data-schema
      - cnn-branches
      - ensemble-fusion
  - id: metrics-synthetic
    content: 扩展评估指标为方向与 EC 指标，合成数据加入产物、方向、EC
    status: completed
    dependencies:
      - data-schema
  - id: demo-audit
    content: 使用 [subagent:code-explorer] 清理旧引用并重写 KcatDemo 全流程与持久化往返测试
    status: completed
    dependencies:
      - model-orchestration
      - metrics-synthetic
---

## Product Overview

在 GCModeller 的 ProteinMatrix / Kcat 模块中，将现有「酶序列 + 底物 SMILES」的 kcat/Vmax/Km 预测模型升级为「酶 + 底物 + 产物」的完整酶催化反应预测模型（酶催化骨架预测），并把融合层从 MLP/XGBoost 换成集成学习（Ensemble）投票模型，输出扩展为动力学参数、反应方向与 EC 一级分类，同时补齐模型持久化与往返验证，最后用合成数据跑通端到端 demo。

## Core Features

- 三路输入：蛋白质氨基酸序列、底物 SMILES、产物 SMILES；产物缺失时以全零图像参与，不中断流程。
- 三路 2D CNN 特征提取：序列仍编码为氨基酸距离/相似度双通道矩阵；底物与产物各自由 SMILES 经二维布局栅格化为 13 通道分子图像；三路各自卷积-池化-全连接得到嵌入向量（默认 64 / 32 / 32 维）。
- 融合层改为集成学习：对拼接后的 128 维特征做标准化后，kcat、Vmax、Km 各用一个 Voting 回归器（随机森林 + XGBoost + SVR 加权平均）；反应方向 direction（0=可逆，1=不可逆）用二分类投票集成；EC 号一级分类用 7 类投票集成，输出 7 维 one-hot，缺失类别以全零标注。
- CNN 分支的辅助回归头扩展为 11 维（3 连续 + 方向 1 + EC one-hot 7），使嵌入同时携带连续与离散信息。
- 模型持久化：配置、目标编解码器、特征标准化器、三路 CNN 网络与五个集成子模型统一落盘；加载后可零重训复现预测，且提供完整的保存-加载往返测试。
- 合成数据 demo：生成含产物 SMILES、反应方向、EC 号的可复现数据集，跑通编码、训练、评估、持久化、报告全流程，并输出报告文件。

## Tech Stack Selection

沿用项目既有栈，不引入新依赖：

- 语言/框架：VB.NET，`net10.0`（`ProteinMatrix.vbproj`，SDK 风格，自动包含 Compile 项，新增/删除文件无需改 vbproj）
- 深度学习：`DeepLearning.NET6.vbproj`（`ConvolutionalNN`、`LayerBuilder`、`SGD/Adam/AdaGrad`、`SaveModelCNN`）
- 集成学习：`Bootstrapping.vbproj`（`VotingRegressor`、`VotingClassifier`、`EnsembleModelStore`）
- 分子解析与二维布局：`SMILES.vbproj`（`MoleculeIO.ParseSmiles`、`MoleculeGraph.Layout2D`）
- 表格 IO：`dataframework-netcore5.vbproj`（`LoadCsv(Of T)`、`ColumnAttribute`、`SaveTo`）
- 测试审计：`Core.vbproj` 的 `Microsoft.VisualBasic.ApplicationServices.Debugging.DebugAudit`

上述引用均已在 `ProteinMatrix.vbproj` 中存在，无需新增项目引用。

## Implementation Approach

### 总体策略

保留现有「两阶段训练」骨架（分支预训练 → 冻结分支 → 训练融合头），在此基础上做三件事：

1. 把「输入路数」从 2 路扩为 3 路，产物路直接复用 `MoleculeGridEncoder` 与 `CnnBranch`（同一类型两个实例，避免复制代码）。
2. 把「目标空间」从 3 列连续量扩为 11 列混合目标，并用独立的编解码器把连续段与离片段分离处理。
3. 把「融合后端」从 `IKcatFusion` 抽象替换为基于 Ensemble 的具体实现，去掉 `MlpFusion` / `XGBoostFusion` 两套旧后端。

### 关键决策与理由

**决策 1：连续段沿用 log10 + z-score，离片段用固定放大系数**
`kcat`、`Km` 量级跨多个数量级，沿用现有 log10 + z-score；`direction` 与 EC one-hot 是 0/1，若混入同一 MSE 会被连续列的梯度淹没。因此离片段在编码时乘以 `AuxScale`（默认 2.0），解码时反算，既保留 0/1 语义又让 MSE 权重足够。整个 11 列统一交给 CNN 辅助头（用户明确选择），融合层则按列类型分别送回归器/分类器。

**决策 2：EC 固定 7 维，用「类别号」而非 one-hot 训练分类器**
`VotingClassifier.Train(x, y)` 内部用 `LabelEncoder.Fit(y)` 自动编码类别并保存 `Classes`，因此 EC 分类器直接吃 1~7 的类别号即可，预测返回原始类别号，再转成 7 维 one-hot。这样避免了「7 个独立二分类」的模型爆炸，也天然对齐 `IClassifier.PredictProbability` 的概率契约。

**决策 3：EC 只用 SVM + NaiveBayes，direction 用 Logistic + XGBoost**
已核实 `LogisticClassifierLearner`（`ClassificationAdapters.vb:153`）与 `XGBoostClassifierLearner`（`:409`）在 `classes.Length <> 2` 时抛 `NotSupportedException`；`SvmClassifierLearner`（`:308`）走 libsvm `C_SVC` 原生多类，`NaiveBayesClassifierLearner`（`:62`）支持多类。因此 7 类 EC 只能选后两者，二分类 direction 可选前两者。这是硬约束，配置类需按此分层暴露基学习器清单，避免运行期抛异常。

**决策 4：持久化沿用目录式，但子模型交给 `EnsembleModelStore`**
`VotingRegressor` 与 `VotingClassifier` 均实现 `IPersistableModel`，`Save(directory)` 内部写 `model.json` + CSV 附表，基模型递归落到 `base/{i}`，并支持零重训恢复。因此整体模型目录保持现有风格（配置 + 三个 .cnn 二进制），融合部分改为 `fusion/{kcat,vmax,km,direction,ec}/` 五个独立模型包，由 `EnsembleModelStore.LoadRegressor` / `LoadClassifier` 恢复。

**决策 5：CNN 分支目标维度参数化，不再硬编码常量**
`CnnBranch.Build` 当前硬编码 `buildFullyConnectedLayer(KcatTargetIndex.Count)`（`CnnBranch.vb:121`），`Train` 校验同样硬编码（`:145`）。改为可配置 `TargetCount`，默认 11，既能满足本次升级，也避免后续扩目标时再改网络构造代码。

### 性能与可靠性

- **CNN 是瓶颈**：三路输入分别为 32×32×2、32×32×13、32×32×13，第二三路带宽是蛋白路的 6.5 倍。总训练量约为原 2 路的 1.5 倍。缓解手段：`MoleculeGridEncoder` 的 SMILES 级缓存从实例级提升为静态共享缓存（同一 SMILES 常同时作底物与产物出现，命中率高）；demo 复用 24×24 网格；`Layout2D` 迭代数与原子数呈平方关系，缓存带来的收益显著。复杂度：编码 O(iterations × atoms²)，CNN 训练 O(epochs × samples × conv FLOPs)，Ensemble 训练 O(13 × samples × 128)。
- **集成层开销可控**：共 3 个 Voting 回归器（各 3 基学习器）+ 2 个 Voting 分类器（各 2 基学习器）= 13 个基模型，在数百样本、128 维上为秒级。`Parallel` 属性保持默认 `False`，避免与 xgboost/libsvm 内部并行嵌套导致线程超订。
- **EC 类别不足的健壮性**：SVM 与 NaiveBayes 对极少数类会退化。加 `MinSamplesPerClass`（默认 5）守卫：样本数不足的类别从 EC 训练集中剔除并记录告警；若剩余类别少于 2，禁用 EC 分类器，预测期输出全零 one-hot，并在报告中标记。
- **单输出契约**：`IRegressor.Predict` 只返回标量（`Contracts.vb:28`），融合层必须按列拆模型，不能指望一次多输出。
- **CNN 目标长度陷阱**：`TrainerAlgorithm.train` 在 `y.Length = 1` 时走分类分支并 `CInt` 截断（`TrainerAlgorithm.vb:161-165`），任何分支标签维度不得为 1；本次固定 11 维天然安全，但参数化后仍需在 `CnnBranch.Train` 中断言 `TargetCount > 1`。

## Implementation Notes

1. **配置序列化约束（最易踩坑）**：`KcatModelText` 仅支持基础类型、枚举、基础类型一维数组与「有无参构造的嵌套类」（`KcatOptions.vb:722-737`），数组以 `;` 连接。新增的 `EnsembleOptions` 必须只含 `Integer/Double/Boolean/String/VotingMode/一维数组`，禁止出现交错数组（`Double()()`），否则 `options.txt` 往返会静默丢字段。
2. **`KcatTargetTransform` 的形状耦合**：其 `ensureShape` 用 `KcatTargetIndex.Count` 决定数组长度（`:443-453`）。把 `Count` 改成 11 会让 `Log10/Mean/Std` 变成 11 长度并污染既有逻辑。必须新增 `ContinuousCount = 3` 常量，让变换器只处理前三列。
3. **拼接顺序与分块标准化三处必须同步**：`concat` 顺序、`FeatureScaler.Fit(x, blocks)` 的块定义、持久化的块信息，改动任一处都要同步另外两处，否则加载后预测漂移。`FeatureScaler.Fit` 已支持 `blocks As Integer()()`（`:521`），直接传 `{{0,64},{64,32},{96,32}}` 即可，无需改该类。
4. **`writeInput` 的 +0.5 补偿必须保留**：`DataBlock.addImageData` 内部固定 `v/max - 0.5`（`DataBlock.vb:407-413`），`CnnBranch.InputShift = 0.5` 是对该行为的补偿（`CnnBranch.vb:54-62`），产物路复用同一构造，不能去掉。
5. **嵌入提取用 `Layer(i).forward(act, training:=False)` 而非 `take(n)`**：现有 `Encode`（`:204-217`）已按 `EmbeddingLayerIndex` 逐层前向，路径稳定；`take(n)` 会重建网络并附 loss 层，反而多一层前向。
6. **持久化加载要 fail-fast**：`LoadModel` 校验 `manifest.txt` 的 `FormatVersion`、目标维度、EC 维度、三个 .cnn 文件与 `fusion/` 子目录存在性；维度不一致时抛 `InvalidDataException` 并给出期望/实际维度，不做静默降级。
7. **临时目录清理**：`EnsembleModelStore.Save` 写入目录时若目标已存在会导致残留混合，保存前先清理 `fusion/` 下的五个子目录（仅清理本模型目录内路径，绝不递归删除父目录）。
8. **日志与报告**：沿用现有 `Action(Of String)` 日志回调风格；分支训练、集成训练、持久化各阶段输出一行摘要，不打印特征矩阵。测试断言与指标统一用 `DebugAudit.Test/AreEqual/Capture`，报告用 `DebugAudit.SaveReport`。
9. **破坏半径控制**：`Kcat` 目录以外的 `FamilyCluster/`、`Linclust/`、`Kmer/`、`MorganFingerprint.vb` 等与本任务无关，不得改动。`test/Program.vb`、`CDHitDemo.vb`、`LinclustDemo.vb` 若引用旧 Kcat API 需同步修正（用户已声明无需兼容旧接口）。

## Architecture Design

### 数据流

```mermaid
flowchart LR
    A[蛋白质序列] --> B[ProteinGridEncoder<br/>32x32x2]
    B --> C[酶 CNN 分支<br/>embed=64]
    D[底物 SMILES] --> E[MoleculeGridEncoder<br/>32x32x13]
    E --> F[底物 CNN 分支<br/>embed=32]
    G[产物 SMILES] --> H[MoleculeGridEncoder<br/>32x32x13]
    H --> I[产物 CNN 分支<br/>embed=32]
    C --> J[拼接 128 维]
    F --> J
    I --> J
    J --> K[FeatureScaler 三块标准化]
    K --> L[VotingRegressor x3<br/>RF+XGB+SVR]
    K --> M[VotingClassifier<br/>Logistic+XGB]
    K --> N[VotingClassifier<br/>SVM+NaiveBayes]
    L --> O[kcat / Vmax / Km]
    M --> P[direction 0/1]
    N --> Q[EC one-hot 7 维]
```

### 两阶段训练

- 阶段一：三路分支各自用 11 列编码目标预训练，训练完成后丢弃末端 FC(11)+Regression，仅用嵌入层输出。
- 阶段二：三路嵌入拼接 → 分块 z-score → 分别训练 3 个回归器与 2 个分类器。
- 预测：三路前向取嵌入 → 拼接待标准化 → 标准化 → 五个集成模型输出 → 逆变换（连续段 log10/z-score 反算、direction 已由分类器给出、EC 由类别号转 one-hot）。

### 目标空间布局

| 下标 | 名称 | 编码方式 | 融合模型 |
| --- | --- | --- | --- |
| 0 | kcat | log10 + z-score | VotingRegressor |
| 1 | Vmax | z-score | VotingRegressor |
| 2 | Km | log10 + z-score | VotingRegressor |
| 3 | direction | 0/1 | VotingClassifier（二分类） |
| 4~10 | EC1~EC7 | one-hot（缺失类全零） | VotingClassifier（7 类） |


## Directory Structure

```
GCModeller/analysis/ProteinTools/ProteinMatrix/
├── ProteinMatrix.vbproj                                  # [KEEP] SDK 风格，自动包含编译项，无需改动
├── Kcat/
│   ├── KcatOptions.vb                                    # [MODIFY] 移除 FusionOptions/KcatFusionBackend；新增 Product、ProductBranch 配置与 EnsembleOptions；Validate 覆盖新配置；KcatTargetTransform 改用 ContinuousCount 并保持仅前三列；KcatModelText 保持兼容
│   ├── KcatTargets.vb                                    # [NEW] 目标布局常量（ContinuousCount=3、Direction=3、EcBase=4、EcCount=7、Count=11、Names）与 KcatTargetEncoder（连续段 log10+z-score、离片段 AuxScale 编码/解码、EC 号一级分类解析、EC 类别守卫 Warnings）
│   ├── KcatModelManifest.vb                              # [NEW] 持久化清单：FormatVersion=2、TargetCount、EcCount、分支名数组、是否含方向/EC 模型；供 KcatModelText 序列化
│   ├── KcatSample.vb                                     # [MODIFY] 新增 product_smiles / direction / ec_number 列；TargetVector 返回 11 列；新增 EcLevel1、EcOneHot 辅助；KcatPrediction 新增 ProductSmiles、Direction、EcNumber、EcOneHot；Validate 仅要求底物必填
│   ├── KcatDatasetIO.vb                                  # [MODIFY] 读写新列、EC 号解析告警、缺失产物记空字符串；SaveSamples/SavePredictions/SaveComparison 表头同步；保持 fasta 补齐逻辑
│   ├── ProteinGridEncoder.vb                             # [KEEP] 双通道蛋白矩阵编码，无需改动
│   ├── MoleculeGridEncoder.vb                            # [MODIFY] SMILES 缓存改为静态共享；新增 EncodeOrZeros(空/解析失败返回全零图像)，供产物缺失与稳健降级
│   ├── CnnBranch.vb                                      # [MODIFY] 构造新增 targetCount 参数并暴露 TargetCount；Build 用 TargetCount 构造末端 FC；Train 断言 TargetCount 大于 1 且与标签维度一致；Save/Load 保留现有二进制格式
│   ├── KcatFusionModel.vb                                # [MODIFY] 三路分支（Enzyme/Substrate/Product）编排；Train 生成 11 列目标与分类标签；FitFusion 调 EnsembleKcatFusion；Predict 返回扩展后的 KcatPrediction；SaveModel/LoadModel 改为新目录布局并做清单校验；移除旧融合后端分支与 TypeOf 判断
│   ├── EnsembleKcatFusion.vb                             # [NEW] 融合核心：3 个 VotingRegressor(RF+XGB+SVR) + 方向 VotingClassifier(Logistic+XGB) + EC VotingClassifier(SVM+NaiveBayes)；Fit 按列拆解与类别守卫；Predict 逆变换与 one-hot 还原；Save/Load 走 EnsembleModelStore 五个子包；暴露 Warnings 与基模型信息
│   ├── KcatEvaluation.vb                                 # [MODIFY] 连续指标仅取前 3 列；新增 direction 准确率与 F1、EC top-1/top-3 准确率、one-hot 汉明距离；报告表格适配 11 列命名
│   ├── SyntheticKcatData.vb                              # [MODIFY] 新增 Reaction 表（底物/产物/方向/EC 一级号/描述子）；产物描述子参与 kcat/Km 公式；保证 7 个 EC 类与两个方向均有足量样本；GenerateOne 填新字段
│   ├── IKcatFusion.vb                                    # [DELETE] 由 EnsembleKcatFusion 取代
│   ├── MlpFusion.vb                                      # [DELETE] 旧 MLP 融合后端不再使用
│   └── XGBoostFusion.vb                                  # [DELETE] 旧 XGBoost 融合后端不再使用
└── test/
    ├── KcatDemo.vb                                       # [MODIFY] 重写全流程：三路编码自检 → 合成数据 → 三路分支训练 → Ensemble 融合 → 连续/方向/EC 评估 → 保存加载往返 → CSV 往返 → DebugAudit 报告落盘
    ├── Program.vb                                        # [MODIFY] 同步入口调用签名（如 Run 参数变化）
    └── test.vbproj                                       # [KEEP] 无需改动
```

## Key Code Structures

目标布局与编解码契约（多处依赖，需精确定义）：

```
Public Module KcatTargetIndex
    Public Const KCAT As Integer = 0
    Public Const VMAX As Integer = 1
    Public Const KM As Integer = 2
    Public Const ContinuousCount As Integer = 3
    Public Const Direction As Integer = 3
    Public Const EcBase As Integer = 4
    Public Const EcCount As Integer = 7
    Public Const Count As Integer = 11
End Module

Public Class KcatTargetEncoder
    Public Property Continuous As KcatTargetTransform
    Public Property AuxScale As Double = 2.0
    Public Property Warnings As New List(Of String)

    Public Function Fit(labels As Double()()) As KcatTargetEncoder
    Public Function Encode(raw As Double()) As Double()
    Public Function EncodeBatch(raw As Double()()) As Double()()
    Public Function Decode(raw As Double()) As KcatPrediction
    Public Shared Function EcLevel1Of(ecNumber As String) As Integer   ' 0 表示无法解析
End Class
```

融合层契约（编排层唯一依赖）：

```
Public Class EnsembleKcatFusion
    Public Property IsFitted As Boolean
    Public Property Warnings As IReadOnlyList(Of String)
    Public Property ContinuousModels As VotingRegressor()
    Public Property DirectionModel As VotingClassifier
    Public Property EcModel As VotingClassifier

    Public Sub Fit(features As Double()(), labels As Double()())
    Public Function Predict(features As Double()) As KcatPrediction
    Public Function PredictBatch(features As Double()()) As KcatPrediction()
    Public Sub Save(directory As String)
    Public Shared Function Load(directory As String, options As EnsembleOptions) As EnsembleKcatFusion
End Class
```

模型目录布局：

```
model/
├── options.txt        KcatOptions（含 Product/Ensemble 配置）
├── manifest.txt       KcatModelManifest（FormatVersion=2）
├── targets.txt        KcatTargetEncoder
├── scaler.txt         FeatureScaler（三块）
├── enzyme.cnn         CnnBranch 二进制（magic "CNN"）
├── substrate.cnn
├── product.cnn
└── fusion/
    ├── kcat/          EnsembleModelStore 模型包
    ├── vmax/
    ├── km/
    ├── direction/
    └── ec/
```

## Agent Extensions

### Skill

- **scibasic-csv-serialization**
- Purpose: 扩展 `KcatSample` / `KcatDatasetIO` 的 CSV/TSV 列（`product_smiles`、`direction`、`ec_number`）时，按项目既有 `LoadCsv(Of T)`、`ColumnAttribute`、`SaveTo` 约定实现读写与表头映射，并保证列名风格与属性名风格双回退逻辑正确。
- Expected outcome: 新增三列可被正确解析与回写，CSV 往返测试通过，缺失产物与非法 EC 号不抛异常而降级为告警。

### SubAgent

- **code-explorer**
- Purpose: 在实施删除旧融合后端（`IKcatFusion`、`MlpFusion`、`XGBoostFusion`）与替换 `KcatTargetIndex.Count` 语义前，全仓库定位所有调用点与引用点，避免遗漏编译断链。
- Expected outcome: 输出完整的引用清单（含 `test/` 目录与其它项目），确认无残留引用后一次性完成替换与删除。