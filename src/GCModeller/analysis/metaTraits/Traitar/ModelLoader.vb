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
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.Persistence
Imports Microsoft.VisualBasic.MachineLearning.SVM
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports Microsoft.VisualBasic.Serialization.JSON
Imports ModelsNS = SMRUCC.genomics.Analysis.metaTraits.Traitar.Models

Namespace Traitar

    ''' <summary>
    ''' index.json 之中的单条表型记录
    ''' </summary>
    Public Class PhenotypeModelIndex

        Public Property trait_name As String
        Public Property data_type As String
        Public Property unit As String
        Public Property group_1_category As String
        Public Property group_2_subcategory As String
        ''' <summary>模型状态：trained / skipped</summary>
        Public Property status As String
        ''' <summary>参与训练的样本数量</summary>
        Public Property sampleCount As Integer
        ''' <summary>交叉验证得分</summary>
        Public Property cvScore As Double
        ''' <summary>模型所使用的惩罚系数 C</summary>
        Public Property c As Double
        ''' <summary>模型所使用的核参数 gamma</summary>
        Public Property gamma As Double
        ''' <summary>被跳过（或失败）的原因</summary>
        Public Property errorMessage As String
        ''' <summary>该表型模型所对应的 json 文件名，skipped 时为空</summary>
        Public Property modelFile As String
        ''' <summary>模型家族：svm / ensemble</summary>
        Public Property model_family As String
        ''' <summary>集成模式（voting）</summary>
        Public Property ensembleMode As String
        ''' <summary>基模型数量</summary>
        Public Property baseModelCount As Integer
        ''' <summary>归一化之后的集成权重</summary>
        Public Property weights As Double()
        ''' <summary>集成模型的类别标签值</summary>
        Public Property classes As Double()
        ''' <summary>集成模型的类别文本</summary>
        Public Property classLabels As String()
        ''' <summary>集成模型 DTO 文件名</summary>
        Public Property ensembleFile As String
        ''' <summary>该表型的关键 Pfam 特征（加载时还原）</summary>
        Public Property keyFeatures As Modules.KeyFeature()

    End Class

    ''' <summary>
    ''' 模型仓库的目录索引
    ''' </summary>
    Public Class ModelStoreIndex

        ''' <summary>模型仓库的创建时间</summary>
        Public Property createdTime As String
        ''' <summary>特征维度数量（Pfam 词表长度）</summary>
        Public Property dimensions As Integer
        ''' <summary>Pfam 编码方式</summary>
        Public Property encoding As PfamEncoding
        ''' <summary>Pfam 词表剪枝阈值</summary>
        Public Property minGenomes As Integer
        ''' <summary>样本（基因组）数量</summary>
        Public Property sampleCount As Integer
        ''' <summary>全部表型的索引记录</summary>
        Public Property models As PhenotypeModelIndex()

    End Class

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
        ''' 把表型名转换为安全的 json 文件名
        ''' </summary>
        Public Shared Function SafeFileName(trait_name As String, Optional index As Integer = 0,
                                            Optional suffix As String = Nothing) As String
            Dim name As String = If(trait_name, "")

            For Each c As Char In System.IO.Path.GetInvalidFileNameChars()
                name = name.Replace(c, "_"c)
            Next

            name = name.Trim()

            If name.Length > 80 Then
                name = name.Substring(0, 80).Trim()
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
        Public Shared Function SaveOne(dir As String, trait_name As String, index As Integer,
                                       model As Models.PhenotypeModel) As PhenotypeModelIndex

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
        Public Shared Sub SaveIndex(dir As String, embedding As PfamEmbedding,
                                    index As IEnumerable(Of PhenotypeModelIndex),
                                    Optional sampleCount As Integer = 0,
                                    Optional verbose As Boolean = True)

            If Not System.IO.Directory.Exists(dir) Then
                Call System.IO.Directory.CreateDirectory(dir)
            End If

            Dim records As PhenotypeModelIndex() = If(index Is Nothing, New PhenotypeModelIndex() {}, index.ToArray())
            Dim store As New ModelStoreIndex With {
                .createdTime = Now.ToString("yyyy-MM-dd HH:mm:ss"),
                .dimensions = If(embedding Is Nothing, 0, embedding.GetDimensionCount()),
                .encoding = If(embedding Is Nothing, PfamEncoding.NormalizedCount, embedding.encoding),
                .minGenomes = If(embedding Is Nothing, 1, embedding.minGenomes),
                .sampleCount = sampleCount,
                .models = records
            }

            Call System.IO.File.WriteAllText(System.IO.Path.Combine(dir, INDEX_FILE), store.GetJson)

            If embedding IsNot Nothing Then
                Call embedding.Save(System.IO.Path.Combine(dir, VOCABULARY_FILE))
            End If

            If verbose Then
                Console.WriteLine($"[ModelLoader] saved {records.Where(Function(m) m.modelFile.Length > 0).Count()} models to '{dir}'")
            End If
        End Sub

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
                                             Optional lazy As Boolean = False) As ModelLoader

            Dim loader As New ModelLoader With {.Directory = dir, .Lazy = lazy}
            Dim indexFile As String = System.IO.Path.Combine(dir, INDEX_FILE)
            Dim vocabularyFile As String = System.IO.Path.Combine(dir, VOCABULARY_FILE)

            If System.IO.File.Exists(vocabularyFile) Then
                loader.Embedding = PfamEmbedding.Load(vocabularyFile)
            End If

            If Not System.IO.File.Exists(indexFile) Then
                Throw New FileNotFoundException($"the model index file '{indexFile}' is not exists!", indexFile)
            End If

            Dim store As ModelStoreIndex = System.IO.File _
                .ReadAllText(indexFile) _
                .LoadJSON(Of ModelStoreIndex)()
            Dim n As Integer = 0

            loader.Index = store.models
            Call loader.BuildIndexLookup(store.models)

            For Each item As PhenotypeModelIndex In store.models
                If lazy Then
                    ' 懒加载：只保留索引，数值状态在 GetModel 时读取
                    If String.IsNullOrEmpty(item.status) Then
                        item.status = "trained"
                    End If
                    Continue For
                End If

                Dim model As Models.PhenotypeModel = LoadOne(dir, item)

                If model.IsTrained() Then
                    n += 1
                End If

                loader.Models(item.trait_name) = model
            Next

            If verbose Then
                If lazy Then
                    Console.WriteLine($"[ModelLoader] indexed {loader.Index.Length} models from '{dir}' (lazy)")
                Else
                    Console.WriteLine($"[ModelLoader] loaded {n} trained models from '{dir}'")
                End If
            End If

            Return loader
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
                Dim metaPath As String = System.IO.Path.Combine(dir, item.ensembleFile)

                If System.IO.File.Exists(metaPath) Then
                    Dim dto As ModelsNS.EnsembleModelDTO = System.IO.File _
                        .ReadAllText(metaPath) _
                        .LoadJSON(Of ModelsNS.EnsembleModelDTO)()
                    Dim bundlePath As String = System.IO.Path.Combine(
                        dir, System.IO.Path.GetFileNameWithoutExtension(item.ensembleFile))

                    Call Modules.ScaledSvmCodecRegistration.EnsureRegistered()

                    If System.IO.Directory.Exists(bundlePath) Then
                        model.Ensemble = dto.CreateEnsemble(EnsembleModelStore.LoadModel(bundlePath))
                    Else
                        model.Status = "skipped"
                        model.ErrorMessage = $"the ensemble model bundle '{bundlePath}' is not found"
                    End If
                End If
            End If

            If item.modelFile IsNot Nothing AndAlso item.modelFile.Length > 0 Then
                Dim path As String = System.IO.Path.Combine(dir, item.modelFile)

                If System.IO.File.Exists(path) Then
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

    ''' <summary>
    ''' 流式模型仓库写入器：每训练完一个表型就立即落盘并丢弃运行时对象，
    ''' 内存中只保留轻量索引记录，因此可以安全地训练上千个表型。
    ''' </summary>
    ''' <remarks>
    ''' 全量训练（2652 个表型 × 约 8MB/模型）如果先在内存里攒齐再统一落盘，
    ''' 峰值会达到 20GB 以上；流式写入把「模型生命周期」压缩到单次迭代之内，
    ''' 峰值与表型总数无关。
    ''' </remarks>
    Public NotInheritable Class ModelStoreWriter

        ''' <summary>模型仓库目录</summary>
        Public ReadOnly Property Directory As String
        ''' <summary>Pfam 词表与编码配置（写入 pfam_vocabulary.json）</summary>
        Public ReadOnly Property Embedding As PfamEmbedding
        ''' <summary>训练集样本数量（写入 index.json，仅用于诊断）</summary>
        Public Property SampleCount As Integer = 0
        ''' <summary>是否输出写入日志</summary>
        Public Property Verbose As Boolean = True

        Private ReadOnly records As New List(Of PhenotypeModelIndex)()
        Private ReadOnly sync As New Object()

        Public Sub New(dir As String, embedding As PfamEmbedding,
                       Optional sampleCount As Integer = 0,
                       Optional verbose As Boolean = True)
            If String.IsNullOrEmpty(dir) Then
                Throw New ArgumentException("the model repository directory can not be empty!", NameOf(dir))
            End If

            Me.Directory = dir
            Me.Embedding = embedding
            Me.SampleCount = sampleCount
            Me.Verbose = verbose

            If Not System.IO.Directory.Exists(dir) Then
                Call System.IO.Directory.CreateDirectory(dir)
            End If

            Call Modules.ScaledSvmCodecRegistration.EnsureRegistered()
        End Sub

        ''' <summary>已经写入的模型数量</summary>
        Public ReadOnly Property Count As Integer
            Get
                SyncLock sync
                    Return records.Count
                End SyncLock
            End Get
        End Property

        ''' <summary>
        ''' 写入一个表型模型；返回之后调用方应立即丢弃该模型对象。
        ''' </summary>
        Public Sub Write(trait_name As String, model As Models.PhenotypeModel)
            SyncLock sync
                Dim record As PhenotypeModelIndex = ModelLoader.SaveOne(Directory, trait_name, records.Count, model)

                Call records.Add(record)

                If Verbose Then
                    Console.WriteLine($"  [{records.Count}] {record.trait_name}: {record.status}" &
                                      If(record.modelFile.Length > 0, "", $" ({record.errorMessage})"))
                End If
            End SyncLock
        End Sub

        ''' <summary>写出 index.json 与 pfam_vocabulary.json，返回指向该仓库的加载器</summary>
        Public Function Complete() As ModelLoader
            Dim snapshot As PhenotypeModelIndex()

            SyncLock sync
                snapshot = records.ToArray()
            End SyncLock

            Call ModelLoader.SaveIndex(Directory, Embedding, snapshot, SampleCount, Verbose)

            Return New ModelLoader With {
                .Models = New Dictionary(Of String, Models.PhenotypeModel)(),
                .Embedding = Embedding,
                .Directory = Directory,
                .Index = snapshot,
                .Lazy = True
            }
        End Function

    End Class
End Namespace
