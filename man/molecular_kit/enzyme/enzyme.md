# enzyme

酶催化反应（kcat）预测模型的训练数据集构建与训练工具。
> 该模块把「BRENDA 测量 → ChEBI 化合物名称转 SMILES → UniProt 序列 → 训练/测试集 → 训练 → 验证」
>  整条链路暴露给 R# 脚本，全部计算都在 `Kcat` 程序集内完成，脚本只负责编排与断言。
>  
> 
> 
>  
> 
> 
>  典型脚本流程：
>  
> ```
>  imports "enzyme" from "molecular_kit";
>  let chebi = enzyme::kcat_chebi_index("F:/brenda/chebi.obo", cache = "F:/brenda/chebi-smiles.tsv");
>  let dataset = enzyme::kcat_dataset_build(
>      brenda = "F:/brenda/brenda_2026_1.json",
>      chebi = "F:/brenda/chebi.obo",
>      uniprot_cache = "F:/brenda/uniprot-cache",
>      sample_size = 600, grid = 20, epochs = 8);
>  let result = enzyme::kcat_train(dataset, grid = 20, epochs = 8);
>  print(enzyme::kcat_training_summary(result));
>  
> ```

+ [kcat_chebi_index](enzyme/kcat_chebi_index.1) 装载 ChEBI 的「化合物名称 → SMILES」索引；存在缓存文件时直接读取缓存。
+ [kcat_chebi_smiles](enzyme/kcat_chebi_smiles.1) 查询一批化合物名称对应的 SMILES；未命中的位置返回空字符串。
+ [kcat_chebi_unmatched](enzyme/kcat_chebi_unmatched.1) 取出索引中已经查询过但没有命中的化合物名称。
+ [kcat_brenda_measurements](enzyme/kcat_brenda_measurements.1) 读取 BRENDA 的 kcat 测量表（供检查数据质量与调试用）。
+ [kcat_dataset_build](enzyme/kcat_dataset_build.1) 从 BRENDA、ChEBI 与 UniProt 构建 kcat 训练数据集。
+ [kcat_dataset_frame](enzyme/kcat_dataset_frame.1) 把数据集结果投影成 dataframe（列名与 `KcatSample` 一致）。
+ [kcat_dataset_statistics](enzyme/kcat_dataset_statistics.1) 取出数据集构建的逐级统计文本。
+ [kcat_dataset_export](enzyme/kcat_dataset_export.1) 把数据集与统计写入目录（数据集 CSV 的列名与 `KcatSample` 完全一致）。
+ [kcat_train](enzyme/kcat_train.1) 用数据集训练三路 CNN + Ensemble 模型，并在测试集上评估。
+ [kcat_training_summary](enzyme/kcat_training_summary.1) 取出训练与验证的完整文本摘要。
+ [kcat_metrics](enzyme/kcat_metrics.1) 把训练结果的指标整理成一行一个目标的表格。
+ [kcat_predict](enzyme/kcat_predict.1) 对一条「酶序列 + 底物 SMILES + 产物 SMILES」做预测。
+ [kcat_model](enzyme/kcat_model.1) 训练结果的模型对象。
+ [kcat_save_model](enzyme/kcat_save_model.1) 保存模型到目录。
+ [kcat_load_model](enzyme/kcat_load_model.1) 从目录装载模型。
+ [kcat_roundtrip_drift](enzyme/kcat_roundtrip_drift.1) 把训练结果中的模型保存后重新装载，返回两次预测之间的最大相对漂移。
+ [ec_dataset_build](enzyme/ec_dataset_build.1) 把 EC number 阳性训练集与可选的非酶负样本集编码为两层模型所需的训练数据集。
+ [ec_train](enzyme/ec_train.1) 训练两级 EC number 预测模型：第一层 OOF stacking 集成学习 + 第二层共享 trunk 多 head CNN。
+ [ec_predict](enzyme/ec_predict.1) 对 fasta 文件中的蛋白序列（或单条氨基酸序列）进行 EC number 预测。
+ [ec_evaluate](enzyme/ec_evaluate.1) 在给定 fasta 数据集上端到端评估模型的分类与层级指标（含硬/软路由消融）。
+ [ec_save_model](enzyme/ec_save_model.1) 保存 EC number 模型到指定目录，其中 CNN 网络以 ONNX 模型文件（cnn.onnx）持久化。
+ [ec_export_onnx](enzyme/ec_export_onnx.1) 将模型中的共享 trunk 多 head CNN 网络单独导出为 ONNX 文件。
+ [ec_load_model](enzyme/ec_load_model.1) 从指定目录装载 EC number 模型，供后续预测使用。
+ [ec_roundtrip_drift](enzyme/ec_roundtrip_drift.1) 保存并重新装载模型，验证序列化往返之后预测结果的一致性。
