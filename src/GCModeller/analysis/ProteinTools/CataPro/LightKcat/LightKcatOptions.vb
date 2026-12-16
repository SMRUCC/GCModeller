Imports System.IO
Imports System.Text

Namespace LightKcat

    ''' <summary>
    ''' 轻量特征编码和模型训练参数。
    ''' </summary>
    Public Class LightKcatOptions

        ''' <summary>
        ''' 紧凑特征编码配置。
        ''' </summary>
        Public Property Features As New LightKcatFeatureOptions

        ''' <summary>
        ''' XGBoost 回归树的数量。
        ''' </summary>
        Public Property Rounds As Integer = 200

        ''' <summary>
        ''' XGBoost 单棵树的最大深度。
        ''' </summary>
        Public Property MaxDepth As Integer = 5

        ''' <summary>
        ''' 集成回归器的数量；大于 1 时使用子采样训练多个 XGBoost 模型并平均预测。
        ''' </summary>
        Public Property EnsembleSize As Integer = 1

        ''' <summary>
        ''' 参与加权融合的回归器名称列表。支持 xgboost、random_forest、svr、bayesian、mlr、lasso、ridge。
        ''' </summary>
        Public Property Regressors As String() = New String() {"xgboost", "random_forest", "svr", "bayesian", "mlr", "lasso"}

        ''' <summary>
        ''' 从训练集中划出用于学习融合权重的验证集比例。
        ''' </summary>
        Public Property ValidationRatio As Double = 0.15

        ''' <summary>随机森林树数量。</summary>
        Public Property RandomForestTrees As Integer = 30
        ''' <summary>随机森林单棵树最大分支数。</summary>
        Public Property RandomForestMaxBranch As Integer = 1000
        ''' <summary>随机森林训练样本上限。</summary>
        Public Property RandomForestMaxSamples As Integer = 6000
        ''' <summary>随机森林使用的相关性筛选特征数量。</summary>
        Public Property RandomForestFeatures As Integer = 512

        ''' <summary>SVR 惩罚系数 C。</summary>
        Public Property SvrC As Double = 8.0
        ''' <summary>SVR 不敏感带 epsilon。</summary>
        Public Property SvrEpsilon As Double = 0.05
        ''' <summary>SVR RBF gamma；小于等于 0 时自动。</summary>
        Public Property SvrGamma As Double = 0.0
        ''' <summary>SVR 训练样本上限。</summary>
        Public Property SvrMaxSamples As Integer = 1000
        ''' <summary>SVR 使用的相关性筛选特征数量。</summary>
        Public Property SvrFeatures As Integer = 256

        ''' <summary>贝叶斯回归分箱数。</summary>
        Public Property BayesianBins As Integer = 10
        ''' <summary>贝叶斯回归训练样本上限。</summary>
        Public Property BayesianMaxSamples As Integer = 12000
        ''' <summary>贝叶斯回归使用的相关性筛选特征数量。</summary>
        Public Property BayesianFeatures As Integer = 512

        ''' <summary>MLR / Lasso / Ridge 使用的相关性筛选特征数量。</summary>
        Public Property LinearFeatures As Integer = 128
        ''' <summary>MLR / Lasso / Ridge 训练样本上限。</summary>
        Public Property LinearMaxSamples As Integer = 8000

        ''' <summary>
        ''' 随机种子。
        ''' </summary>
        Public Property Seed As Integer = 42

        ''' <summary>
        ''' 是否直接由 kcat 与 Km 预测值的差得到 activity（log10 kcat - log10 Km）。
        ''' 由于 activity = kcat/Km，通常比独立 activity 回归头更稳定；默认关闭以兼容旧模型。
        ''' </summary>
        Public Property DeriveActivity As Boolean = False

        ''' <summary>
        ''' 校验配置是否合法。
        ''' </summary>
        Public Function Validate(ByRef [error] As String) As Boolean
            If Features Is Nothing Then
                [error] = "缺少特征编码配置"
                Return False
            End If
            If Not Features.Validate([error]) Then Return False
            If Rounds < 1 Then
                [error] = "XGBoost 轮数必须大于零"
                Return False
            End If
            If MaxDepth < 1 Then
                [error] = "XGBoost 树深度必须大于零"
                Return False
            End If
            If EnsembleSize < 1 OrElse EnsembleSize > 32 Then
                [error] = "EnsembleSize 应位于 1 到 32 之间"
                Return False
            End If
            If Regressors Is Nothing OrElse Regressors.Length = 0 Then
                [error] = "至少需要一个回归器"
                Return False
            End If
            If ValidationRatio <= 0 OrElse ValidationRatio >= 0.5 Then
                [error] = "ValidationRatio 应位于 (0, 0.5) 区间"
                Return False
            End If
            If RandomForestTrees < 1 OrElse RandomForestMaxSamples < 16 OrElse RandomForestFeatures < 1 Then
                [error] = "随机森林参数不合法"
                Return False
            End If
            If SvrC <= 0 OrElse SvrEpsilon < 0 OrElse SvrMaxSamples < 16 OrElse SvrFeatures < 1 Then
                [error] = "SVR 参数不合法"
                Return False
            End If
            If BayesianBins < 2 OrElse BayesianMaxSamples < 16 OrElse BayesianFeatures < 1 Then
                [error] = "贝叶斯回归参数不合法"
                Return False
            End If
            If LinearFeatures < 1 OrElse LinearMaxSamples < 16 Then
                [error] = "线性回归参数不合法"
                Return False
            End If
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 蛋白序列与底物 SMILES 的特征配置。
    ''' 默认值保持旧版 lightkcat-v1 的 616 维布局，以兼容已训练模型；
    ''' 新训练可通过 <see cref="CreateRich"/> 使用更高容量的 lightkcat-v2 特征。
    ''' </summary>
    Public Class LightKcatFeatureOptions

        ''' <summary>
        ''' 特征版本标识。
        ''' </summary>
        Public Property Version As String = "lightkcat-v1"

        ''' <summary>
        ''' 蛋白 k-mer 哈希特征维度。
        ''' </summary>
        Public Property KmerBits As Integer = 256

        ''' <summary>
        ''' 蛋白 k-mer 长度，默认 3。
        ''' </summary>
        Public Property KmerSize As Integer = 3

        ''' <summary>
        ''' 是否加入完整的 20×20 氨基酸二肽组成特征（400 维）。
        ''' </summary>
        Public Property IncludeFullDipeptide As Boolean = False

        ''' <summary>
        ''' 分子圆形指纹半径。
        ''' </summary>
        Public Property FingerprintRadius As Integer = 2

        ''' <summary>
        ''' 分子圆形指纹位数。
        ''' </summary>
        Public Property FingerprintBits As Integer = 256

        ''' <summary>
        ''' 是否加入 167 位 MACCS 风格分子指纹。
        ''' </summary>
        Public Property IncludeMaccs As Boolean = False

        ''' <summary>
        ''' 创建旧版紧凑特征配置（616 维）。
        ''' </summary>
        Public Shared Function CreateLegacy() As LightKcatFeatureOptions
            Return New LightKcatFeatureOptions With {
                .Version = "lightkcat-v1",
                .KmerBits = 256,
                .KmerSize = 3,
                .IncludeFullDipeptide = False,
                .FingerprintRadius = 2,
                .FingerprintBits = 256,
                .IncludeMaccs = False
            }
        End Function

        ''' <summary>
        ''' 创建平衡特征配置：保留正则化的蛋白 256 维 3-mer，增强分子侧指纹和 MACCS。
        ''' </summary>
        Public Shared Function CreateBalanced() As LightKcatFeatureOptions
            Return New LightKcatFeatureOptions With {
                .Version = "lightkcat-v2-balanced",
                .KmerBits = 256,
                .KmerSize = 3,
                .IncludeFullDipeptide = False,
                .FingerprintRadius = 3,
                .FingerprintBits = 512,
                .IncludeMaccs = True
            }
        End Function

        ''' <summary>
        ''' 创建高容量特征配置（完整二肽、1024 维 3-mer 哈希、512 位半径 3 指纹和 MACCS 指纹）。
        ''' </summary>
        Public Shared Function CreateRich() As LightKcatFeatureOptions
            Return New LightKcatFeatureOptions With {
                .Version = "lightkcat-v2",
                .KmerBits = 1024,
                .KmerSize = 3,
                .IncludeFullDipeptide = True,
                .FingerprintRadius = 3,
                .FingerprintBits = 512,
                .IncludeMaccs = True
            }
        End Function

        ''' <summary>
        ''' 校验配置。
        ''' </summary>
        Public Function Validate(ByRef [error] As String) As Boolean
            If String.IsNullOrWhiteSpace(Version) Then
                [error] = "特征版本不能为空"
                Return False
            End If
            If KmerBits < 16 OrElse KmerBits > 16384 Then
                [error] = "KmerBits 应位于 [16, 16384] 区间"
                Return False
            End If
            If KmerSize < 1 OrElse KmerSize > 6 Then
                [error] = "KmerSize 应位于 [1, 6] 区间"
                Return False
            End If
            If FingerprintBits < 16 OrElse FingerprintBits > 8192 Then
                [error] = "FingerprintBits 应位于 [16, 8192] 区间"
                Return False
            End If
            If FingerprintRadius < 0 OrElse FingerprintRadius > 5 Then
                [error] = "FingerprintRadius 应位于 [0, 5] 区间"
                Return False
            End If
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 单个目标在训练集和测试集上的回归指标。
    ''' </summary>
    Public Class LightKcatMetrics

        ''' <summary>样本数量。</summary>
        Public Property Count As Integer
        ''' <summary>均方根误差。</summary>
        Public Property Rmse As Double
        ''' <summary>平均绝对误差。</summary>
        Public Property Mae As Double
        ''' <summary>决定系数。</summary>
        Public Property R2 As Double
        ''' <summary>Pearson 相关系数。</summary>
        Public Property Pearson As Double
        ''' <summary>Spearman 秩相关系数。</summary>
        Public Property Spearman As Double

    End Class

    ''' <summary>
    ''' 单个目标头的元数据，不包含树模型权重。
    ''' </summary>
    Public Class LightKcatHeadInfo

        ''' <summary>目标名称。</summary>
        Public Property Target As String
        ''' <summary>训练样本数量。</summary>
        Public Property TrainCount As Integer
        ''' <summary>测试或留出样本数量。</summary>
        Public Property TestCount As Integer
        ''' <summary>训练集指标。</summary>
        Public Property Train As New LightKcatMetrics
        ''' <summary>测试集指标。</summary>
        Public Property Test As New LightKcatMetrics
        ''' <summary>基回归器名称，顺序与 Weights 对齐。</summary>
        Public Property Regressors As String()
        ''' <summary>验证集学习得到的非负融合权重。</summary>
        Public Property Weights As Double()
        ''' <summary>各基回归器在验证集上的 R²。</summary>
        Public Property ValidationR2 As Double()
        ''' <summary>加权融合后在验证集上的 R²。</summary>
        Public Property BlendValidationR2 As Double
        ''' <summary>训练期间被跳过的基回归器告警。</summary>
        Public Property Warnings As String()
        ''' <summary>目标标签是否经过 z-score 标准化训练。</summary>
        Public Property StandardizedTarget As Boolean
        ''' <summary>目标标签均值。</summary>
        Public Property TargetMean As Double
        ''' <summary>目标标签标准差。</summary>
        Public Property TargetStd As Double = 1.0

    End Class

End Namespace
