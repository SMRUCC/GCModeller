// export R# package module type define for javascript/typescript language
//
//    imports "enzyme" from "molecular_kit";
//
// ref=molecular_kit.enzyme_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * 酶催化反应（kcat）预测模型的训练数据集构建与训练工具。
 * 
 * > 该模块把「BRENDA 测量 → ChEBI 化合物名称转 SMILES → UniProt 序列 → 训练/测试集 → 训练 → 验证」
 * >  整条链路暴露给 R# 脚本，全部计算都在 `Kcat` 程序集内完成，脚本只负责编排与断言。
 * >  
 * > 
 * > 
 * >  
 * > 
 * > 
 * >  典型脚本流程：
 * >  
 * > ```
 * >  imports "enzyme" from "molecular_kit";
 * >  let chebi = enzyme::kcat_chebi_index("F:/brenda/chebi.obo", cache = "F:/brenda/chebi-smiles.tsv");
 * >  let dataset = enzyme::kcat_dataset_build(
 * >      brenda = "F:/brenda/brenda_2026_1.json",
 * >      chebi = "F:/brenda/chebi.obo",
 * >      uniprot_cache = "F:/brenda/uniprot-cache",
 * >      sample_size = 600, grid = 20, epochs = 8);
 * >  let result = enzyme::kcat_train(dataset, grid = 20, epochs = 8);
 * >  print(enzyme::kcat_training_summary(result));
 * >  
 * > ```
*/
declare namespace enzyme {
   /**
    * 把 EC number 阳性训练集与可选的非酶负样本集编码为两层模型所需的训练数据集。
    * 
    * 
     * @param fasta 阳性蛋白序列 fasta 文件，header 第一个 token 为 EC 号（FastaSeq.locus_tag）。
     * @param negative_fasta 非酶负样本 fasta 文件（可选）。
     * 
     * + default value Is ``null``.
     * @param max_samples 最多读取的阳性序列数，0 表示全部。
     * 
     * + default value Is ``0``.
     * @param max_negatives 最多读取的负样本序列数，0 表示全部。
     * 
     * + default value Is ``0``.
     * @param max_per_class 每个 EnzymeClass 最多保留的序列数，0 表示不限制。
     * 
     * + default value Is ``0``.
     * @param window_max CNN 输入固定窗口数。
     * 
     * + default value Is ``64``.
     * @param seed 随机种子。
     * 
     * + default value Is ``42``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return `ECNumberDataset` 对象，可直接传给 `ec_train`。
   */
   function ec_dataset_build(fasta: string, negative_fasta?: string, max_samples?: object, max_negatives?: object, max_per_class?: object, window_max?: object, seed?: object, env?: object): object;
   /**
    * 在给定 fasta 数据集上端到端评估模型的分类与层级指标（含硬/软路由消融）。
    * 
    * 
     * @param model 已训练或已装载的 EC number 模型。
     * @param fasta 阳性 fasta 路径。
     * @param negative_fasta 非酶负样本 fasta 路径（可选）。
     * 
     * + default value Is ``null``.
     * @param max_samples 最多读取的序列数。
     * 
     * + default value Is ``0``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 指标 dataframe 与路由混淆矩阵文本组成的命名 list。
   */
   function ec_evaluate(model: object, fasta: string, negative_fasta?: string, max_samples?: object, env?: object): object;
   /**
    * 将模型中的共享 trunk 多 head CNN 网络单独导出为 ONNX 文件。
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function ec_export_onnx(model: object, onnx_file: string, env?: object): string;
   /**
    * 从指定目录装载 EC number 模型，供后续预测使用。
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function ec_load_model(model_dir: string, env?: object): object;
   /**
    * 对 fasta 文件中的蛋白序列（或单条氨基酸序列）进行 EC number 预测。
    * 
    * 
     * @param model 由 `ec_train$model` 或 `ec_load_model` 得到的模型。
     * @param fasta fasta 文件路径或单条氨基酸序列字符串。
     * @param top_n 输出候选数量上限（保留参数以便后续扩展）。
     * 
     * + default value Is ``5``.
     * @param hard_routing 强制使用硬路由模式（消融测试）。
     * 
     * + default value Is ``false``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 包含序列 ID、大类、预测 EC、置信度与路由信息的 dataframe。
   */
   function ec_predict(model: object, fasta: string, top_n?: object, hard_routing?: boolean, env?: object): object;
   /**
    * 保存并重新装载模型，验证序列化往返之后预测结果的一致性。
    * 
    * 
     * @param model 原始模型。
     * @param fasta 用于漂移检查的 fasta 路径或单条氨基酸序列。
     * @param model_dir 临时模型保存目录。
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 最大概率漂移；若 EC 预测或大类不一致则返回 Inf。
   */
   function ec_roundtrip_drift(model: object, fasta: string, model_dir: string, env?: object): number;
   /**
    * 保存 EC number 模型到指定目录，其中 CNN 网络以 ONNX 模型文件（cnn.onnx）持久化。
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function ec_save_model(model: object, output_dir: string, env?: object): string;
   /**
    * 训练两级 EC number 预测模型：第一层 OOF stacking 集成学习 + 第二层共享 trunk 多 head CNN。
    * 
    * 
     * @param dataset 由 `ec_dataset_build` 构建的数据集。
     * @param epochs CNN 训练轮数。
     * 
     * + default value Is ``5``.
     * @param class_threshold 软路由大分类概率阈值。
     * 
     * + default value Is ``0.15``.
     * @param decode_threshold 层级 EC 解码阈值。
     * 
     * + default value Is ``0.35``.
     * @param top_k 最多路由的大类分支数量。
     * 
     * + default value Is ``2``.
     * @param soft_routing False 时做硬路由消融实验。
     * 
     * + default value Is ``true``.
     * @param learning_rate CNN 学习率。
     * 
     * + default value Is ``0.01``.
     * @param solver 优化器名称（adam/sgd/adagrad）。
     * 
     * + default value Is ``'adam'``.
     * @param min_samples_per_ec level-4 稀有类并入父级的样本阈值。
     * 
     * + default value Is ``2``.
     * @param threads 并行线程数，0 表示使用全部 CPU 核心。
     * 
     * + default value Is ``0``.
     * @param level1_max_per_class level-1 每个大类的正样本上限（核方法无法扩展到全量数据）。
     * 
     * + default value Is ``0``.
     * @param cnn_chunk_size CNN 流式训练的分块大小。
     * 
     * + default value Is ``16384``.
     * @param max_eval_samples 端到端评估的最大样本数。
     * 
     * + default value Is ``2000``.
     * @param cnn_parallel_workers CNN 数据并行副本数，0 表示自动（线程数的一半）。
     * 
     * + default value Is ``0``.
     * @param cnn_round_batch 每个 CNN 副本每轮同步处理的样本数。
     * 
     * + default value Is ``256``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 包含 `model` 与验证集 `metrics` 的命名 list。
   */
   function ec_train(dataset: object, epochs?: object, class_threshold?: number, decode_threshold?: number, top_k?: object, soft_routing?: boolean, learning_rate?: number, solver?: string, min_samples_per_ec?: object, threads?: object, level1_max_per_class?: object, cnn_chunk_size?: object, max_eval_samples?: object, cnn_parallel_workers?: object, cnn_round_batch?: object, env?: object): object;
   /**
    * 读取 BRENDA 的 kcat 测量表（供检查数据质量与调试用）。
    * 
    * 
     * @param brenda BRENDA 数据文件路径（JSON 或 TXT）。
     * @param take 只解析前多少个 EC 条目；0 表示全量。
     * 
     * + default value Is ``0``.
     * @param require_accession 是否只保留带 UniProt 登录号的记录。
     * 
     * + default value Is ``true``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 测量表的 dataframe 视图。
   */
   function kcat_brenda_measurements(brenda: string, take?: object, require_accession?: boolean, env?: object): object;
   /**
    * 装载 ChEBI 的「化合物名称 → SMILES」索引；存在缓存文件时直接读取缓存。
    * 
    * 
     * @param obo chebi.obo 文件路径。
     * @param cache 索引缓存文件路径；为 NULL 时不使用缓存。
     * 
     * + default value Is ``null``.
     * @param rebuild 是否强制重新解析 obo。
     * 
     * + default value Is ``false``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 索引对象，或错误信息。
   */
   function kcat_chebi_index(obo: string, cache?: string, rebuild?: boolean, env?: object): object;
   /**
    * 查询一批化合物名称对应的 SMILES；未命中的位置返回空字符串。
    * 
    * 
     * @param index 由 `kcat_chebi_index` 创建的索引对象。
     * @param names 化合物名称向量。
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 与输入等长的 SMILES 字符向量。
   */
   function kcat_chebi_smiles(index: object, names: string, env?: object): string;
   /**
    * 取出索引中已经查询过但没有命中的化合物名称。
    * 
    * 
     * @param index 由 `kcat_chebi_index` 创建的索引对象。
     * @return 未命中的名称向量。
   */
   function kcat_chebi_unmatched(index: object): string;
   /**
    * 从 BRENDA、ChEBI 与 UniProt 构建 kcat 训练数据集。
    * 
    * 
     * @param brenda BRENDA 数据文件路径。
     * @param chebi chebi.obo 文件路径。
     * @param chebi_cache ChEBI 索引缓存文件路径。
     * 
     * + default value Is ``null``.
     * @param uniprot_cache UniProt 序列缓存目录。
     * 
     * + default value Is ``'uniprot-cache'``.
     * @param sample_size 分层抽样后的样本上限；0 表示全量。
     * 
     * + default value Is ``3000``.
     * @param train_ratio 训练集占比。
     * 
     * + default value Is ``0.75``.
     * @param seed 随机种子。
     * 
     * + default value Is ``42``.
     * @param brenda_take 只解析前多少个 EC 条目；0 表示全量。
     * 
     * + default value Is ``0``.
     * @param concurrency UniProt 并发下载数。
     * 
     * + default value Is ``8``.
     * @param timeout_ms 单条序列下载超时（毫秒）。
     * 
     * + default value Is ``15000``.
     * @param grid 模型输入网格边长（写入数据集参数，供后续训练复用）。
     * 
     * + default value Is ``24``.
     * @param epochs 三路 CNN 训练轮数（写入数据集参数，供后续训练复用）。
     * 
     * + default value Is ``25``.
     * @param index 可复用的 ChEBI 索引对象。
     * 
     * + default value Is ``null``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 数据集结果对象，或错误信息。
   */
   function kcat_dataset_build(brenda: string, chebi: string, chebi_cache?: string, uniprot_cache?: string, sample_size?: object, train_ratio?: number, seed?: object, brenda_take?: object, concurrency?: object, timeout_ms?: object, grid?: object, epochs?: object, index?: object, env?: object): object;
   /**
    * 把数据集与统计写入目录（数据集 CSV 的列名与 `KcatSample` 完全一致）。
    * 
    * 
     * @param dataset 数据集结果。
     * @param outputDir 输出目录。
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 写出的完整数据集 CSV 路径。
   */
   function kcat_dataset_export(dataset: object, outputDir: string, env?: object): string;
   /**
    * 把数据集结果投影成 dataframe（列名与 `KcatSample` 一致）。
    * 
    * 
     * @param dataset 数据集结果。
     * @param part 取哪一部分：`all`、`train` 或 `test`。
     * 
     * + default value Is ``'all'``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 样本表。
   */
   function kcat_dataset_frame(dataset: object, part?: string, env?: object): object;
   /**
    * 取出数据集构建的逐级统计文本。
    * 
    * 
     * @param dataset 数据集结果。
     * @return 统计文本行向量。
   */
   function kcat_dataset_statistics(dataset: object): string;
   /**
    * 从目录装载模型。
    * 
    * 
     * @param modelDir 模型目录。
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 装载之后的模型对象，或错误信息。
   */
   function kcat_load_model(modelDir: string, env?: object): object;
   /**
    * 把训练结果的指标整理成一行一个目标的表格。
    * 
    * 
     * @param result 训练结果对象。
     * @param part 取哪一部分：`test`（默认）或 `train`。
     * 
     * + default value Is ``'test'``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 指标表，列包括 target/n/R2/RMSE/MAE/accuracy/top3。
   */
   function kcat_metrics(result: object, part?: string, env?: object): object;
   /**
    * 训练结果的模型对象。
    * 
    * 
     * @param result 训练结果对象。
     * @return 模型对象，可直接传给 `kcat_predict` 与 `kcat_save_model`。
   */
   function kcat_model(result: object): object;
   /**
    * 对一条「酶序列 + 底物 SMILES + 产物 SMILES」做预测。
    * 
    * 
     * @param model 已训练或已装载的模型对象。
     * @param sequence 酶的氨基酸序列。
     * @param smiles 底物 SMILES。
     * @param product_smiles 产物 SMILES。
     * 
     * + default value Is ``null``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 单行预测表（kcat/vmax/km/direction/ec_level1）。
   */
   function kcat_predict(model: object, sequence: string, smiles: string, product_smiles?: string, env?: object): object;
   /**
    * 把训练结果中的模型保存后重新装载，返回两次预测之间的最大相对漂移。
    * 
    * 
     * @param result 训练结果对象。
     * @param modelDir 模型落盘目录。
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 最大相对漂移；方向或 EC 分类不一致时返回 Inf。
   */
   function kcat_roundtrip_drift(result: object, modelDir: string, env?: object): number;
   /**
    * 保存模型到目录。
    * 
    * 
     * @param model 模型对象。
     * @param outputDir 输出目录。
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 成功时返回模型目录，失败返回错误信息。
   */
   function kcat_save_model(model: object, outputDir: string, env?: object): string;
   /**
    * 用数据集训练三路 CNN + Ensemble 模型，并在测试集上评估。
    * 
    * 
     * @param dataset 数据集结果。
     * @param grid 输入网格边长；小于等于 0 时沿用数据集参数。
     * 
     * + default value Is ``0``.
     * @param epochs CNN 训练轮数；小于等于 0 时沿用数据集参数。
     * 
     * + default value Is ``0``.
     * @param seed 随机种子；小于 0 时沿用数据集参数。
     * 
     * + default value Is ``-1``.
     * @param min_class_samples 
     * + default value Is ``5``.
     * @param epoch_sample_size 
     * + default value Is ``0``.
     * @param max_kernel_samples 
     * + default value Is ``1200``.
     * @param env R# 运行时环境。
     * 
     * + default value Is ``null``.
     * @return 训练结果对象，或错误信息。
   */
   function kcat_train(dataset: object, grid?: object, epochs?: object, seed?: object, min_class_samples?: object, epoch_sample_size?: object, max_kernel_samples?: object, env?: object): object;
   /**
    * 取出训练与验证的完整文本摘要。
    * 
    * 
     * @param result 训练结果对象。
     * @return 摘要文本行向量。
   */
   function kcat_training_summary(result: object): string;
}
