Imports System.IO
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.VirtualCellular.Cuda
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.Analysis.VirtualCellular.IO
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports SMRUCC.genomics.BioSystem
Imports SMRUCC.genomics.BioSystem.Intervention
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner.Contrast
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.[Object]
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal
Imports std = System.Math

''' <summary>
''' VirtualCellular: 基于 CellularAI 的虚拟细胞模型与虚拟扰动实验
''' </summary>
''' <remarks>
''' <para>
''' 模块内的每个 api 只做**一件事**，可以按需组合；计算与文件 IO 严格分离：
''' </para>
''' <list type="table">
''' <item><description><b>数据加载</b>：<c>load_expr</c>（表达矩阵 + 元数据 → <c>ExpressionStream</c>）</description></item>
''' <item><description><b>纯计算</b>：<c>model.build</c>（装配模型，不落盘）、<c>as_perturbation</c>（包装成扰动实验对象）、
''' <c>overexpress_genes</c>（联合过表达）</description></item>
''' <item><description><b>纯 IO</b>：<c>model.save</c> / <c>model.open</c> / <c>export.de</c> / <c>export.summary</c></description></item>
''' <item><description><b>查询</b>：<c>model.genes</c> / <c>model.perturbations</c></description></item>
''' </list>
''' <para>
''' <c>as_perturbation</c> 返回的对象实现了 <see cref="InsilicoPerturbationExperiment"/>，
''' 因此可以直接交给 <c>intervention</c> 包已有的 <c>knockouts</c> / <c>overexpress</c> /
''' <c>knockdown</c> / <c>make_exports</c> 复用，不必在本模块里重复实现扰动与批量导出。
''' </para>
''' </remarks>
<Package("VirtualCellular")>
Public Module virtualCellularTools

    ''' <param name="expr">表达矩阵 CSV（行=基因，列=细胞）</param>
    ''' <param name="meta">细胞元数据 CSV（首列须为 barcode，例如 <c>ID</c>；其余列随意）</param>
    ''' <param name="filter">
    ''' 细胞筛选选择器（字符串向量，全部命中的细胞才保留）；<c>NULL</c> 表示全量。
    ''' 语法见 <c>as_selection</c>：<c>"batch==b1"</c> / <c>"donor!=&lt;missing&gt;"</c> /
    ''' <c>"timepoint in (0h,6h)"</c> / <c>"line~A*"</c>
    ''' </param>
    ''' <param name="group_by">
    ''' 限流抽样的维度列名（任意列）；<c>NULL</c> 表示不分组
    ''' </param>
    ''' <param name="limit">每组最多保留的细胞数；0 表示不限制</param>
    <ExportAPI("load_expr")>
    Public Function LoadExpression(expr As String, meta As CellMetadata,
                                   Optional filter As String() = Nothing,
                                   Optional group_by As String = Nothing,
                                   Optional limit As Integer = 0) As ExpressionStream
        Return ExpressionStream.Load(expr, meta, Selection.ParseAll(filter),
                                     verbose:=True, groupBy:=group_by, limitPerGroup:=limit)
    End Function

    ''' <summary>
    ''' 构造一条通用选择器（<c>字段 + 算子 + 取值</c>）。
    ''' </summary>
    ''' <param name="text">
    ''' 选择器文本：<c>field==value</c>（等值，<c>field:value</c> 等价）、
    ''' <c>field!=value</c>（不等，缺失值视为不等成立）、<c>field in (a,b,c)</c>（集合）、
    ''' <c>field==&lt;missing&gt;</c> / <c>field!=&lt;missing&gt;</c>（该列为空 / 有值）、
    ''' <c>field~IV*</c>（通配，<c>*</c> 任意长度、<c>?</c> 单个字符）
    ''' </param>
    ''' <param name="name">上下文名（用作输出目录名）；缺省派生 <c>{field}_{value}</c></param>
    ''' <remarks>
    ''' 模块<b>不认识任何具体列名</b>：<c>stage</c> / <c>type</c> / <c>donor</c> 只是数据里
    ''' 的普通列，含义完全由脚本决定。选择器文本会原样写进模型清单（<c>reference=</c> /
    ''' <c>filter=</c>），因此训练契约永远可追溯。
    ''' </remarks>
    <ExportAPI("as_selection")>
    <RApiReturn(GetType(Selection))>
    Public Function AsSelection(<RRawVectorArgument(TypeCodes.string)> text As Object,
                                <RRawVectorArgument(TypeCodes.string)>
                                Optional name As Object = Nothing,
                                Optional env As Environment = Nothing) As Object

        Dim text_vec As String() = CLRVector.asCharacter(text)
        Dim name_vec As String() = CLRVector.asCharacter(name)

        If text_vec.TryCount = 1 Then
            Return Selection.Parse(text_vec(0), name_vec.ElementAtOrNull(0))
        ElseIf name_vec.IsNullOrEmpty Then
            Return Selection.ParseAll(text_vec)
        Else
            Return RInternal.debug.stop("invalid data input!", env)
        End If
    End Function

    ''' <summary>构造一对"处理组 vs 对照组"声明。</summary>
    ''' <param name="text">
    ''' <c>"case&gt;control"</c>（两侧都是选择器文本），或
    ''' <c>"name=case;control"</c> 显式命名
    ''' </param>
    <ExportAPI("as_contrast")>
    <RApiReturn(GetType(ContrastSpec))>
    Public Function AsContrast(text As String) As ContrastSpec
        Return ContrastSpec.Parse(text)
    End Function

    ''' <summary>构造装配参数（<c>model.build</c> 的 <c>assembly</c> 实参）。</summary>
    ''' <param name="group_field">把细胞归入一条训练记录的列名（必填）</param>
    ''' <param name="reference">参考对照组的选择器文本（必填，算法不会自己猜哪一组是对照）</param>
    ''' <param name="contrasts">要计算的对比（<c>"case&gt;control"</c> 或 <c>"name=case;control"</c>）</param>
    ''' <param name="response_targets">做表达分层签名的目标基因（为空则不产出 response 视图）</param>
    ''' <param name="min_cells">每组最少细胞数，默认 10</param>
    ''' <param name="quantile">分层比例，默认 0.25（取上/下各 25%）</param>
    ''' <param name="views">视图名三元组 <c>contrast / group / response</c>（默认即这三个名字）</param>
    <ExportAPI("assembly_options")>
    <RApiReturn(GetType(AssemblyOptions))>
    Public Function AssemblyOptionsOf(group_field As String, reference As String,
                                     Optional contrasts As String() = Nothing,
                                     Optional response_targets As String() = Nothing,
                                     Optional min_cells As Integer = 10,
                                     Optional quantile As Double = 0.25,
                                     Optional views As String() = Nothing) As AssemblyOptions

        Dim options As New AssemblyOptions With {
            .GroupField = group_field,
            .Reference = Selection.Parse(reference),
            .Contrasts = ContrastSpec.ParseAll(contrasts),
            .ResponseTargets = If(response_targets, New String() {}),
            .MinCells = If(min_cells > 0, min_cells, 10),
            .StratifyQuantile = If(quantile > 0 AndAlso quantile < 0.5, quantile, 0.25)
        }

        If views IsNot Nothing AndAlso views.Length >= 3 Then
            options.ViewContrast = views(0)
            options.ViewGroup = views(1)
            options.ViewResponse = views(2)
        End If

        Return options
    End Function

    <ExportAPI("as_cellmeta")>
    <RApiReturn(GetType(CellMetadata))>
    Public Function as_cellmeta(<RRawVectorArgument(GetType(SampleInfo))> metadata As Object, Optional env As Environment = Nothing) As Object
        Dim pull As PipeIterator(Of SampleInfo) = pipeline.Stream(Of SampleInfo)(metadata, env)

        If pull.isError Then
            Return pull.getError
        Else
            Return New CellMetadata(pull)
        End If
    End Function

    ''' <summary>
    ''' <b>单趟扫描</b>表达矩阵，抽出多个"细胞上下文"，可直接作为虚拟扰动的对照输入。
    ''' </summary>
    ''' <param name="expr">表达矩阵 CSV（行=基因，列=细胞）</param>
    ''' <param name="meta">细胞元数据 CSV（任意列，选择器自己指名列名）</param>
    ''' <param name="selectors">
    ''' 上下文选择器（字符串向量，每个元素一个上下文），语法见 <c>as_selection</c>：
    ''' <c>"type==normal"</c>（全等）、<c>"timepoint in (0h,6h)"</c>（集合）、
    ''' <c>"stage~IV*"</c>（通配前缀，等价于"期别 IV 及其亚期"这类由脚本定义的语义）
    ''' </param>
    ''' <param name="names">上下文名（与 <paramref name="selectors"/> 等长）；<c>NULL</c> 时自动派生</param>
    ''' <param name="limit">每组最多保留的细胞数；<c>0</c> 表示用该组全部细胞</param>
    ''' <returns><see cref="PerturbContext"/> 数组，顺序与 <paramref name="selectors"/> 一致</returns>
    ''' <remarks>
    ''' <para>
    ''' 数 GB 的矩阵解析一遍是十几分钟，因此这里只扫一次：先把所有分组的细胞取并集建成矩阵，
    ''' 再按行切分（<c>O(nnz)</c>）。返回的上下文各自持有"细胞 × 基因"的 CSR。
    ''' </para>
    ''' <para>
    ''' 上下文名会用于输出目录与合成细胞的 barcode 前缀，缺省按 <c>{field}_{value}</c> 派生
    ''' 并做文件名安全化。
    ''' </para>
    ''' </remarks>
    <ExportAPI("load_contexts")>
    <RApiReturn(GetType(PerturbContext))>
    Public Function LoadContexts(expr As String, meta As CellMetadata, selectors As String(),
                                 Optional names As String() = Nothing,
                                 Optional limit As Integer = 0) As PerturbContext()
        Dim groups As Selection() = Selection.ParseAll(selectors)

        If names IsNot Nothing AndAlso names.Length = groups.Length Then
            For i As Integer = 0 To groups.Length - 1
                If Not String.IsNullOrWhiteSpace(names(i)) Then
                    groups(i).Name = Selection.Sanitize(names(i))
                End If
            Next
        End If

        Return ExpressionStream.LoadContexts(expr, meta, groups, limit, verbose:=True)
    End Function

    ''' <summary>上下文摘要（名称 / 细胞数 / 基因数 / 非零数）。</summary>
    <ExportAPI("context.info")>
    <RApiReturn(GetType(String))>
    Public Function ContextInfo(context As PerturbContext) As String
        If context Is Nothing Then
            Return ""
        End If

        Return context.Info()
    End Function

    ''' <summary>上下文名（用作输出目录名，缺省为 <c>{field}_{value}</c>，可由 <c>load_contexts(names=)</c> 覆盖）。</summary>
    <ExportAPI("context.name")>
    <RApiReturn(GetType(String))>
    Public Function ContextName(context As PerturbContext) As String
        Return If(context?.Name, "")
    End Function

    ''' <summary>上下文的细胞数。</summary>
    <ExportAPI("context.cells")>
    <RApiReturn(GetType(Integer))>
    Public Function ContextCells(context As PerturbContext) As Integer
        Return If(context Is Nothing, 0, context.CellCount)
    End Function

    ''' <summary>释放上下文占用的矩阵内存（处理完一个上下文后调用）。</summary>
    <ExportAPI("context.release")>
    Public Sub ReleaseContext(context As PerturbContext)
        Call context?.Release()
    End Sub

    ''' <summary>
    ''' 一次扰动（或一条伪时间轨迹）的摘要。
    ''' </summary>
    ''' <param name="value">
    ''' <see cref="PerturbationBlock"/>（<c>perturbation.cells</c> 的返回）或
    ''' <see cref="PerturbationTrajectory"/>（<c>as_trajectory</c> 的返回）
    ''' </param>
    <ExportAPI("perturbation.info")>
    <RApiReturn(GetType(String))>
    Public Function PerturbationInfo(value As Object) As String
        If value Is Nothing Then
            Return ""
        End If

        Dim trajectory As PerturbationTrajectory = TryCast(value, PerturbationTrajectory)

        If trajectory IsNot Nothing Then
            Return trajectory.ToString()
        End If

        Dim block As PerturbationBlock = DirectCast(value, PerturbationBlock)

        Return $"{block.Context}/{block.Perturbation}: {block.CellCount} cell x {If(block.Genes, New String() {}).Length} gene, {block.NonZeros} nnz, {block.ElapsedMilliseconds} ms, mode={block.Mode}, dose={block.Dose:0.###}"
    End Function

    ''' <summary>
    ''' 由加载好的表达数据装配虚拟细胞模型（纯计算，不写任何文件）。
    ''' </summary>
    ''' <param name="exp">由 <c>load_expr</c> 得到的表达数据（含对照矩阵与细胞元数据）</param>
    ''' <param name="assembly">
    ''' 装配契约（由 <c>assembly_options</c> 构造）；<b>必填</b>——
    ''' 分组列与参考组必须由调用方声明，算法不做任何推断
    ''' </param>
    ''' <param name="opt">CellularAI 参数；<c>NULL</c> 使用默认值</param>
    ''' <param name="seed">随机种子（写入模型清单，供后续扰动复现）</param>
    ''' <returns>装配好的 <see cref="VirtualCellModel"/>；需要保存时另行调用 <c>model.save</c></returns>
    ''' <remarks>
    ''' <para>
    ''' 装配出来的视图名（<c>contrast</c> / <c>group</c> / <c>response</c>）会同步写进
    ''' <c>opt.Pooling.Views</c>，否则池化阶段按默认的 <c>view_0/view_1</c> 取训练行会一行都取不到。
    ''' </para>
    ''' <para>
    ''' 传入的 <paramref name="opt"/> 会被克隆后修改，调用方对象保持原样。
    ''' </para>
    ''' </remarks>
    <ExportAPI("model.build")>
    <RApiReturn(GetType(VirtualCellModel))>
    Public Function BuildModel(exp As ExpressionStream,
                               Optional assembly As AssemblyOptions = Nothing,
                               Optional opt As CellularAiModel = Nothing,
                               Optional seed As Integer = 0) As VirtualCellModel
        If assembly Is Nothing Then
            Throw New ArgumentException(
                "the assembly options are required: use assembly_options(group_field=..., reference=...) " &
                "to declare how training records are built",
                NameOf(assembly))
        End If

        Dim bundle As SummaryBundle = SummaryAssembly.Build(exp, assembly)
        Dim settings As CellularAiModel = If(opt, CellularAiModel.Default()).Clone()
        Dim views As String() = SummaryAssembly.TrainingViews(bundle)

        If views.Length > 0 Then
            settings.Pooling.Views = views
        End If

        Dim applied As Selection() = If(exp.Filter, New Selection() {})
        Dim filter As String() = applied.Select(Function(s) s.Text).ToArray
        Dim targets As String() = If(assembly.ResponseTargets, New String() {})
        Dim responseView As String = If(targets.Length > 0, assembly.ViewResponse, "")

        Return New VirtualCellModel With {
            .Options = settings,
            .Bundle = bundle,
            .Controls = exp.Controls,
            .Genes = exp.Genes,
            .Cells = exp.Cells,
            .Metadata = exp.Metadata,
            .Manifest = New ModelManifest With {
                .Seed = seed,
                .GroupField = assembly.GroupField,
                .Reference = assembly.Reference.Text,
                .Filter = filter,
                .Groups = bundle.Catalog.CellLines(),
                .PrimaryView = bundle.Catalog.PrimaryView,
                .ResponseView = responseView
            }
        }
    End Function

    ''' <summary>模型的分组（训练记录名，来自装配时声明的分组列）。</summary>
    <ExportAPI("model.groups")>
    <RApiReturn(GetType(String))>
    Public Function ModelGroups(model As VirtualCellModel) As String()
        If model?.Bundle?.Catalog Is Nothing Then
            Return New String() {}
        End If

        Return model.Bundle.Catalog.CellLines()
    End Function

    ''' <summary>把模型保存为模型包（纯 IO）。</summary>
    ''' <param name="output">模型包路径（*.zip）</param>
    <ExportAPI("model.save")>
    <RApiReturn(GetType(String))>
    Public Function SaveModel(model As VirtualCellModel, output As String) As String
        ' 参数名与 System.IO.Path 类同名（VB 不区分大小写），这里显式全限定
        Dim folder As String = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(output))

        If Not String.IsNullOrEmpty(folder) Then
            Call Directory.CreateDirectory(folder)
        End If

        Using stream As Stream = File.Create(output)
            Call model.Save(stream)
        End Using

        Return output
    End Function

    ''' <summary>打开一个已保存的模型包（纯 IO）。</summary>
    ''' <param name="path">模型包路径（*.zip）</param>
    <ExportAPI("model.open")>
    <RApiReturn(GetType(VirtualCellModel))>
    Public Function OpenModel(path As String) As VirtualCellModel
        Using input As Stream = File.OpenRead(path)
            Return VirtualCellModel.Load(input)
        End Using
    End Function

    ''' <summary>模型的基因轴。</summary>
    <ExportAPI("model.genes")>
    <RApiReturn(GetType(String))>
    Public Function ModelGenes(model As VirtualCellModel) As String()
        Return model.Genes
    End Function

    ''' <summary>模型的伪扰动轴（对比视图 / 分组视图 / 应答分层视图的并集）。</summary>
    <ExportAPI("model.perturbations")>
    <RApiReturn(GetType(String))>
    Public Function ModelPerturbations(model As VirtualCellModel) As String()
        Return model.Perturbations
    End Function

    ''' <summary>
    ''' 把模型包装成虚拟扰动实验对象（纯计算，不做任何 IO）。
    ''' </summary>
    ''' <param name="model">由 <c>model.build</c> 或 <c>model.open</c> 得到的模型</param>
    ''' <param name="cells">默认合成细胞数；<c>intervention</c> 包的 api 未显式指定时使用</param>
    ''' <param name="seed">随机种子</param>
    ''' <param name="threads">合成内核的并行度；<c>0</c>（默认）用满所有核心，<c>1</c> 为串行</param>
    ''' <param name="context">
    ''' 可选的单细胞上下文（由 <c>load_contexts</c> 得到）：用它替换模型自带的对照细胞，
    ''' 即"在另一组细胞的背景下做同一个扰动"。<c>NULL</c> 表示沿用模型对照。
    ''' </param>
    ''' <param name="dose">
    ''' 默认剂量（靶基因幅度与下游响应的乘性缩放系数）。
    ''' <c>1</c>（默认）等价于"固定的默认强度"，<c>0</c> 表示不扰动，大于 <c>1</c> 为超生理；
    ''' 之后可被 <c>perturbation.cells(dose = ...)</c> 单次覆盖。
    ''' </param>
    ''' <returns>
    ''' 实现了 <see cref="InsilicoPerturbationExperiment"/> 的 <see cref="CellularAIPerturbation"/>，
    ''' 可直接传给 <c>intervention::overexpress</c> / <c>knockouts</c> / <c>knockdown</c>。
    ''' </returns>
    <ExportAPI("as_perturbation")>
    <RApiReturn(GetType(CellularAIPerturbation))>
    Public Function AsPerturbation(model As VirtualCellModel,
                                   Optional cells As Integer = 1200,
                                   Optional seed As Integer = 0,
                                   Optional threads As Integer = 0,
                                   Optional context As PerturbContext = Nothing,
                                   Optional dose As Double = 1.0) As CellularAIPerturbation
        Dim experiment As New CellularAIPerturbation(model, seed) With {
            .DefaultCells = If(cells > 0, cells, 1200),
            .MaxDegreeOfParallelism = If(threads > 0, threads, 0),
            .DefaultDose = If(dose >= 0.0, dose, 1.0)
        }

        If context IsNot Nothing Then
            Call experiment.SetContext(context)
        End If

        Return experiment
    End Function

    ''' <summary>
    ''' 一次带单细胞矩阵输出的虚拟扰动（默认过表达，可多基因联合、可指定模式与剂量）。
    ''' </summary>
    ''' <param name="experiment">由 <c>as_perturbation</c> 得到的实验对象（可带上下文）</param>
    ''' <param name="genes">目标基因</param>
    ''' <param name="cells">合成细胞数；<c>0</c> 表示用实验对象的默认值（1200）</param>
    ''' <param name="mode">
    ''' 干预模式：<c>"overexpression"</c>（默认）/ <c>"knockdown"</c> / <c>"knockout"</c> / <c>"custom"</c>
    ''' </param>
    ''' <param name="dose">
    ''' 剂量（乘性缩放系数）；缺省（<c>NA</c>）时使用 <c>as_perturbation(dose = ...)</c> 设的默认值
    ''' </param>
    ''' <returns>同时包含单细胞计数矩阵与差异表达汇总的 <see cref="PerturbationBlock"/></returns>
    ''' <code>
    ''' let pert = VirtualCellular::as_perturbation(model, cells = 300);
    ''' let block = VirtualCellular::perturbation.cells(pert, c("CD3D", "MS4A1"), dose = 2);
    ''' print(VirtualCellular::perturbation.info(block));
    ''' </code>
    <ExportAPI("perturbation.cells")>
    <RApiReturn(GetType(PerturbationBlock))>
    Public Function PerturbationCells(experiment As CellularAIPerturbation, genes As String(),
                                      Optional cells As Integer = 0,
                                      Optional mode As String = "overexpression",
                                      Optional dose As Double = Double.NaN) As PerturbationBlock
        Dim targets As String() = If(genes, New String() {})
        Dim setting As InterventionMode = ParseMode(mode)

        If Double.IsNaN(dose) Then
            Return experiment.RunBlock(targets, setting, cells)
        End If

        Return experiment.RunBlock(targets, setting, cells, dose)
    End Function

    ''' <summary>
    ''' 联合过表达（接口只定义了单基因，多基因场景走这个入口）。
    ''' </summary>
    ''' <param name="experiment">由 <c>as_perturbation</c> 得到的实验对象</param>
    ''' <param name="genes">同时过表达的基因集合</param>
    ''' <param name="cells">合成细胞数；0 表示使用实验对象的默认值</param>
    <ExportAPI("overexpress_genes")>
    <RApiReturn(GetType(InterventionResult))>
    Public Function OverexpressGenes(experiment As CellularAIPerturbation, genes As String(),
                                     Optional cells As Integer = 0) As InterventionResult
        Return experiment.OverexpressGenes(If(genes, New String() {}), cells)
    End Function

    ''' <summary>
    ''' 剂量-响应曲线：同一个扰动在一组剂量上各跑一次，返回"剂量 × 基因"的长表。
    ''' </summary>
    ''' <param name="experiment">由 <c>as_perturbation</c> 得到的实验对象</param>
    ''' <param name="genes">目标基因</param>
    ''' <param name="doses">
    ''' 剂量网格；<c>NULL</c> 时取 <c>c(0, 0.25, 0.5, 1, 2)</c>
    ''' （<c>0</c> = 无扰动、<c>1</c> = 默认强度、<c>2</c> = 超生理）
    ''' </param>
    ''' <param name="cells">每次合成的细胞数；<c>0</c> 表示用实验对象的默认值</param>
    ''' <param name="mode">干预模式</param>
    ''' <param name="top">只返回 |z| 最大的前多少个基因（按最大剂量处的 |z| 排名）；<c>0</c> 表示全部</param>
    ''' <param name="env">R# 运行时环境（用于报错）</param>
    ''' <returns>
    ''' 长表 <c>dose</c> / <c>gene</c> / <c>fold_change</c> / <c>percent_change</c> / <c>z_score</c> / <c>significant</c>
    ''' </returns>
    ''' <remarks>
    ''' <para>
    ''' 每个剂量都是一次<b>完整的</b>扰动（含细胞合成），因此耗时 = 剂量点数 × 单次扰动。
    ''' 想要"只算均值、不要细胞"的快速扫描时，请把 <paramref name="cells"/> 调到较小值。
    ''' </para>
    ''' <para>
    ''' <c>dose = 0</c> 时靶基因幅度与下游响应都为 0，结果应当接近"无扰动"，
    ''' 因此同一基因的 <c>|fold_change|</c> 会随剂量单调上升——这正是剂量-响应曲线的判读依据。
    ''' </para>
    ''' </remarks>
    ''' <code>
    ''' let pert = VirtualCellular::as_perturbation(model, cells = 300);
    ''' let curve = VirtualCellular::perturbation.dose_response(pert, "CD3D", top = 20);
    ''' write.csv(curve, file = "dose_response.csv");
    ''' </code>
    <ExportAPI("perturbation.dose_response")>
    <RApiReturn(GetType(dataframe))>
    Public Function PerturbationDoseResponse(experiment As CellularAIPerturbation, genes As String(),
                                             Optional doses As Double() = Nothing,
                                             Optional cells As Integer = 0,
                                             Optional mode As String = "overexpression",
                                             Optional top As Integer = 50,
                                             Optional env As Environment = Nothing) As Object
        If experiment Is Nothing Then
            Return RInternal.debug.stop("a perturbation experiment is required: use as_perturbation(model)", env)
        End If

        Dim grid As Double() = If(doses IsNot Nothing AndAlso doses.Length > 0,
                                  doses,
                                  New Double() {0.0, 0.25, 0.5, 1.0, 2.0})
        Dim setting As InterventionMode

        Try
            setting = ParseMode(mode)
        Catch ex As Exception
            Return RInternal.debug.stop(ex.Message, env)
        End Try

        Dim targets As String() = If(genes, New String() {})
        Dim n As Integer = grid.Length
        Dim folds As Double()() = New Double(n - 1)() {}
        Dim percents As Double()() = New Double(n - 1)() {}
        Dim zscores As Double()() = New Double(n - 1)() {}
        Dim significant As Boolean()() = New Boolean(n - 1)() {}
        Dim axis As String() = Nothing

        For i As Integer = 0 To n - 1
            If Double.IsNaN(grid(i)) OrElse Double.IsInfinity(grid(i)) OrElse grid(i) < 0.0 Then
                Return RInternal.debug.stop(
                    $"dose #{i + 1} is invalid ({grid(i)}); doses must be finite and non-negative", env)
            End If

            Dim detail As InterventionResult

            Try
                detail = experiment.Run(targets, setting, cells, grid(i))
            Catch ex As Exception
                Return RInternal.debug.stop($"dose {grid(i)}: {ex.Message}", env)
            End Try

            If detail Is Nothing OrElse detail.FoldChanges Is Nothing Then
                Return RInternal.debug.stop("the perturbation produced no differential expression table", env)
            End If

            If axis Is Nothing Then
                axis = detail.GeneNames
            End If

            folds(i) = detail.FoldChanges
            percents(i) = detail.PercentChanges
            zscores(i) = detail.ZScores
            significant(i) = detail.IsSignificant
        Next

        Dim picked As Integer() = TopByMaxZ(zscores, If(axis, New String() {}).Length, top)

        Return DoseTable(grid, axis, picked, folds, percents, zscores, significant)
    End Function

    ''' <summary>
    ''' 一次虚拟扰动的伪时间轨迹（显式松弛层 + 终态约束）。
    ''' </summary>
    ''' <param name="experiment">由 <c>as_perturbation</c> 得到的实验对象</param>
    ''' <param name="genes">目标基因</param>
    ''' <param name="cells">合成细胞数（<b>只合成末态一次</b>）；<c>0</c> 表示用实验对象的默认值</param>
    ''' <param name="mode">干预模式</param>
    ''' <param name="dose">剂量；缺省（<c>NA</c>）时用 <c>as_perturbation(dose = ...)</c> 的默认值</param>
    ''' <param name="steps">松弛迭代步数；<c>0</c> 表示用对象默认值（20）</param>
    ''' <param name="omega">阻尼系数 ω（<c>(0, 1]</c>）；<c>0</c> 表示用对象默认值（0.35）</param>
    ''' <param name="tolerance">收敛容差；<c>0</c> 表示用对象默认值（1e-3）</param>
    ''' <param name="top">带单细胞样本向量的焦点基因数（目标基因之外按末态 |FC| 排名）</param>
    ''' <param name="env">R# 运行时环境（用于报错）</param>
    ''' <returns>
    ''' <see cref="PerturbationTrajectory"/>：逐步均值 <c>MeanZ</c>、残差、收敛信息、
    ''' 焦点基因的样本向量、末态单细胞矩阵，以及已填好 <c>DynamicTrajectory</c> 的结果对象
    ''' </returns>
    ''' <remarks>
    ''' <para>
    ''' 迭代式子是 <c>x(t+1) = x(t) + ω·(f(W·x(t)+b) − x(t))</c>：<c>W</c> 由模型的应答分层面板
    ''' 投影而来，偏置 <c>b</c> 由终态目标反解，因此 CellularAI 的<b>合成终态严格是不动点</b>
    ''' （<c>t = steps</c> 的轨迹与真正合成出来的细胞一致）。
    ''' </para>
    ''' <para>
    ''' 用 <c>export.trajectory</c> 把它落成 <c>trajectory.mean.csv</c> /
    ''' <c>trajectory.samples.csv</c> / <c>terminal/</c>；用
    ''' <c>perturbation.trajectory</c> 直接拿长表。
    ''' </para>
    ''' </remarks>
    ''' <code>
    ''' let pert = VirtualCellular::as_perturbation(model, cells = 300);
    ''' let traj = VirtualCellular::as_trajectory(pert, "CD3D", steps = 30, omega = 0.4);
    ''' print(traj);
    ''' VirtualCellular::export.trajectory(traj, "./result/traj_CD3D", samples = FALSE);
    ''' </code>
    <ExportAPI("as_trajectory")>
    <RApiReturn(GetType(PerturbationTrajectory))>
    Public Function AsTrajectory(experiment As CellularAIPerturbation, genes As String(),
                                 Optional cells As Integer = 0,
                                 Optional mode As String = "overexpression",
                                 Optional dose As Double = Double.NaN,
                                 Optional steps As Integer = 0,
                                 Optional omega As Double = 0.0,
                                 Optional tolerance As Double = 0.0,
                                 Optional top As Integer = 100,
                                 Optional env As Environment = Nothing) As Object
        If experiment Is Nothing Then
            Return RInternal.debug.stop("a perturbation experiment is required: use as_perturbation(model)", env)
        End If

        Try
            Return experiment.RunTrajectory(If(genes, New String() {}), ParseMode(mode), cells,
                                            dose, steps, omega, tolerance, top)
        Catch ex As Exception
            Return RInternal.debug.stop(ex.Message, env)
        End Try
    End Function

    ''' <summary>
    ''' 伪时间轨迹的长表（直接可画图）：<c>as_trajectory</c> 的表格形态。
    ''' </summary>
    ''' <param name="experiment">由 <c>as_perturbation</c> 得到的实验对象</param>
    ''' <param name="genes">目标基因</param>
    ''' <param name="cells">合成细胞数；<c>0</c> 表示用实验对象的默认值</param>
    ''' <param name="mode">干预模式</param>
    ''' <param name="dose">剂量；缺省（<c>NA</c>）时用实验对象的默认值</param>
    ''' <param name="steps">松弛迭代步数；<c>0</c> 表示用对象默认值</param>
    ''' <param name="omega">阻尼系数；<c>0</c> 表示用对象默认值</param>
    ''' <param name="tolerance">收敛容差；<c>0</c> 表示用对象默认值</param>
    ''' <param name="top">焦点基因数</param>
    ''' <param name="env">R# 运行时环境（用于报错）</param>
    ''' <returns>
    ''' 长表 <c>step</c> / <c>pseudo_time</c> / <c>gene</c> / <c>log2_z</c> / <c>mean_cpm</c> /
    ''' <c>residual</c> / <c>is_target</c>
    ''' </returns>
    ''' <code>
    ''' let curve = VirtualCellular::perturbation.trajectory(pert, "CD3D", top = 30);
    ''' </code>
    <ExportAPI("perturbation.trajectory")>
    <RApiReturn(GetType(dataframe))>
    Public Function PerturbationTrajectoryTable(experiment As CellularAIPerturbation, genes As String(),
                                                Optional cells As Integer = 0,
                                                Optional mode As String = "overexpression",
                                                Optional dose As Double = Double.NaN,
                                                Optional steps As Integer = 0,
                                                Optional omega As Double = 0.0,
                                                Optional tolerance As Double = 0.0,
                                                Optional top As Integer = 100,
                                                Optional env As Environment = Nothing) As Object
        Dim result As Object = AsTrajectory(experiment, genes, cells, mode, dose, steps, omega, tolerance, top, env)
        Dim trajectory As PerturbationTrajectory = TryCast(result, PerturbationTrajectory)

        If trajectory Is Nothing Then
            ' 已经是 R# 的错误对象，原样传回去
            Return result
        End If

        Return TrajectoryTable(trajectory)
    End Function

    ''' <summary>
    ''' 导出伪时间轨迹（纯 IO）：均值表 + 单细胞长表 + 末态矩阵。
    ''' </summary>
    ''' <param name="trajectory">由 <c>as_trajectory</c> 得到的轨迹对象</param>
    ''' <param name="folder">输出目录（不存在会自动创建）</param>
    ''' <param name="format">末态矩阵格式：<c>"mtx"</c>（默认）或 <c>"csv"</c></param>
    ''' <param name="samples">
    ''' 是否写 <c>trajectory.samples.csv</c>；行数 = <c>(steps+1) × 焦点基因数 × 细胞数</c>，
    ''' 只要均值曲线时设成 <c>FALSE</c>
    ''' </param>
    ''' <returns>输出目录</returns>
    <ExportAPI("export.trajectory")>
    <RApiReturn(GetType(String))>
    Public Function ExportTrajectory(trajectory As PerturbationTrajectory, folder As String,
                                     Optional format As String = "mtx",
                                     Optional samples As Boolean = True) As String
        If trajectory Is Nothing Then
            Throw New ArgumentNullException(NameOf(trajectory))
        End If

        Return SMRUCC.genomics.Analysis.VirtualCellular.IO.TrajectoryExporter.Write(
            trajectory, folder, format, samples)
    End Function

    ''' <summary>
    ''' 启用 CUDA 后端（虚拟扰动合成的 GPU 加速）。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 成功时会把 GPU 后端注册到 <c>SynthesisBackend</c>，之后的 <c>as_perturbation</c> /
    ''' <c>overexpress</c> 自动走设备；失败（没有驱动、没有 NVRTC、内核编译失败、
    ''' 显存不足……）时返回 <c>FALSE</c> 并<b>静默回退 CPU</b>，请用 <c>gpu.status()</c> 查原因。
    ''' </para>
    ''' <para>
    ''' 默认<b>不启用</b>：CPU 路径已经用满多核，GPU 只在"合成规模很大且驱动/工具链齐全"时才有额外收益。
    ''' </para>
    ''' </remarks>
    ''' <param name="device">设备序号，默认 0</param>
    ''' <param name="nvrtc">可选的 NVRTC 目录（默认自动探测）</param>
    ''' <param name="image">可选的预编译镜像（*.cubin）路径，跳过 NVRTC 编译</param>
    ''' <param name="min_cells">
    ''' 盈亏平衡的"每基因合成细胞数"（默认 512）：小于它时整批交回 CPU，
    ''' 因为设备往返的开销会盖过内层计算收益。传 1 可强制走设备做对比。
    ''' </param>
    <ExportAPI("gpu.enable")>
    <RApiReturn(GetType(Boolean))>
    Public Function EnableGpu(Optional device As Integer = 0,
                              Optional nvrtc As String = Nothing,
                              Optional image As String = Nothing,
                              Optional min_cells As Integer = 0) As Boolean
        Return CudaSynthesis.Enable(device, nvrtc, image, min_cells)
    End Function

    ''' <summary>关闭 CUDA 后端，回到 CPU 求解。</summary>
    <ExportAPI("gpu.disable")>
    Public Sub DisableGpu()
        Call CudaSynthesis.Disable()
    End Sub

    ''' <summary>当前加速后端的状态摘要（诊断用）。</summary>
    <ExportAPI("gpu.status")>
    <RApiReturn(GetType(String))>
    Public Function GpuStatus() As String
        Return CudaSynthesis.Describe()
    End Function

    ''' <summary>显著变化的基因（纯查询，无 IO）。</summary>
    ''' <param name="result">一次扰动结果（<see cref="InterventionResult"/> 或 <see cref="PerturbationBlock"/>）</param>
    <ExportAPI("perturbation.significant")>
    <RApiReturn(GetType(String))>
    Public Function SignificantGenes(result As Object) As String()
        Dim detail As InterventionResult = AsResult(result)

        If detail Is Nothing OrElse detail.GeneNames Is Nothing OrElse detail.IsSignificant Is Nothing Then
            Return New String() {}
        End If

        Dim genes As New List(Of String)

        For i As Integer = 0 To detail.GeneNames.Length - 1
            If detail.IsSignificant(i) Then
                Call genes.Add(detail.GeneNames(i))
            End If
        Next

        Return genes.ToArray
    End Function

    ''' <summary>导出差异表达表（纯 IO）。</summary>
    ''' <param name="result">一次扰动结果（<see cref="InterventionResult"/> 或 <see cref="PerturbationBlock"/>）</param>
    ''' <param name="path">输出 CSV 路径</param>
    <ExportAPI("export.de")>
    <RApiReturn(GetType(String))>
    Public Function ExportDe(result As Object, path As String) As String
        Call EnsureFolder(path)
        Call ResultExporter.WriteDe(AsResult(result), path)

        Return path
    End Function

    ''' <summary>导出 Top 变化清单（纯 IO）。</summary>
    ''' <param name="result">一次扰动结果（<see cref="InterventionResult"/> 或 <see cref="PerturbationBlock"/>）</param>
    ''' <param name="path">输出 CSV 路径</param>
    ''' <param name="top_n">导出前多少个基因，默认 200</param>
    <ExportAPI("export.summary")>
    <RApiReturn(GetType(String))>
    Public Function ExportSummary(result As Object, path As String,
                                  Optional top_n As Integer = 200) As String
        Call EnsureFolder(path)
        Call ResultExporter.WriteSummary(AsResult(result), path, top_n)

        Return path
    End Function

    ''' <summary>
    ''' 导出单细胞结果矩阵（纯 IO）。
    ''' </summary>
    ''' <param name="block">由 <c>perturbation.cells</c> 得到的扰动块</param>
    ''' <param name="folder">输出目录</param>
    ''' <param name="format">
    ''' <c>"mtx"</c>（默认，MatrixMarket 三件套：<c>matrix.mtx</c> + <c>barcodes.tsv</c> + <c>genes.tsv</c>）
    ''' 或 <c>"csv"</c>（基因 × 细胞的稠密表）
    ''' </param>
    <ExportAPI("export.cells")>
    <RApiReturn(GetType(String))>
    Public Function ExportCells(block As PerturbationBlock, folder As String, Optional format As String = "mtx") As String
        Call Directory.CreateDirectory(folder)

        Return CellMatrixExporter.Write(block, folder, format)
    End Function

    ''' <summary>
    ''' 把上下文对照矩阵本身导出为文件（下游分析需要"未扰动的对照组"）。
    ''' </summary>
    ''' <param name="context">由 <c>load_contexts</c> 得到的上下文</param>
    ''' <param name="folder">输出目录</param>
    ''' <param name="format"><c>"mtx"</c>（默认，稀疏三件套）或 <c>"csv"</c>（基因 × 细胞稠密表）</param>
    ''' <remarks>
    ''' 导出的是<b>该上下文自己的基因轴与细胞轴</b>（不是对齐到模型轴之后的版本），
    ''' 因此行名/列名与原始 <c>expression.csv</c> 完全对应。
    ''' 上下文比较大时（例如健康组 4.2 万细胞）会走流式写出，几秒钟到一两分钟。
    ''' 已被 <c>context.release</c> 释放的上下文无法再导出，会直接报错。
    ''' </remarks>
    <ExportAPI("export.context")>
    <RApiReturn(GetType(String))>
    Public Function ExportContext(context As PerturbContext, folder As String, Optional format As String = "mtx") As String
        If context Is Nothing Then
            Throw New ArgumentNullException(NameOf(context))
        End If
        If context.Counts Is Nothing Then
            Throw New InvalidOperationException(
                $"the context '{context.Name}' has been released; reload it before exporting")
        End If

        Return CellMatrixExporter.WriteMatrix(context.Counts, context.Genes, context.Cells, folder, format)
    End Function

    ''' <summary>把 R# 侧的字符串模式解析成 <see cref="InterventionMode"/>（大小写不敏感，支持常用缩写）。</summary>
    Private Function ParseMode(mode As String) As InterventionMode
        Select Case If(mode, "").Trim().ToLowerInvariant()
            Case "", "overexpression", "overexpress", "oe"
                Return InterventionMode.Overexpression
            Case "knockdown", "kd"
                Return InterventionMode.Knockdown
            Case "knockout", "ko"
                Return InterventionMode.Knockout
            Case "custom"
                Return InterventionMode.Custom
            Case Else
                Throw New ArgumentException(
                    $"unknown intervention mode '{mode}': use overexpression / knockdown / knockout / custom")
        End Select
    End Function

    ''' <summary>按"各剂量下 |z| 的最大值"排名，取前 <paramref name="top"/> 个基因下标（<c>top ≤ 0</c> 取全部）。</summary>
    Private Function TopByMaxZ(zscores As Double()(), n As Integer, top As Integer) As Integer()
        Dim ranked As New List(Of (Index As Integer, Score As Double))

        For g As Integer = 0 To n - 1
            Dim score As Double = 0.0

            For i As Integer = 0 To zscores.Length - 1
                Dim value As Double() = zscores(i)

                If value IsNot Nothing AndAlso g < value.Length Then
                    Dim weight As Double = std.Abs(value(g))

                    If weight > score Then
                        score = weight
                    End If
                End If
            Next

            Call ranked.Add((g, score))
        Next

        Call ranked.Sort(Function(a, b) b.Score.CompareTo(a.Score))

        Dim count As Integer = If(top > 0 AndAlso top < ranked.Count, top, ranked.Count)
        Dim picked(count - 1) As Integer

        For i As Integer = 0 To count - 1
            picked(i) = ranked(i).Index
        Next

        Return picked
    End Function

    ''' <summary>剂量-响应 → 长表 <c>dose / gene / fold_change / percent_change / z_score / significant</c>。</summary>
    Private Function DoseTable(doses As Double(), axis As String(), picked As Integer(),
                               folds As Double()(), percents As Double()(), zscores As Double()(),
                               significant As Boolean()()) As dataframe
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
        Dim names As String() = If(axis, New String() {})
        Dim count As Integer = doses.Length * picked.Length
        Dim doseColumn(count - 1) As Double
        Dim geneColumn(count - 1) As String
        Dim foldColumn(count - 1) As Double
        Dim percentColumn(count - 1) As Double
        Dim zColumn(count - 1) As Double
        Dim significantColumn(count - 1) As Boolean
        Dim cursor As Integer = 0

        For i As Integer = 0 To doses.Length - 1
            Dim flags As Boolean() = If(significant(i), New Boolean() {})

            For Each at As Integer In picked
                doseColumn(cursor) = doses(i)
                geneColumn(cursor) = If(at < names.Length, names(at), CStr(at))
                foldColumn(cursor) = value(folds(i), at)
                percentColumn(cursor) = value(percents(i), at)
                zColumn(cursor) = value(zscores(i), at)
                significantColumn(cursor) = at < flags.Length AndAlso flags(at)
                cursor += 1
            Next
        Next

        Call table.add("dose", doseColumn)
        Call table.add("gene", geneColumn)
        Call table.add("fold_change", foldColumn)
        Call table.add("percent_change", percentColumn)
        Call table.add("z_score", zColumn)
        Call table.add("significant", significantColumn)

        Return table
    End Function

    ''' <summary>轨迹 → 长表 <c>step / pseudo_time / gene / log2_z / mean_cpm / residual / is_target</c>。</summary>
    Private Function TrajectoryTable(trajectory As PerturbationTrajectory) As dataframe
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
        Dim focus As Integer() = If(trajectory.FocusGenes, New Integer() {})
        Dim genes As String() = If(trajectory.Genes, New String() {})
        Dim steps As Integer = trajectory.Steps
        Dim count As Integer = (steps + 1) * focus.Length
        Dim targets As New HashSet(Of String)(If(trajectory.Targets, New String() {}), StringComparer.OrdinalIgnoreCase)
        Dim stepColumn(count - 1) As Integer
        Dim timeColumn(count - 1) As Double
        Dim geneColumn(count - 1) As String
        Dim zColumn(count - 1) As Double
        Dim cpmColumn(count - 1) As Double
        Dim residualColumn(count - 1) As Double
        Dim targetColumn(count - 1) As Boolean
        Dim cursor As Integer = 0

        For t As Integer = 0 To steps
            Dim residual As Double = 0.0

            If trajectory.Residual IsNot Nothing AndAlso t < trajectory.Residual.Length Then
                residual = trajectory.Residual(t)
            End If

            For Each at As Integer In focus
                stepColumn(cursor) = t
                timeColumn(cursor) = trajectory.PseudoTime(t)
                geneColumn(cursor) = If(at < genes.Length, genes(at), CStr(at))
                zColumn(cursor) = trajectory.MeanZ(t, at)
                cpmColumn(cursor) = trajectory.MeanCpm(t, at)
                residualColumn(cursor) = residual
                targetColumn(cursor) = at < genes.Length AndAlso targets.Contains(If(genes(at), ""))
                cursor += 1
            Next
        Next

        Call table.add("step", stepColumn)
        Call table.add("pseudo_time", timeColumn)
        Call table.add("gene", geneColumn)
        Call table.add("log2_z", zColumn)
        Call table.add("mean_cpm", cpmColumn)
        Call table.add("residual", residualColumn)
        Call table.add("is_target", targetColumn)

        Return table
    End Function

    Private Function value(data As Double(), at As Integer) As Double
        If data Is Nothing OrElse at < 0 OrElse at >= data.Length Then
            Return Double.NaN
        End If

        Return data(at)
    End Function

    ''' <summary>把 <see cref="InterventionResult"/> 或 <see cref="PerturbationBlock"/> 统一成前者。</summary>
    Private Function AsResult(value As Object) As InterventionResult
        If value Is Nothing Then
            Return Nothing
        End If

        Dim block As PerturbationBlock = TryCast(value, PerturbationBlock)

        If block IsNot Nothing Then
            Return block.Result
        End If

        Return DirectCast(value, InterventionResult)
    End Function

    Private Sub EnsureFolder(path As String)
        Dim folder As String = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))

        If Not String.IsNullOrEmpty(folder) Then
            Call Directory.CreateDirectory(folder)
        End If
    End Sub

End Module
