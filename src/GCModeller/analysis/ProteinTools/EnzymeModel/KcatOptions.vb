Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports Ens = Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble

Namespace Kcat

    ''' <summary>
    ''' 酶催化反应预测目标的列索引定义。
    ''' </summary>
    ''' <remarks>
    ''' 目标空间固定为 11 列，顺序为：
    ''' <c>kcat, Vmax, Km</c>（连续量，前三列）、<c>direction</c>（第 4 列，0 表示可逆、1 表示不可逆）、
    ''' <c>EC1 … EC7</c>（第 5 至 11 列，EC 号一级分类的 one-hot 编码）。
    ''' 该顺序在所有标签矩阵、CNN 辅助回归头与模型持久化文件里保持一致。
    ''' </remarks>
    Public Module KcatTargetIndex

        ''' <summary>kcat 催化常数的列下标。</summary>
        Public Const KCAT As Integer = 0
        ''' <summary>Vmax 最大反应速率的列下标。</summary>
        Public Const VMAX As Integer = 1
        ''' <summary>Km 米氏常数的列下标。</summary>
        Public Const KM As Integer = 2
        ''' <summary>连续动力学目标的列数量，固定为 3（不含方向与 EC 分类）。</summary>
        Public Const ContinuousCount As Integer = 3
        ''' <summary>反应方向的列下标（0 可逆、1 不可逆）。</summary>
        Public Const Direction As Integer = 3
        ''' <summary>EC 号一级分类 one-hot 编码的起始列下标。</summary>
        Public Const EcBase As Integer = 4
        ''' <summary>EC 号一级分类的类别数量，固定为 7（EC 1 ~ EC 7）。</summary>
        Public Const EcCount As Integer = 7
        ''' <summary>全部预测目标的维度，固定为 11。</summary>
        Public Const Count As Integer = EcBase + EcCount

        ''' <summary>EC 一级分类的标准名称，下标 0 对应 EC 1。</summary>
        Public ReadOnly Property EcLevel1Names As String()
            Get
                Return New String() {
                    "oxidoreductase", "transferase", "hydrolase", "lyase",
                    "isomerase", "ligase", "translocase"
                }
            End Get
        End Property

        ''' <summary>返回按列下标顺序排列的目标名称。</summary>
        ''' <returns>长度为 <see cref="Count"/> 的名称数组。</returns>
        Public ReadOnly Property Names As String()
            Get
                Dim items As New List(Of String) From {"kcat", "Vmax", "Km", "direction"}

                For i As Integer = 1 To EcCount
                    Call items.Add($"EC{i}")
                Next

                Return items.ToArray()
            End Get
        End Property

    End Module

    ''' <summary>
    ''' 蛋白序列编码为二维距离矩阵的参数。
    ''' </summary>
    Public Class ProteinMatrixOptions

        ''' <summary>输出矩阵的边长（像素数）。默认 32。</summary>
        Public Property GridSize As Integer = 32

        ''' <summary>氨基酸组成描述子的权重系数。默认 1.0。</summary>
        Public Property CompositionWeight As Double = 1.0

        ''' <summary>氨基酸理化性质描述子的权重系数。默认 2.0。</summary>
        Public Property PhysChemWeight As Double = 2.0

        ''' <summary>输出的通道数量：距离通道与组成相似度通道，固定为 2。</summary>
        Public ReadOnly Property ChannelCount As Integer
            Get
                Return 2
            End Get
        End Property

        ''' <summary>校验参数合法性的。</summary>
        ''' <param name="error">校验失败时的错误说明。</param>
        ''' <returns>参数是否合法。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If GridSize < 8 Then
                [error] = "ProteinMatrixOptions.GridSize 不应小于 8"
                Return False
            End If
            If CompositionWeight < 0 OrElse PhysChemWeight < 0 Then
                [error] = "ProteinMatrixOptions 的权重系数不能为负数"
                Return False
            End If
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 代谢物分子结构编码为二维网格矩阵的参数。
    ''' </summary>
    Public Class MoleculeMatrixOptions

        ''' <summary>输出矩阵的边长（像素数）。默认 32。</summary>
        Public Property GridSize As Integer = 32

        ''' <summary>2D 布局的随机种子，固定之后同一个分子每次产生相同的矩阵。</summary>
        Public Property LayoutSeed As Integer = 12345

        ''' <summary>2D 布局力导向精修的迭代轮数。</summary>
        Public Property LayoutIterations As Integer = 300

        ''' <summary>坐标归一化后保留的边界空白比例（0 表示紧贴边界）。</summary>
        Public Property Padding As Double = 0.06

        ''' <summary>输出的通道数量，固定为 13。</summary>
        Public ReadOnly Property ChannelCount As Integer
            Get
                Return MoleculeGridEncoder.ChannelCount
            End Get
        End Property

        ''' <summary>校验参数合法性。</summary>
        ''' <param name="error">校验失败时的错误说明。</param>
        ''' <returns>参数是否合法。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If GridSize < 8 Then
                [error] = "MoleculeMatrixOptions.GridSize 不应小于 8"
                Return False
            End If
            If Padding < 0 OrElse Padding >= 0.5 Then
                [error] = "MoleculeMatrixOptions.Padding 应位于 [0, 0.5) 区间"
                Return False
            End If
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 卷积分支可用的参数更新算法。
    ''' </summary>
    Public Enum CnnSolver

        ''' <summary>Adam 自适应矩估计。收敛快但在小批量下容易振荡。</summary>
        Adam

        ''' <summary>带惯性的随机梯度下降，数值最稳定，适合作特征提取分支。</summary>
        SGD

        ''' <summary>AdaGrad 累积梯度平方。</summary>
        AdaGrad

    End Enum

    ''' <summary>
    ''' 单个 2D CNN 特征提取分支的训练参数。
    ''' </summary>
    Public Class CnnBranchOptions

        ''' <summary>分支输出的特征向量维度。</summary>
        Public Property EmbeddingSize As Integer = 64

        ''' <summary>各卷积层的输出通道数量，数组长度即卷积层数量。默认三层。</summary>
        Public Property ConvFilters As Integer() = New Integer() {16, 32, 32}

        ''' <summary>卷积核的边长（方形核）。</summary>
        Public Property KernelSize As Integer = 3

        ''' <summary>卷积的滑动步长。</summary>
        Public Property Stride As Integer = 1

        ''' <summary>卷积的零填充宽度。</summary>
        Public Property Padding As Integer = 1

        ''' <summary>最大池化窗口的边长。</summary>
        Public Property PoolSize As Integer = 2

        ''' <summary>训练轮数。</summary>
        Public Property Epochs As Integer = 40

        ''' <summary>每批更新的样本数量。</summary>
        Public Property BatchSize As Integer = 16

        ''' <summary>
        ''' 每个训练轮次最多参与更新的样本数量；小于等于 0 表示使用全部样本。
        ''' </summary>
        ''' <remarks>
        ''' 纯托管实现的 2D 卷积在数万条样本上单轮耗时随样本量超线性增长（大数组分配触发
        ''' LOH 回收），因此大样本集时按轮随机抽样：每一轮都重新洗牌并截取前
        ''' <c>EpochSampleSize</c> 条，多个轮次累计仍然覆盖全部样本。
        ''' </remarks>
        Public Property EpochSampleSize As Integer = 0

        ''' <summary>权重初始化的随机种子，保证同一配置下的训练结果可复现。</summary>
        Public Property Seed As Integer = 42

        ''' <summary>参数更新算法，默认使用数值最稳定的 SGD。</summary>
        Public Property Solver As CnnSolver = CnnSolver.SGD

        ''' <summary>SGD 的动量系数。</summary>
        Public Property Momentum As Double = 0.9

        ''' <summary>优化器的学习率。</summary>
        Public Property LearningRate As Double = 0.002

        ''' <summary>L2 正则化系数。</summary>
        Public Property L2Decay As Single = 0.0001

        ''' <summary>全连接层的 dropout 概率，0 表示不使用 dropout。</summary>
        Public Property Dropout As Double = 0.0

        ''' <summary>校验参数合法性。</summary>
        ''' <param name="error">校验失败时的错误说明。</param>
        ''' <returns>参数是否合法。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If EmbeddingSize < 4 Then
                [error] = "CnnBranchOptions.EmbeddingSize 不应小于 4"
                Return False
            End If
            If ConvFilters Is Nothing OrElse ConvFilters.Length < 1 Then
                [error] = "CnnBranchOptions.ConvFilters 至少需要一层卷积"
                Return False
            End If
            If ConvFilters.Any(Function(f) f < 1) Then
                [error] = "CnnBranchOptions.ConvFilters 的每个通道数必须为正整数"
                Return False
            End If
            If Epochs < 1 OrElse BatchSize < 1 Then
                [error] = "CnnBranchOptions 的 Epochs 与 BatchSize 必须为正整数"
                Return False
            End If
            If LearningRate <= 0 Then
                [error] = "CnnBranchOptions.LearningRate 必须为正数"
                Return False
            End If
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 集成学习融合层的配置。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 融合层由五个集成模型组成：kcat / Vmax / Km 三个回归目标各用一个
    ''' <c>VotingRegressor</c>（随机森林 + XGBoost + SVR 的加权平均），
    ''' 反应方向用一个二分类 <c>VotingClassifier</c>（逻辑回归 + XGBoost），
    ''' EC 号一级分类用一个 7 类 <c>VotingClassifier</c>（SVM + 朴素贝叶斯）。
    ''' </para>
    ''' <para>
    ''' 基学习器的选择受集成模块的硬约束限制：<c>LogisticClassifierLearner</c> 与
    ''' <c>XGBoostClassifierLearner</c> 只支持二分类，多分类必须使用 SVM 或朴素贝叶斯，
    ''' 因此方向与 EC 的分类器基学习器清单不可互换。
    ''' </para>
    ''' <para>
    ''' 本类型只包含基础类型与基础类型数组，<see cref="KcatModelText"/> 可以逐字段往返。
    ''' </para>
    ''' </remarks>
    Public Class EnsembleOptions

        ''' <summary>
        ''' 离散目标（方向与 EC one-hot）在写入 CNN 辅助回归头之前的放大系数。
        ''' </summary>
        ''' <remarks>
        ''' 连续目标已经过 z-score 标准化，量级约为 1；方向与 one-hot 是 0/1，若按原值参与
        ''' 平方误差会被连续列的梯度淹没。放大之后离散列在辅助头的损失中拥有可比权重，
        ''' 嵌入因此同时携带连续与离散信息。该系数只在辅助头内部使用，融合层不使用。
        ''' </remarks>
        Public Property AuxScale As Double = 2.0

        ''' <summary>随机森林的树的棵数。</summary>
        Public Property ForestTrees As Integer = 60

        ''' <summary>随机森林单棵树允许的最大分支数。</summary>
        Public Property ForestMaxBranch As Integer = 2000

        ''' <summary>XGBoost 回归器的提升轮数。</summary>
        Public Property XGBoostRounds As Integer = 120

        ''' <summary>XGBoost 回归器单棵树的最大深度。</summary>
        Public Property XGBoostMaxDepth As Integer = 4

        ''' <summary>XGBoost 分类器（反应方向）的提升轮数。</summary>
        Public Property ClassifierRounds As Integer = 60

        ''' <summary>XGBoost 分类器（反应方向）单棵树的最大深度。</summary>
        Public Property ClassifierMaxDepth As Integer = 4

        ''' <summary>SVR 的惩罚系数。</summary>
        Public Property SvrC As Double = 8.0

        ''' <summary>SVR 的不敏感带宽度。</summary>
        Public Property SvrEpsilon As Double = 0.05

        ''' <summary>SVR 的 RBF 核宽度；小于等于 0 时自动取特征数的倒数。</summary>
        Public Property SvrGamma As Double = 0.0

        ''' <summary>回归投票器中「随机森林 / XGBoost / SVR」的权重。</summary>
        Public Property RegressionWeights As Double() = New Double() {1.0, 1.0, 1.0}

        ''' <summary>方向分类投票器中「逻辑回归 / XGBoost」的权重。</summary>
        Public Property DirectionWeights As Double() = New Double() {1.0, 1.0}

        ''' <summary>
        ''' EC 分类投票器中「SVM / 朴素贝叶斯」的权重。
        ''' </summary>
        ''' <remarks>
        ''' CNN 嵌入是标准化之后的连续特征，而朴素贝叶斯在连续特征上几乎没有判别力，
        ''' 因此 SVM 在投票中占主导，朴素贝叶斯只提供一个小权重的先验修正。
        ''' </remarks>
        Public Property EcWeights As Double() = New Double() {4.0, 1.0}

        ''' <summary>EC 分类器的投票模式，默认软投票（概率加权平均）。</summary>
        Public Property EcVoting As Ens.VotingMode = Ens.VotingMode.Soft

        ''' <summary>
        ''' 某个类别参与训练所需的最少样本数。样本数不足的类别会被剔除并记录告警，
        ''' 避免 SVM 与朴素贝叶斯在极少数类上退化。
        ''' </summary>
        Public Property MinSamplesPerClass As Integer = 5

        ''' <summary>基学习器的随机种子。</summary>
        Public Property Seed As Integer = 42

        ''' <summary>
        ''' 是否启用「基学习器性能守卫」。
        ''' </summary>
        ''' <remarks>
        ''' SVR 在个别目标列上可能发散（RBF 核在高维标准化特征上的外推），一旦参与加权平均
        ''' 就会把整个回归结果拉偏。启用守卫之后，回归端会先在训练集上评估每个基学习器的 R²，
        ''' 低于 <see cref="MinBaseR2"/> 的基学习器权重被置零并记录告警，避免单个算法拖垮投票。
        ''' </remarks>
        Public Property GuardBaseModels As Boolean = True

        ''' <summary>基学习器参与投票所需的最小训练集 R²。</summary>
        Public Property MinBaseR2 As Double = 0.05

        ''' <summary>
        ''' 核方法基学习器（SVR / SVM）最多使用的训练行数；小于等于 0 表示不限。
        ''' </summary>
        ''' <remarks>
        ''' 随机森林与 XGBoost 的训练代价随样本量近似线性，可以直接吃下全部样本；
        ''' 而 libsvm 的求解器在高维标准化特征上容易跑到迭代上限，代价随样本量平方增长。
        ''' 因此只对核方法做行数上限：SVR 用随机子样本，EC 的 SVM 用按类别分层的子样本，
        ''' 以保证各类别都仍有代表，其余学习器始终使用全部样本。
        ''' </remarks>
        Public Property MaxKernelSamples As Integer = 1200

        ''' <summary>校验参数合法性。</summary>
        ''' <param name="error">校验失败时的错误说明。</param>
        ''' <returns>参数是否合法。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If AuxScale <= 0 Then
                [error] = "EnsembleOptions.AuxScale 必须为正数"
                Return False
            End If
            If ForestTrees < 1 OrElse XGBoostRounds < 1 OrElse XGBoostMaxDepth < 1 Then
                [error] = "EnsembleOptions 的 ForestTrees / XGBoostRounds / XGBoostMaxDepth 必须为正整数"
                Return False
            End If
            If SvrC <= 0 OrElse SvrEpsilon < 0 Then
                [error] = "EnsembleOptions 的 SvrC 必须为正数、SvrEpsilon 不能为负数"
                Return False
            End If
            If MinSamplesPerClass < 1 Then
                [error] = "EnsembleOptions.MinSamplesPerClass 必须为正整数"
                Return False
            End If
            If MinBaseR2 < -1.0 Then
                [error] = "EnsembleOptions.MinBaseR2 不应小于 -1"
                Return False
            End If
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 酶催化反应模型的整体配置。
    ''' </summary>
    Public Class KcatOptions

        ''' <summary>蛋白序列编码参数。</summary>
        Public Property Protein As New ProteinMatrixOptions

        ''' <summary>底物分子编码参数。</summary>
        Public Property Molecule As New MoleculeMatrixOptions

        ''' <summary>产物分子编码参数。</summary>
        Public Property Product As New MoleculeMatrixOptions

        ''' <summary>蛋白分支的 CNN 参数。</summary>
        Public Property ProteinBranch As New CnnBranchOptions With {.EmbeddingSize = 64}

        ''' <summary>底物分支的 CNN 参数。</summary>
        Public Property MoleculeBranch As New CnnBranchOptions With {.EmbeddingSize = 32}

        ''' <summary>产物分支的 CNN 参数。</summary>
        Public Property ProductBranch As New CnnBranchOptions With {.EmbeddingSize = 32}

        ''' <summary>集成学习融合层的参数。</summary>
        Public Property Ensemble As New EnsembleOptions

        ''' <summary>数据划分与初始化的随机种子。</summary>
        Public Property Seed As Integer = 42

        ''' <summary>连续目标值的变换参数；为 <c>Nothing</c> 时将在训练阶段自动拟合。</summary>
        Public Property Transform As KcatTargetTransform

        ''' <summary>校验全部子配置的合法性。</summary>
        ''' <param name="error">校验失败时的错误说明。</param>
        ''' <returns>配置是否合法。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If Not Protein.Validate([error]) Then Return False
            If Not Molecule.Validate([error]) Then Return False
            If Not Product.Validate([error]) Then Return False
            If Not ProteinBranch.Validate([error]) Then Return False
            If Not MoleculeBranch.Validate([error]) Then Return False
            If Not ProductBranch.Validate([error]) Then Return False
            If Not Ensemble.Validate([error]) Then Return False
            Return True
        End Function

        ''' <summary>
        ''' 通过文本序列化做一次深度拷贝，得到与当前实例完全独立的配置快照。
        ''' </summary>
        ''' <returns>新的配置实例。</returns>
        Public Function DeepClone() As KcatOptions
            Return KcatModelText.Deserialize(Of KcatOptions)(KcatModelText.Serialize(Me))
        End Function

    End Class

    ''' <summary>
    ''' kcat / Vmax / Km 三个目标值的变换器：可选的 log10 变换加 z-score 标准化。
    ''' 训练前把物理量纲压缩到可比较的数值区间，预测之后再逆变换回原始量纲。
    ''' </summary>
    Public Class KcatTargetTransform

        ''' <summary>每个目标是否先取以 10 为底的对数。默认 kcat 与 Km 取对数。</summary>
        Public Property Log10 As Boolean() = New Boolean() {True, False, True}

        ''' <summary>每个目标在对数变换之后的均值。</summary>
        Public Property Mean As Double() = New Double() {0, 0, 0}

        ''' <summary>每个目标在对数变换之后的标准差。</summary>
        Public Property Std As Double() = New Double() {1, 1, 1}

        ''' <summary>创建一个使用默认配置（kcat/Km 取对数，未拟合）的变换器。</summary>
        ''' <returns>新的变换器实例。</returns>
        Public Shared Function CreateDefault() As KcatTargetTransform
            Return New KcatTargetTransform()
        End Function

        ''' <summary>
        ''' 在原始物理量纲的标签矩阵上拟合均值与标准差。
        ''' </summary>
        ''' <param name="y">形状为 [样本数, 3] 的原始标签矩阵。</param>
        Public Sub Fit(y As Double()())
            If y Is Nothing OrElse y.Length = 0 Then
                Throw New ArgumentException("标签矩阵不能为空", NameOf(y))
            End If

            Call ensureShape()

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim values As Double() = New Double(y.Length - 1) {}

                For i As Integer = 0 To y.Length - 1
                    values(i) = If(Log10(j), safeLog10(y(i)(j)), y(i)(j))
                Next

                Dim m As Double = average(values)
                Dim s As Double = deviation(values, m)

                Mean(j) = m
                Std(j) = If(s <= 0.000000001, 1.0, s)
            Next
        End Sub

        ''' <summary>把单个原始目标向量变换到训练空间。</summary>
        ''' <param name="raw">长度为 3 的原始目标向量。</param>
        ''' <returns>变换后的目标向量。</returns>
        Public Function Transform(raw As Double()) As Double()
            Call ensureShape()

            Dim z As Double() = New Double(KcatTargetIndex.ContinuousCount - 1) {}

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim v As Double = If(Log10(j), safeLog10(raw(j)), raw(j))

                z(j) = (v - Mean(j)) / Std(j)
            Next

            Return z
        End Function

        ''' <summary>把标签矩阵整体变换到训练空间。</summary>
        ''' <param name="raw">形状为 [样本数, 3] 的原始标签矩阵。</param>
        ''' <returns>形状相同的变换后矩阵。</returns>
        Public Function Transform(raw As Double()()) As Double()()
            Dim z As Double()() = New Double(raw.Length - 1)() {}

            For i As Integer = 0 To raw.Length - 1
                z(i) = Transform(raw(i))
            Next

            Return z
        End Function

        ''' <summary>把单个训练空间的目标向量还原为原始物理量纲。</summary>
        ''' <param name="z">长度为 3 的训练空间目标向量。</param>
        ''' <returns>还原后的目标向量。</returns>
        Public Function Inverse(z As Double()) As Double()
            Call ensureShape()

            Dim raw As Double() = New Double(KcatTargetIndex.ContinuousCount - 1) {}

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim v As Double = z(j) * Std(j) + Mean(j)

                raw(j) = If(Log10(j), Math.Pow(10, v), v)
            Next

            Return raw
        End Function

        ''' <summary>把预测矩阵整体还原为原始物理量纲。</summary>
        ''' <param name="z">形状为 [样本数, 3] 的训练空间预测矩阵。</param>
        ''' <returns>还原后的矩阵。</returns>
        Public Function Inverse(z As Double()()) As Double()()
            Dim raw As Double()() = New Double(z.Length - 1)() {}

            For i As Integer = 0 To z.Length - 1
                raw(i) = Inverse(z(i))
            Next

            Return raw
        End Function

        Private Sub ensureShape()
            If Log10 Is Nothing OrElse Log10.Length <> KcatTargetIndex.ContinuousCount Then
                Log10 = New Boolean() {True, False, True}
            End If
            If Mean Is Nothing OrElse Mean.Length <> KcatTargetIndex.ContinuousCount Then
                Mean = New Double() {0, 0, 0}
            End If
            If Std Is Nothing OrElse Std.Length <> KcatTargetIndex.ContinuousCount Then
                Std = New Double() {1, 1, 1}
            End If
        End Sub

        Private Shared Function safeLog10(v As Double) As Double
            If Double.IsNaN(v) OrElse Double.IsInfinity(v) Then Return 0
            Return Math.Log10(If(v <= 0.000001, 0.000001, v))
        End Function

        Private Shared Function average(values As Double()) As Double
            Dim sum As Double = 0

            For Each v As Double In values
                sum += v
            Next

            Return sum / values.Length
        End Function

        Private Shared Function deviation(values As Double(), mean As Double) As Double
            Dim sum As Double = 0

            For Each v As Double In values
                sum += (v - mean) * (v - mean)
            Next

            Return Math.Sqrt(sum / values.Length)
        End Function

    End Class

    ''' <summary>
    ''' 按列（分块）对特征矩阵做 z-score 标准化。蛋白嵌入与代谢物嵌入的量纲差异很大，
    ''' 拼接前必须分别标准化，否则数值较大的分支会主导融合层的梯度。
    ''' </summary>
    Public Class FeatureScaler

        ''' <summary>每一列的中心值。</summary>
        Public Property Mean As Double() = New Double() {}

        ''' <summary>每一列的尺度（标准差）。</summary>
        Public Property Std As Double() = New Double() {}

        ''' <summary>特征的总维度。</summary>
        Public Property Dimension As Integer = 0

        ''' <summary>创建一个未拟合的空标准化器。</summary>
        Public Sub New()
        End Sub

        ''' <summary>创建一个指定维度的标准化器（均值 0、尺度 1）。</summary>
        ''' <param name="dimension">特征维度。</param>
        Public Sub New(dimension As Integer)
            Me.Dimension = dimension
            Me.Mean = New Double(dimension - 1) {}
            Me.Std = New Double(dimension - 1) {}

            For i As Integer = 0 To dimension - 1
                Std(i) = 1.0
            Next
        End Sub

        ''' <summary>
        ''' 在特征矩阵上拟合每一列的均值与尺度。
        ''' </summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的特征矩阵。</param>
        ''' <param name="blocks">
        ''' 可选的分块定义，每个元素为 <c>{起始列, 列数}</c>。分块时每一块独立计算均值与标准差，
        ''' 用于把不同来源的特征分别标准化。为空时整行作为一个块。
        ''' </param>
        Public Sub Fit(x As Double()(), Optional blocks As Integer()() = Nothing)
            If x Is Nothing OrElse x.Length = 0 Then
                Throw New ArgumentException("特征矩阵不能为空", NameOf(x))
            End If

            Dim dims As Integer = x(0).Length

            Me.Dimension = dims
            Me.Mean = New Double(dims - 1) {}
            Me.Std = New Double(dims - 1) {}

            For i As Integer = 0 To dims - 1
                Std(i) = 1.0
            Next

            If blocks Is Nothing OrElse blocks.Length = 0 Then
                blocks = New Integer()() {New Integer() {0, dims}}
            End If

            For Each block As Integer() In blocks
                Dim start As Integer = block(0)
                Dim size As Integer = block(1)

                For c As Integer = start To start + size - 1
                    Dim sum As Double = 0

                    For i As Integer = 0 To x.Length - 1
                        sum += x(i)(c)
                    Next

                    Dim m As Double = sum / x.Length
                    Dim acc As Double = 0

                    For i As Integer = 0 To x.Length - 1
                        acc += (x(i)(c) - m) * (x(i)(c) - m)
                    Next

                    Dim s As Double = Math.Sqrt(acc / x.Length)

                    Mean(c) = m
                    ' 阈值取得足够小：分支嵌入的尺度可能非常小但仍有真实差异，
                    ' 过早退化为 1.0 会把整列特征压成常数，导致融合头失效。
                    Std(c) = If(s <= 0.000000000001, 1.0, s)
                Next
            Next
        End Sub

        ''' <summary>对单条特征向量做标准化。</summary>
        ''' <param name="v">长度等于 <see cref="Dimension"/> 的特征向量。</param>
        ''' <returns>标准化之后的特征向量。</returns>
        Public Function Transform(v As Double()) As Double()
            If Mean Is Nothing OrElse Mean.Length <> v.Length Then
                Throw New InvalidOperationException($"特征维度不匹配：期望 {If(Mean?.Length, 0)}，实际 {v.Length}")
            End If

            Dim z As Double() = New Double(v.Length - 1) {}

            For i As Integer = 0 To v.Length - 1
                z(i) = (v(i) - Mean(i)) / Std(i)
            Next

            Return z
        End Function

        ''' <summary>对整批特征矩阵做标准化。</summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的特征矩阵。</param>
        ''' <returns>形状相同的标准化后矩阵。</returns>
        Public Function Transform(x As Double()()) As Double()()
            Dim z As Double()() = New Double(x.Length - 1)() {}

            For i As Integer = 0 To x.Length - 1
                z(i) = Transform(x(i))
            Next

            Return z
        End Function

    End Class

    ''' <summary>
    ''' 把配置对象与模型状态以「键=值」文本格式写入磁盘或从磁盘恢复。
    ''' 只处理基础类型、基础类型数组以及具有无参构造函数的嵌套类，
    ''' 足以覆盖本模块的全部配置与标准化参数，避免引入额外的序列化依赖。
    ''' </summary>
    Public Module KcatModelText

        ''' <summary>把一个对象序列化为「键=值」文本。</summary>
        ''' <param name="model">待序列化的对象。</param>
        ''' <returns>包含全部可写基础属性的文本。</returns>
        Public Function Serialize(model As Object) As String
            Dim sb As New StringBuilder()

            Call writeObject(sb, "", model)

            Return sb.ToString()
        End Function

        ''' <summary>把「键=值」文本反序列化为指定类型的新实例。</summary>
        ''' <typeparam name="T">目标类型，必须具有无参构造函数。</typeparam>
        ''' <param name="text">由 <see cref="Serialize"/> 生成的文本。</param>
        ''' <returns>恢复之后的对象。</returns>
        Public Function Deserialize(Of T As New)(text As String) As T
            Dim obj As New T()

            If Not String.IsNullOrWhiteSpace(text) Then
                Call applyObject(parse(text), "", obj)
            End If

            Return obj
        End Function

        ''' <summary>把一个对象写入到文本文件。</summary>
        ''' <param name="path">输出文件路径。</param>
        ''' <param name="model">待保存的对象。</param>
        Public Sub Save(path As String, model As Object)
            Call File.WriteAllText(path, Serialize(model), Encoding.UTF8)
        End Sub

        ''' <summary>从文本文件恢复对象。</summary>
        ''' <typeparam name="T">目标类型。</typeparam>
        ''' <param name="path">输入文件路径。</param>
        ''' <returns>恢复之后的对象；文件不存在时返回默认构造的实例。</returns>
        Public Function Load(Of T As New)(path As String) As T
            If Not File.Exists(path) Then
                Return New T()
            End If

            Return Deserialize(Of T)(File.ReadAllText(path, Encoding.UTF8))
        End Function

        Private Sub writeObject(sb As StringBuilder, prefix As String, model As Object)
            If model Is Nothing Then Return

            Dim props = model.GetType() _
                .GetProperties(BindingFlags.Public Or BindingFlags.Instance) _
                .Where(Function(p) p.GetIndexParameters.Length = 0) _
                .OrderBy(Function(p) p.Name)

            For Each p As PropertyInfo In props
                Dim key As String = prefix & p.Name
                Dim value As Object = p.GetValue(model)
                Dim t As Type = p.PropertyType

                If isSimple(t) Then
                    Call sb.AppendLine(key & "=" & encodeScalar(t, value))
                ElseIf t.IsArray AndAlso isSimple(t.GetElementType) Then
                    Call sb.AppendLine(key & "[]=" & encodeArray(value))
                ElseIf isNested(t) Then
                    Call writeObject(sb, key & ".", value)
                End If
            Next
        End Sub

        Private Sub applyObject(table As Dictionary(Of String, String), prefix As String, model As Object)
            Dim props = model.GetType() _
                .GetProperties(BindingFlags.Public Or BindingFlags.Instance) _
                .Where(Function(p) p.GetIndexParameters.Length = 0 AndAlso p.CanWrite)

            For Each p As PropertyInfo In props
                Dim key As String = prefix & p.Name
                Dim t As Type = p.PropertyType

                If isSimple(t) Then
                    Dim raw As String = Nothing

                    If table.TryGetValue(key, raw) Then
                        p.SetValue(model, decodeScalar(t, raw))
                    End If
                ElseIf t.IsArray AndAlso isSimple(t.GetElementType) Then
                    Dim raw As String = Nothing

                    If table.TryGetValue(key & "[]", raw) Then
                        p.SetValue(model, decodeArray(t.GetElementType, raw))
                    End If
                ElseIf isNested(t) Then
                    Dim child As Object = p.GetValue(model)

                    If child Is Nothing Then
                        child = Activator.CreateInstance(t)
                        p.SetValue(model, child)
                    End If

                    Call applyObject(table, key & ".", child)
                End If
            Next
        End Sub

        Private Function parse(text As String) As Dictionary(Of String, String)
            Dim table As New Dictionary(Of String, String)(StringComparer.Ordinal)

            For Each line As String In text.Split({ControlChars.CrLf, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                Dim i As Integer = line.IndexOf("="c)

                If i > 0 Then
                    table(line.Substring(0, i)) = line.Substring(i + 1)
                End If
            Next

            Return table
        End Function

        Private Function isSimple(t As Type) As Boolean
            Return t Is GetType(String) OrElse
                   t Is GetType(Boolean) OrElse
                   t Is GetType(Integer) OrElse
                   t Is GetType(Long) OrElse
                   t Is GetType(Double) OrElse
                   t Is GetType(Single) OrElse
                   t.IsEnum
        End Function

        Private Function isNested(t As Type) As Boolean
            Return Not t.IsValueType AndAlso
                   t IsNot GetType(String) AndAlso
                   Not t.IsArray AndAlso
                   t.GetConstructor(Type.EmptyTypes) IsNot Nothing
        End Function

        Private Function encodeScalar(t As Type, value As Object) As String
            If value Is Nothing Then
                Return ""
            ElseIf t Is GetType(Boolean) Then
                Return If(CBool(value), "true", "false")
            ElseIf t.IsEnum Then
                Return value.ToString()
            ElseIf t Is GetType(Double) OrElse t Is GetType(Single) Then
                Return CDbl(value).ToString("R", CultureInfo.InvariantCulture)
            Else
                Return Convert.ToString(value, CultureInfo.InvariantCulture) _
                    .Replace(ControlChars.Cr, " "c) _
                    .Replace(ControlChars.Lf, " "c)
            End If
        End Function

        Private Function decodeScalar(t As Type, raw As String) As Object
            If t Is GetType(String) Then
                Return raw
            ElseIf t Is GetType(Boolean) Then
                Return String.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
            ElseIf t.IsEnum Then
                Return [Enum].Parse(t, raw, ignoreCase:=True)
            ElseIf t Is GetType(Integer) Then
                Return Integer.Parse(raw, CultureInfo.InvariantCulture)
            ElseIf t Is GetType(Long) Then
                Return Long.Parse(raw, CultureInfo.InvariantCulture)
            ElseIf t Is GetType(Single) Then
                Return Single.Parse(raw, CultureInfo.InvariantCulture)
            ElseIf t Is GetType(Double) Then
                Return Double.Parse(raw, CultureInfo.InvariantCulture)
            Else
                Return raw
            End If
        End Function

        Private Function encodeArray(value As Object) As String
            If value Is Nothing Then Return ""

            Dim items As New List(Of String)

            For Each v As Object In DirectCast(value, Array)
                Call items.Add(encodeScalar(If(v Is Nothing, GetType(String), v.GetType()), v))
            Next

            Return String.Join(";", items)
        End Function

        Private Function decodeArray(elementType As Type, raw As String) As Array
            If String.IsNullOrEmpty(raw) Then
                Return Array.CreateInstance(elementType, 0)
            End If

            Dim parts As String() = raw.Split(";"c)
            Dim values As Array = Array.CreateInstance(elementType, parts.Length)

            For i As Integer = 0 To parts.Length - 1
                values.SetValue(decodeScalar(elementType, parts(i)), i)
            Next

            Return values
        End Function

    End Module

End Namespace
