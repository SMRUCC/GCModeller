' ============================================================================
' ModelCompaction.vb
'
' 训练结束后裁剪基学习器模型里与预测无关的诊断副本。
'
' 背景（内存问题）：
'   LogisticFit / MLRFit 在 Fit 时为每个训练样本保留一条 IFitError 记录
'   （LogisticFit.vb:92、MLR\MLRFit.vb:130 的 ErrorTest），其中
'   `item.x.AsVector` 会把整行特征**复制**一份，等于每个模型额外常驻
'   「样本数 × 特征数 × 8 字节」的矩阵。集成投票只用 Predict /
'   PredictProbability，ErrorTest 只在 R² 等诊断属性里被读取。
'
'   模型编解码器同样不读它：LogisticCodec 只写 Factors/Intercept/LogLoss/
'   standardization（GlmCodec.vb:36-57），MlrCodec 只写 beta/N/p/SSE/SST
'   （GlmCodec.vb:224-242）。因此置空之后持久化与预测语义完全不变。
'
'   注意：这里不做任何反射。两个属性的 setter 都是公开的。
' ============================================================================

Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble

Namespace Traitar.Modules

    ''' <summary>
    ''' 裁剪基学习器模型里与预测无关诊断副本（逐样本误差记录）。
    ''' </summary>
    Public Module ModelCompaction

        ''' <summary>
        ''' 把模型内部保存的逐样本误差记录置空；未知类型直接忽略。
        ''' </summary>
        ''' <param name="model">已训练的分类器 / 回归器实例</param>
        Public Sub DetachDiagnostics(model As Object)
            If model Is Nothing Then
                Return
            End If

            Dim logistic As LogisticClassifier = TryCast(model, LogisticClassifier)

            If logistic IsNot Nothing AndAlso logistic.FittedModel IsNot Nothing Then
                logistic.FittedModel.ErrorTest = Nothing
                Return
            End If

            Dim mlr As MlrRegressor = TryCast(model, MlrRegressor)

            If mlr IsNot Nothing AndAlso mlr.FittedModel IsNot Nothing Then
                mlr.FittedModel.ErrorTest = Nothing
            End If
        End Sub

    End Module

End Namespace
