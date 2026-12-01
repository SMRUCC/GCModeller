' ============================================================================
' ScaledSvmLearners.vb
'
' 与 Ensemble 自带的 SvmClassifierLearner 不同，这里的 SVM 基学习器可以在
' Fit 内部自行决定是否完成 RangeTransform.Compute/Scale，并保留 SVMModel
' （含 transform），因此：
'   1. 与现有 PhenotypeSVMTrainer 的特征缩放保持一致（UseRangeTransform=True 时）；
'   2. 可以直接复用 SvmModelJSON 做逐基模型持久化。
'
' 内存说明（重要）：
'   LibSVM 的 supportVectors 直接引用训练 problem 的节点数组
'   （MachineLearning\SVM\Procedures.vb:845 `model.supportVectors(j) = prob.X(i)`），
'   因此 problem 表示得多稠密，训练得到的模型就驻留多少内存。
'
'   RangeTransform 会把每个维度的最小值映射为 -1，于是「0」不再是缺省值，
'   节点数组必须是稠密的（DIMS 个 Node，约 16B/维）。Pfam 丰度本身已经在
'   [0,1] 区间内，缩放对精度没有实质收益，却让每个支持向量从数千字节膨胀到
'   上百 KB —— 全量 2652 个表型时会直接耗尽物理内存。
'
'   所以新模型默认 UseRangeTransform=False，并且训练结束后立即把支持向量
'   压成稀疏节点（只保留非零维度）。libsvm 的核函数本身就是按稀疏节点实现
'   （Kernel.dot / Kernel.computeSquaredDistance 用双指针归并，缺失维度视为 0），
'   因此去掉零节点与保留零节点在数学上完全等价。
' ============================================================================

Imports System
Imports System.Linq
Imports Microsoft.VisualBasic.ComponentModel
Imports Microsoft.VisualBasic.DataMining.ComponentModel.Encoder
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.SVM
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure

Namespace Traitar.Modules

    ''' <summary>
    ''' SVM 分类基学习器（<c>C_SVC</c> + RBF，可选内部特征缩放，概率来自
    ''' <c>svm_predict_probability</c>）。
    ''' </summary>
    Public NotInheritable Class ScaledSvmClassifierLearner : Implements IClassifierLearner

        ''' <summary>惩罚系数 <c>C</c></summary>
        Public Property C As Double = 1.0R
        ''' <summary>RBF 的 <c>gamma</c>；小于等于 0 时按特征维度自动推导</summary>
        Public Property Gamma As Double = 0.0R
        ''' <summary>特征索引基，默认 1（与现有 SVM 训练一致）</summary>
        Public Property FeatureOffset As Integer = 1
        ''' <summary>
        ''' 是否在训练之前用 <see cref="RangeTransform"/> 把各维度缩放到 [-1,1]。
        ''' 默认为 <c>False</c>：Pfam 丰度已在 [0,1] 内，缩放只带来额外的稠密副本，
        ''' 并且会让支持向量无法稀疏存储（详见文件头注释）。
        ''' </summary>
        Public Property UseRangeTransform As Boolean = False
        ''' <summary>libsvm 核缓存大小（MB），降低它可以进一步压低峰值内存</summary>
        Public Property CacheSizeMB As Integer = 100

        Public ReadOnly Property Name As String Implements IClassifierLearner.Name
            Get
                Return "svm"
            End Get
        End Property

        Public Function Fit(x As Double()(), yIndex As Integer(), classes As Double()) As IClassifier Implements IClassifierLearner.Fit
            Dim offset As Integer = FeatureOffset
            Dim labels As Double() = yIndex.Select(Function(v) CDbl(v)).ToArray()
            Dim problem As Problem = ScaledSvmHelper.CreateProblem(x, labels, offset, offset, skipZeros:=Not UseRangeTransform)

            ' 不做缩放时无需复制整份稠密节点矩阵，直接把 problem 交给训练器
            Dim transform As RangeTransform = If(UseRangeTransform, RangeTransform.Compute(problem), Nothing)
            Dim scaled As Problem = If(transform Is Nothing, problem, transform.Scale(problem))
            Dim parameter As New Parameter With {
                .svmType = SvmType.C_SVC,
                .kernelType = KernelType.RBF,
                .c = C,
                .gamma = ScaledSvmHelper.ResolveGamma(Gamma, x(0).Length, UseRangeTransform),
                .probability = True,
                .cacheSize = CacheSizeMB
            }
            Dim trained As Microsoft.VisualBasic.MachineLearning.SVM.Model = Training.Train(scaled, parameter)

            If transform Is Nothing Then
                ' 训练数据未缩放，支持向量里的 0 值可以直接丢弃
                Call ScaledSvmHelper.CompactSupportVectors(trained)
            End If

            Dim svm As New SVMModel With {
                .model = trained,
                .transform = transform,
                .factors = New ClassEncoder(scaled.Y)
            }

            Return New ScaledSvmClassifier(svm, classes, offset, offset, x(0).Length)
        End Function

    End Class

    ''' <summary>SVM 分类适配器（保留 <see cref="SVMModel"/> 以支持持久化）</summary>
    Public NotInheritable Class ScaledSvmClassifier
        Implements IClassifier
        Implements IFeatureSchema

        ''' <summary>训练得到的完整 SVM 模型（含缩放与类别编码）</summary>
        Public ReadOnly Property Fitted As SVMModel

        Private ReadOnly classesArray As Double()
        Private ReadOnly labelOffset As Integer
        Private ReadOnly featureOffset As Integer
        Private ReadOnly featureWidthValue As Integer

        Public Sub New(fitted As SVMModel, classes As Double(),
                       labelOffset As Integer, featureOffset As Integer,
                       Optional featureWidth As Integer = 0)
            Me.Fitted = fitted
            Me.classesArray = classes
            Me.labelOffset = labelOffset
            Me.featureOffset = featureOffset
            Me.featureWidthValue = Math.Max(0, featureWidth)
        End Sub

        Public ReadOnly Property Classes As Double() Implements IClassifier.Classes
            Get
                Return classesArray
            End Get
        End Property

        ''' <summary>
        ''' 训练期的特征维度。无缩放的新模型没有 <see cref="RangeTransform"/>，
        ''' 因此宽度必须由适配器自身携带（否则持久化之后无法还原）。
        ''' </summary>
        Public ReadOnly Property FeatureWidth As Integer Implements IFeatureSchema.FeatureWidth
            Get
                If featureWidthValue > 0 Then
                    Return featureWidthValue
                ElseIf Fitted IsNot Nothing AndAlso TypeOf Fitted.transform Is RangeTransform Then
                    Return ScaledSvmHelper.TransformLength(Fitted.transform)
                Else
                    Return 0
                End If
            End Get
        End Property

        ''' <summary>类别标签的索引基（持久化恢复时使用）</summary>
        Public ReadOnly Property IndexOffset As Integer
            Get
                Return labelOffset
            End Get
        End Property

        ''' <summary>特征索引基（持久化恢复时使用）</summary>
        Public ReadOnly Property InputOffset As Integer
            Get
                Return featureOffset
            End Get
        End Property

        Public Function PredictProbability(x As Double()) As Double() Implements IClassifier.PredictProbability
            Dim nodes As Node() = EnsembleFeatureMatrix.ToNodes(x, featureOffset)
            Dim scaled As Node() = If(Fitted.transform Is Nothing,
                                       nodes,
                                       Fitted.transform.Transform(nodes))
            Dim probability As Double() = Fitted.model.PredictProbability(scaled)
            Dim labels As Integer() = Fitted.model.classLabels

            If labels Is Nothing OrElse labels.Length <> probability.Length Then
                Throw New InvalidOperationException(
                    "the SVM model does not carry class labels; retrain it with Parameter.probability = True!")
            End If

            Dim result As Double() = New Double(classesArray.Length - 1) {}

            For i As Integer = 0 To probability.Length - 1
                Dim slot As Integer = labels(i) - labelOffset

                If slot >= 0 AndAlso slot < result.Length Then
                    result(slot) = probability(i)
                End If
            Next

            Return ProbabilityMath.Normalize(result)
        End Function

    End Class

    ''' <summary>
    ''' SVM 回归基学习器（<c>EPSILON_SVR</c>，可选内部特征缩放）
    ''' </summary>
    Public NotInheritable Class ScaledSvmRegressorLearner : Implements IRegressorLearner

        ''' <summary>惩罚系数 <c>C</c></summary>
        Public Property C As Double = 1.0R
        ''' <summary>RBF 的 <c>gamma</c>；小于等于 0 时按特征维度自动推导</summary>
        Public Property Gamma As Double = 0.0R
        ''' <summary>不敏感带宽度 <c>epsilon</c></summary>
        Public Property Epsilon As Double = 0.1R
        ''' <summary>特征索引基，默认 1</summary>
        Public Property FeatureOffset As Integer = 1
        ''' <summary>是否在训练之前做 <see cref="RangeTransform"/> 缩放，默认关闭</summary>
        Public Property UseRangeTransform As Boolean = False
        ''' <summary>libsvm 核缓存大小（MB）</summary>
        Public Property CacheSizeMB As Integer = 100

        Public ReadOnly Property Name As String Implements IRegressorLearner.Name
            Get
                Return "svr"
            End Get
        End Property

        Public Function Fit(x As Double()(), y As Double()) As IRegressor Implements IRegressorLearner.Fit
            Dim offset As Integer = FeatureOffset
            Dim problem As Problem = ScaledSvmHelper.CreateProblem(x, y, offset, 0, skipZeros:=Not UseRangeTransform)
            Dim transform As RangeTransform = If(UseRangeTransform, RangeTransform.Compute(problem), Nothing)
            Dim scaled As Problem = If(transform Is Nothing, problem, transform.Scale(problem))
            Dim parameter As New Parameter With {
                .svmType = SvmType.EPSILON_SVR,
                .kernelType = KernelType.RBF,
                .c = C,
                .gamma = ScaledSvmHelper.ResolveGamma(Gamma, x(0).Length, UseRangeTransform),
                .P = Epsilon,
                .probability = False,
                .cacheSize = CacheSizeMB
            }
            Dim trained As Microsoft.VisualBasic.MachineLearning.SVM.Model = Training.Train(scaled, parameter)

            If transform Is Nothing Then
                Call ScaledSvmHelper.CompactSupportVectors(trained)
            End If

            Dim svm As New SVMModel With {
                .model = trained,
                .transform = transform,
                .factors = New ClassEncoder()
            }

            Return New ScaledSvmRegressor(svm, offset, x(0).Length)
        End Function

    End Class

    ''' <summary>SVR 回归适配器（保留 <see cref="SVMModel"/> 以支持持久化）</summary>
    Public NotInheritable Class ScaledSvmRegressor
        Implements IRegressor
        Implements IFeatureSchema

        ''' <summary>训练得到的完整 SVM 模型（含缩放）</summary>
        Public ReadOnly Property Fitted As SVMModel

        Private ReadOnly featureOffset As Integer
        Private ReadOnly featureWidthValue As Integer

        Public Sub New(fitted As SVMModel, featureOffset As Integer, Optional featureWidth As Integer = 0)
            Me.Fitted = fitted
            Me.featureOffset = featureOffset
            Me.featureWidthValue = Math.Max(0, featureWidth)
        End Sub

        ''' <summary>训练期的特征维度（无缩放时由适配器自身携带）</summary>
        Public ReadOnly Property FeatureWidth As Integer Implements IFeatureSchema.FeatureWidth
            Get
                If featureWidthValue > 0 Then
                    Return featureWidthValue
                ElseIf Fitted IsNot Nothing AndAlso TypeOf Fitted.transform Is RangeTransform Then
                    Return ScaledSvmHelper.TransformLength(Fitted.transform)
                Else
                    Return 0
                End If
            End Get
        End Property

        ''' <summary>特征索引基（持久化恢复时使用）</summary>
        Public ReadOnly Property InputOffset As Integer
            Get
                Return featureOffset
            End Get
        End Property

        Public Function Predict(x As Double()) As Double Implements IRegressor.Predict
            Dim nodes As Node() = EnsembleFeatureMatrix.ToNodes(x, featureOffset)
            Dim scaled As Node() = If(Fitted.transform Is Nothing,
                                       nodes,
                                       Fitted.transform.Transform(nodes))

            ' 回归模型的 class 字段是哨兵值，真实预测值在 score 里
            Return Fitted.model.Predict(scaled).score
        End Function

    End Class

    ''' <summary>供 ScaledSvm 分类/回归共用的 Problem 构造与支持向量压实</summary>
    Friend Module ScaledSvmHelper

        ''' <summary>
        ''' 未缩放时用于推导默认 gamma 的系数。
        ''' <see cref="RangeTransform"/> 把 [0,1] 线性映射到 [-1,1]（乘以 2），
        ''' 因此缩放过后的平方距离是原始空间的 4 倍；去掉缩放之后必须把 gamma
        ''' 同步放大 4 倍，才能与旧模型的核宽度保持一致。
        ''' </summary>
        Public Const UnscaledGammaFactor As Double = 4.0R

        ''' <summary>
        ''' 构造 LibSVM 的 <see cref="Problem"/>：分类时 <paramref name="labelOffset"/>
        ''' 等于特征索引基，回归时传 0 以保留真实目标值。
        ''' </summary>
        ''' <param name="x">0-based 稠密特征矩阵</param>
        ''' <param name="labels">类别索引或连续目标值</param>
        ''' <param name="featureOffset">特征索引基</param>
        ''' <param name="labelOffset">标签偏移</param>
        ''' <param name="skipZeros">
        ''' 为 <c>True</c> 时把 0 值维度从节点数组中剔除（稀疏表示）。只有在训练数据
        ''' 未做缩放（0 仍是缺省值）时才允许这样做。
        ''' </param>
        Public Function CreateProblem(x As Double()(), labels As Double(),
                                      featureOffset As Integer, labelOffset As Integer,
                                      Optional skipZeros As Boolean = False) As Problem

            Dim nodes As Node()() = New Node(x.Length - 1)() {}
            Dim placeholder As String() = New String(x.Length - 1) {}

            For i As Integer = 0 To x.Length - 1
                If skipZeros Then
                    nodes(i) = EnsembleFeatureMatrix.ToSparseNodes(x(i), featureOffset)
                Else
                    nodes(i) = EnsembleFeatureMatrix.ToNodes(x(i), featureOffset)
                End If

                placeholder(i) = CStr(i)
            Next

            ' maxIndex 必须显式给出：稀疏节点的最大下标可能小于真实维度
            Dim problem As New Problem(placeholder, nodes, x(0).Length)
            Dim colored As ColorClass() = New ColorClass(labels.Length - 1) {}

            For i As Integer = 0 To labels.Length - 1
                colored(i) = New ColorClass With {
                    .factor = labels(i) + labelOffset,
                    .name = CStr(labels(i))
                }
            Next

            problem.Y = colored

            Return problem
        End Function

        ''' <summary>
        ''' 把训练得到的支持向量压成稀疏节点。
        ''' </summary>
        ''' <remarks>
        ''' libsvm 直接复用训练 problem 的行作为支持向量（不复制），所以不压实的话
        ''' 每个模型都会把整份训练矩阵「钉」在内存里，全量训练时会直接 OOM。
        ''' 稀疏化只丢弃精确的 0 值，核函数对缺失维度按 0 处理，预测结果不变。
        ''' </remarks>
        Public Sub CompactSupportVectors(model As Microsoft.VisualBasic.MachineLearning.SVM.Model)
            If model Is Nothing OrElse model.supportVectors Is Nothing Then
                Return
            End If

            For i As Integer = 0 To model.supportVectors.Length - 1
                Dim sparse As Node() = EnsembleFeatureMatrix.Sparse(model.supportVectors(i))

                If sparse IsNot Nothing Then
                    model.supportVectors(i) = sparse
                End If
            Next
        End Sub

        ''' <summary>按特征维度与是否缩放推导 RBF 的默认 gamma</summary>
        Public Function ResolveGamma(gamma As Double, dims As Integer, useRangeTransform As Boolean) As Double
            If gamma > 0.0R Then
                Return gamma
            End If
            If dims <= 0 Then
                Return 0.5R
            End If

            Return If(useRangeTransform, 1.0R / dims, UnscaledGammaFactor / dims)
        End Function

        ''' <summary>读取 <see cref="RangeTransform"/> 的特征维度（字段为 Friend）</summary>
        Public Function TransformLength(transform As RangeTransform) As Integer
            Return New RangeTransformModel(transform).length
        End Function

    End Module
End Namespace
