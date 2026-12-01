' ============================================================================
' PhenotypeModel.vb
'
' 表型预测模型数据结构：每一种生物表型对应着一个具体的 SVM 模型实例。
'
' 重构之后不再使用旧的「多个 C 参数的子模型投票委员会」机制，而是把整
' 个 SVM 模型（支持向量 + 决策系数 + RangeTransform + 类别编码器）封装为
' 一个 PhenotypeModel，全部训练与预测工作委托给底层的 LibSVM 算法库完成。
' ============================================================================

Imports Microsoft.VisualBasic.ComponentModel
Imports Microsoft.VisualBasic.MachineLearning.SVM

Namespace Traitar.Models

    ''' <summary>
    ''' 单一种生物表型所对应的 SVM 模型实例
    ''' </summary>
    Public Class PhenotypeModel

        ''' <summary>该模型所对应的表型元数据</summary>
        Public Property Trait As PhenotypeTrait
        ''' <summary>
        ''' 训练得到的 LibSVM 模型（含支持向量、决策系数、
        ''' RangeTransform 以及类别编码器）
        ''' </summary>
        ''' <remarks>
        ''' 集成学习模式下本属性仅作为兼容视图保留（可能为 Nothing）。
        ''' </remarks>
        Public Property Model As SVMModel

        ''' <summary>
        ''' 集成学习模型（Voting 加权投票）；与 <see cref="Model"/> 二者至少有一个非空。
        ''' </summary>
        Public Property Ensemble As PhenotypeEnsemble

        ''' <summary>参与该模型训练的样本数量</summary>
        Public Property SampleCount As Integer
        ''' <summary>交叉验证得分（分类为准确率，回归为相关系数）</summary>
        Public Property CVScore As Double
        ''' <summary>该模型所使用的惩罚系数 C</summary>
        Public Property C As Double
        ''' <summary>该模型所使用的核参数 gamma</summary>
        Public Property gamma As Double
        ''' <summary>模型状态：``trained`` / ``skipped``</summary>
        Public Property Status As String
        ''' <summary>训练失败（或被跳过）的原因</summary>
        Public Property ErrorMessage As String
        ''' <summary>该表型的关键 Pfam 结构域特征</summary>
        Public Property KeyFeatures As Modules.KeyFeature()

        ''' <summary>该模型是否已经训练成功（SVM 兼容视图或集成模型任一存在）</summary>
        Public Function IsTrained() As Boolean
            Return Model IsNot Nothing OrElse Ensemble IsNot Nothing
        End Function

        ''' <summary>该模型是否是一个回归模型（numeric 型表型）</summary>
        Public Function IsRegression() As Boolean
            If Trait Is Nothing Then
                Return False
            End If

            Return Trait.IsRegression()
        End Function

        ''' <summary>
        ''' 使用已经归一化之后的 Pfam 特征向量进行表型预测
        ''' </summary>
        ''' <param name="profile">Pfam 编号 -> 归一化之后的丰度值</param>
        ''' <param name="embedding">Pfam 嵌入配置（提供词表顺序）</param>
        Public Function Predict(profile As IDictionary(Of String, Double), embedding As PfamEmbedding) As TraitPrediction
            Return Predict(embedding.ToNodes(profile))
        End Function

        ''' <summary>
        ''' 使用 1-based 的稠密特征向量进行表型预测
        ''' </summary>
        ''' <param name="features">未经缩放的原始特征向量</param>
        Public Function Predict(features As Node()) As TraitPrediction
            Dim result As New TraitPrediction With {
                .trait_name = If(Trait Is Nothing, Nothing, Trait.trait_name),
                .data_type = If(Trait Is Nothing, Nothing, Trait.data_type),
                .unit = If(Trait Is Nothing, Nothing, Trait.unit),
                .group_1 = If(Trait Is Nothing, Nothing, Trait.group_1_category),
                .group_2 = If(Trait Is Nothing, Nothing, Trait.group_2_subcategory),
                .status = Status
            }

            If Not IsTrained() Then
                result.predict = Nothing
                result.confidence = 0
                Return result
            End If

            ' 集成学习路径：Ensemble 只接受 0-based 稠密向量
            If Me.Ensemble IsNot Nothing Then
                Dim vector As Double() = SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules.EnsembleFeatureMatrix _
                    .FromNodes(features, Me.Ensemble.FeatureCount)

                Return PredictEnsemble(result, vector)
            End If

            ' 预测之前必须应用与训练时完全相同的变换；新训练的模型不做缩放
            ' （transform 为 Nothing），此时直接使用原始节点即可
            Dim input As Node() = features

            If Model.transform IsNot Nothing Then
                input = Model.transform.Transform(features)
            End If

            Dim pred As SVMPrediction = Microsoft.VisualBasic.MachineLearning.SVM.Prediction.Predict(Model.model, input)

            If Model.SVR Then
                ' 回归模型：unifyValue 即为回归预测值
                result.value = pred.unifyValue
                result.score = pred.score
                result.predict = pred.unifyValue.ToString("G6")
                result.confidence = 1.0
            Else
                Dim margin As Double = GetDecisionMargin(pred)

                result.value = pred.class
                result.score = pred.score
                result.votes = pred.vote
                result.confidence = 1.0 / (1.0 + System.Math.Exp(-System.Math.Abs(margin)))

                Dim cls As ColorClass = Model.factors.GetColor(pred.class)

                If cls Is Nothing Then
                    result.predict = pred.class.ToString()
                Else
                    result.predict = cls.name
                End If
            End If

            Return result
        End Function

        ''' <summary>
        ''' 集成学习的预测路径：分类输出加权概率与类别标签，回归输出加权值
        ''' </summary>
        Private Function PredictEnsemble(result As TraitPrediction, vector As Double()) As TraitPrediction
            If Me.Ensemble.IsClassifier Then
                Dim probability As Double() = Me.Ensemble.PredictProbability(vector)
                Dim best As Integer = Me.Ensemble.ArgMaxClass(probability)

                result.votes = probability
                result.score = If(best >= 0 AndAlso best < probability.Length, probability(best), 0.0R)
                result.confidence = result.score
                result.value = If(Me.Ensemble.Classes IsNot Nothing AndAlso best < Me.Ensemble.Classes.Length,
                                  Me.Ensemble.Classes(best),
                                  CDbl(best))
                result.predict = Me.Ensemble.GetClassLabel(best)

                If result.predict Is Nothing Then
                    result.predict = result.value.ToString("G6")
                End If
            Else
                Dim value As Double = Me.Ensemble.PredictValue(vector)

                result.value = value
                result.score = value
                result.predict = value.ToString("G6")
                result.confidence = 1.0
            End If

            Return result
        End Function

        ''' <summary>
        ''' 取出预测类别所对应的决策边距值，用于计算预测置信度
        ''' </summary>
        Private Function GetDecisionMargin(pred As SVMPrediction) As Double
            If pred.vote Is Nothing OrElse pred.vote.Length = 0 Then
                Return 0
            End If
            If Model.model.classLabels Is Nothing Then
                Return 0
            End If

            Dim index As Integer = Array.IndexOf(Model.model.classLabels, pred.class)

            If index < 0 OrElse index >= pred.vote.Length Then
                Return 0
            End If

            Return pred.vote(index)
        End Function

        Public Overrides Function ToString() As String
            If Trait Is Nothing Then
                Return "n/a"
            End If

            Return $"[{Status}] {Trait.trait_name}, samples={SampleCount}, cv={CVScore:F4}"
        End Function

    End Class
End Namespace
