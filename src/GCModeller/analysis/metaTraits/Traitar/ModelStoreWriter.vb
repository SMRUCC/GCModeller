Namespace Traitar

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
        ''' <summary>
        ''' IPC 多进程模式下由子进程落盘、主进程回填的索引记录：
        ''' key = 表型在本次训练序列之中的序号
        ''' </summary>
        Private ReadOnly slots As New SortedDictionary(Of Integer, PhenotypeModelIndex)()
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
                    Return records.Count + slots.Count
                End SyncLock
            End Get
        End Property

        ''' <summary>
        ''' 回填一条已经由 <b>子进程</b> 落盘的模型索引记录。
        ''' </summary>
        ''' <param name="order">
        ''' 该表型在本次训练序列之中的序号（同时也是模型文件名的数字前缀）。
        ''' </param>
        ''' <param name="record">子进程回传的索引记录</param>
        ''' <remarks>
        ''' IPC 模式下模型由子进程直接写入 <see cref="Directory"/>，
        ''' 主进程不再持有模型对象，只负责按序号汇总索引，
        ''' 这样即使并发度不同，最终的文件名与 index.json 顺序也完全一致。
        ''' </remarks>
        Public Sub SetIndex(order As Integer, record As PhenotypeModelIndex)
            If record Is Nothing Then
                Return
            End If

            SyncLock sync
                slots(order) = record

                If Verbose Then
                    Console.WriteLine($"  [{slots.Count}] {record.trait_name}: {record.status}" &
                                      If(String.IsNullOrEmpty(record.errorMessage), "", $" ({record.errorMessage})"))
                End If
            End SyncLock
        End Sub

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
                If slots.Count > 0 Then
                    ' IPC 模式：按表型序号稳定排序，保证与并发度无关的可复现输出
                    snapshot = slots.Values.ToArray()
                Else
                    snapshot = records.ToArray()
                End If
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