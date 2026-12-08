#Region "Microsoft.VisualBasic::f3c68c65e73bb125467a17377d2abb14, R#\metagenomics_kit\metaTraits.vb"

' Author:
' 
'       asuka (amethyst.asuka@gcmodeller.org)
'       xie (genetics@smrucc.org)
'       xieguigang (xie.guigang@live.com)
' 
' Copyright (c) 2018 GPL3 Licensed
' 
' 
' GNU GENERAL PUBLIC LICENSE (GPL3)
' 
' 
' This program is free software: you can redistribute it and/or modify
' it under the terms of the GNU General Public License as published by
' the Free Software Foundation, either version 3 of the License, or
' (at your option) any later version.
' 
' This program is distributed in the hope that it will be useful,
' but WITHOUT ANY WARRANTY; without even the implied warranty of
' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
' GNU General Public License for more details.
' 
' You should have received a copy of the GNU General Public License
' along with this program. If not, see <http://www.gnu.org/licenses/>.



' /********************************************************************************/

' Summaries:


' Code Statistics:

'   Total Lines: 108
'    Code Lines: 89 (82.41%)
' Comment Lines: 2 (1.85%)
'    - Xml Docs: 0.00%
' 
'   Blank Lines: 17 (15.74%)
'     File Size: 5.44 KB


' Module metaTraitsTool
' 
'     Function: load_metatraits, load_traitModels, make_predicts, phenotype_features, result_table
' 
'     Sub: Main
' 
' /********************************************************************************/

#End Region

Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Data.Framework
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.MachineLearning.SVM
Imports Microsoft.VisualBasic.MIME.application.json
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports Microsoft.VisualBasic.Serialization.JSON
Imports SMRUCC.genomics.Analysis.metaTraits
Imports SMRUCC.genomics.Analysis.metaTraits.CrossFeed
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules
Imports SMRUCC.genomics.ProteinModel
Imports SMRUCC.Rsharp
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.[Object]
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization
Imports rdataframe = SMRUCC.Rsharp.Runtime.Internal.Object.dataframe
Imports REnv = SMRUCC.Rsharp.Runtime
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' toolkit for the microbial phenotype (Traitar) svm models
''' </summary>
''' <remarks>
''' 该工具集把生物表型的 SVM 训练与预测管线暴露给 R# 环境：
''' 
''' 1. 通过 R# 函数 ``load.phenotype_traits`` 读取表型定义表，
'''    每一种表型按照其数据类型（boolean / categorical / numeric）对应一个
'''    SVM 模型实例（C_SVC 或者 EPSILON_SVR）；
''' 2. 通过 R# 函数 ``pfam.embedding`` 把各微生物基因组所预测的蛋白质组
'''    Pfam 结构域组成嵌入为 per-genome 归一化的特征向量；
''' 3. 通过 R# 函数 ``train.phenotype_models`` 训练出全部表型的模型，
'''    并通过 ``save.trait_models`` 落盘为 json 模型仓库；
''' 4. 通过 R# 函数 ``make_predicts`` 使用模型仓库预测新基因组的全部表型。
''' </remarks>
<Package("metaTraits", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
<RTypeExport("phenotype_trait", GetType(PhenotypeTrait))>
<RTypeExport("trait_annotation", GetType(TraitAnnotation))>
<RTypeExport("pfam_embedding", GetType(PfamEmbedding))>
<RTypeExport("trait_training_set", GetType(TraitTrainingSet))>
<RTypeExport("trait_models", GetType(ModelLoader))>
<RTypeExport("trait_prediction", GetType(TraitPrediction))>
<RTypeExport("trait_report", GetType(ReportJSON))>
<RTypeExport("crossfeed_network", GetType(CrossFeedNetwork))>
<RTypeExport("crossfeed_edge", GetType(CrossFeedEdge))>
Module metaTraitsTool

    Public Sub Main()
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(ReportJSON()), AddressOf result_table)
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(TraitPrediction()), AddressOf prediction_table)
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(CrossFeedNetwork), AddressOf network_edges)
        Call RInternal.ConsolePrinter.AttachConsoleFormatter(Of ModelLoader)(AddressOf printModelRepo)
        Call RInternal.ConsolePrinter.AttachConsoleFormatter(Of PfamEmbedding)(AddressOf printEmbedding)
        Call RInternal.ConsolePrinter.AttachConsoleFormatter(Of CrossFeedNetwork)(AddressOf printCrossFeed)
    End Sub

    Private Function printModelRepo(models As ModelLoader) As String
        Return models.ToString
    End Function

    Private Function printEmbedding(embedding As PfamEmbedding) As String
        Return embedding.ToString
    End Function

    <RGenericOverloads("as.data.frame")>
    Public Function result_table(result As ReportJSON(), args As list, env As Environment) As rdataframe
        Dim df As New rdataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = result.Select(Function(a) a.phenotypeId).ToArray
        }

        Call df.add(NameOf(ReportJSON.accession), From r As ReportJSON In result Select r.accession)
        Call df.add(NameOf(ReportJSON.category), From r As ReportJSON In result Select r.category)
        Call df.add(NameOf(ReportJSON.data_type), From r As ReportJSON In result Select r.data_type)
        Call df.add(NameOf(ReportJSON.unit), From r As ReportJSON In result Select r.unit)
        Call df.add(NameOf(ReportJSON.predict), From r As ReportJSON In result Select r.predict)
        Call df.add(NameOf(ReportJSON.confidence), From r As ReportJSON In result Select r.confidence)
        Call df.add(NameOf(ReportJSON.score), From r As ReportJSON In result Select r.score)
        Call df.add(NameOf(ReportJSON.status), From r As ReportJSON In result Select r.status)
        Call df.add(NameOf(ReportJSON.cvScore), From r As ReportJSON In result Select r.cvScore)
        Call df.add(NameOf(ReportJSON.sampleCount), From r As ReportJSON In result Select r.sampleCount)
        Call df.add(NameOf(ReportJSON.votes), From r As ReportJSON In result Select r.votes.SafeQuery.JoinBy("; "))
        Call df.add("keys", From r As ReportJSON
                            In result
                            Select r.KeyFeatures _
                                .SafeQuery _
                                .Select(Function(k) k.PfamId) _
                                .JoinBy(", "))
        Return df
    End Function

    <RGenericOverloads("as.data.frame")>
    Public Function prediction_table(predicts As TraitPrediction(), args As list, env As Environment) As rdataframe
        Dim df As New rdataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = predicts.Select(Function(a) a.trait_name).ToArray
        }

        Call df.add(NameOf(TraitPrediction.data_type), From r In predicts Select r.data_type)
        Call df.add(NameOf(TraitPrediction.unit), From r In predicts Select r.unit)
        Call df.add(NameOf(TraitPrediction.group_1), From r In predicts Select r.group_1)
        Call df.add(NameOf(TraitPrediction.group_2), From r In predicts Select r.group_2)
        Call df.add(NameOf(TraitPrediction.predict), From r In predicts Select r.predict)
        Call df.add(NameOf(TraitPrediction.value), From r In predicts Select r.value)
        Call df.add(NameOf(TraitPrediction.score), From r In predicts Select r.score)
        Call df.add(NameOf(TraitPrediction.confidence), From r In predicts Select r.confidence)
        Call df.add(NameOf(TraitPrediction.status), From r In predicts Select r.status)

        Return df
    End Function

    ''' <summary>
    ''' 读取表型标注数据并按物种组织为表型谱
    ''' </summary>
    ''' <param name="file">ncbi/gtdb species summary tsv 表文件</param>
    <ExportAPI("load.meta_traits")>
    <RApiReturn(GetType(metaTraitData))>
    Public Function load_metatraits(file As String, Optional env As Environment = Nothing) As Object
        Return TraitAnnotation.CreateProfiles(TraitAnnotation.ParseTable(file)).ToArray
    End Function

    ''' <summary>
    ''' 读取表型标注的原始表格（每一行是一个物种的一种表型标注）
    ''' </summary>
    ''' <param name="file">ncbi/gtdb species summary tsv 表文件路径向量</param>
    <ExportAPI("load.trait_annotations")>
    <RApiReturn(GetType(TraitAnnotation))>
    Public Function load_trait_annotations(<RRawVectorArgument(TypeCodes.string)> file As Object, Optional env As Environment = Nothing) As Object
        Dim list As New List(Of TraitAnnotation)

        For Each path As String In CLRVector.asCharacter(file)
            Call list.AddRange(TraitAnnotation.ParseTable(path))
        Next

        Return list.ToArray
    End Function

    ''' <summary>
    ''' 读取表型定义表，每一种表型对应一个 SVM 模型实例
    ''' </summary>
    ''' <param name="file">
    ''' phenotype_traits_and_types.csv，其中定义了每一种表型的数据类型
    ''' （boolean / categorical / numeric (continuous)）
    ''' </param>
    <ExportAPI("load.phenotype_traits")>
    <RApiReturn(GetType(PhenotypeTrait))>
    Public Function load_phenotype_traits(file As String, Optional env As Environment = Nothing) As Object
        Return PhenotypeTraits.LoadTable(file)
    End Function

    ''' <summary>
    ''' 读取一个目录之下的全部微生物基因组的蛋白质组 Pfam 结构域注释
    ''' </summary>
    ''' <param name="dir">
    ''' 每一个子目录是一个微生物基因组，目录名即物种名，
    ''' 其中包含一个 Pfam.csv 文件
    ''' </param>
    ''' <returns>一个以基因组名为键的 list，每一个元素是该基因组的蛋白质组 Pfam 注释</returns>
    <ExportAPI("read.pfam_proteomes")>
    <RApiReturn(GetType(PfamString))>
    Public Function read_pfam_proteomes(dir As String, Optional filename As String = "Pfam.csv", Optional env As Environment = Nothing) As Object
        If Not Directory.Exists(dir) Then
            Return RInternal.debug.stop($"the pfam proteome directory '{dir}' is not exists!", env)
        End If

        Dim pfams As Dictionary(Of String, PfamString()) = LoadPfamSets(dir, filename)
        Dim out As list = list.empty

        For Each genome As KeyValuePair(Of String, PfamString()) In pfams
            Call out.add(genome.Key, CObj(genome.Value))
        Next

        Return out
    End Function

    ''' <summary>
    ''' 构建 Pfam 结构域的嵌入配置（词表 + 编码方式）
    ''' </summary>
    ''' <param name="pfams">
    ''' 可以是 R# 函数 ``read.pfam_proteomes`` 的输出，也可以直接是
    ''' 一个包含各微生物基因组 Pfam.csv 的目录路径
    ''' </param>
    ''' <param name="minGenomes">
    ''' 词表剪枝阈值：Pfam 结构域至少要在这么多个基因组之中出现才会被保留，默认为 1（不剪枝）
    ''' </param>
    ''' <param name="encoding">
    ''' 编码方式：``normalized`` 表示按基因组内的最大出现次数做归一化（默认），
    ''' ``binary`` 表示退化为 0/1 的 one-hot 编码
    ''' </param>
    <ExportAPI("pfam.embedding")>
    <RApiReturn(GetType(PfamEmbedding))>
    Public Function pfam_embedding(pfams As ProfileMatrix,
                                   Optional minGenomes As Integer = 1,
                                   Optional encoding As String = "normalized",
                                   Optional threads As Integer = 0,
                                   Optional env As Environment = Nothing) As Object

        Return TraitProblemBuilder.CreateEmbedding(pfams, minGenomes, getEncoding(encoding))
    End Function

    ''' <summary>
    ''' Load pfam annotation profiles from a directory
    ''' </summary>
    ''' <param name="dir">A direcotry path that contains multiple genome pfam annotation profiles</param>
    ''' <param name="filename"></param>
    ''' <returns></returns>
    <ExportAPI("pfam_profile")>
    Public Function pfamProfile(dir As String,
                                Optional filename As String = Nothing,
                                Optional threads As Integer = 0,
                                Optional maxGenomes As Integer = 0,
                                Optional perSpecies As Integer = 0,
                                Optional sampleSeed As Integer = 1234) As ProfileMatrix
        Dim counts As ProfileMatrix = PfamEmbedding.LoadCounts(dir, filename, threads, maxGenomes, perSpecies, sampleSeed)
        Return counts
    End Function

    <ExportAPI("as.pfam_profile")>
    <RApiReturn(GetType(ProfileMatrix))>
    Public Function pfamProfile(pfam_sets As list, Optional env As Environment = Nothing) As Object
        Dim mat As New ProfileMatrix
        Dim err As Message = Nothing

        For Each name As String In pfam_sets.getNames
            Dim vals As PfamString() = pfam_sets.getValue(Of PfamString())(name, env, err:=err)

            If err IsNot Nothing Then
                Return err
            End If

            Call mat.Add(name, PfamEmbedding.CountDomains(vals))
        Next

        Return mat
    End Function

    ''' <summary>
    ''' 流式读取一个目录下各基因组的 Pfam 结构域命中计数（用于检查数据/调参）
    ''' </summary>
    ''' <param name="dir">每一个子目录是一个微生物基因组，目录名即基因组名</param>
    ''' <param name="filename">Pfam 注释文件名，留空时自动探测</param>
    ''' <returns>基因组名 -&gt; data.frame(pfam, count)</returns>
    <ExportAPI("read.pfam_counts")>
    <RApiReturn(GetType(rdataframe))>
    Public Function read_pfam_counts(dir As String,
                                     Optional filename As String = Nothing,
                                     Optional env As Environment = Nothing) As Object

        If Not Directory.Exists(dir) Then
            Return RInternal.debug.stop($"the pfam proteome directory '{dir}' is not exists!", env)
        End If

        Dim counts As ProfileMatrix = PfamEmbedding.LoadCounts(dir, filename)
        Dim out As New list With {.slots = New Dictionary(Of String, Object)}

        For Each genome As String In counts.names
            Dim atoms As String() = counts(genome).Keys.ToArray
            Dim vec As Dictionary(Of String, Integer) = counts(genome)
            Dim values As Integer() = atoms.Select(Function(id) vec(id)).ToArray
            Dim df As New rdataframe With {
                .columns = New Dictionary(Of String, Array) From {
                    {"pfam", atoms},
                    {"count", values}
                },
                .rownames = atoms
            }

            Call out.add(genome, CObj(df))
        Next

        Return out
    End Function

    ''' <summary>
    ''' 装配表型的训练数据集
    ''' </summary>
    ''' <param name="traits">表型定义表</param>
    ''' <param name="annotations">表型标注数据</param>
    ''' <param name="pfams">各微生物基因组的蛋白质组 Pfam 注释（list 或者目录路径）</param>
    ''' <param name="embedding">Pfam 嵌入配置</param>
    ''' <returns>
    ''' 行 = 微生物基因组样本，topic = 表型名的训练数据集
    ''' </returns>
    <ExportAPI("phenotype.problem")>
    <RApiReturn(GetType(TraitTrainingSet))>
    Public Function phenotype_problem(<RRawVectorArgument> traits As Object,
                                      <RRawVectorArgument> annotations As Object,
                                      pfams As ProfileMatrix,
                                      embedding As PfamEmbedding,
                                      Optional threads As Integer = 0,
                                      Optional env As Environment = Nothing) As Object

        Dim traitList As PhenotypeTrait() = env.NullableVector(Of PhenotypeTrait)(traits)
        Dim annoList As TraitAnnotation() = env.NullableVector(Of TraitAnnotation)(annotations)

        If traitList Is Nothing OrElse annoList Is Nothing Then
            Return Nothing
        End If
        If embedding Is Nothing Then
            Return RInternal.debug.stop("the required pfam embedding can not be nothing!", env)
        End If

        Return TraitProblemBuilder.Build(annoList, pfams, traitList, embedding)
    End Function

    ''' <summary>
    ''' 训练全部表型所对应的 SVM 模型
    ''' </summary>
    ''' <param name="dataset">由 <see cref="phenotype_problem"/> 装配出来的训练数据集</param>
    ''' <param name="kernel">核函数类型：rbf（默认）/ linear / poly / sigmoid</param>
    ''' <param name="nrfold">交叉验证的折数</param>
    ''' <param name="tune">
    ''' 网格搜索的作用范围：``regression`` 表示只对数值型表型做搜索（默认，开销很小），
    ''' ``none`` 表示全部使用默认参数，``all`` 表示对全部表型做搜索（分类型表型
    ''' 在部分网格点上收敛极慢，耗时可能达到分钟级）
    ''' </param>
    ''' <param name="verbose">是否输出训练日志</param>
    ''' <param name="dir">输出目录；指定时走流式落盘（训练完一个表型立即释放）</param>
    ''' <param name="threads">
    ''' 训练线程数，``0``（默认）= 自动使用全部 CPU 逻辑核（再按内存预算收敛）
    ''' </param>
    ''' <param name="compact">
    ''' 精简模式：随机森林树数与 XGBoost 轮数减半以下，适合快速迭代；
    ''' 实测 XGBoost 约占单表型训练时间的一半且无法并行，精简模式可以显著缩短等待
    ''' </param>
    ''' <param name="inner_degree">
    ''' 表型内部的并行度（基学习器 × 交叉验证折）；``0``（默认）= 自动
    ''' </param>
    ''' <param name="ipc">
    ''' 是否使用 IPC 多进程训练（每一种表型运行在一个独立的 ``batch`` 子进程中），
    ''' 默认为 ``TRUE``。多进程模式能真正吃满服务器的全部 CPU 核心，但要求模型
    ''' 由子进程直接落盘，因此必须同时指定 ``dir``；``ipc = FALSE`` 时退回进程内
    ''' 多线程实现（``dir`` 可以为空，此时模型留在内存中返回）。
    ''' 当找不到可用的 ``batch`` 运行时时，会自动回退到多线程实现。
    ''' 
    ''' 对于IPC并行，在Linux docker容器中会使用/dev/shm共享内存来传递数据，但是docker容器默认的shm大小仅为64MB，可能会导致内存不足的错误而无法启动IPC并行。可以通过在运行docker时添加参数--shm-size=32g来增加共享内存大小。
    ''' </param>
    ''' <param name="weight_mode">
    ''' 集成权重的估计方式：``holdout``（默认）为单次 80/20 留出，每个基学习器只训练一次；
    ''' ``cv`` 为 K 折交叉验证（训练量是留出法的 F 倍，``nrfold`` 生效）。
    ''' 样本数少于 200 时无论该参数为何都会退回交叉验证。
    ''' </param>
    ''' <param name="resume_training">
    ''' 断点续训（默认 ``TRUE``）：``dir`` 指向的仓库里已经有索引时，
    ''' 只训练其中尚未完成的表型；``skipped``（样本不足/训练失败）会重试。
    ''' 续训时训练集必须用 ``load.pfam_vocabulary(repo)`` 的词表装配，否则会报错。
    ''' 设为 ``FALSE`` 表示忽略已有索引、从头重训并重建索引
    ''' （旧模型文件会变成不再被索引引用的孤立文件）。
    ''' </param>
    <ExportAPI("train.phenotype_models")>
    <RApiReturn(GetType(ModelLoader))>
    Public Function train_phenotype_models(dataset As TraitTrainingSet,
                                           Optional kernel As String = "rbf",
                                           Optional nrfold As Integer = 5,
                                           Optional tune As String = "regression",
                                           Optional verbose As Boolean = True,
                                           Optional estimator As String = "ensemble",
                                           Optional dir As String = Nothing,
                                           Optional threads As Integer = 0,
                                           Optional filter As String = Nothing,
                                           Optional topN As Integer = 0,
                                           Optional compact As Boolean = False,
                                           Optional inner_degree As Integer = 0,
                                           Optional ipc As Boolean = True,
                                           Optional weight_mode As String = "holdout",
                                           Optional resume_training As Boolean = True,
                                           Optional env As Environment = Nothing) As Object

        If dataset Is Nothing Then
            Return RInternal.debug.stop("the required training dataset can not be nothing!", env)
        End If

        ' svm: 旧的单模型路径（保留兼容）；ensemble: 默认的 Voting 集成学习
        If String.Equals(estimator, "svm", StringComparison.OrdinalIgnoreCase) Then
            Dim svmTrainer As New PhenotypeSVMTrainer With {
                .verbose = verbose,
                .nrfold = nrfold,
                .kernel = Script.getKernel(kernel),
                .autoTune = getTuneMode(tune)
            }

            Return New ModelLoader With {
                .Models = svmTrainer.TrainAll(dataset),
                .Embedding = dataset.embedding,
                .Directory = Nothing
            }
        End If

        ' IPC 多进程模式下模型由子进程直接落盘（IClassifier/IRegressor 无法跨进程
        ' 传输），因此必须显式指定模型仓库目录
        If ipc AndAlso String.IsNullOrEmpty(dir) Then
            Return RInternal.debug.stop(
                "the ``dir`` parameter is required when training the phenotype models in the ipc multi-process mode: " &
                "specify ``dir = <model repository>``, or use ``ipc = FALSE`` to train the models in memory.", env)
        End If

        Dim weighting As EnsembleWeightMode

        Select Case If(weight_mode, "").Trim.ToLower
            Case "cv", "crossvalidation", "cross-validation", "kfold", "k-fold"
                weighting = EnsembleWeightMode.CrossValidation
            Case Else
                weighting = EnsembleWeightMode.HoldOut
        End Select

        Dim trainer As New PhenotypeEnsembleTrainer With {
            .Verbose = verbose,
            .Folds = nrfold,
            .AutoWeight = True,
            .Weighting = weighting,
            .ResumeTraining = resume_training,
            .Parallel = True,
            .MaxDegreeOfParallelism = threads,
            .TraitFilter = filter,
            .TopN = topN,
            .Compact = compact,
            .TargetInnerDegree = inner_degree,
            .UseIpc = ipc,
            .IpcProcessCount = threads
        }

        ' 指定输出目录时走流式落盘：每训练完一个表型立即写盘并释放运行时对象。
        ' 全量训练 2652 个表型时，这是把峰值内存控制在常数级别的唯一方式
        ' （每个模型约 8MB，全部驻留会吃掉 20GB 以上）。
        ' TrainEachPersist 内部优先使用 IPC 多进程（一表型一 batch 子进程），
        ' 环境不可用时自动回退到进程内多线程。
        If Not String.IsNullOrEmpty(dir) Then
            Return trainer.TrainEachPersist(dataset, dir)
        Else
            Dim models As Dictionary(Of String, PhenotypeModel) = trainer.TrainAll(dataset)

            Return New ModelLoader With {
                .Models = models,
                .Embedding = dataset.embedding,
                .Directory = Nothing
            }
        End If
    End Function

    ''' <summary>
    ''' 把训练得到的表型模型仓库保存到指定目录
    ''' </summary>
    ''' <param name="models">模型仓库</param>
    ''' <param name="dir">输出目录，每一种表型会被写为一个独立的 json 文件</param>
    ''' <param name="sampleCount">训练集的样本数量</param>
    <ExportAPI("save.trait_models")>
    <RApiReturn(GetType(ModelLoader))>
    Public Function save_trait_models(models As ModelLoader, dir As String,
                                      Optional sampleCount As Integer = 0,
                                      Optional verbose As Boolean = True,
                                      Optional env As Environment = Nothing) As Object

        If models Is Nothing Then
            Return RInternal.debug.stop("the required model repository can not be nothing!", env)
        End If

        ' 流式训练（train.phenotype_models(dir=...)）已经把模型全部落盘，
        ' 内存中不再持有模型对象，这里直接返回即可（幂等）
        If models.Models Is Nothing OrElse models.Models.Count = 0 Then
            If models.Directory IsNot Nothing AndAlso Directory.Exists(models.Directory) Then
                If verbose Then
                    Call env.AddMessage($"the models are already persisted at '{models.Directory}', nothing to save.")
                End If

                Return models
            End If
        End If

        Return ModelLoader.SaveDirectory(models.Models, models.Embedding, dir, sampleCount, verbose)
    End Function

    ''' <summary>
    ''' 读取模型仓库里已经落盘的 Pfam 词表（训练期的特征空间）
    ''' </summary>
    ''' <remarks>
    ''' 断点续训时必须用这份词表装配训练集：新加载的 Pfam 注释按它对齐
    ''' （缺失维度补 0、词表外的新家族直接丢弃），旧模型才能继续使用。
    ''' </remarks>
    ''' <param name="repo">模型仓库目录</param>
    <ExportAPI("load.pfam_vocabulary")>
    <RApiReturn(GetType(PfamEmbedding))>
    Public Function load_pfamVocabulary(repo As String,
                                        Optional env As Environment = Nothing) As Object
        If Not Directory.Exists(repo) Then
            Return RInternal.debug.stop($"the trait model repository '{repo}' is not exists!", env)
        End If

        Dim vocabulary As PfamEmbedding = ModelLoader.LoadVocabulary(repo)

        If vocabulary Is Nothing Then
            Return RInternal.debug.stop(
                $"the model repository '{repo}' has no 'pfam_vocabulary.json': " &
                "it was probably produced by an older version of the trainer, or the training was " &
                "interrupted before it started. retrain the repository from scratch.", env)
        End If

        Return vocabulary
    End Function

    ''' <summary>
    ''' 从 json 模型仓库目录之中加载全部表型的 SVM 模型
    ''' </summary>
    ''' <param name="repo">模型仓库目录</param>
    ''' <param name="lazy">
    ''' 为 ``TRUE`` 时只读取索引，模型在预测时按需从磁盘加载。
    ''' 全量表型（2000+ 个）的仓库务必使用懒加载，否则仅模型本身就会占满内存。
    ''' </param>
    <ExportAPI("load.trait_models")>
    <RApiReturn(GetType(ModelLoader))>
    Public Function load_traitModels(repo As String,
                                     Optional lazy As Boolean = False,
                                     Optional verbose As Boolean = True,
                                     Optional env As Environment = Nothing) As Object
        If Not Directory.Exists(repo) Then
            Return RInternal.debug.stop($"the trait model repository '{repo}' is not exists!", env)
        End If

        Return ModelLoader.LoadDirectory(repo, verbose, lazy)
    End Function

    ''' <summary>
    ''' 使用表型模型仓库预测基因组的全部表型（返回 ReportJSON 报告记录）
    ''' </summary>
    ''' <remarks>
    ''' 返回值是下游数据流程统一使用的 <see cref="ReportJSON"/> 类型：
    ''' 单基因组返回 ReportJSON 数组，批量返回「基因组名 -&gt; ReportJSON 数组」的 list。
    ''' 报告里的 cvScore / sampleCount / keyFeatures 来自 index.json 的索引记录。
    ''' </remarks>
    ''' <param name="models">模型仓库</param>
    ''' <param name="pfams">
    ''' 待预测基因组的蛋白质组 Pfam 注释：
    ''' 传入单个基因组的 PfamString 向量时返回该基因组的预测结果；
    ''' 传入 list（R# 函数 ``read.pfam_proteomes`` 的输出）或者目录路径时，
    ''' 返回以基因组名为键的预测结果列表
    ''' </param>
    ''' <param name="traits">
    ''' 只预测这些表型（按名字精确匹配）；为空时预测模型仓库里的全部表型。
    ''' 过滤发生在模型加载之前，因此被排除的表型对应的模型包不会被读盘。
    ''' </param>
    <ExportAPI("make_predicts")>
    <RApiReturn(GetType(ReportJSON))>
    Public Function make_predicts(models As ModelLoader,
                                  <RRawVectorArgument> pfams As Object,
                                  <RRawVectorArgument> Optional traits As Object = Nothing,
                                  Optional env As Environment = Nothing) As Object

        If models Is Nothing Then
            Return RInternal.debug.stop("the required model repository can not be nothing!", env)
        End If
        If models.Embedding Is Nothing Then
            Return RInternal.debug.stop("the pfam embedding of the given model repository is missing!", env)
        End If

        Dim traitFilter As String() = Nothing

        If traits IsNot Nothing Then
            traitFilter = CLRVector.asCharacter(traits)

            If traitFilter.Length = 0 Then
                traitFilter = Nothing
            End If
        End If

        Dim predictor As New PhenotypePredictor(models)
        Dim pfamDir As String = Nothing

        If REnv.isScalarVector(pfams) Then
            If REnv.isVector(Of String)(pfams) Then
                pfamDir = CLRVector.asScalarCharacter(pfams)
            ElseIf TypeOf pfams Is ProfileMatrix Then
                Return predictAllFromCounts(predictor, DirectCast(pfams, ProfileMatrix), traitFilter)
            End If
        End If

        If Not String.IsNullOrEmpty(pfamDir) Then
            ' make prediction for a set of the genome from a matrix of pfam counts, the matrix is loaded from a directory
            Return predictAllFromCounts(predictor, pfamDir, traitFilter)
        ElseIf TypeOf pfams Is list Then
            Dim slots As list = DirectCast(pfams, list)
            Dim sets As New Dictionary(Of String, PfamString())

            ' make prediction for a set of the genome from a list
            For Each name As String In slots.getNames
                Dim proteome As PfamString() = env.NullableVector(Of PfamString)(slots.getByName(name))

                If proteome Is Nothing Then
                    Return Nothing
                End If

                sets(name) = proteome
            Next

            Return predictAll(predictor, sets, traitFilter)
        Else
            ' preidct for a single genome
            Dim proteome As PfamString() = env.NullableVector(Of PfamString)(pfams)

            If proteome Is Nothing Then
                Return Nothing
            End If

            Return ToReports(predictor.PredictGenome(proteome), buildIndexLookup(models))
        End If
    End Function

    ''' <summary>
    ''' 目录输入路径：Pfam 注释按「计数」流式读取，再逐基因组嵌入为丰度向量，
    ''' 全程不需要保留任何蛋白质组对象。
    ''' </summary>
    Private Function predictAllFromCounts(predictor As PhenotypePredictor, dir As String,
                                          Optional traitFilter As String() = Nothing) As Object
        Return predictAllFromCounts(predictor, counts:=PfamEmbedding.LoadCounts(dir), traitFilter:=traitFilter)
    End Function

    ''' <summary>
    ''' 目录输入路径：Pfam 注释按「计数」流式读取，再逐基因组嵌入为丰度向量，
    ''' 全程不需要保留任何蛋白质组对象。
    ''' </summary>
    Private Function predictAllFromCounts(predictor As PhenotypePredictor, counts As ProfileMatrix,
                                          Optional traitFilter As String() = Nothing) As Object
        Dim embedding As PfamEmbedding = predictor.Loader.Embedding
        Dim profiles As New Dictionary(Of String, IDictionary(Of String, Double))

        For Each genome As String In counts.names
            profiles(genome) = embedding.Embed(counts(genome))
        Next

        counts = Nothing

        Return ToReportList(predictor.PredictMany(profiles, traitFilter:=traitFilter), predictor.Loader)
    End Function

    ''' <summary>
    ''' 把批量预测结果转换为 R# 的 list，每个基因组对应一份 <see cref="ReportJSON"/> 数组。
    ''' </summary>
    ''' <remarks>
    ''' 报告元数据（cvScore / sampleCount / keyFeatures）取自 index.json 的索引记录，
    ''' 而不是 <see cref="ModelLoader.GetModel"/> —— 后者会在批量预测时
    ''' 每处理一条预测就重新读一次模型包。
    ''' </remarks>
    Private Function ToReportList(results As Dictionary(Of String, TraitPrediction()),
                                  models As ModelLoader) As Object
        Dim out As New list With {.slots = New Dictionary(Of String, Object)}

        If results Is Nothing Then
            Return out
        End If

        Dim lookup As Dictionary(Of String, PhenotypeModelIndex) = buildIndexLookup(models)

        For Each genome As KeyValuePair(Of String, TraitPrediction()) In results
            Call out.add(genome.Key, CObj(ToReports(genome.Value, lookup)))
        Next

        Return out
    End Function

    ''' <summary>把单条预测结果数组转换为报告数组（元数据来自索引记录）</summary>
    Private Function ToReports(predictions As IEnumerable(Of TraitPrediction),
                               lookup As Dictionary(Of String, PhenotypeModelIndex)) As ReportJSON()
        Dim reports As New List(Of ReportJSON)

        For Each pred As TraitPrediction In predictions
            If pred Is Nothing Then
                Call reports.Add(Nothing)
                Continue For
            End If

            Dim item As PhenotypeModelIndex = Nothing

            Call lookup.TryGetValue(pred.trait_name, item)
            Call reports.Add(Export.ToReport(pred, item))
        Next

        Return reports.ToArray
    End Function

    ''' <summary>表型名 -&gt; index.json 里的索引记录</summary>
    Private Function buildIndexLookup(models As ModelLoader) As Dictionary(Of String, PhenotypeModelIndex)
        Dim lookup As New Dictionary(Of String, PhenotypeModelIndex)(StringComparer.Ordinal)

        If models Is Nothing OrElse models.Index Is Nothing Then
            Return lookup
        End If

        For Each item As PhenotypeModelIndex In models.Index
            If item.trait_name IsNot Nothing Then
                lookup(item.trait_name) = item
            End If
        Next

        Return lookup
    End Function

    ''' <summary>
    ''' 批量预测：内层先把每个基因组嵌入为 Pfam 丰度向量（嵌入之后立即释放
    ''' 蛋白质组对象），再由 <see cref="PhenotypePredictor.PredictMany"/> 以
    ''' 「模型外层、基因组内层」的方式完成预测，任一时刻内存中只有一个模型。
    ''' </summary>
    Private Function predictAll(predictor As PhenotypePredictor, sets As Dictionary(Of String, PfamString()),
                                Optional traitFilter As String() = Nothing) As Object
        Dim embedding As PfamEmbedding = predictor.Loader.Embedding
        Dim profiles As New Dictionary(Of String, IDictionary(Of String, Double))
        Dim genomeNames As String() = sets.Keys.ToArray

        For Each name As String In Tqdm.Wrap(genomeNames)
            Dim proteome As PfamString() = Nothing

            If sets.TryGetValue(name, proteome) AndAlso proteome IsNot Nothing Then
                profiles(name) = embedding.EmbedProteins(proteome)

                ' 及时释放蛋白质组级别的对象（每个基因组可达数 MB）
                Call sets.Remove(name)
            End If
        Next

        Return ToReportList(predictor.PredictMany(profiles, traitFilter:=traitFilter), predictor.Loader)
    End Function

    <ExportAPI("load_report")>
    <RApiReturn(GetType(ReportJSON))>
    Public Function loadReport(file As String, Optional strict As Boolean? = Nothing, Optional env As Environment = Nothing) As Object
        Dim strictOpt As Boolean = env.strictOption(opt:=strict)

        If Not file.FileExists Then
            Dim err As String = $"the given file '{file}' could not be found!"

            If strictOpt Then
                Return RInternal.debug.stop(err, env)
            Else
                Call err.warning
                Return Nothing
            End If
        End If

        Select Case file.ExtensionSuffix
            Case "csv"
                Return file.LoadCsv(Of ReportJSON)(mute:=True).ToArray
            Case "txt", "tsv"
                Return file.LoadCsv(Of ReportJSON)(mute:=True, tsv:=True).ToArray
            Case "json"
                Return JsonParser.Open(file).CreateObject(Of ReportJSON())
            Case "jsonl"
                Dim list As New List(Of ReportJSON)

                For Each line As String In file.IterateAllLines
                    Call list.Add(JsonParser.Parse(line).CreateObject(Of ReportJSON))
                Next

                Return list.ToArray
            Case Else
                Dim err As String = $"the given file '{file}' is file format could not be recognized for the parser!"

                If strictOpt Then
                    Return RInternal.debug.stop(err, env)
                Else
                    Call err.warning
                    Return Nothing
                End If
        End Select
    End Function

    ''' <summary>
    ''' 把预测结果合并上模型的元数据，生成最终的表型预测报告
    ''' </summary>
    ''' <param name="predicts">预测结果</param>
    ''' <param name="models">模型仓库</param>
    ''' <param name="dataset">
    ''' 训练数据集，提供该参数时会额外计算每一个表型的关键 Pfam 结构域特征
    ''' </param>
    ''' <param name="topN">关键特征的数量上限</param>
    <ExportAPI("phenotype_result")>
    <RApiReturn(GetType(ReportJSON))>
    Public Function phenotype_result(<RRawVectorArgument> predicts As Object,
                                     models As ModelLoader,
                                     <RRawVectorArgument> Optional dataset As Object = Nothing,
                                     Optional topN As Integer = 20,
                                     Optional env As Environment = Nothing) As Object

        ' make_predicts 现在直接返回 ReportJSON：这里原样返回（幂等），
        ' 让 `make_predicts(...) |> phenotype_result(models = ...)` 的旧写法继续可用
        Dim reports As ReportJSON() = TryCast(predicts, ReportJSON())

        If reports IsNot Nothing Then
            Return reports
        End If

        Dim predictions As TraitPrediction() = env.NullableVector(Of TraitPrediction)(predicts)

        If predictions Is Nothing Then
            Return Nothing
        End If
        If models Is Nothing Then
            Return RInternal.debug.stop("the required model repository can not be nothing!", env)
        End If

        If dataset IsNot Nothing AndAlso TypeOf dataset Is TraitTrainingSet Then
            Dim training As TraitTrainingSet = DirectCast(dataset, TraitTrainingSet)
            Dim selector As New FeatureSelection(models)

            For Each pred As TraitPrediction In predictions
                Dim model As PhenotypeModel = models.GetModel(pred.trait_name)

                If model IsNot Nothing AndAlso model.IsTrained() Then
                    model.KeyFeatures = selector _
                        .SelectKeyFeatures(model, training, topN) _
                        .ToArray
                End If
            Next
        End If

        Return predictions.ResultTable(models).ToArray
    End Function

    ''' <summary>
    ''' 对单个表型做超参数（C / gamma）的网格搜索
    ''' </summary>
    ''' <param name="dataset">训练数据集</param>
    ''' <param name="trait">目标表型</param>
    ''' <param name="nrfold">交叉验证折数</param>
    <ExportAPI("tune.trait_model")>
    <RApiReturn(GetType(ParameterSearchResult))>
    Public Function tune_trait_model(dataset As TraitTrainingSet,
                                     trait As PhenotypeTrait,
                                     Optional kernel As String = "rbf",
                                     Optional nrfold As Integer = 5,
                                     Optional env As Environment = Nothing) As Object

        If dataset Is Nothing OrElse trait Is Nothing Then
            Return RInternal.debug.stop("the required training dataset and trait can not be nothing!", env)
        End If

        Return ParameterSearch.SearchTrait(dataset, trait, Script.getKernel(kernel), nrfold)
    End Function

    ' ------------------------------------------------------------
    ' 参数与数据转换工具
    ' ------------------------------------------------------------

    Private Function getEncoding(name As String) As PfamEncoding
        If name Is Nothing Then
            Return PfamEncoding.NormalizedCount
        End If

        Select Case name.ToLower
            Case "binary", "onehot", "one-hot", "0/1"
                Return PfamEncoding.Binary
            Case Else
                Return PfamEncoding.NormalizedCount
        End Select
    End Function

    Private Function getTuneMode(name As String) As TuneMode
        If name Is Nothing Then
            Return TuneMode.RegressionOnly
        End If

        Select Case name.ToLower
            Case "none", "false", "off" : Return TuneMode.None
            Case "all", "true", "on" : Return TuneMode.All
            Case Else : Return TuneMode.RegressionOnly
        End Select
    End Function

    Private Function LoadPfamSets(dir As String, Optional filename As String = "Pfam.csv") As Dictionary(Of String, PfamString())
        Dim table As New Dictionary(Of String, PfamString())
        Dim bar As ProgressBar = Nothing
        Dim proteomes As PfamString()

        For Each d As String In TqdmWrapper.Wrap(dir.ListDirectory.ToArray, bar:=bar)
            proteomes = $"{d}/{filename}".LoadCsv(Of PfamString)(mute:=True).ToArray
            table(d.BaseName) = proteomes

            Call bar.SetLabel(d.BaseName)
        Next

        Return table
    End Function

    ''' <summary>
    ''' 把 R# 端传入的 pfam 数据统一转换为 基因组名 -> 蛋白质组注释 的字典
    ''' </summary>
    Private Function tryGetPfamSets(pfams As Object, env As Environment) As Dictionary(Of String, PfamString())
        If pfams Is Nothing Then
            If env IsNot Nothing Then
                Call RInternal.debug.stop("the required pfam proteome data can not be nothing!", env)
            End If

            Return Nothing
        End If

        If TypeOf pfams Is String Then
            Dim dir As String = DirectCast(pfams, String)

            If Not Directory.Exists(dir) Then
                Call RInternal.debug.stop($"the pfam proteome directory '{dir}' is not exists!", env)
                Return Nothing
            End If

            Return LoadPfamSets(dir)
        ElseIf TypeOf pfams Is list Then
            Dim slots As list = DirectCast(pfams, list)
            Dim sets As New Dictionary(Of String, PfamString())

            For Each name As String In slots.getNames
                Dim proteome As PfamString() = env.NullableVector(Of PfamString)(slots.getByName(name))

                If proteome Is Nothing Then
                    Return Nothing
                End If

                sets(name) = proteome
            Next

            Return sets
        Else
            If env IsNot Nothing Then
                Call RInternal.debug.stop("the pfam data should be a directory path or a list of proteomes!", env)
            End If

            Return Nothing
        End If
    End Function

    ' ------------------------------------------------------------
    ' 交叉喂养网络（cross-feeding）
    ' ------------------------------------------------------------

    Private Function printCrossFeed(net As CrossFeedNetwork) As String
        Return net.ToString
    End Function

    ''' <summary>
    ''' 把交叉喂养网络的资源级边表转换为 data.frame
    ''' </summary>
    <RGenericOverloads("as.data.frame")>
    Public Function network_edges(net As CrossFeedNetwork, args As list, env As Environment) As rdataframe
        Return edgeTable(net)
    End Function

    Private Function edgeTable(net As CrossFeedNetwork) As rdataframe
        Dim edges As CrossFeedEdge()

        If net Is Nothing Then
            edges = New CrossFeedEdge() {}
        Else
            edges = net.edges.SafeQuery.ToArray
        End If

        Dim df As New rdataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = Nothing
        }

        Call df.add(NameOf(CrossFeedEdge.producer), From e As CrossFeedEdge In edges Select e.producer)
        Call df.add(NameOf(CrossFeedEdge.consumer), From e As CrossFeedEdge In edges Select e.consumer)
        Call df.add(NameOf(CrossFeedEdge.resource), From e As CrossFeedEdge In edges Select e.resource)
        Call df.add(NameOf(CrossFeedEdge.weight), From e As CrossFeedEdge In edges Select e.weight)
        Call df.add(NameOf(CrossFeedEdge.specificity), From e As CrossFeedEdge In edges Select e.specificity)
        Call df.add(NameOf(CrossFeedEdge.producer_confidence), From e As CrossFeedEdge In edges Select e.producer_confidence)
        Call df.add(NameOf(CrossFeedEdge.consumer_confidence), From e As CrossFeedEdge In edges Select e.consumer_confidence)
        Call df.add(NameOf(CrossFeedEdge.producer_trait), From e As CrossFeedEdge In edges Select e.producer_trait)
        Call df.add(NameOf(CrossFeedEdge.consumer_trait), From e As CrossFeedEdge In edges Select e.consumer_trait)
        Call df.add(NameOf(CrossFeedEdge.is_obligate), From e As CrossFeedEdge In edges Select e.is_obligate)

        Return df
    End Function

    Private Function linkTable(net As CrossFeedNetwork) As rdataframe
        Dim links As CrossFeedLink()

        If net Is Nothing Then
            links = New CrossFeedLink() {}
        Else
            links = net.links.SafeQuery.ToArray
        End If

        Dim df As New rdataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = Nothing
        }

        Call df.add(NameOf(CrossFeedLink.producer), From e As CrossFeedLink In links Select e.producer)
        Call df.add(NameOf(CrossFeedLink.consumer), From e As CrossFeedLink In links Select e.consumer)
        Call df.add(NameOf(CrossFeedLink.n_resources), From e As CrossFeedLink In links Select e.n_resources)
        Call df.add(NameOf(CrossFeedLink.total_weight), From e As CrossFeedLink In links Select e.total_weight)
        Call df.add(NameOf(CrossFeedLink.n_obligate), From e As CrossFeedLink In links Select e.n_obligate)
        Call df.add(NameOf(CrossFeedLink.resources), From e As CrossFeedLink In links Select e.resources)

        Return df
    End Function

    Private Function nodeTable(net As CrossFeedNetwork) As rdataframe
        Dim nodes As CrossFeedNode()

        If net Is Nothing Then
            nodes = New CrossFeedNode() {}
        Else
            nodes = net.nodes.SafeQuery.ToArray
        End If

        Dim df As New rdataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = Nothing
        }

        Call df.add(NameOf(CrossFeedNode.strain), From e As CrossFeedNode In nodes Select e.strain)
        Call df.add(NameOf(CrossFeedNode.out_degree), From e As CrossFeedNode In nodes Select e.out_degree)
        Call df.add(NameOf(CrossFeedNode.in_degree), From e As CrossFeedNode In nodes Select e.in_degree)
        Call df.add(NameOf(CrossFeedNode.degree), From e As CrossFeedNode In nodes Select e.degree)
        Call df.add(NameOf(CrossFeedNode.out_weight), From e As CrossFeedNode In nodes Select e.out_weight)
        Call df.add(NameOf(CrossFeedNode.in_weight), From e As CrossFeedNode In nodes Select e.in_weight)
        Call df.add(NameOf(CrossFeedNode.n_provides), From e As CrossFeedNode In nodes Select e.n_provides)
        Call df.add(NameOf(CrossFeedNode.n_consumes), From e As CrossFeedNode In nodes Select e.n_consumes)

        Return df
    End Function

    Private Function resourceTable(net As CrossFeedNetwork) As rdataframe
        Dim stats As ResourceStatistic()

        If net Is Nothing Then
            stats = New ResourceStatistic() {}
        Else
            stats = net.resources.SafeQuery.ToArray
        End If

        Dim df As New rdataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = Nothing
        }

        Call df.add(NameOf(ResourceStatistic.resource), From e As ResourceStatistic In stats Select e.resource)
        Call df.add(NameOf(ResourceStatistic.n_providers), From e As ResourceStatistic In stats Select e.n_providers)
        Call df.add(NameOf(ResourceStatistic.n_consumers), From e As ResourceStatistic In stats Select e.n_consumers)
        Call df.add(NameOf(ResourceStatistic.prevalence), From e As ResourceStatistic In stats Select e.prevalence)
        Call df.add(NameOf(ResourceStatistic.specificity), From e As ResourceStatistic In stats Select e.specificity)
        Call df.add(NameOf(ResourceStatistic.retained), From e As ResourceStatistic In stats Select e.retained)

        Return df
    End Function

    ''' <summary>
    ''' 把 R# 端传入的表型报告统一转换为 菌株名 -> ReportJSON 数组 的字典
    ''' </summary>
    Private Function loadReports(reports As Object, env As Environment) As Dictionary(Of String, ReportJSON())
        Dim out As New Dictionary(Of String, ReportJSON())

        If reports Is Nothing Then
            Return out
        End If

        If TypeOf reports Is list Then
            Dim slots As list = DirectCast(reports, list)

            For Each name As String In slots.getNames
                Dim one As ReportJSON() = env.NullableVector(Of ReportJSON)(slots.getByName(name))

                If one.IsNullOrEmpty Then
                    Continue For
                End If

                out(StrainResourceProfile.CleanName(name)) = one
            Next
        Else
            Dim one As ReportJSON() = env.NullableVector(Of ReportJSON)(reports)

            If Not one.IsNullOrEmpty Then
                out("community") = one
            End If
        End If

        Return out
    End Function

    Private Sub applyCrossFeedRules(rules As CrossFeedRules, [override] As Object, env As Environment)
        If Not TypeOf [override] Is list Then
            Return
        End If

        Dim slots As list = DirectCast([override], list)
        Dim productMap As Dictionary(Of String, String()) = Nothing
        Dim roleMap As Dictionary(Of String, String) = Nothing

        For Each name As String In slots.getNames
            Dim value As Object = slots.getByName(name)

            Select Case name.ToLower
                Case "products"
                    If TypeOf value Is list Then
                        productMap = DirectCast(value, list).asGeneric(Of String())(env)
                    End If
                Case "roles"
                    If TypeOf value Is list Then
                        roleMap = DirectCast(value, list).as_character
                    End If
            End Select
        Next

        Call rules.Apply(productMap, roleMap)
    End Sub

    ''' <summary>
    ''' 基于微生物细胞表型的预测结果组装菌株之间的交叉喂养网络
    ''' </summary>
    ''' <param name="reports">
    ''' 菌株名称到表型预测报告（``load_report`` 的返回值）的映射，
    ''' 可以是命名 list，也可以是单株菌的 ``ReportJSON`` 数组
    ''' </param>
    ''' <param name="minSpecificity">
    ''' 资源稀有度下限，默认 0.3，即排除在群落中出现率高于 70% 的底物
    ''' </param>
    ''' <param name="minConfidence">提供方与消费方的预测置信度下限，默认 0.5</param>
    ''' <param name="obligateOnly">是否只保留消费方自身不能提供该资源的专性交叉喂养</param>
    ''' <param name="expandProducts">是否按照水解 / 降解底物的产物表扩展提供方能力</param>
    ''' <param name="excludeSelf">是否去掉自环</param>
    ''' <param name="rules">
    ''' 可选的规则覆盖，是一个 list，支持 ``products``（底物 -> 产物）与
    ''' ``roles``（表型前缀 -> Provider/Consumer/Both/Ignored）两个 slot
    ''' </param>
    ''' <param name="env"></param>
    <ExportAPI("crossfeed_network")>
    <RApiReturn(GetType(CrossFeedNetwork))>
    Public Function crossfeed_network(<RRawVectorArgument> reports As Object,
                                      Optional minSpecificity As Double = 0.3,
                                      Optional minConfidence As Double = 0.5,
                                      Optional obligateOnly As Boolean = True,
                                      Optional expandProducts As Boolean = True,
                                      Optional excludeSelf As Boolean = True,
                                      Optional rules As Object = Nothing,
                                      Optional env As Environment = Nothing) As Object

        Dim data As Dictionary(Of String, ReportJSON()) = loadReports(reports, env)

        If data.IsNullOrEmpty Then
            Return RInternal.debug.stop("no phenotype report data could be loaded for the cross-feeding network!", env)
        End If

        Dim ruleSet As CrossFeedRules = CrossFeedRules.Default.Clone()
        Call applyCrossFeedRules(ruleSet, rules, env)

        Dim options As New CrossFeedOptions With {
            .minSpecificity = minSpecificity,
            .minConfidence = minConfidence,
            .obligateOnly = obligateOnly,
            .expandProducts = expandProducts,
            .excludeSelf = excludeSelf
        }

        Return CrossFeedBuilder.Build(data, ruleSet, options)
    End Function

    ''' <summary>
    ''' 交叉喂养网络的资源级边表（producer -> consumer via resource）
    ''' </summary>
    <ExportAPI("crossfeed_edges")>
    <RApiReturn(GetType(rdataframe))>
    Public Function crossfeed_edges(net As CrossFeedNetwork, Optional env As Environment = Nothing) As Object
        If net Is Nothing Then
            Return RInternal.debug.stop("the given cross-feeding network can not be nothing!", env)
        End If

        Return edgeTable(net)
    End Function

    ''' <summary>
    ''' 交叉喂养网络的菌株对聚合表
    ''' </summary>
    <ExportAPI("crossfeed_links")>
    <RApiReturn(GetType(rdataframe))>
    Public Function crossfeed_links(net As CrossFeedNetwork, Optional env As Environment = Nothing) As Object
        If net Is Nothing Then
            Return RInternal.debug.stop("the given cross-feeding network can not be nothing!", env)
        End If

        Return linkTable(net)
    End Function

    ''' <summary>
    ''' 交叉喂养网络的节点度表
    ''' </summary>
    <ExportAPI("crossfeed_nodes")>
    <RApiReturn(GetType(rdataframe))>
    Public Function crossfeed_nodes(net As CrossFeedNetwork, Optional env As Environment = Nothing) As Object
        If net Is Nothing Then
            Return RInternal.debug.stop("the given cross-feeding network can not be nothing!", env)
        End If

        Return nodeTable(net)
    End Function

    ''' <summary>
    ''' 交叉喂养网络的资源诊断表：说明哪些资源因为过于普遍而被过滤
    ''' </summary>
    <ExportAPI("crossfeed_resources")>
    <RApiReturn(GetType(rdataframe))>
    Public Function crossfeed_resources(net As CrossFeedNetwork, Optional env As Environment = Nothing) As Object
        If net Is Nothing Then
            Return RInternal.debug.stop("the given cross-feeding network can not be nothing!", env)
        End If

        Return resourceTable(net)
    End Function

    ''' <summary>
    ''' 把交叉喂养网络的四张表写入目标目录
    ''' </summary>
    ''' <param name="net">交叉喂养网络</param>
    ''' <param name="dir">输出目录，不存在时会自动创建</param>
    ''' <param name="env"></param>
    ''' <returns>输出目录</returns>
    <ExportAPI("write.crossfeed")>
    Public Function write_crossfeed(net As CrossFeedNetwork, dir As String,
                                    Optional env As Environment = Nothing) As Object

        If net Is Nothing Then
            Return RInternal.debug.stop("the given cross-feeding network can not be nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(dir) Then
            Return RInternal.debug.stop("the output directory for the cross-feeding network can not be empty!", env)
        End If

        Return net.Save(dir)
    End Function

End Module
