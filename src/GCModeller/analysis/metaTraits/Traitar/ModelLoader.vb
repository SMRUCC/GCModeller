' ============================================================================
' ModelLoader.vb
'
' 表型模型仓库：把每一个表型所对应的 SVM 模型实例序列化为一个独立的 json
' 文件，并使用一个目录级的 index.json 记录全部表型的元数据与训练指标，
' 同时把 Pfam 词表与编码配置写入 pfam_vocabulary.json。
'
'   {index}.json                 目录索引（表型元数据 + 训练指标 + 模型文件名）
'   {nnnnn}_{sanitized}.json     单个表型模型（SvmModelJSON）
'   pfam_vocabulary.json         Pfam 词表与编码配置（预测端必须还原）
' ============================================================================

Imports System.IO
Imports System.Runtime.InteropServices
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.Persistence
Imports Microsoft.VisualBasic.MachineLearning.SVM
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports Microsoft.VisualBasic.Serialization.JSON
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports ModelsNS = SMRUCC.genomics.Analysis.metaTraits.Traitar.Models

Namespace Traitar

    ''' <summary>
    ''' 表型 SVM 模型仓库：负责把训练得到的模型集落盘以及从磁盘还原
    ''' </summary>
    Public Class ModelLoader

        ''' <summary>表型名 -> 该表型所对应的 SVM 模型实例</summary>
        Public Property Models As New Dictionary(Of String, Models.PhenotypeModel)()
        ''' <summary>Pfam 词表与编码配置</summary>
        Public Property Embedding As PfamEmbedding
        ''' <summary>模型仓库所在的目录</summary>
        Public Property Directory As String

        Public Const INDEX_FILE As String = "index.json"
        Public Const VOCABULARY_FILE As String = "pfam_vocabulary.json"

        ''' <summary>已经训练成功的模型数量</summary>
        Public ReadOnly Property TrainedCount As Integer
            Get
                Return Models.Values.Where(Function(m) m.IsTrained()).Count()
            End Get
        End Property

        ''' <summary>表型模型总数</summary>
        Public ReadOnly Property PhenotypeCount As Integer
            Get
                Return Models.Count
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return $"{TrainedCount}/{PhenotypeCount} trained models @ {Directory}"
        End Function

        ''' <summary>
        ''' 原子地写出一个文本文件：先写 <c>path.tmp</c>，再整体替换目标文件。
        ''' </summary>
        ''' <remarks>
        ''' 索引与词表在训练过程中会被反复刷新，而用户可能同时在读仓库
        ''' （<c>load.trait_models</c>）。直接 <c>WriteAllText</c> 会在覆盖窗口内
        ''' 暴露半截 JSON，因此统一走「临时文件 + 同目录移动替换」。
        ''' </remarks>
        Friend Shared Sub WriteAtomic(path As String, text As String)
            Dim tmp As String = path & ".tmp"

            Try
                System.IO.File.WriteAllText(tmp, text)
                System.IO.File.Move(tmp, path, overwrite:=True)
            Catch ex As Exception
                ' 目标文件被占用等极端情况：回退到直接覆盖，不能让训练中断
                Try
                    Call System.IO.File.WriteAllText(path, text)
                Catch
                    Throw
                End Try
                Try
                    If System.IO.File.Exists(tmp) Then
                        Call System.IO.File.Delete(tmp)
                    End If
                Catch
                End Try
            End Try
        End Sub

        ''' <summary>
        ''' 把表型名转换为安全的 json 文件名
        ''' </summary>
        ''' <remarks>
        ''' 表型名里常常带有冒号（例如 <c>enzyme activity: beta-galactosidase (EC3.2.1.23)</c>），
        ''' 以及括号、斜杠等字符，必须按 Windows 规则净化后才能落盘。
        ''' </remarks>
        Public Shared Function SafeFileName(trait_name As String, Optional index As Integer = 0,
                                            Optional suffix As String = Nothing) As String

            Dim name As String = SanitizeFileName(trait_name, alphabetOnly:=False, niceName:=True)

            If name.Length > 80 Then
                Dim cut As Integer = 80

                ' 避免把代理对（surrogate pair）从中间截断，产生半个字符
                If Char.IsHighSurrogate(name(cut - 1)) Then
                    cut -= 1
                End If

                name = name.Substring(0, cut).Trim().TrimEnd("."c, " "c)
            End If

            If name.Length = 0 Then
                name = "trait"
            End If

            Dim tail As String = If(String.IsNullOrEmpty(suffix), "", "." & suffix)

            Return $"{index:D5}_{name}{tail}.json"
        End Function

        ''' <summary>
        ''' 把全部表型模型保存到目标目录之中
        ''' </summary>
        ''' <param name="models">表型名 -> SVM 模型实例</param>
        ''' <param name="embedding">Pfam 嵌入配置</param>
        ''' <param name="dir">模型仓库目录</param>
        ''' <param name="sampleCount">训练集之中的样本数量</param>
        Public Shared Function SaveDirectory(models As IDictionary(Of String, Models.PhenotypeModel),
                                             embedding As PfamEmbedding,
                                             dir As String,
                                             Optional sampleCount As Integer = 0,
                                             Optional verbose As Boolean = True) As ModelLoader

            If Not System.IO.Directory.Exists(dir) Then
                Call System.IO.Directory.CreateDirectory(dir)
            End If

            Dim index As New List(Of PhenotypeModelIndex)
            Dim i As Integer = 0

            For Each kvp As KeyValuePair(Of String, Models.PhenotypeModel) In models
                Call index.Add(SaveOne(dir, kvp.Key, i, kvp.Value))
                i += 1
            Next

            Call SaveIndex(dir, embedding, index, sampleCount, verbose)

            Return New ModelLoader With {
                .Models = New Dictionary(Of String, Models.PhenotypeModel)(models),
                .Embedding = embedding,
                .Directory = dir
            }
        End Function

        ''' <summary>
        ''' 把单个表型模型写入模型仓库目录，并返回它在 index.json 之中的记录。
        ''' </summary>
        ''' <param name="dir">模型仓库目录（调用方负责确保目录存在）</param>
        ''' <param name="trait_name">表型名</param>
        ''' <param name="index">该模型在仓库之中的序号（用于文件命名）</param>
        ''' <param name="model">模型实例；为 Nothing 时生成一条 skipped 记录</param>
        Public Shared Function SaveOne(dir As String, trait_name As String, index As Integer, model As PhenotypeModel) As PhenotypeModelIndex
            Dim trait As PhenotypeTrait = If(model Is Nothing, Nothing, model.Trait)
            Dim modelFile As String = ""
            Dim ensembleFile As String = ""
            Dim family As String = If(model IsNot Nothing AndAlso model.Ensemble IsNot Nothing, "ensemble", "svm")

            If model Is Nothing Then
                Return New PhenotypeModelIndex With {
                    .trait_name = trait_name,
                    .status = "skipped",
                    .errorMessage = "the model is NULL",
                    .modelFile = "",
                    .ensembleFile = "",
                    .model_family = family
                }
            End If

            If model.Ensemble IsNot Nothing Then
                Dim dto As ModelsNS.EnsembleModelDTO = ModelsNS.EnsembleModelDTO.CreateDTO(model.Ensemble)
                Dim voting As Object

                If model.Ensemble.Classifier IsNot Nothing Then
                    voting = model.Ensemble.Classifier
                Else
                    voting = model.Ensemble.Regressor
                End If

                If dto IsNot Nothing AndAlso voting IsNot Nothing Then
                    ensembleFile = SafeFileName(trait_name, index, "ensemble")

                    Dim ensembleDir As String = System.IO.Path.GetFileNameWithoutExtension(ensembleFile)

                    Call Modules.ScaledSvmCodecRegistration.EnsureRegistered()
                    Call EnsembleModelStore.Save(voting, System.IO.Path.Combine(dir, ensembleDir))
                    Call System.IO.File.WriteAllText(
                        System.IO.Path.Combine(dir, ensembleFile), dto.GetJson)
                End If
            End If

            If model.Model IsNot Nothing Then
                ' transform 为 Nothing 表示「训练时未做特征缩放」（新格式，支持稀疏
                ' 支持向量）；RangeTransform 表示旧的缩放模型。两者都可以落盘，
                ' 只有其它未知的变换类型才视为不可序列化
                If model.Model.transform IsNot Nothing AndAlso Not TypeOf model.Model.transform Is RangeTransform Then
                    If model.Ensemble Is Nothing Then
                        model.Status = "skipped"
                        model.ErrorMessage = "the range transform of this model is not supported for serialization"
                    End If
                    model.Model = Nothing
                Else
                    modelFile = SafeFileName(trait_name, index)
                    Call System.IO.File.WriteAllText(
                        System.IO.Path.Combine(dir, modelFile),
                        SvmModelJSON.CreateJSONModel(model.Model).GetJson)
                End If
            End If

            Return New PhenotypeModelIndex With {
                .trait_name = If(trait Is Nothing, trait_name, trait.trait_name),
                .data_type = If(trait Is Nothing, Nothing, trait.data_type),
                .unit = If(trait Is Nothing, Nothing, trait.unit),
                .group_1_category = If(trait Is Nothing, Nothing, trait.group_1_category),
                .group_2_subcategory = If(trait Is Nothing, Nothing, trait.group_2_subcategory),
                .status = model.Status,
                .sampleCount = model.SampleCount,
                .cvScore = model.CVScore,
                .c = model.C,
                .gamma = model.gamma,
                .errorMessage = model.ErrorMessage,
                .modelFile = modelFile,
                .model_family = family,
                .ensembleMode = If(model.Ensemble Is Nothing, Nothing, model.Ensemble.Mode),
                .baseModelCount = If(model.Ensemble Is Nothing, 0, model.Ensemble.BaseModelCount),
                .weights = If(model.Ensemble Is Nothing, Nothing, model.Ensemble.Weights),
                .classes = If(model.Ensemble Is Nothing, Nothing, model.Ensemble.Classes),
                .classLabels = If(model.Ensemble Is Nothing, Nothing, model.Ensemble.ClassLabels),
                .ensembleFile = ensembleFile,
                .keyFeatures = model.KeyFeatures
            }
        End Function

        ''' <summary>
        ''' 写出 index.json 与 pfam_vocabulary.json（流式写入的最后一步）。
        ''' </summary>
        ''' <param name="dir">模型仓库目录</param>
        ''' <param name="embedding">Pfam 词表与编码配置</param>
        ''' <param name="index">全部表型记录（整体覆盖）</param>
        ''' <param name="sampleCount">训练集样本数量</param>
        ''' <param name="verbose">是否输出日志</param>
        ''' <param name="writeVocabulary">
        ''' 是否同时重写词表。增量刷新索引时词表不会变，跳过它可以少一次大文件写入。
        ''' </param>
        ''' <param name="createdTime">
        ''' 仓库首次创建时间；增量刷新时传入旧值，避免每次刷新都把创建时间改成当下。
        ''' </param>
        Public Shared Sub SaveIndex(dir As String, embedding As PfamEmbedding,
                                    index As IEnumerable(Of PhenotypeModelIndex),
                                    Optional sampleCount As Integer = 0,
                                    Optional verbose As Boolean = True,
                                    Optional writeVocabulary As Boolean = True,
                                    Optional createdTime As String = Nothing)

            If Not System.IO.Directory.Exists(dir) Then
                Call System.IO.Directory.CreateDirectory(dir)
            End If

            Dim records As PhenotypeModelIndex() = If(index Is Nothing, New PhenotypeModelIndex() {}, index.ToArray())
            Dim store As New ModelStoreIndex With {
                .createdTime = If(String.IsNullOrEmpty(createdTime),
                                  Now.ToString("yyyy-MM-dd HH:mm:ss"), createdTime),
                .dimensions = If(embedding Is Nothing, 0, embedding.GetDimensionCount()),
                .encoding = If(embedding Is Nothing, PfamEncoding.NormalizedCount, embedding.encoding),
                .minGenomes = If(embedding Is Nothing, 1, embedding.minGenomes),
                .sampleCount = sampleCount,
                .models = records
            }

            Call WriteAtomic(System.IO.Path.Combine(dir, INDEX_FILE), store.GetJson)

            If writeVocabulary AndAlso embedding IsNot Nothing Then
                Call embedding.Save(System.IO.Path.Combine(dir, VOCABULARY_FILE))
            End If

            If verbose Then
                Console.WriteLine($"[ModelLoader] saved {records.Where(Function(m) m.modelFile.Length > 0).Count()} models to '{dir}'")
            End If
        End Sub

        ''' <summary>
        ''' 读取目录索引；<c>index.json</c> 不存在时返回 <c>Nothing</c>（不抛异常）。
        ''' </summary>
        ''' <remarks>
        ''' 训练中途按表型增量刷新索引时，调用方（续训逻辑）需要区分
        ''' 「仓库还没有索引」与「索引损坏」，前者是正常的初始状态。
        ''' </remarks>
        Public Shared Function LoadIndex(dir As String) As ModelStoreIndex
            Dim indexFile As String = System.IO.Path.Combine(dir, INDEX_FILE)

            If Not System.IO.File.Exists(indexFile) Then
                Return Nothing
            End If

            Return System.IO.File.ReadAllText(indexFile).LoadJSON(Of ModelStoreIndex)()
        End Function

        ''' <summary>
        ''' 读取仓库的 Pfam 词表；<c>pfam_vocabulary.json</c> 不存在时返回 <c>Nothing</c>。
        ''' </summary>
        Public Shared Function LoadVocabulary(dir As String) As PfamEmbedding
            Dim vocabularyFile As String = System.IO.Path.Combine(dir, VOCABULARY_FILE)

            If Not System.IO.File.Exists(vocabularyFile) Then
                Return Nothing
            End If

            Return PfamEmbedding.Load(vocabularyFile)
        End Function

        ''' <summary>
        ''' 判断一条索引记录对应的模型是否真的存在于仓库之中（可用于续训跳过）。
        ''' </summary>
        ''' <remarks>
        ''' 只有 <c>status = trained</c> 且模型文件 / 集成模型包可定位时才返回 <c>True</c>；
        ''' <c>skipped</c> 记录一律视为未完成，让下一次续训重新尝试。
        ''' </remarks>
        Public Shared Function IsRecordAvailable(dir As String, item As PhenotypeModelIndex) As Boolean
            If item Is Nothing OrElse Not String.Equals(item.status, "trained", StringComparison.OrdinalIgnoreCase) Then
                Return False
            End If

            If Not String.IsNullOrEmpty(item.ensembleFile) Then
                ' 集成模型需要 DTO 清单与 bundle 目录同时存在才可加载
                If resolveRepoFile(dir, item.ensembleFile) Is Nothing Then
                    Return False
                End If

                Return resolveRepoDirectory(
                    dir, System.IO.Path.GetFileNameWithoutExtension(item.ensembleFile)) IsNot Nothing
            End If

            If Not String.IsNullOrEmpty(item.modelFile) Then
                Return resolveRepoFile(dir, item.modelFile) IsNot Nothing
            End If

            Return False
        End Function

        ''' <summary>
        ''' 从模型仓库目录之中还原表型模型
        ''' </summary>
        ''' <param name="dir">模型仓库目录</param>
        ''' <param name="verbose">是否输出加载日志</param>
        ''' <param name="lazy">
        ''' 为 <c>True</c> 时只读取 index.json（模型数值状态按需通过
        ''' <see cref="GetModel"/> 从磁盘加载），从而避免上千个模型同时驻留内存。
        ''' </param>
        Public Shared Function LoadDirectory(dir As String,
                                             Optional verbose As Boolean = True,
                                             Optional lazy As Boolean = False,
                                             Optional parallel As Boolean = True) As ModelLoader

            Dim store As ModelStoreIndex = Nothing
            Dim loader As ModelLoader = MakeIndexCommon(dir, lazy, store)
            Dim n As Integer = 0

            If lazy Then
                Return LoadDirectoryLazy(loader, store, verbose:=verbose)
            Else
                Call "load all phenotype trait models...".debug

                If parallel Then
                    loader = LoadDirectoryParallel(loader, store, dir, n:=n)
                Else
                    loader = LoadDirectorySequential(loader, store, dir, n:=n)
                End If
            End If

            If verbose Then
                Call Console.WriteLine($"[ModelLoader] loaded {n} trained models from '{dir}'")
            End If

            Return loader
        End Function

        Private Shared Function LoadDirectorySequential(loader As ModelLoader, store As ModelStoreIndex, dir As String, <Out> ByRef n As Integer) As ModelLoader
            Dim bar As ProgressBar = Nothing

            For Each item As PhenotypeModelIndex In TqdmWrapper.Wrap(store.models, bar:=bar)
                Call bar.SetLabel(item.ToString)

                Dim model As Models.PhenotypeModel = LoadOne(dir, item)

                If model.IsTrained() Then
                    n += 1
                End If

                loader.Models(item.trait_name) = model
            Next

            Return loader
        End Function

        Private Shared Function LoadDirectoryParallel(loader As ModelLoader, store As ModelStoreIndex, dir As String, <Out> ByRef n As Integer) As ModelLoader
            Dim records As PhenotypeModelIndex() = store.models
            Dim loaded As Models.PhenotypeModel() = New Models.PhenotypeModel(records.Length - 1) {}

            Call Modules.ScaledSvmCodecRegistration.EnsureRegistered()

            If records.Length > 0 Then
                Dim progress As ProgressBar = TqdmWrapper.Wrap(records.Length)
                Dim done As Integer = 0
                Dim barSync As New Object()
                Dim options As New ParallelOptions With {
                    .MaxDegreeOfParallelism = Math.Max(1, Math.Min(Environment.ProcessorCount, 8))
                }

                Call System.Threading.Tasks.Parallel.For(0, records.Length, options,
                    Sub(i)
                        Dim item As PhenotypeModelIndex = records(i)
                        Dim model As Models.PhenotypeModel = LoadOne(dir, item)

                        loaded(i) = model

                        Dim finished As Integer = System.Threading.Interlocked.Increment(done)

                        SyncLock barSync
                            Call progress.Progress(finished, records.Length)
                            Call progress.SetLabel(item.trait_name)
                        End SyncLock
                    End Sub)

                Call progress.Finish()
            End If

            For i As Integer = 0 To records.Length - 1
                Dim model As Models.PhenotypeModel = loaded(i)

                If model Is Nothing Then Continue For
                If model.IsTrained() Then n += 1

                loader.Models(records(i).trait_name) = model
            Next

            Return loader
        End Function

        Private Shared Function MakeIndexCommon(dir As String, lazy As Boolean, <Out> ByRef store As ModelStoreIndex) As ModelLoader
            Dim loader As New ModelLoader With {.Directory = dir, .Lazy = lazy}

            loader.Embedding = LoadVocabulary(dir)
            store = LoadIndex(dir)

            If store Is Nothing Then
                Dim indexFile As String = System.IO.Path.Combine(dir, INDEX_FILE)
                Throw New FileNotFoundException($"the model index file '{indexFile}' is not exists!", indexFile)
            Else
                loader.Index = store.models
                loader.BuildIndexLookup(store.models)

                Return loader
            End If
        End Function

        Private Shared Function LoadDirectoryLazy(loader As ModelLoader, store As ModelStoreIndex, Optional verbose As Boolean = True) As ModelLoader
            For Each item As PhenotypeModelIndex In store.models
                If String.IsNullOrEmpty(item.status) Then
                    item.status = "trained"
                End If
            Next

            If verbose Then
                Console.WriteLine($"[ModelLoader] indexed {loader.Index.Length} models from '{loader.Directory}' (lazy)")
            End If

            Return loader
        End Function

        Public Shared Function LoadDirectoryLazy(dir As String, Optional verbose As Boolean = True) As ModelLoader
            Dim store As ModelStoreIndex = Nothing
            Dim loader As ModelLoader = MakeIndexCommon(dir, lazy:=True, store)

            Return LoadDirectoryLazy(loader, store, verbose:=verbose)
        End Function

        ''' <summary>
        ''' 在仓库目录下定位一个记录在 index.json 之中的文件。
        ''' </summary>
        ''' <remarks>
        ''' 兼容「在 Linux 上训练、文件名含 Windows 非法字符（例如冒号）」的旧仓库：
        ''' 原始名字找不到时，再按净化后的名字探测一次。在 Linux 上把这类字符改名
        ''' 为 <c>_</c> 之后（<c>for f in *; do mv "$f" "${f//:/_}"; done</c>），
        ''' 该仓库即可在 Windows 上直接读取，不需要重新训练。
        ''' </remarks>
        Friend Shared Function resolveRepoFile(dir As String, fileName As String) As String
            If String.IsNullOrEmpty(fileName) Then
                Return Nothing
            End If

            Dim path As String = System.IO.Path.Combine(dir, fileName)

            If System.IO.File.Exists(path) Then
                Return path
            End If

            Dim alternative As String = System.IO.Path.Combine(dir, SanitizeFileName(fileName))

            If System.IO.File.Exists(alternative) Then
                Return alternative
            End If

            Return Nothing
        End Function

        ''' <summary>
        ''' 在仓库目录下定位一个记录在 index.json 之中的子目录（集成模型的 bundle）。
        ''' </summary>
        ''' <remarks>
        ''' 与 <see cref="resolveRepoFile"/> 相同，带净化后名字的兼容探测。
        ''' </remarks>
        Friend Shared Function resolveRepoDirectory(dir As String, name As String) As String
            If String.IsNullOrEmpty(name) Then
                Return Nothing
            End If

            Dim path As String = System.IO.Path.Combine(dir, name)

            If System.IO.Directory.Exists(path) Then
                Return path
            End If

            Dim alternative As String = System.IO.Path.Combine(dir, SanitizeFileName(name))

            If System.IO.Directory.Exists(alternative) Then
                Return alternative
            End If

            Return Nothing
        End Function

        ''' <summary>
        ''' 从模型仓库目录之中还原单个表型模型（流式预测使用）。
        ''' </summary>
        ''' <param name="dir">模型仓库目录</param>
        ''' <param name="item">index.json 之中的模型记录</param>
        Public Shared Function LoadOne(dir As String, item As PhenotypeModelIndex) As Models.PhenotypeModel
            Dim trait As New PhenotypeTrait With {
                .trait_name = item.trait_name,
                .data_type = item.data_type,
                .unit = item.unit,
                .group_1_category = item.group_1_category,
                .group_2_subcategory = item.group_2_subcategory
            }
            Dim model As New Models.PhenotypeModel With {
                .Trait = trait,
                .SampleCount = item.sampleCount,
                .CVScore = item.cvScore,
                .C = item.c,
                .gamma = item.gamma,
                .Status = item.status,
                .ErrorMessage = item.errorMessage
            }

            If item.model_family = "ensemble" AndAlso Not String.IsNullOrEmpty(item.ensembleFile) Then
                Dim metaPath As String = resolveRepoFile(dir, item.ensembleFile)

                If metaPath IsNot Nothing Then
                    Dim dto As ModelsNS.EnsembleModelDTO = System.IO.File _
                        .ReadAllText(metaPath) _
                        .LoadJSON(Of ModelsNS.EnsembleModelDTO)()
                    Dim bundlePath As String = resolveRepoDirectory(
                        dir, System.IO.Path.GetFileNameWithoutExtension(item.ensembleFile))

                    Call Modules.ScaledSvmCodecRegistration.EnsureRegistered()

                    If bundlePath IsNot Nothing Then
                        model.Ensemble = dto.CreateEnsemble(EnsembleModelStore.LoadModel(bundlePath))
                    Else
                        model.Status = "skipped"
                        model.ErrorMessage = $"the ensemble model bundle of '{item.trait_name}' is not found"
                    End If
                End If
            End If

            If item.modelFile IsNot Nothing AndAlso item.modelFile.Length > 0 Then
                Dim path As String = resolveRepoFile(dir, item.modelFile)

                If path IsNot Nothing Then
                    model.Model = System.IO.File _
                        .ReadAllText(path) _
                        .LoadJSON(Of SvmModelJSON)() _
                        .CreateSVMModel()
                End If
            End If

            model.KeyFeatures = item.keyFeatures

            Return model
        End Function

        ''' <summary>
        ''' 获取指定表型所对应的模型实例，不存在时返回 Nothing。
        ''' 懒加载模式下会按需从磁盘读取（不缓存，调用方用完即可释放）。
        ''' </summary>
        Public Function GetModel(trait_name As String) As Models.PhenotypeModel
            Dim model As Models.PhenotypeModel = Nothing

            If Models.TryGetValue(trait_name, model) Then
                Return model
            End If
            If Not Lazy OrElse Directory Is Nothing Then
                Return Nothing
            End If

            Dim item As PhenotypeModelIndex = Nothing

            If indexLookup IsNot Nothing AndAlso indexLookup.TryGetValue(trait_name, item) Then
                SyncLock loadSync
                    Return LoadOne(Directory, item)
                End SyncLock
            End If

            Return Nothing
        End Function

        ''' <summary>表型名到 index.json 记录的查找表（懒加载模式使用）</summary>
        Private indexLookup As Dictionary(Of String, PhenotypeModelIndex)
        Private ReadOnly loadSync As New Object()

        Private Sub BuildIndexLookup(records As PhenotypeModelIndex())
            indexLookup = New Dictionary(Of String, PhenotypeModelIndex)(StringComparer.Ordinal)

            If records Is Nothing Then
                Return
            End If

            For Each item As PhenotypeModelIndex In records
                If item.trait_name IsNot Nothing Then
                    indexLookup(item.trait_name) = item
                End If
            Next
        End Sub

        ''' <summary>
        ''' 全部表型的名称（与 <see cref="Models"/> 或 index.json 对齐）。
        ''' 懒加载模式下即使模型尚未载入内存也能枚举。
        ''' </summary>
        Public Function ModelNames() As String()
            If Models.Count > 0 Then
                Return Models.Keys.ToArray()
            ElseIf Index IsNot Nothing Then
                Return Index.Select(Function(i) i.trait_name).Where(Function(n) n IsNot Nothing).ToArray()
            Else
                Return New String() {}
            End If
        End Function

        ''' <summary>
        ''' 全部模型的轻量索引记录（懒加载模式下列出可用表型）。
        ''' </summary>
        Public Property Index As PhenotypeModelIndex()

        ''' <summary>
        ''' 是否为懒加载模式：数值状态不常驻内存，
        ''' <see cref="GetModel"/> 每次从磁盘读取。
        ''' </summary>
        Public Property Lazy As Boolean = False

        ''' <summary>
        ''' 获取全部已经训练成功的表型模型（懒加载模式下请改用
        ''' <see cref="ModelNames"/> + <see cref="GetModel"/> 逐个处理）
        ''' </summary>
        Public Iterator Function GetTrainedModels() As IEnumerable(Of Models.PhenotypeModel)
            For Each model As Models.PhenotypeModel In Models.Values
                If model.IsTrained() Then
                    Yield model
                End If
            Next
        End Function

        ''' <summary>
        ''' 逐个产出模型：懒加载模式下每拿到一个模型都从磁盘重新读取，
        ''' 迭代器返回之后即可被 GC 回收（内存占用与表型总数无关）。
        ''' </summary>
        Public Iterator Function IterateModels() As IEnumerable(Of Models.PhenotypeModel)
            If Not Lazy OrElse Directory Is Nothing Then
                For Each model As Models.PhenotypeModel In Models.Values
                    Yield model
                Next

                Return
            End If

            For Each name As String In ModelNames()
                Dim model As Models.PhenotypeModel = GetModel(name)

                If model IsNot Nothing Then
                    Yield model
                End If
            Next
        End Function

    End Class

End Namespace
