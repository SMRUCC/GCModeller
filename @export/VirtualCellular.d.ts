// export R# package module type define for javascript/typescript language
//
//    imports "VirtualCellular" from "biosystem";
//
// ref=biosystem.virtualCellularTools@biosystem, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * VirtualCellular: 基于 CellularAI 的虚拟细胞模型与虚拟扰动实验
 * 
 * > 模块内的每个 api 只做**一件事**，可以按需组合；计算与文件 IO 严格分离：
 * >  
 * > 
 * > 
 * >  
 * > - 数据加载：`load_expr`（表达矩阵 + 元数据 → `ExpressionStream`）
 * > - 纯计算：`model.build`（装配模型，不落盘）、`as_perturbation`（包装成扰动实验对象）、
 * >  `overexpress_genes`（联合过表达）
 * > - 纯 IO：`model.save` / `model.open` / `export.de` / `export.summary`
 * > - 查询：`model.genes` / `model.perturbations`
 * > 
 * > 
 * >  
 * > 
 * > 
 * >  `as_perturbation` 返回的对象实现了 [InsilicoPerturbationExperiment](cref:T:SMRUCC.genomics.BioSystem.InsilicoPerturbationExperiment)，
 * >  因此可以直接交给 `intervention` 包已有的 `knockouts` / `overexpress` /
 * >  `knockdown` / `make_exports` 复用，不必在本模块里重复实现扰动与批量导出。
*/
declare namespace VirtualCellular {
   /**
     * @param env default value Is ``null``.
   */
   function as_cellmeta(metadata: any, env?: object): object;
   /**
    * 把模型包装成虚拟扰动实验对象（纯计算，不做任何 IO）。
    * 
    * 
     * @param model 由 `model.build` 或 `model.open` 得到的模型
     * @param cells 默认合成细胞数；`intervention` 包的 api 未显式指定时使用
     * 
     * + default value Is ``1200``.
     * @param seed 随机种子
     * 
     * + default value Is ``0``.
     * @param threads 合成内核的并行度；`0`（默认）用满所有核心，`1` 为串行
     * 
     * + default value Is ``0``.
     * @param context 可选的单细胞上下文（由 `load_contexts` 得到）：用它替换模型自带的对照细胞，
     *  即"在另一组细胞的背景下做同一个扰动"。`NULL` 表示沿用模型对照。
     * 
     * + default value Is ``null``.
     * @return 实现了 [InsilicoPerturbationExperiment](cref:T:SMRUCC.genomics.BioSystem.InsilicoPerturbationExperiment) 的 [CellularAIPerturbation](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Perturbation.CellularAIPerturbation)，
     *  可直接传给 `intervention::overexpress` / `knockouts` / `knockdown`。
   */
   function as_perturbation(model: object, cells?: object, seed?: object, threads?: object, context?: object): object;
   module context {
      /**
       * 上下文的细胞数。
       * 
       * 
      */
      function cells(context: object): object;
      /**
       * 上下文摘要（名称 / 细胞数 / 基因数 / 非零数）。
       * 
       * 
      */
      function info(context: object): string;
      /**
       * 上下文名（用作输出目录名，例如 `normal` / `stage_II`）。
       * 
       * 
      */
      function name(context: object): string;
      /**
       * 释放上下文占用的矩阵内存（处理完一个上下文后调用）。
       * 
       * 
      */
      function release(context: object): ;
   }
   module export {
      /**
       * 导出单细胞结果矩阵（纯 IO）。
       * 
       * 
        * @param block 由 `perturbation.cells` 得到的扰动块
        * @param folder 输出目录
        * @param format `"mtx"`（默认，MatrixMarket 三件套：`matrix.mtx` + `barcodes.tsv` + `genes.tsv`）
        *  或 `"csv"`（基因 × 细胞的稠密表）
        * 
        * + default value Is ``'mtx'``.
      */
      function cells(block: object, folder: string, format?: string): string;
      /**
       * 把上下文对照矩阵本身导出为文件（下游分析需要"未扰动的对照组"）。
       * 
       * > 导出的是该上下文自己的基因轴与细胞轴（不是对齐到模型轴之后的版本），
       * >  因此行名/列名与原始 `expression.csv` 完全对应。
       * >  上下文比较大时（例如健康组 4.2 万细胞）会走流式写出，几秒钟到一两分钟。
       * >  已被 `context.release` 释放的上下文无法再导出，会直接报错。
       * 
        * @param context 由 `load_contexts` 得到的上下文
        * @param folder 输出目录
        * @param format `"mtx"`（默认，稀疏三件套）或 `"csv"`（基因 × 细胞稠密表）
        * 
        * + default value Is ``'mtx'``.
      */
      function context(context: object, folder: string, format?: string): string;
      /**
       * 导出差异表达表（纯 IO）。
       * 
       * 
        * @param result 一次扰动结果（[InterventionResult](cref:T:SMRUCC.genomics.BioSystem.Intervention.InterventionResult) 或 [PerturbationBlock](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Perturbation.PerturbationBlock)）
        * @param path 输出 CSV 路径
      */
      function de(result: any, path: string): string;
      /**
       * 导出 Top 变化清单（纯 IO）。
       * 
       * 
        * @param result 一次扰动结果（[InterventionResult](cref:T:SMRUCC.genomics.BioSystem.Intervention.InterventionResult) 或 [PerturbationBlock](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Perturbation.PerturbationBlock)）
        * @param path 输出 CSV 路径
        * @param top_n 导出前多少个基因，默认 200
        * 
        * + default value Is ``200``.
      */
      function summary(result: any, path: string, top_n?: object): string;
   }
   module gpu {
      /**
       * 关闭 CUDA 后端，回到 CPU 求解。
       * 
       * 
      */
      function disable(): ;
      /**
       * 启用 CUDA 后端（虚拟扰动合成的 GPU 加速）。
       * 
       * > 成功时会把 GPU 后端注册到 `SynthesisBackend`，之后的 `as_perturbation` /
       * >  `overexpress` 自动走设备；失败（没有驱动、没有 NVRTC、内核编译失败、
       * >  显存不足……）时返回 `FALSE` 并静默回退 CPU，请用 `gpu.status()` 查原因。
       * >  
       * > 
       * > 
       * >  
       * > 
       * > 
       * >  默认不启用：CPU 路径已经用满多核，GPU 只在"合成规模很大且驱动/工具链齐全"时才有额外收益。
       * 
        * @param device 设备序号，默认 0
        * 
        * + default value Is ``0``.
        * @param nvrtc 可选的 NVRTC 目录（默认自动探测）
        * 
        * + default value Is ``null``.
        * @param image 可选的预编译镜像（*.cubin）路径，跳过 NVRTC 编译
        * 
        * + default value Is ``null``.
        * @param min_cells 盈亏平衡的"每基因合成细胞数"（默认 512）：小于它时整批交回 CPU，
        *  因为设备往返的开销会盖过内层计算收益。传 1 可强制走设备做对比。
        * 
        * + default value Is ``0``.
      */
      function enable(device?: object, nvrtc?: string, image?: string, min_cells?: object): boolean;
      /**
       * 当前加速后端的状态摘要（诊断用）。
       * 
       * 
      */
      function status(): string;
   }
   /**
    * 单趟扫描表达矩阵，抽出多个"细胞上下文"，可直接作为虚拟扰动的对照输入。
    * 
    * > 4.6 GB 的矩阵解析一遍约十几分钟，因此这里只扫一次：先把所有分组的细胞取并集建成矩阵，
    * >  再按行切分（`O(nnz)`）。返回的上下文各自持有"细胞 × 基因"的 CSR。
    * 
     * @param expr 表达矩阵 CSV（行=基因，列=细胞）
     * @param meta 细胞元数据 CSV（含 ID / type / stage 等列）
     * @param groups 选择器，语法 `字段:值`：`type:normal`（全等）、
     *  `stage:II` / `stage:IV`（前缀匹配，`IV` 同时命中 `IVB`/`IVC`）
     * @param limit 每组最多保留的细胞数；`0` 表示用该组全部细胞
     * 
     * + default value Is ``0``.
     * @return [PerturbContext](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Data.PerturbContext) 数组，顺序与 **groups** 一致
   */
   function load_contexts(expr: string, meta: string, groups: string, limit?: object): object;
   /**
    * 
    * 
     * @param expr 表达矩阵 CSV（行=基因，列=细胞）
     * @param meta 细胞元数据 CSV（需含 ID / patient_id / stage / type 列）
     * @param stages 只保留这些期别的细胞；`NULL` 表示全量
     * 
     * + default value Is ``null``.
     * @param limit 每个期别最多保留的细胞数；0 表示不限制
     * 
     * + default value Is ``0``.
   */
   function load_expr(expr: string, meta: string, stages?: string, limit?: object): object;
   module model {
      /**
       * 由加载好的表达数据装配虚拟细胞模型（纯计算，不写任何文件）。
       * 
       * 
        * @param exp 由 `load_expr` 得到的表达数据（含对照矩阵与细胞元数据）
        * @param opt CellularAI 参数；`NULL` 使用默认值
        * 
        * + default value Is ``null``.
        * @param seed 随机种子（写入模型清单，供后续扰动复现）
        * 
        * + default value Is ``0``.
        * @return 装配好的 [VirtualCellModel](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Model.VirtualCellModel)；需要保存时另行调用 `model.save`
      */
      function build(exp: object, opt?: object, seed?: object): object;
      /**
       * 模型的基因轴。
       * 
       * 
      */
      function genes(model: object): string;
      /**
       * 打开一个已保存的模型包（纯 IO）。
       * 
       * 
        * @param path 模型包路径（*.zip）
      */
      function open(path: string): object;
      /**
       * 模型的伪扰动轴（期别对比 / 患者对比 / 高表达签名）。
       * 
       * 
      */
      function perturbations(model: object): string;
      /**
       * 把模型保存为模型包（纯 IO）。
       * 
       * 
        * @param output 模型包路径（*.zip）
      */
      function save(model: object, output: string): string;
   }
   /**
    * 联合过表达（接口只定义了单基因，多基因场景走这个入口）。
    * 
    * 
     * @param experiment 由 `as_perturbation` 得到的实验对象
     * @param genes 同时过表达的基因集合
     * @param cells 合成细胞数；0 表示使用实验对象的默认值
     * 
     * + default value Is ``0``.
   */
   function overexpress_genes(experiment: object, genes: string, cells?: object): object;
   module perturbation {
      /**
       * 一次带单细胞矩阵输出的虚拟扰动（过表达，可多基因联合）。
       * 
       * 
        * @param experiment 由 `as_perturbation` 得到的实验对象（可带上下文）
        * @param genes 目标基因
        * @param cells 合成细胞数；`0` 表示用实验对象的默认值（1200）
        * 
        * + default value Is ``0``.
        * @return 同时包含单细胞计数矩阵与差异表达汇总的 [PerturbationBlock](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Perturbation.PerturbationBlock)
      */
      function cells(experiment: object, genes: string, cells?: object): object;
      /**
       * 一次扰动的摘要（上下文 / 扰动 / 细胞数 / 非零数 / 耗时）。
       * 
       * 
      */
      function info(block: object): string;
      /**
       * 显著变化的基因（纯查询，无 IO）。
       * 
       * 
        * @param result 一次扰动结果（[InterventionResult](cref:T:SMRUCC.genomics.BioSystem.Intervention.InterventionResult) 或 [PerturbationBlock](cref:T:SMRUCC.genomics.Analysis.VirtualCellular.Perturbation.PerturbationBlock)）
      */
      function significant(result: any): string;
   }
}
