Imports System.Linq
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat
Imports SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat.Dataset
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' 酶催化反应（kcat）预测模型的训练数据集构建与训练工具。
''' </summary>
''' <remarks>
''' <para>
''' 该模块把「BRENDA 测量 → ChEBI 化合物名称转 SMILES → UniProt 序列 → 训练/测试集 → 训练 → 验证」
''' 整条链路暴露给 R# 脚本，全部计算都在 <c>Kcat</c> 程序集内完成，脚本只负责编排与断言。
''' </para>
''' <para>
''' 典型脚本流程：
''' <code>
''' imports "enzyme" from "molecular_kit";
''' let chebi = enzyme::kcat_chebi_index("F:/brenda/chebi.obo", cache = "F:/brenda/chebi-smiles.tsv");
''' let dataset = enzyme::kcat_dataset_build(
'''     brenda = "F:/brenda/brenda_2026_1.json",
'''     chebi = "F:/brenda/chebi.obo",
'''     uniprot_cache = "F:/brenda/uniprot-cache",
'''     sample_size = 600, grid = 20, epochs = 8);
''' let result = enzyme::kcat_train(dataset, grid = 20, epochs = 8);
''' print(enzyme::kcat_training_summary(result));
''' </code>
''' </para>
''' </remarks>
<Package("enzyme", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module enzyme_tools

    ''' <summary>
    ''' 构造一个把进度写进 R# 控制台的日志回调。
    ''' </summary>
    Private Function logger(prefix As String) As Action(Of String)
        Return Sub(message As String) Call Console.WriteLine($"[{prefix}] {message}")
    End Function

#Region "ChEBI"

    ''' <summary>
    ''' 装载 ChEBI 的「化合物名称 → SMILES」索引；存在缓存文件时直接读取缓存。
    ''' </summary>
    ''' <param name="obo">chebi.obo 文件路径。</param>
    ''' <param name="cache">索引缓存文件路径；为 NULL 时不使用缓存。</param>
    ''' <param name="rebuild">是否强制重新解析 obo。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>索引对象，或错误信息。</returns>
    ''' <example>
    ''' let chebi = kcat_chebi_index("F:/brenda/chebi.obo", cache = "F:/brenda/chebi-smiles.tsv");
    ''' </example>
    <ExportAPI("kcat_chebi_index")>
    <RApiReturn(GetType(ChebiCompoundIndex))>
    Public Function kcatChebiIndex(obo As String,
                                   Optional cache As String = Nothing,
                                   Optional rebuild As Boolean = False,
                                   Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(obo) Then
            Return RInternal.debug.stop("the chebi obo file path can not be empty!", env)
        End If

        Try
            Return ChebiCompoundIndex.Load(obo, cache, rebuild, logger("chebi"))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load the chebi index: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' 查询一批化合物名称对应的 SMILES；未命中的位置返回空字符串。
    ''' </summary>
    ''' <param name="index">由 <c>kcat_chebi_index</c> 创建的索引对象。</param>
    ''' <param name="names">化合物名称向量。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>与输入等长的 SMILES 字符向量。</returns>
    ''' <example>
    ''' print(kcat_chebi_smiles(chebi, c("ethanol", "NAD+", "pyruvate")));
    ''' </example>
    <ExportAPI("kcat_chebi_smiles")>
    <RApiReturn(GetType(String))>
    Public Function kcatChebiSmiles(index As ChebiCompoundIndex, names As String(),
                                    Optional env As Environment = Nothing) As Object
        If index Is Nothing Then
            Return RInternal.debug.stop("the chebi index is nothing, please call kcat_chebi_index first!", env)
        End If
        If names Is Nothing OrElse names.Length = 0 Then
            Return RInternal.debug.stop("the compound name vector is empty!", env)
        End If

        Dim result As String() = New String(names.Length - 1) {}

        For i As Integer = 0 To names.Length - 1
            Dim smiles As String = Nothing
            Dim method As String = Nothing

            If index.TryGetSmiles(names(i), smiles, method) Then
                result(i) = smiles
            Else
                result(i) = ""
            End If
        Next

        Return result
    End Function

    ''' <summary>
    ''' 取出索引中已经查询过但没有命中的化合物名称。
    ''' </summary>
    ''' <param name="index">由 <c>kcat_chebi_index</c> 创建的索引对象。</param>
    ''' <returns>未命中的名称向量。</returns>
    <ExportAPI("kcat_chebi_unmatched")>
    <RApiReturn(GetType(String))>
    Public Function kcatChebiUnmatched(index As ChebiCompoundIndex) As Object
        If index Is Nothing Then Return New String() {}

        Return index.Unmatched
    End Function

#End Region

#Region "BRENDA"

    ''' <summary>
    ''' 读取 BRENDA 的 kcat 测量表（供检查数据质量与调试用）。
    ''' </summary>
    ''' <param name="brenda">BRENDA 数据文件路径（JSON 或 TXT）。</param>
    ''' <param name="take">只解析前多少个 EC 条目；0 表示全量。</param>
    ''' <param name="require_accession">是否只保留带 UniProt 登录号的记录。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>测量表的 dataframe 视图。</returns>
    ''' <example>
    ''' let table = kcat_brenda_measurements("F:/brenda/brenda_2026_1.json", take = 200);
    ''' </example>
    <ExportAPI("kcat_brenda_measurements")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatBrendaMeasurements(brenda As String,
                                           Optional take As Integer = 0,
                                           Optional require_accession As Boolean = True,
                                           Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(brenda) Then
            Return RInternal.debug.stop("the brenda data file path can not be empty!", env)
        End If

        Try
            Dim db As SMRUCC.genomics.Data.Rhea.Brenda.BrendaDatabase =
                SMRUCC.genomics.Data.Rhea.Brenda.BrendaDatabase.Load(
                    brenda, SMRUCC.genomics.Data.Rhea.Brenda.BrendaFormat.Auto, take, Nothing, logger("brenda"))

            Dim exported As SMRUCC.genomics.Data.Rhea.Brenda.BrendaKcatDataset =
                SMRUCC.genomics.Data.Rhea.Brenda.BrendaKcatDatasetBuilder.Build(db.Enzymes,
                    New SMRUCC.genomics.Data.Rhea.Brenda.BrendaKcatOptions With {
                        .Aggregate = False,
                        .RequireAccession = require_accession,
                        .MaxWarnings = 0
                    })

            Return measurementFrame(exported.Measurements)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to read the brenda data: {ex.Message}", env)
        End Try
    End Function

    Private Function measurementFrame(rows As SMRUCC.genomics.Data.Rhea.Brenda.BrendaKcatMeasurementRow()) As dataframe
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        If rows Is Nothing Then rows = New SMRUCC.genomics.Data.Rhea.Brenda.BrendaKcatMeasurementRow() {}

        Call table.columns.Add("id", rows.Select(Function(r) r.ID).ToArray)
        Call table.columns.Add("ec_number", rows.Select(Function(r) r.EcNumber).ToArray)
        Call table.columns.Add("uniprot", rows.Select(Function(r) r.Uniprot).ToArray)
        Call table.columns.Add("organism", rows.Select(Function(r) r.Organism).ToArray)
        Call table.columns.Add("substrate", rows.Select(Function(r) r.Substrate).ToArray)
        Call table.columns.Add("products", rows.Select(Function(r) r.Products).ToArray)
        Call table.columns.Add("direction", rows.Select(Function(r) r.Direction).ToArray)
        Call table.columns.Add("kcat", rows.Select(Function(r) r.Kcat).ToArray)
        Call table.columns.Add("km", rows.Select(Function(r) r.Km).ToArray)
        Call table.columns.Add("vmax", rows.Select(Function(r) r.Vmax).ToArray)

        Return table
    End Function

#End Region

#Region "数据集"

    ''' <summary>
    ''' 从 BRENDA、ChEBI 与 UniProt 构建 kcat 训练数据集。
    ''' </summary>
    ''' <param name="brenda">BRENDA 数据文件路径。</param>
    ''' <param name="chebi">chebi.obo 文件路径。</param>
    ''' <param name="chebi_cache">ChEBI 索引缓存文件路径。</param>
    ''' <param name="uniprot_cache">UniProt 序列缓存目录。</param>
    ''' <param name="sample_size">分层抽样后的样本上限；0 表示全量。</param>
    ''' <param name="train_ratio">训练集占比。</param>
    ''' <param name="seed">随机种子。</param>
    ''' <param name="brenda_take">只解析前多少个 EC 条目；0 表示全量。</param>
    ''' <param name="concurrency">UniProt 并发下载数。</param>
    ''' <param name="timeout_ms">单条序列下载超时（毫秒）。</param>
    ''' <param name="grid">模型输入网格边长（写入数据集参数，供后续训练复用）。</param>
    ''' <param name="epochs">三路 CNN 训练轮数（写入数据集参数，供后续训练复用）。</param>
    ''' <param name="index">可复用的 ChEBI 索引对象。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>数据集结果对象，或错误信息。</returns>
    ''' <example>
    ''' let dataset = kcat_dataset_build(
    '''     brenda = "F:/brenda/brenda_2026_1.json",
    '''     chebi = "F:/brenda/chebi.obo",
    '''     uniprot_cache = "F:/brenda/uniprot-cache",
    '''     sample_size = 600, brenda_take = 0, grid = 20, epochs = 8);
    ''' </example>
    <ExportAPI("kcat_dataset_build")>
    <RApiReturn(GetType(KcatDatasetResult))>
    Public Function kcatDatasetBuild(brenda As String,
                                     chebi As String,
                                     Optional chebi_cache As String = Nothing,
                                     Optional uniprot_cache As String = "uniprot-cache",
                                     Optional sample_size As Integer = 3000,
                                     Optional train_ratio As Double = 0.75,
                                     Optional seed As Integer = 42,
                                     Optional brenda_take As Integer = 0,
                                     Optional concurrency As Integer = 8,
                                     Optional timeout_ms As Integer = 15000,
                                     Optional grid As Integer = 24,
                                     Optional epochs As Integer = 25,
                                     Optional index As ChebiCompoundIndex = Nothing,
                                     Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(brenda) Then
            Return RInternal.debug.stop("the brenda data file path can not be empty!", env)
        End If
        If String.IsNullOrWhiteSpace(chebi) Then
            Return RInternal.debug.stop("the chebi obo file path can not be empty!", env)
        End If

        Dim options As New KcatDatasetOptions With {
            .BrendaPath = brenda,
            .BrendaTake = brenda_take,
            .ChebiOboPath = chebi,
            .ChebiCachePath = chebi_cache,
            .UniProtCacheDir = If(String.IsNullOrWhiteSpace(uniprot_cache), "uniprot-cache", uniprot_cache),
            .UniProtConcurrency = Math.Max(1, concurrency),
            .UniProtTimeoutMs = Math.Max(1000, timeout_ms),
            .SampleSize = sample_size,
            .TrainRatio = train_ratio,
            .Seed = seed,
            .GridSize = grid,
            .Epochs = epochs
        }

        Try
            Return KcatDatasetPipeline.Build(options, index, logger("kcat"))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to build the kcat dataset: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' 把数据集结果投影成 dataframe（列名与 <c>KcatSample</c> 一致）。
    ''' </summary>
    ''' <param name="dataset">数据集结果。</param>
    ''' <param name="part">取哪一部分：<c>all</c>、<c>train</c> 或 <c>test</c>。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>样本表。</returns>
    ''' <example>
    ''' print(kcat_dataset_frame(dataset, part = "train"));
    ''' </example>
    <ExportAPI("kcat_dataset_frame")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatDatasetFrame(dataset As KcatDatasetResult,
                                     Optional part As String = "all",
                                     Optional env As Environment = Nothing) As Object
        If dataset Is Nothing Then
            Return RInternal.debug.stop("the kcat dataset is nothing!", env)
        End If

        Dim samples As KcatSample()

        Select Case If(part, "all").Trim().ToLowerInvariant()
            Case "train" : samples = dataset.Train
            Case "test" : samples = dataset.Test
            Case Else : samples = dataset.Samples
        End Select

        Return sampleFrame(samples)
    End Function

    Private Function sampleFrame(samples As KcatSample()) As dataframe
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        If samples Is Nothing Then samples = New KcatSample() {}

        Call table.columns.Add("id", samples.Select(Function(s) s.ID).ToArray)
        Call table.columns.Add("protein_id", samples.Select(Function(s) s.ProteinId).ToArray)
        Call table.columns.Add("sequence", samples.Select(Function(s) s.Sequence).ToArray)
        Call table.columns.Add("sequence_length", samples.Select(Function(s) If(s.Sequence, "").Length).ToArray)
        Call table.columns.Add("smiles", samples.Select(Function(s) s.Smiles).ToArray)
        Call table.columns.Add("product_smiles", samples.Select(Function(s) s.ProductSmiles).ToArray)
        Call table.columns.Add("direction", samples.Select(Function(s) s.Direction).ToArray)
        Call table.columns.Add("ec_number", samples.Select(Function(s) s.EcNumber).ToArray)
        Call table.columns.Add("kcat", samples.Select(Function(s) s.Kcat).ToArray)
        Call table.columns.Add("vmax", samples.Select(Function(s) s.Vmax).ToArray)
        Call table.columns.Add("km", samples.Select(Function(s) s.Km).ToArray)

        Return table
    End Function

    ''' <summary>
    ''' 取出数据集构建的逐级统计文本。
    ''' </summary>
    ''' <param name="dataset">数据集结果。</param>
    ''' <returns>统计文本行向量。</returns>
    <ExportAPI("kcat_dataset_statistics")>
    <RApiReturn(GetType(String))>
    Public Function kcatDatasetStatistics(dataset As KcatDatasetResult) As Object
        If dataset Is Nothing OrElse dataset.Statistics Is Nothing Then Return New String() {}

        Return splitLines(dataset.Statistics.FormatSummary())
    End Function

    ''' <summary>把多行文本拆成行向量。</summary>
    Private Function splitLines(text As String) As String()
        If String.IsNullOrWhiteSpace(text) Then Return New String() {}

        Return text.Split({ControlChars.CrLf, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
    End Function

    ''' <summary>
    ''' 把数据集与统计写入目录（数据集 CSV 的列名与 <c>KcatSample</c> 完全一致）。
    ''' </summary>
    ''' <param name="dataset">数据集结果。</param>
    ''' <param name="outputDir">输出目录。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>写出的完整数据集 CSV 路径。</returns>
    <ExportAPI("kcat_dataset_export")>
    <RApiReturn(GetType(String))>
    Public Function kcatDatasetExport(dataset As KcatDatasetResult, outputDir As String,
                                      Optional env As Environment = Nothing) As Object
        If dataset Is Nothing Then
            Return RInternal.debug.stop("the kcat dataset is nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(outputDir) Then
            Return RInternal.debug.stop("the output directory can not be empty!", env)
        End If

        Dim datasetPath As String = Nothing
        Dim trainPath As String = Nothing
        Dim testPath As String = Nothing
        Dim statisticsPath As String = Nothing
        Dim unmatchedPath As String = Nothing

        Try
            Call dataset.ExportTo(outputDir, datasetPath, trainPath, testPath, statisticsPath, unmatchedPath)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to export the dataset: {ex.Message}", env)
        End Try

        Return datasetPath
    End Function

#End Region

#Region "训练与验证"

    ''' <summary>
    ''' 用数据集训练三路 CNN + Ensemble 模型，并在测试集上评估。
    ''' </summary>
    ''' <param name="dataset">数据集结果。</param>
    ''' <param name="grid">输入网格边长；小于等于 0 时沿用数据集参数。</param>
    ''' <param name="epochs">CNN 训练轮数；小于等于 0 时沿用数据集参数。</param>
    ''' <param name="seed">随机种子；小于 0 时沿用数据集参数。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>训练结果对象，或错误信息。</returns>
    ''' <example>
    ''' let result = kcat_train(dataset, grid = 20, epochs = 8);
    ''' </example>
    <ExportAPI("kcat_train")>
    <RApiReturn(GetType(KcatTrainingResult))>
    Public Function kcatTrain(dataset As KcatDatasetResult,
                              Optional grid As Integer = 0,
                              Optional epochs As Integer = 0,
                              Optional seed As Integer = -1,
                              Optional min_class_samples As Integer = 5,
                              Optional epoch_sample_size As Integer = 0,
                              Optional max_kernel_samples As Integer = 1200,
                              Optional env As Environment = Nothing) As Object
        If dataset Is Nothing Then
            Return RInternal.debug.stop("the kcat dataset is nothing!", env)
        End If
        If dataset.Train Is Nothing OrElse dataset.Train.Length = 0 Then
            Return RInternal.debug.stop("the kcat dataset has no training samples!", env)
        End If

        Dim defaultGrid As Integer = If(dataset.Options Is Nothing, 24, dataset.Options.GridSize)
        Dim defaultEpochs As Integer = If(dataset.Options Is Nothing, 25, dataset.Options.Epochs)
        Dim defaultSeed As Integer = If(dataset.Options Is Nothing, 42, dataset.Options.Seed)

        Dim options As KcatOptions = KcatModelTrainer.CreateDefaultOptions(
            If(grid > 0, grid, defaultGrid),
            If(epochs > 0, epochs, defaultEpochs),
            If(seed >= 0, seed, defaultSeed),
            min_class_samples,
            epoch_sample_size,
            max_kernel_samples)

        Try
            Return KcatModelTrainer.Train(dataset, options, logger("kcat"))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to train the kcat model: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' 取出训练与验证的完整文本摘要。
    ''' </summary>
    ''' <param name="result">训练结果对象。</param>
    ''' <returns>摘要文本行向量。</returns>
    <ExportAPI("kcat_training_summary")>
    <RApiReturn(GetType(String))>
    Public Function kcatTrainingSummary(result As KcatTrainingResult) As Object
        If result Is Nothing Then Return New String() {}

        Return splitLines(result.FormatSummary())
    End Function

    ''' <summary>
    ''' 把训练结果的指标整理成一行一个目标的表格。
    ''' </summary>
    ''' <param name="result">训练结果对象。</param>
    ''' <param name="part">取哪一部分：<c>test</c>（默认）或 <c>train</c>。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>指标表，列包括 target/n/R2/RMSE/MAE/accuracy/top3。</returns>
    ''' <example>
    ''' print(kcat_metrics(result));
    ''' </example>
    <ExportAPI("kcat_metrics")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatMetrics(result As KcatTrainingResult,
                                Optional part As String = "test",
                                Optional env As Environment = Nothing) As Object
        If result Is Nothing Then
            Return RInternal.debug.stop("the kcat training result is nothing!", env)
        End If

        Dim evaluation As KcatEvaluationResult = If(String.Equals(If(part, "test"), "train", StringComparison.OrdinalIgnoreCase),
                                                    result.Train, result.Test)

        If evaluation Is Nothing Then
            Return RInternal.debug.stop("the requested evaluation result is empty!", env)
        End If

        Return metricFrame(evaluation)
    End Function

    Private Function metricFrame(evaluation As KcatEvaluationResult) As dataframe
        Dim target As New List(Of String)
        Dim count As New List(Of Integer)
        Dim r2 As New List(Of Double)
        Dim rmse As New List(Of Double)
        Dim mae As New List(Of Double)
        Dim accuracy As New List(Of Double)
        Dim top3 As New List(Of Double)

        If evaluation.Metrics IsNot Nothing Then
            For Each item As KcatMetric In evaluation.Metrics
                Call target.Add(item.Target)
                Call count.Add(item.Count)
                Call r2.Add(item.R2)
                Call rmse.Add(item.RMSE)
                Call mae.Add(item.MAE)
                Call accuracy.Add(Double.NaN)
                Call top3.Add(Double.NaN)
            Next
        End If

        If evaluation.Direction IsNot Nothing Then
            Call target.Add("direction")
            Call count.Add(evaluation.Direction.Count)
            Call r2.Add(Double.NaN)
            Call rmse.Add(Double.NaN)
            Call mae.Add(Double.NaN)
            Call accuracy.Add(evaluation.Direction.Accuracy)
            Call top3.Add(Double.NaN)
        End If

        If evaluation.Ec IsNot Nothing Then
            Call target.Add("EC1")
            Call count.Add(evaluation.Ec.Count)
            Call r2.Add(Double.NaN)
            Call rmse.Add(Double.NaN)
            Call mae.Add(Double.NaN)
            Call accuracy.Add(evaluation.Ec.Top1)
            Call top3.Add(evaluation.Ec.Top3)
        End If

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("target", target.ToArray)
        Call table.columns.Add("n", count.ToArray)
        Call table.columns.Add("R2", r2.ToArray)
        Call table.columns.Add("RMSE", rmse.ToArray)
        Call table.columns.Add("MAE", mae.ToArray)
        Call table.columns.Add("accuracy", accuracy.ToArray)
        Call table.columns.Add("top3", top3.ToArray)

        Return table
    End Function

    ''' <summary>
    ''' 对一条「酶序列 + 底物 SMILES + 产物 SMILES」做预测。
    ''' </summary>
    ''' <param name="model">已训练或已装载的模型对象。</param>
    ''' <param name="sequence">酶的氨基酸序列。</param>
    ''' <param name="smiles">底物 SMILES。</param>
    ''' <param name="product_smiles">产物 SMILES。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>单行预测表（kcat/vmax/km/direction/ec_level1）。</returns>
    ''' <example>
    ''' print(kcat_predict(result$Model, seq, smiles, product_smiles));
    ''' </example>
    <ExportAPI("kcat_predict")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatPredict(model As KcatFusionModel, sequence As String, smiles As String,
                                Optional product_smiles As String = Nothing,
                                Optional env As Environment = Nothing) As Object
        If model Is Nothing Then
            Return RInternal.debug.stop("the kcat model is nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(sequence) Then
            Return RInternal.debug.stop("the protein sequence can not be empty!", env)
        End If
        If String.IsNullOrWhiteSpace(smiles) Then
            Return RInternal.debug.stop("the substrate smiles can not be empty!", env)
        End If

        Dim prediction As KcatPrediction

        Try
            prediction = model.Predict(sequence, smiles, product_smiles)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to predict: {ex.Message}", env)
        End Try

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("kcat", {prediction.Kcat})
        Call table.columns.Add("vmax", {prediction.Vmax})
        Call table.columns.Add("km", {prediction.Km})
        Call table.columns.Add("direction", {prediction.Direction})
        Call table.columns.Add("ec_level1", {prediction.EcLevel1})

        Return table
    End Function

    ''' <summary>
    ''' 训练结果的模型对象。
    ''' </summary>
    ''' <param name="result">训练结果对象。</param>
    ''' <returns>模型对象，可直接传给 <c>kcat_predict</c> 与 <c>kcat_save_model</c>。</returns>
    <ExportAPI("kcat_model")>
    <RApiReturn(GetType(KcatFusionModel))>
    Public Function kcatModel(result As KcatTrainingResult) As Object
        If result Is Nothing Then Return Nothing

        Return result.Model
    End Function

    ''' <summary>
    ''' 保存模型到目录。
    ''' </summary>
    ''' <param name="model">模型对象。</param>
    ''' <param name="outputDir">输出目录。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>成功时返回模型目录，失败返回错误信息。</returns>
    <ExportAPI("kcat_save_model")>
    <RApiReturn(GetType(String))>
    Public Function kcatSaveModel(model As KcatFusionModel, outputDir As String,
                                  Optional env As Environment = Nothing) As Object
        If model Is Nothing Then
            Return RInternal.debug.stop("the kcat model is nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(outputDir) Then
            Return RInternal.debug.stop("the output directory can not be empty!", env)
        End If

        Try
            Call model.SaveModel(outputDir)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to save the model: {ex.Message}", env)
        End Try

        Return outputDir
    End Function

    ''' <summary>
    ''' 从目录装载模型。
    ''' </summary>
    ''' <param name="modelDir">模型目录。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>装载之后的模型对象，或错误信息。</returns>
    <ExportAPI("kcat_load_model")>
    <RApiReturn(GetType(KcatFusionModel))>
    Public Function kcatLoadModel(modelDir As String, Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(modelDir) Then
            Return RInternal.debug.stop("the model directory can not be empty!", env)
        End If

        Try
            Dim model As New KcatFusionModel()

            Call model.LoadModel(modelDir)

            Return model
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load the model: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' 把训练结果中的模型保存后重新装载，返回两次预测之间的最大相对漂移。
    ''' </summary>
    ''' <param name="result">训练结果对象。</param>
    ''' <param name="modelDir">模型落盘目录。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <returns>最大相对漂移；方向或 EC 分类不一致时返回 Inf。</returns>
    <ExportAPI("kcat_roundtrip_drift")>
    <RApiReturn(GetType(Double))>
    Public Function kcatRoundtripDrift(result As KcatTrainingResult, modelDir As String,
                                       Optional env As Environment = Nothing) As Object
        If result Is Nothing OrElse result.Model Is Nothing Then
            Return RInternal.debug.stop("the kcat model is nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(modelDir) Then
            Return RInternal.debug.stop("the model directory can not be empty!", env)
        End If

        Dim probes As KcatSample() = If(result.TestSamples, New KcatSample() {})

        If probes.Length = 0 Then
            Return RInternal.debug.stop("no sample is available for the round trip check!", env)
        End If

        Dim reloaded As KcatFusionModel = Nothing

        Try
            Return KcatModelTrainer.RoundTripDrift(result.Model, probes, modelDir, reloaded)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to verify the model round trip: {ex.Message}", env)
        End Try
    End Function

#End Region

End Module
