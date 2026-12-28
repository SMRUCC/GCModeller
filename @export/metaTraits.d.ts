// export R# package module type define for javascript/typescript language
//
//    imports "metaTraits" from "annotationKit";
//
// ref=annotationKit.metaTraitsTool@annotationKit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * toolkit for the microbial phenotype (Traitar) svm models
 * 
 * > 该工具集把生物表型的 SVM 训练与预测管线暴露给 R# 环境：
 * >  
 * >  1. 通过 R# 函数 ``load.phenotype_traits`` 读取表型定义表，
 * >     每一种表型按照其数据类型（boolean / categorical / numeric）对应一个
 * >     SVM 模型实例（C_SVC 或者 EPSILON_SVR）；
 * >  2. 通过 R# 函数 ``pfam.embedding`` 把各微生物基因组所预测的蛋白质组
 * >     Pfam 结构域组成嵌入为 per-genome 归一化的特征向量；
 * >  3. 通过 R# 函数 ``train.phenotype_models`` 训练出全部表型的模型，
 * >     并通过 ``save.trait_models`` 落盘为 json 模型仓库；
 * >  4. 通过 R# 函数 ``make_predicts`` 使用模型仓库预测新基因组的全部表型。
*/
declare namespace metaTraits {
   module as {
      /**
       * Load pfam annotation profiles from a directory
       * 
       * 
        * @param env 
        * + default value Is ``null``.
      */
      function pfam_profile(pfam_sets: object, env?: object): object;
   }
   /**
    * 交叉喂养网络的资源级边表（producer -> consumer via resource）
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function crossfeed_edges(net: object, env?: object): object;
   /**
    * 交叉喂养网络的菌株对聚合表
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function crossfeed_links(net: object, env?: object): object;
   /**
    * 基于微生物细胞表型的预测结果组装菌株之间的交叉喂养网络
    * 
    * 
     * @param reports 菌株名称到表型预测报告（``load_report`` 的返回值）的映射，
     *  可以是命名 list，也可以是单株菌的 ``ReportJSON`` 数组
     * @param minSpecificity 资源稀有度下限，默认 0.3，即排除在群落中出现率高于 70% 的底物
     * 
     * + default value Is ``0.3``.
     * @param minConfidence 提供方与消费方的预测置信度下限，默认 0.5
     * 
     * + default value Is ``0.5``.
     * @param obligateOnly 是否只保留消费方自身不能提供该资源的专性交叉喂养
     * 
     * + default value Is ``true``.
     * @param expandProducts 是否按照水解 / 降解底物的产物表扩展提供方能力
     * 
     * + default value Is ``true``.
     * @param excludeSelf 是否去掉自环
     * 
     * + default value Is ``true``.
     * @param rules 可选的规则覆盖，是一个 list，支持 ``products``（底物 -> 产物）与
     *  ``roles``（表型前缀 -> Provider/Consumer/Both/Ignored）两个 slot
     * 
     * + default value Is ``null``.
     * @param env -
     * 
     * + default value Is ``null``.
   */
   function crossfeed_network(reports: any, minSpecificity?: number, minConfidence?: number, obligateOnly?: boolean, expandProducts?: boolean, excludeSelf?: boolean, rules?: any, env?: object): object;
   /**
    * 交叉喂养网络的节点度表
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function crossfeed_nodes(net: object, env?: object): object;
   /**
    * 交叉喂养网络的资源诊断表：说明哪些资源因为过于普遍而被过滤
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function crossfeed_resources(net: object, env?: object): object;
   module load {
      /**
       * 读取表型标注数据并按物种组织为表型谱
       * 
       * 
        * @param file ncbi/gtdb species summary tsv 表文件
        * @param env 
        * + default value Is ``null``.
      */
      function meta_traits(file: string, env?: object): object;
      /**
       * 读取模型仓库里已经落盘的 Pfam 词表（训练期的特征空间）
       * 
       * > 断点续训时必须用这份词表装配训练集：新加载的 Pfam 注释按它对齐
       * >  （缺失维度补 0、词表外的新家族直接丢弃），旧模型才能继续使用。
       * 
        * @param repo 模型仓库目录
        * @param env 
        * + default value Is ``null``.
      */
      function pfam_vocabulary(repo: string, env?: object): object;
      /**
       * 读取表型定义表，每一种表型对应一个 SVM 模型实例
       * 
       * 
        * @param file phenotype_traits_and_types.csv，其中定义了每一种表型的数据类型
        *  （boolean / categorical / numeric (continuous)）
        * @param env 
        * + default value Is ``null``.
      */
      function phenotype_traits(file: string, env?: object): object;
      /**
       * 读取表型标注的原始表格（每一行是一个物种的一种表型标注）
       * 
       * 
        * @param file ncbi/gtdb species summary tsv 表文件路径向量
        * @param env 
        * + default value Is ``null``.
      */
      function trait_annotations(file: any, env?: object): object;
      /**
       * 从 json 模型仓库目录之中加载全部表型的 SVM 模型
       * 
       * 
        * @param repo 模型仓库目录
        * @param lazy 为 ``TRUE`` 时只读取索引，模型在预测时按需从磁盘加载。
        *  全量表型（2000+ 个）的仓库务必使用懒加载，否则仅模型本身就会占满内存。
        * 
        * + default value Is ``false``.
        * @param verbose 
        * + default value Is ``null``.
        * @param parallel 
        * + default value Is ``true``.
        * @param env 
        * + default value Is ``null``.
      */
      function trait_models(repo: string, lazy?: boolean, verbose?: object, parallel?: boolean, env?: object): object;
   }
   /**
     * @param strict default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function load_report(file: string, strict?: object, env?: object): object;
   /**
    * 使用表型模型仓库预测基因组的全部表型（返回 ReportJSON 报告记录）
    * 
    * > 返回值是下游数据流程统一使用的 [ReportJSON](cref:T:SMRUCC.genomics.Analysis.metaTraits.Traitar.ReportJSON) 类型：
    * >  单基因组返回 ReportJSON 数组，批量返回「基因组名 -> ReportJSON 数组」的 list。
    * >  报告里的 cvScore / sampleCount / keyFeatures 来自 index.json 的索引记录。
    * 
     * @param models 模型仓库
     * @param pfams 待预测基因组的蛋白质组 Pfam 注释：
     *  传入单个基因组的 PfamString 向量时返回该基因组的预测结果；
     *  传入 list（R# 函数 ``read.pfam_proteomes`` 的输出）或者目录路径时，
     *  返回以基因组名为键的预测结果列表
     * @param traits 只预测这些表型（按名字精确匹配）；为空时预测模型仓库里的全部表型。
     *  过滤发生在模型加载之前，因此被排除的表型对应的模型包不会被读盘。
     * 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function make_predicts(models: object, pfams: any, traits?: any, env?: object): object;
   module pfam {
      /**
       * 构建 Pfam 结构域的嵌入配置（词表 + 编码方式）
       * 
       * 
        * @param pfams 可以是 R# 函数 ``read.pfam_proteomes`` 的输出，也可以直接是
        *  一个包含各微生物基因组 Pfam.csv 的目录路径
        * @param minGenomes 词表剪枝阈值：Pfam 结构域至少要在这么多个基因组之中出现才会被保留，默认为 1（不剪枝）
        * 
        * + default value Is ``1``.
        * @param encoding 编码方式：``normalized`` 表示按基因组内的最大出现次数做归一化（默认），
        *  ``binary`` 表示退化为 0/1 的 one-hot 编码
        * 
        * + default value Is ``null``.
        * @param threads 
        * + default value Is ``0``.
        * @param env 
        * + default value Is ``null``.
      */
      function embedding(pfams: object, minGenomes?: object, encoding?: object, threads?: object, env?: object): object;
   }
   /**
    * Load pfam annotation profiles from a directory
    * 
    * 
     * @param dir A direcotry path that contains multiple genome pfam annotation profiles
     * @param filename -
     * 
     * + default value Is ``null``.
     * @param threads 
     * + default value Is ``0``.
     * @param maxGenomes 
     * + default value Is ``0``.
     * @param perSpecies 
     * + default value Is ``0``.
     * @param sampleSeed 
     * + default value Is ``1234``.
   */
   function pfam_profile(dir: string, filename?: string, threads?: object, maxGenomes?: object, perSpecies?: object, sampleSeed?: object): object;
   module phenotype {
      /**
       * 装配表型的训练数据集
       * 
       * 
        * @param traits 表型定义表
        * @param annotations 表型标注数据
        * @param pfams 各微生物基因组的蛋白质组 Pfam 注释（list 或者目录路径）
        * @param embedding Pfam 嵌入配置
        * @param threads 
        * + default value Is ``0``.
        * @param env 
        * + default value Is ``null``.
        * @return 行 = 微生物基因组样本，topic = 表型名的训练数据集
      */
      function problem(traits: any, annotations: any, pfams: object, embedding: object, threads?: object, env?: object): object;
   }
   /**
    * 把预测结果合并上模型的元数据，生成最终的表型预测报告
    * 
    * 
     * @param predicts 预测结果
     * @param models 模型仓库
     * @param dataset 训练数据集，提供该参数时会额外计算每一个表型的关键 Pfam 结构域特征
     * 
     * + default value Is ``null``.
     * @param topN 关键特征的数量上限
     * 
     * + default value Is ``20``.
     * @param env 
     * + default value Is ``null``.
   */
   function phenotype_result(predicts: any, models: object, dataset?: any, topN?: object, env?: object): object;
   module read {
      /**
       * 流式读取一个目录下各基因组的 Pfam 结构域命中计数（用于检查数据/调参）
       * 
       * 
        * @param dir 每一个子目录是一个微生物基因组，目录名即基因组名
        * @param filename Pfam 注释文件名，留空时自动探测
        * 
        * + default value Is ``null``.
        * @param env 
        * + default value Is ``null``.
        * @return 基因组名 -> data.frame(pfam, count)
      */
      function pfam_counts(dir: string, filename?: string, env?: object): object;
      /**
       * 读取一个目录之下的全部微生物基因组的蛋白质组 Pfam 结构域注释
       * 
       * 
        * @param dir 每一个子目录是一个微生物基因组，目录名即物种名，
        *  其中包含一个 Pfam.csv 文件
        * @param filename 
        * + default value Is ``'Pfam.csv'``.
        * @param env 
        * + default value Is ``null``.
        * @return 一个以基因组名为键的 list，每一个元素是该基因组的蛋白质组 Pfam 注释
      */
      function pfam_proteomes(dir: string, filename?: string, env?: object): object;
   }
   module save {
      /**
       * 把训练得到的表型模型仓库保存到指定目录
       * 
       * 
        * @param models 模型仓库
        * @param dir 输出目录，每一种表型会被写为一个独立的 json 文件
        * @param sampleCount 训练集的样本数量
        * 
        * + default value Is ``0``.
        * @param verbose 
        * + default value Is ``true``.
        * @param env 
        * + default value Is ``null``.
      */
      function trait_models(models: object, dir: string, sampleCount?: object, verbose?: boolean, env?: object): object;
   }
   module train {
      /**
       * 训练全部表型所对应的 SVM 模型
       * 
       * 
        * @param dataset 由 [metaTraitsTool.phenotype_problem()](cref:M:annotationKit.metaTraitsTool.phenotype_problem(System.Object,System.Object,Microsoft.VisualBasic.ComponentModel.DataSourceModel.ProfileMatrix,SMRUCC.genomics.Analysis.metaTraits.Traitar.PfamEmbedding,System.Int32,SMRUCC.Rsharp.Runtime.Environment)) 装配出来的训练数据集
        * @param kernel 核函数类型：rbf（默认）/ linear / poly / sigmoid
        * 
        * + default value Is ``'rbf'``.
        * @param nrfold 交叉验证的折数
        * 
        * + default value Is ``5``.
        * @param tune 网格搜索的作用范围：``regression`` 表示只对数值型表型做搜索（默认，开销很小），
        *  ``none`` 表示全部使用默认参数，``all`` 表示对全部表型做搜索（分类型表型
        *  在部分网格点上收敛极慢，耗时可能达到分钟级）
        * 
        * + default value Is ``'regression'``.
        * @param verbose 是否输出训练日志
        * 
        * + default value Is ``true``.
        * @param estimator 
        * + default value Is ``'ensemble'``.
        * @param dir 输出目录；指定时走流式落盘（训练完一个表型立即释放）
        * 
        * + default value Is ``null``.
        * @param threads 训练线程数，``0``（默认）= 自动使用全部 CPU 逻辑核（再按内存预算收敛）
        * 
        * + default value Is ``0``.
        * @param filter 
        * + default value Is ``null``.
        * @param topN 
        * + default value Is ``0``.
        * @param compact 精简模式：随机森林树数与 XGBoost 轮数减半以下，适合快速迭代；
        *  实测 XGBoost 约占单表型训练时间的一半且无法并行，精简模式可以显著缩短等待
        * 
        * + default value Is ``false``.
        * @param inner_degree 表型内部的并行度（基学习器 × 交叉验证折）；``0``（默认）= 自动
        * 
        * + default value Is ``0``.
        * @param ipc 是否使用 IPC 多进程训练（每一种表型运行在一个独立的 ``batch`` 子进程中），
        *  默认为 ``TRUE``。多进程模式能真正吃满服务器的全部 CPU 核心，但要求模型
        *  由子进程直接落盘，因此必须同时指定 ``dir``；``ipc = FALSE`` 时退回进程内
        *  多线程实现（``dir`` 可以为空，此时模型留在内存中返回）。
        *  当找不到可用的 ``batch`` 运行时时，会自动回退到多线程实现。
        *  
        *  对于IPC并行，在Linux docker容器中会使用/dev/shm共享内存来传递数据，但是docker容器默认的shm大小仅为64MB，可能会导致内存不足的错误而无法启动IPC并行。可以通过在运行docker时添加参数--shm-size=32g来增加共享内存大小。
        * 
        * + default value Is ``true``.
        * @param weight_mode 集成权重的估计方式：``holdout``（默认）为单次 80/20 留出，每个基学习器只训练一次；
        *  ``cv`` 为 K 折交叉验证（训练量是留出法的 F 倍，``nrfold`` 生效）。
        *  样本数少于 200 时无论该参数为何都会退回交叉验证。
        * 
        * + default value Is ``'holdout'``.
        * @param resume_training 断点续训（默认 ``TRUE``）：``dir`` 指向的仓库里已经有索引时，
        *  只训练其中尚未完成的表型；``skipped``（样本不足/训练失败）会重试。
        *  续训时训练集必须用 ``load.pfam_vocabulary(repo)`` 的词表装配，否则会报错。
        *  设为 ``FALSE`` 表示忽略已有索引、从头重训并重建索引
        *  （旧模型文件会变成不再被索引引用的孤立文件）。
        * 
        * + default value Is ``true``.
        * @param env 
        * + default value Is ``null``.
      */
      function phenotype_models(dataset: object, kernel?: string, nrfold?: object, tune?: string, verbose?: boolean, estimator?: string, dir?: string, threads?: object, filter?: string, topN?: object, compact?: boolean, inner_degree?: object, ipc?: boolean, weight_mode?: string, resume_training?: boolean, env?: object): object;
   }
   module tune {
      /**
       * 对单个表型做超参数（C / gamma）的网格搜索
       * 
       * 
        * @param dataset 训练数据集
        * @param trait 目标表型
        * @param kernel 
        * + default value Is ``'rbf'``.
        * @param nrfold 交叉验证折数
        * 
        * + default value Is ``5``.
        * @param env 
        * + default value Is ``null``.
      */
      function trait_model(dataset: object, trait: object, kernel?: string, nrfold?: object, env?: object): object;
   }
   module write {
      /**
       * 把交叉喂养网络的四张表写入目标目录
       * 
       * 
        * @param net 交叉喂养网络
        * @param dir 输出目录，不存在时会自动创建
        * @param env -
        * 
        * + default value Is ``null``.
        * @return 输出目录
      */
      function crossfeed(net: object, dir: string, env?: object): any;
   }
}
