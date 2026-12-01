---
name: metaTraits-memory-optimization
overview: 修复 metaTraits 表型模型训练中因「每个表型模型按引用持有整份稠密训练矩阵」以及「全量模型常驻内存」导致的内存爆炸（>128GB），目标把全部 2652 个表型一次训完的峰值压到 ≤64GB。
todos:
  - id: baseline-memory-audit
    content: 新增 test/MemoryProfileTest.vb 内存审计用例（60 基因组×20 表型），用 DebugAudit 生成修复前基线报告
    status: completed
  - id: compact-models
    content: 用 [subagent:code-explorer] 定位调用点，实现 CompactNaiveBayesLearner 与 SVM 稀疏节点/去 RangeTransform，修 Predict 与 codec 判空
    status: completed
    dependencies:
      - baseline-memory-audit
  - id: streaming-train
    content: 新增 ModelLoader.SaveOne 与 PhenotypeEnsembleTrainer 流式训练、MaxDegreeOfParallelism、周期 LOH 压缩，MLR 秩亏跳过
    status: completed
    dependencies:
      - compact-models
  - id: streaming-predict
    content: 实现 ModelLoader 懒加载与 PhenotypePredictor.PredictMany 模型外层批量预测，避免 2652 模型同时驻留
    status: completed
    dependencies:
      - streaming-train
  - id: counts-ingest
    content: 用 [skill:scibasic-csv-serialization] 实现 Pfam 计数流式读取与基于 counts 的词表/训练集装配 API
    status: completed
    dependencies:
      - baseline-memory-audit
  - id: rsharp-api-verify
    content: 更新 annotationKit/metaTraits.vb 与子集脚本，按 SKILL.md 两次构建并带超时验证 [PASS] 与内存上限
    status: completed
    dependencies:
      - streaming-train
      - streaming-predict
      - counts-ingest
---

## 用户需求

排查并修复 `G:\GCModeller\src\GCModeller\analysis\metaTraits\metaTraits.vbproj` 的机器学习训练流程内存爆炸问题（128GB 物理内存被耗尽），使全部 2652 个表型可在一次训练中完成，峰值内存 ≤ 64GB。

## 已确认约束

- 目标峰值 ≤ 64GB，全部表型一次训完；以消除「对象被不当长期持有」为主，允许并发度适中。
- 新训练模型允许改用「稀疏支持向量 + 去掉 RangeTransform」表示；旧模型仍须可正常加载与预测。
- `train.phenotype_models` 允许新增输出目录参数，改为「训练完一个表型立即落盘并释放」。
- 集成基学习器数量保持不变：二分类仍是 NB + SVM + Logistic + XGBoost 四个，另加交叉验证加权。
- 严禁运行全量 `G:\GCModeller\test\demo\annotations\trait_svm.R`；验证只能用小规模子集（控制基因组数与表型数）。

## 核心功能

1. 定位内存占用来源并给出可量化证据（每表型常驻内存、峰值工作集、模型累积曲线）。
2. 训练侧内存结构优化：模型压实、特征稀疏化、并发上限、流式落盘后立即释放。
3. 预测侧内存结构优化：模型懒加载 + 预测循环翻转，避免 2652 个模型同时驻留。
4. 数据侧降内存：Pfam 注释按计数流式聚合，不再长驻蛋白质组对象。
5. 回归验证：模型精度与预测结果保持等价，提供子集测试与审计报告。

## 预期效果

- 单表型模型常驻内存从约 90MB 降至 18MB 以内；全量流式训练峰值控制在 8~12GB。
- 训练结果（类别、概率、CV 分数）与优化前保持一致或仅有可解释的极小偏差。
- 提供可重复执行的子集内存审计报告，便于后续调优。

## 技术栈

- 语言/运行时：VB.NET / .NET 10.0（沿用现有 `metaTraits.vbproj`、`Bootstrapping`、`MachineLearning.SVM`、`DataMining` 依赖）
- R# 导出层：`G:\GCModeller\src\workbench\R#\annotationKit\metaTraits.vb`（`ExportAPI` + `RApiReturn`）
- 测试：Console 测试工程 `test\test.vbproj`，使用 `Microsoft.VisualBasic.ApplicationServices.Debugging.DebugAudit` 记录并落盘 JSON 报告
- 验证流程：严格遵循 `G:\GCModeller\src\R-sharp\SKILL.md`（解决方案级构建 → 刷新 R# 运行时 → 在 `App\net10.0` 执行脚本并设置超时）

## 根因结论（已核实）

| 编号 | 根因 | 证据 |
| --- | --- | --- |
| R1 | 朴素贝叶斯模型按引用持有整份稠密训练矩阵 | `Ensemble\Adapters\ClassificationAdapters.vb:74` → `Bayesian.Load(x, yIndex, Smoothing)`；`NumericTable.vb:228` `Me.features = x.ToArray`；`NaiveBayesModel.vb:68` `_features = table.features`。每个表型矩阵约 600×8000×8B ≈ 38MB，2618 个二分类表型累计 100GB+ |
| R2 | SVM 支持向量为稠密节点且直接引用训练行 | `SVM\Procedures.vb:845` `model.supportVectors(j) = prob.X(i)`；`Node` 约 16B/维，8000 维 = 128KB/支持向量，单表型 30~80MB |
| R3 | 2652 个模型同时驻留 | `PhenotypeEnsembleTrainer.vb:56-81` 全部塞入字典后交给 `ModelLoader` |
| R4 | 按表型并行无上限 | `PhenotypeEnsembleTrainer.vb:65-69` `Parallel.For` 无 `MaxDegreeOfParallelism`；`metaTraits.vb:331` `.Parallel = True` 硬编码 |
| R5 | CV 加权重复放大 | `EnsembleWeighting.vb:56-89 / 117-150` 每表型 4 学习器 × 5 折额外 Fit，SVM 每次重建稠密 problem |
| R6 | 缩放引入额外全量副本 | `ScaledSvmLearners.vb:44-46` `RangeTransform.Compute` + `transform.Scale`（`Scaling.vb:102-105` 复制整份稠密 Node 矩阵） |
| R7 | 预测侧全量载入 | `ModelLoader.vb:264-350` `LoadDirectory` 一次性反序列化 2652 个模型 |
| R8 | 蛋白质组对象常驻且重复物化 | `metaTraits.vb:212-225`、`tryGetPfamSets:575-615` 在 `pfam.embedding` 与 `phenotype.problem` 各物化一次，估算 2~4GB |
| R9 | 数值表型在 8000 维上构造 d×d 矩阵 | `RegressionAdapters.vb:384-389` MLR `NumericMatrix(x)` + `LinearFitting`，n≈600 远小于 d≈8000 必然秩亏，仍分配约 512MB |


## 实施策略

**S1 模型压实（消除 R1）**：利用既有的 `Bayesian.Restore(...)`（`Bayesian.vb:159-169`，`_features` 被置为空数组）重建等价且不持有训练数据的模型，用 `NaiveBayesClassifier(restored, classes)` 包装后返回。该模式与 `NaiveBayesCodec.LoadModel:107-117` 的反序列化路径完全一致，因此持久化能力不受影响。

**S2 稀疏节点表示（消除 R2、R6）**：新训练默认 `UseRangeTransform = False`，把稠密 `Double()` 行转成「跳过 0 值」的稀疏 `Node()` 后再构造 `Problem`。libsvm 核函数本身支持稀疏（`Procedures.vb` 中 `Kernel.KernelFunction`），训练与预测使用同一取舍规则即可保持数学一致。由于 `supportVectors(j) = prob.X(i)`，支持向量自然变成稀疏数组，常驻内存约降为 1/4。旧模型因 `transform IsNot Nothing` 仍走原来的稠密+缩放路径。

**S3 流式落盘（消除 R3）**：抽出 `ModelLoader.SaveOne(...)`，训练一个表型即写盘并丢弃运行时对象，内存中只保留轻量索引记录。每 20 个表型触发一次 `GCSettings.LargeObjectHeapCompactionMode = CompactOnce` 与 `GC.Collect()`，抑制 LOH 碎片（大矩阵均为 LOH 对象）。

**S4 并发上限（消除 R4、R9）**：`PhenotypeEnsembleTrainer` 新增 `MaxDegreeOfParallelism`（默认 `min(4, ProcessorCount)`），通过 `ParallelOptions` 生效；同时在 `dims >= 样本数` 时跳过 MLR，避免每次分配 d×d 矩阵。

**S5 预测侧流式（消除 R7）**：`ModelLoader` 增加 `Lazy` 模式与按索引单模型加载；`PhenotypePredictor` 增加 `PredictMany`，把循环翻转为「模型外层、基因组内层」，任一时刻内存中只有一个模型。

**S6 数据侧计数化（消除 R8）**：新增按行流式解析 `pfam_annotation.csv` 直接聚合成 `Dictionary(Of String, Dictionary(Of String, Integer))` 的入口，词表与训练集都从 counts 构建，不再把 1195 份 `PfamString()` 常驻。

## 实施要点与风险控制

- **向后兼容**：`UseRangeTransform` 默认关、`Lazy` 默认关的旧行为通过参数保留；磁盘上带 `rangeTransform` 的旧模型仍按原路径加载（`SvmModelJSON.CreateSVMModel` 需补 `Nothing` 判空，属 sciBASIC# 改动）。
- **一致性验证**：新增断言「同一基因组在稀疏与稠密路径下的 top-1 预测一致率 ≥ 95%」，以及「compact NB 与原始 NB 后验概率差 ≤ 1e-9」，防止优化改变模型语义。
- **持久化安全**：`ScaledSvmCodec.GetFeatureWidth` 目前依赖 `RangeTransform` 读维度（`ScaledSvmCodec.vb:112-119`），去缩放后会 NRE，必须改为从适配器显式携带的 `FeatureWidth` 读取。
- **性能不劣化**：去掉 `RangeTransform.Scale` 省掉一次全量 Node 复制；稀疏化减少核函数内循环次数，训练时间预期持平或下降。
- **内存预算**：单表型瞬时约 60~100MB（稠密矩阵 + 稀疏 problem + 100MB libsvm cache），并发 4 → 约 1~2GB；加上 counts 常驻约 100MB，全量训练峰值预计 8~12GB。
- **构建影响面**：改动涉及 `src\runtime\sciBASIC#`（`SvmModelJSON`），因此必须执行 SKILL.md 步骤 1 与步骤 2 两次构建，并核对 dll 时间戳。

## 关键代码结构

```
' 新增 Traitar/Modules/CompactNaiveBayesLearner.vb
Public NotInheritable Class CompactNaiveBayesLearner
    Implements IClassifierLearner

    Public Property Smoothing As Double = 1.0R
    Public ReadOnly Property Name As String Implements IClassifierLearner.Name
        Get
            Return "naive-bayes"
        End Get
    End Property

    ' 训练后立即用 Restore 重建，丢弃 _features 对训练矩阵的引用
    Public Function Fit(x As Double()(), yIndex As Integer(), classes As Double()) As IClassifier _
        Implements IClassifierLearner.Fit
    End Function
End Class
```

```
' Traitar/Modules/ScaledSvmLearners.vb 新增
' skipZeros = False 时必须保持旧的稠密语义（配合 RangeTransform）
Friend Shared Function BuildNodes(vector As Double(), offset As Integer, skipZeros As Boolean) As Node()
```

```
' Traitar/ModelLoader.vb 新增
Public Shared Function SaveOne(dir As String, trait_name As String, index As Integer,
                               model As Models.PhenotypeModel, embedding As PfamEmbedding) As PhenotypeModelIndex
Public Shared Function LoadOne(dir As String, item As PhenotypeModelIndex) As Models.PhenotypeModel
```

## 目录结构

```
analysis\metaTraits\
├── Traitar\
│   ├── PfamEmbedding.vb                       # [MODIFY] 新增 BuildVocabularyFromCounts；ToNodes 保持稠密语义并新增稀疏选项说明
│   ├── ModelLoader.vb                         # [MODIFY] 抽出 SaveOne/LoadOne，SaveDirectory 复用；新增 Lazy 模式与按索引懒加载 GetModel
│   ├── Models\PhenotypeModel.vb               # [MODIFY] Predict 中 Model.transform 判空，兼容无缩放模型
│   └── Modules\
│       ├── CompactNaiveBayesLearner.vb        # [NEW] 基于 Bayesian.Restore 的压实型朴素贝叶斯学习器，训练后不持有 _features
│       ├── ScaledSvmLearners.vb               # [MODIFY] 新增 UseRangeTransform（默认 False）与 FeatureWidth；Problem 用稀疏节点构造；Predict 按 transform 是否为空选择稀疏/稠密
│       ├── EnsembleLearnerFactory.vb          # [MODIFY] 改用 CompactNaiveBayesLearner；CreateRegressors 增加 samples 参数并在 dims>=samples 时跳过 MLR
│       ├── PhenotypeEnsembleTrainer.vb        # [MODIFY] 新增 MaxDegreeOfParallelism、TrainAllStreaming（训练→SaveOne→释放），周期性 LOH 压缩
│       ├── EnsembleWeighting.vb               # [MODIFY] 不再对每个折重复构造稠密副本时可复用已构建的稀疏行（仅在必要时最小改动）
│       ├── TraitProblemBuilder.vb             # [MODIFY] 新增基于 counts 的重载 Build(annotations, counts, traits, embedding)
│       └── PhenotypePredictor.vb              # [MODIFY] 新增 PredictMany：模型外层循环、基因组内层，配合懒加载避免全量驻留
├── test\
│   ├── MemoryProfileTest.vb                   # [NEW] 子集内存审计：采样 WorkingSet64 / GC.GetTotalMemory，断言峰值上限、模型往返一致、稀疏与稠密预测一致率
│   ├── Program.vb                             # [MODIFY] 注册新的内存审计套件
│   └── test.vbproj                            # [MODIFY] 保证新文件参与编译
src\workbench\R#\annotationKit\
└── metaTraits.vb                              # [MODIFY] train.phenotype_models 新增 dir/threads；load.trait_models 新增 lazy；make_predicts 走 PredictMany；新增 read.pfam_counts
src\runtime\sciBASIC#\Data_science\MachineLearning\MachineLearning\SVM\StorageProcedure\Models\
└── SvmModelJSON.vb                            # [MODIFY] CreateSVMModel 对 rangeTransform/gaussianTransform 同时为空时返回 transform=Nothing
test\demo\annotations\
├── trait_svm.R                                # [MODIFY] 注释补充流式落盘用法（不运行）
└── trait_svm_subset.R                         # [NEW] 小规模子集验证脚本（少量基因组 + 少量表型）
```

## Agent Extensions

### Skill

- **scibasic-csv-serialization**
- Purpose: 依据现有 `LoadCsv(Of PfamString)` / `DataFrame` 约定，实现 `pfam_annotation.csv` 的按行流式解析与 Pfam 计数聚合，避免一次性物化 1195 份蛋白质组数组。
- Expected outcome: 产出与现有列映射一致的计数解析实现（含 `Pfam-string` 字段拆分与 `PF\d+` 归一化），并通过单元测试验证计数结果与旧路径完全一致。

### SubAgent

- **code-explorer**
- Purpose: 在改动 `ScaledSvmClassifier/Regressor`、`PfamEmbedding.ToNodes`、`ModelLoader` 之前，全面定位所有调用点与被依赖位置，避免遗漏（例如 `Export.vb`、`PhenotypeSVMTrainer.vb`、`CrossValidation.vb`、`FeatureSelection.vb`）。
- Expected outcome: 输出一份精确的调用点清单与影响面说明，作为改动范围的核对清单。