Namespace Traitar

    ''' <summary>
    ''' 流式模型仓库写入器：每训练完一个表型就立即落盘并丢弃运行时对象，
    ''' 内存中只保留轻量索引记录，因此可以安全地训练上千个表型。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 全量训练（2652 个表型 × 约 8MB/模型）如果先在内存里攒齐再统一落盘，
    ''' 峰值会达到 20GB 以上；流式写入把「模型生命周期」压缩到单次迭代之内，
    ''' 峰值与表型总数无关。
    ''' </para>
    ''' <para>
    ''' 索引在**构造时**就写一次（词表同时落盘），之后每完成一个表型再原子刷新一次。
    ''' 这样即使训练被中断，仓库里也已经有一份可用的 index.json，
    ''' <c>load.trait_models</c> 可以直接读取已经训练好的表型。
    ''' </para>
    ''' <para>
    ''' <c>resumeTraining=True</c> 时会把磁盘上已有的索引读回来作为起点：既有记录被保留，
    ''' 新模型的文件序号接在它们之后（<see cref="NextIndex"/>），因此续训不会覆盖
    ''' 已经训练好的模型。
    ''' </para>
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

        ''' <summary>
        ''' 本轮训练的文件序号起点。续训时等于既有记录数，新模型不会覆盖旧文件。
        ''' </summary>
        Public ReadOnly Property NextIndex As Integer
            Get
                Return nextIndexValue
            End Get
        End Property

        ''' <summary>仓库首次创建时间（续写时保留旧值，不被刷新覆盖）</summary>
        Public ReadOnly Property CreatedTime As String
            Get
                Return createdTimeValue
            End Get
        End Property

        Private ReadOnly records As New List(Of PhenotypeModelIndex)()
        ''' <summary>
        ''' 由子进程（IPC）或主进程线程落盘之后回填的索引记录：
        ''' key = 表型在仓库之中的**绝对**文件序号（续训时已经包含偏移）
        ''' </summary>
        Private ReadOnly slots As New SortedDictionary(Of Integer, PhenotypeModelIndex)()
        Private ReadOnly sync As New Object()
        Private nextIndexValue As Integer
        Private createdTimeValue As String

        ''' <param name="dir">模型仓库目录</param>
        ''' <param name="embedding">Pfam 词表与编码配置</param>
        ''' <param name="sampleCount">训练集样本数量（仅用于诊断）</param>
        ''' <param name="verbose">是否输出写入日志</param>
        ''' <param name="resumeTraining">
        ''' 为 <c>True</c> 时读取并保留磁盘上已有的索引记录（断点续训）。
        ''' 若仓库里的词表与 <paramref name="embedding"/> 不一致则直接抛异常，
        ''' 因为「新旧词表混用」会静默产出错误的模型。
        ''' </param>
        Public Sub New(dir As String, embedding As PfamEmbedding,
                       Optional sampleCount As Integer = 0,
                       Optional verbose As Boolean = True,
                       Optional resumeTraining As Boolean = False)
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

            If resumeTraining Then
                Dim existing As ModelStoreIndex = ModelLoader.LoadIndex(dir)

                If existing IsNot Nothing Then
                    Call validateResume(dir, existing, embedding)

                    If existing.models IsNot Nothing Then
                        Call records.AddRange(existing.models)
                    End If

                    createdTimeValue = existing.createdTime
                End If
            End If

            nextIndexValue = records.Count

            ' 先落词表、再落索引：仓库从第一秒起就是可加载的完整仓库
            If embedding IsNot Nothing Then
                Call embedding.Save(System.IO.Path.Combine(dir, ModelLoader.VOCABULARY_FILE))
            End If

            Call FlushIndex()
        End Sub

        ''' <summary>
        ''' 校验续训仓库的词表与新数据集是否描述同一个特征空间。
        ''' </summary>
        ''' <remarks>
        ''' 空仓库（索引里没有任何记录）不做比较：允许用一份新词表重新开始。
        ''' </remarks>
        Private Shared Sub validateResume(dir As String, existing As ModelStoreIndex, embedding As PfamEmbedding)
            If existing.models Is Nothing OrElse existing.models.Length = 0 Then
                Return
            End If
            If embedding Is Nothing Then
                Throw New InvalidOperationException(
                    "resume training requires the pfam vocabulary of the dataset: " &
                    "build it with `load.pfam_vocabulary(repo = ...)` before `phenotype.problem`.")
            End If

            Dim dims As Integer = embedding.GetDimensionCount()

            If existing.dimensions > 0 AndAlso existing.dimensions <> dims Then
                Throw New InvalidOperationException(
                    $"the existing model repository has {existing.dimensions} pfam dimension(s), " &
                    $"but the dataset has {dims}. reload the vocabulary of the repository with " &
                    "`load.pfam_vocabulary(repo = ...)` and rebuild the training dataset with it, " &
                    "or train into a new repository directory.")
            End If

            Dim vocabulary As PfamEmbedding = ModelLoader.LoadVocabulary(dir)

            If vocabulary Is Nothing Then
                Throw New InvalidOperationException(
                    $"the pfam vocabulary of the model repository '{dir}' is missing: " &
                    "restore 'pfam_vocabulary.json', or delete the repository and retrain from scratch.")
            End If
            If Not vocabulary.SameVocabulary(embedding) Then
                Throw New InvalidOperationException(
                    "the pfam vocabulary of the existing model repository does not match the current dataset: " &
                    "reload it with `load.pfam_vocabulary(repo = ...)` instead of rebuilding a new one.")
            End If
        End Sub

        ''' <summary>已经完成（模型文件确实存在）的表型名集合</summary>
        ''' <remarks>
        ''' <c>status = skipped</c>（样本不足、单表型训练失败）不计入，
        ''' 下一次续训会重新尝试它们。
        ''' </remarks>
        Public ReadOnly Property CompletedTraits As HashSet(Of String)
            Get
                Dim completed As New HashSet(Of String)(StringComparer.Ordinal)

                SyncLock sync
                    For Each item As PhenotypeModelIndex In Merge()
                        If ModelLoader.IsRecordAvailable(Directory, item) Then
                            Call completed.Add(item.trait_name)
                        End If
                    Next
                End SyncLock

                Return completed
            End Get
        End Property

        ''' <summary>已经写入的模型数量（含续训继承的旧记录）</summary>
        Public ReadOnly Property Count As Integer
            Get
                SyncLock sync
                    Return Merge().Length
                End SyncLock
            End Get
        End Property

        ''' <summary>
        ''' 回填一条已经落盘的模型索引记录，并立即原子刷新 index.json。
        ''' </summary>
        ''' <param name="order">
        ''' 该表型在仓库之中的绝对文件序号（续训时已经包含 <see cref="NextIndex"/> 偏移）。
        ''' </param>
        ''' <param name="record">执行训练的进程回传的索引记录</param>
        ''' <remarks>
        ''' IPC 模式下模型由子进程直接写入 <see cref="Directory"/>，主进程只负责汇总索引；
        ''' 序号是绝对序号，因此无论并发度如何，文件名与 index.json 顺序都一致。
        ''' </remarks>
        Public Sub SetIndex(order As Integer, record As PhenotypeModelIndex)
            If record Is Nothing Then
                Return
            End If

            SyncLock sync
                slots(order) = record

                Call FlushIndex()

                If Verbose Then
                    Console.WriteLine($"  [{Merge().Length}] {record.trait_name}: {record.status}" &
                                      If(String.IsNullOrEmpty(record.errorMessage), "", $" ({record.errorMessage})"))
                End If
            End SyncLock
        End Sub

        ''' <summary>
        ''' 写入一个表型模型并立即刷新索引；返回之后调用方应立即丢弃该模型对象。
        ''' </summary>
        Public Sub Write(trait_name As String, model As Models.PhenotypeModel)
            SyncLock sync
                Dim record As PhenotypeModelIndex = ModelLoader.SaveOne(Directory, trait_name, nextIndexValue, model)

                nextIndexValue += 1
                Call records.Add(record)
                Call FlushIndex()

                If Verbose Then
                    Console.WriteLine($"  [{Merge().Length}] {record.trait_name}: {record.status}" &
                                      If(record.modelFile.Length > 0, "", $" ({record.errorMessage})"))
                End If
            End SyncLock
        End Sub

        ''' <summary>
        ''' 原子刷新 index.json（不重写词表），返回本次刷新的完整快照。
        ''' </summary>
        Public Function FlushIndex() As PhenotypeModelIndex()
            SyncLock sync
                Dim snapshot As PhenotypeModelIndex() = Merge()

                Call ModelLoader.SaveIndex(Directory, Embedding, snapshot, SampleCount,
                                           Verbose:=False,
                                           writeVocabulary:=False,
                                           createdTime:=createdTimeValue)

                Return snapshot
            End SyncLock
        End Function

        ''' <summary>合并「续训继承的旧记录」与「本轮按序号回填的记录」</summary>
        Private Function Merge() As PhenotypeModelIndex()
            Dim merged As New List(Of PhenotypeModelIndex)(records)

            If slots.Count > 0 Then
                ' IPC / 多线程路径：序号是绝对序号，按它排序即与文件前缀一致
                Call merged.AddRange(slots.Values)
            End If

            Return merged.ToArray()
        End Function

        ''' <summary>刷新索引，返回指向该仓库的加载器</summary>
        Public Function Complete() As ModelLoader
            Dim snapshot As PhenotypeModelIndex()

            SyncLock sync
                snapshot = FlushIndex()
            End SyncLock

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
