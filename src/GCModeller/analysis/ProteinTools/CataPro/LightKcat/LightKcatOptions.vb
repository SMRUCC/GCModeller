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
        Public Property Rounds As Integer = 80

        ''' <summary>
        ''' XGBoost 单棵树的最大深度。
        ''' </summary>
        Public Property MaxDepth As Integer = 4

        ''' <summary>
        ''' 随机种子。
        ''' </summary>
        Public Property Seed As Integer = 42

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
            Return True
        End Function

    End Class

    ''' <summary>
    ''' 固定维度的蛋白序列与底物 SMILES 特征配置。
    ''' </summary>
    Public Class LightKcatFeatureOptions

        ''' <summary>
        ''' 特征版本，用于模型装载时校验。
        ''' </summary>
        Public Property Version As String = "lightkcat-v1"

        ''' <summary>
        ''' 蛋白 3-mer 哈希特征维度。
        ''' </summary>
        Public Property KmerBits As Integer = 256

        ''' <summary>
        ''' 分子圆形指纹半径。
        ''' </summary>
        Public Property FingerprintRadius As Integer = 2

        ''' <summary>
        ''' 分子圆形指纹位数。
        ''' </summary>
        Public Property FingerprintBits As Integer = LightKcatFeatureEncoder.FingerprintBits

        ''' <summary>
        ''' 校验配置。
        ''' </summary>
        Public Function Validate(ByRef [error] As String) As Boolean
            If KmerBits <> LightKcatFeatureEncoder.KmerBits Then
                [error] = $"当前特征实现仅支持 {LightKcatFeatureEncoder.KmerBits} 维 3-mer 哈希特征"
                Return False
            End If
            If FingerprintBits <> LightKcatFeatureEncoder.FingerprintBits Then
                [error] = $"当前特征实现仅支持 {LightKcatFeatureEncoder.FingerprintBits} 位分子指纹"
                Return False
            End If
            If FingerprintRadius < 0 Then
                [error] = "分子指纹半径不能为负数"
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

    End Class

End Namespace
