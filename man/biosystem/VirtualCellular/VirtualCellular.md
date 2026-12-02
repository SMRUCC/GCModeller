# VirtualCellular

VirtualCellular: 基于 CellularAI 的虚拟细胞模型与虚拟扰动实验
> 模块内的每个 api 只做**一件事**，可以按需组合；计算与文件 IO 严格分离：
>  
> 
> 
>  
> - 数据加载：`load_expr`（表达矩阵 + 元数据 → `ExpressionStream`）
> - 纯计算：`model.build`（装配模型，不落盘）、`as_perturbation`（包装成扰动实验对象）、
>  `overexpress_genes`（联合过表达）
> - 纯 IO：`model.save` / `model.open` / `export.de` / `export.summary`
> - 查询：`model.genes` / `model.perturbations`
> 
> 
>  
> 
> 
>  `as_perturbation` 返回的对象实现了 [InsilicoPerturbationExperiment](cref:T:SMRUCC.genomics.BioSystem.InsilicoPerturbationExperiment)，
>  因此可以直接交给 `intervention` 包已有的 `knockouts` / `overexpress` /
>  `knockdown` / `make_exports` 复用，不必在本模块里重复实现扰动与批量导出。

+ [load_expr](VirtualCellular/load_expr.1) 
+ [as_selection](VirtualCellular/as_selection.1) 构造一条通用选择器（`字段 + 算子 + 取值`）。
+ [as_selections](VirtualCellular/as_selections.1) 构造一组通用选择器（`NULL` / 空向量返回空数组）。
+ [as_contrast](VirtualCellular/as_contrast.1) 构造一对"处理组 vs 对照组"声明。
+ [assembly_options](VirtualCellular/assembly_options.1) 构造装配参数（`model.build` 的 `assembly` 实参）。
+ [as_cellmeta](VirtualCellular/as_cellmeta.1) 
+ [load_contexts](VirtualCellular/load_contexts.1) 单趟扫描表达矩阵，抽出多个"细胞上下文"，可直接作为虚拟扰动的对照输入。
+ [context.info](VirtualCellular/context.info.1) 上下文摘要（名称 / 细胞数 / 基因数 / 非零数）。
+ [context.name](VirtualCellular/context.name.1) 上下文名（用作输出目录名，缺省为 `{field}_{value}`，可由 `load_contexts(names=)` 覆盖）。
+ [context.cells](VirtualCellular/context.cells.1) 上下文的细胞数。
+ [context.release](VirtualCellular/context.release.1) 释放上下文占用的矩阵内存（处理完一个上下文后调用）。
+ [perturbation.info](VirtualCellular/perturbation.info.1) 一次扰动（或一条伪时间轨迹）的摘要。
+ [model.build](VirtualCellular/model.build.1) 由加载好的表达数据装配虚拟细胞模型（纯计算，不写任何文件）。
+ [model.groups](VirtualCellular/model.groups.1) 模型的分组（训练记录名，来自装配时声明的分组列）。
+ [model.save](VirtualCellular/model.save.1) 把模型保存为模型包（纯 IO）。
+ [model.open](VirtualCellular/model.open.1) 打开一个已保存的模型包（纯 IO）。
+ [model.genes](VirtualCellular/model.genes.1) 模型的基因轴。
+ [model.perturbations](VirtualCellular/model.perturbations.1) 模型的伪扰动轴（对比视图 / 分组视图 / 应答分层视图的并集）。
+ [as_perturbation](VirtualCellular/as_perturbation.1) 把模型包装成虚拟扰动实验对象（纯计算，不做任何 IO）。
+ [perturbation.cells](VirtualCellular/perturbation.cells.1) 一次带单细胞矩阵输出的虚拟扰动（默认过表达，可多基因联合、可指定模式与剂量）。
+ [overexpress_genes](VirtualCellular/overexpress_genes.1) 联合过表达（接口只定义了单基因，多基因场景走这个入口）。
+ [perturbation.dose_response](VirtualCellular/perturbation.dose_response.1) 剂量-响应曲线：同一个扰动在一组剂量上各跑一次，返回"剂量 × 基因"的长表。
+ [as_trajectory](VirtualCellular/as_trajectory.1) 一次虚拟扰动的伪时间轨迹（显式松弛层 + 终态约束）。
+ [perturbation.trajectory](VirtualCellular/perturbation.trajectory.1) 伪时间轨迹的长表（直接可画图）：`as_trajectory` 的表格形态。
+ [export.trajectory](VirtualCellular/export.trajectory.1) 导出伪时间轨迹（纯 IO）：均值表 + 单细胞长表 + 末态矩阵。
+ [gpu.enable](VirtualCellular/gpu.enable.1) 启用 CUDA 后端（虚拟扰动合成的 GPU 加速）。
+ [gpu.disable](VirtualCellular/gpu.disable.1) 关闭 CUDA 后端，回到 CPU 求解。
+ [gpu.status](VirtualCellular/gpu.status.1) 当前加速后端的状态摘要（诊断用）。
+ [perturbation.significant](VirtualCellular/perturbation.significant.1) 显著变化的基因（纯查询，无 IO）。
+ [export.de](VirtualCellular/export.de.1) 导出差异表达表（纯 IO）。
+ [export.summary](VirtualCellular/export.summary.1) 导出 Top 变化清单（纯 IO）。
+ [export.cells](VirtualCellular/export.cells.1) 导出单细胞结果矩阵（纯 IO）。
+ [export.context](VirtualCellular/export.context.1) 把上下文对照矩阵本身导出为文件（下游分析需要"未扰动的对照组"）。
