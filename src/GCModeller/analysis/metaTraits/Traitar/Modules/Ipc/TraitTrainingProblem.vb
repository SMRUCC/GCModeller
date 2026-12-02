' ============================================================================
' TraitTrainingProblem.vb
'
' IPC 多进程训练的单表型载荷：主进程把某一个表型的样本行展开成稠密特征矩阵
' 之后，把「矩阵 + 标签 + 超参快照 + 输出仓库信息」打包成一个载荷对象，
' 通过 Darwinism.HPC.Parallel 的 SocketRef 临时文件传到 batch 子进程。
'
' 之所以传「展开后的矩阵」而不是「原始 Pfam 计数目录」：
'   1. 子进程如果自己重建 TraitTrainingSet，就要把全部基因组的 Pfam 计数
'      重新解析一遍，代价为 O(基因组数 x 注释条数) 并且乘以进程数；
'   2. 单表型的矩阵只包含「该表型有标注」的样本行（通常远小于总样本数），
'      载荷只有几十 MB 量级。
'
' 载荷使用类级 <EmitStream> 特性绑定自定义二进制编解码器，StreamEmit 的
' handleSerialize / handleCreate 在 StreamMethods.Auto 分支会读取类级特性，
' 因此主进程写、子进程读都会自动走 TraitTrainingProblemFile，无需再手动
' 调用 SlaveTask.Emit(...) 注册。
' ============================================================================

Imports Darwinism.HPC.Parallel

Namespace Traitar.Modules.Ipc

    ''' <summary>
    ''' 单个表型的跨进程训练载荷
    ''' </summary>
    <EmitStream(GetType(TraitTrainingProblemFile))>
    Public Class TraitTrainingProblem

        ''' <summary>模型仓库目录，子进程训练完成后直接把模型写入该目录</summary>
        Public Property Repository As String
        ''' <summary>
        ''' 该表型在本次训练序列（<c>FilterTraits</c> 的结果）之中的序号，
        ''' 用作模型文件名前缀，保证不同并发度下的产物完全可复现。
        ''' </summary>
        Public Property Index As Integer

        ' --- 表型元数据（跨进程还原 PhenotypeTrait 所需的最小集合） ---

        Public Property TraitName As String
        Public Property DataType As String
        Public Property Unit As String
        Public Property Group1 As String
        Public Property Group2 As String

        ' --- 训练数据 ---

        ''' <summary>特征维度数量（Pfam 词表长度）</summary>
        Public Property Dims As Integer
        ''' <summary>行对齐 <c>PfamEmbedding.dimensionNames</c> 的稠密特征矩阵</summary>
        Public Property X As Double()()
        ''' <summary>与 <see cref="X"/> 行对齐的标签文本</summary>
        Public Property Labels As String()

        ' --- 训练超参 ---

        Public Property Folds As Integer
        Public Property Seed As Integer
        Public Property AutoWeight As Boolean
        Public Property ManualWeights As Double()
        Public Property MinSamples As Integer
        Public Property Compact As Boolean
        Public Property Verbose As Boolean
        ''' <summary>子进程内部的并行度（主进程按「核数 / 并发进程数」算好后下发）</summary>
        Public Property InnerDegree As Integer

        ''' <summary>参与训练的样本数量</summary>
        Public ReadOnly Property SampleCount As Integer
            Get
                Return If(Me.Labels Is Nothing, 0, Me.Labels.Length)
            End Get
        End Property

        ''' <summary>
        ''' 还原出子进程侧需要的表型元数据对象
        ''' </summary>
        Public Function GetTrait() As PhenotypeTrait
            Return New PhenotypeTrait With {
                .trait_name = TraitName,
                .data_type = DataType,
                .unit = Unit,
                .group_1_category = Group1,
                .group_2_subcategory = Group2
            }
        End Function

        Public Overrides Function ToString() As String
            Return $"[{Index}] {TraitName}, samples={SampleCount}, dims={Dims}, inner={InnerDegree}"
        End Function

    End Class

End Namespace
