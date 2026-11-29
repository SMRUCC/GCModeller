Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.MachineLearning.ComponentModel.Activations
Imports Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports MlpModel = Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron.MultilayerPerceptron

Namespace Kcat

    ''' <summary>
    ''' 基于多层感知机的融合回归头：一次前向传播同时输出 kcat、Vmax、Km 三个目标。
    ''' </summary>
    ''' <remarks>
    ''' 输出层恒为线性（<c>MultilayerPerceptron</c> 在回归任务下的固定行为），
    ''' 损失为逐元素均方误差，因此标签需要提前标准化，否则跨数量级的目标会主导梯度。
    ''' </remarks>
    Public Class MlpFusion
        Implements IKcatFusion

        Private _model As MlpModel
        Private _history As Double() = New Double() {}

        ''' <summary>融合头的训练参数。</summary>
        Public ReadOnly Property Options As FusionOptions

        ''' <summary>后端名称。</summary>
        Public ReadOnly Property Name As String Implements IKcatFusion.Name
            Get
                Return "MLP"
            End Get
        End Property

        ''' <summary>是否已经完成训练或装载。</summary>
        Public ReadOnly Property IsFitted As Boolean Implements IKcatFusion.IsFitted
            Get
                Return _model IsNot Nothing
            End Get
        End Property

        ''' <summary>底层的多层感知机实例。</summary>
        Public ReadOnly Property Model As MlpModel
            Get
                Return _model
            End Get
        End Property

        ''' <summary>每一轮训练之后的损失。</summary>
        Public ReadOnly Property LossHistory As Double()
            Get
                Return _history
            End Get
        End Property

        ''' <summary>创建一个 MLP 融合头。</summary>
        ''' <param name="options">训练参数；为空时使用默认参数。</param>
        Public Sub New(Optional options As FusionOptions = Nothing)
            Me.Options = If(options, New FusionOptions())
        End Sub

        ''' <summary>训练融合头。</summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的拼接特征矩阵。</param>
        ''' <param name="y">形状为 [样本数, 3] 的目标矩阵（变换空间）。</param>
        Public Sub Fit(x As Double()(), y As Double()()) Implements IKcatFusion.Fit
            If x Is Nothing OrElse x.Length = 0 Then
                Throw New ArgumentException("融合特征矩阵不能为空", NameOf(x))
            End If
            If x.Length <> y.Length Then
                Throw New ArgumentException("特征样本数与标签样本数不一致")
            End If
            If y(0).Length <> KcatTargetIndex.Count Then
                Throw New ArgumentException($"融合标签必须为 {KcatTargetIndex.Count} 维")
            End If

            Dim inputSize As Integer = x(0).Length
            Dim hidden As Integer() = If(Options.HiddenSizes, New Integer() {})
            Dim activation As ActiveFunction = ActiveFunction.Parse(ActiveFunction.ReLU)

            _model = New MlpModel(inputSize, hidden, KcatTargetIndex.Count, MlpTask.Regression, activation, Options.Seed)

            Dim training As New TrainingOptions With {
                .Epochs = Options.Epochs,
                .LearningRate = Options.LearningRate,
                .BatchSize = Options.BatchSize,
                .Optimizer = OptimizerKind.Adam,
                .Momentum = 0.9,
                .Beta1 = 0.9,
                .Beta2 = 0.999,
                .Epsilon = 0.0000001,
                .Tolerance = Options.Tolerance,
                .Verbose = False,
                .LogEvery = 50
            }

            _history = _model.Fit(New NumericMatrix(x), New NumericMatrix(y), training)
        End Sub

        ''' <summary>预测融合输出。</summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的拼接特征矩阵。</param>
        ''' <returns>形状为 [样本数, 3] 的预测矩阵（变换空间）。</returns>
        Public Function Predict(x As Double()()) As Double()() Implements IKcatFusion.Predict
            If _model Is Nothing Then
                Throw New InvalidOperationException("融合头尚未训练，无法预测")
            End If

            Dim result As NumericMatrix = _model.Predict(New NumericMatrix(x))

            Return result.ArrayPack()
        End Function

        ''' <summary>把 MLP 的权重与结构写入目录。</summary>
        ''' <param name="directory">模型目录。</param>
        Public Sub Save(directory As String) Implements IKcatFusion.Save
            If _model Is Nothing Then
                Throw New InvalidOperationException("融合头尚未训练，无法保存")
            End If

            Call IO.Directory.CreateDirectory(directory)

            Dim prefix As String = IO.Path.Combine(directory, "fusion_mlp")
            Dim meta As New MlpFusionMeta With {
                .InputSize = _model.InputSize,
                .OutputSize = _model.OutputSize,
                .HiddenSizes = If(Options.HiddenSizes, New Integer() {}),
                .HiddenActivation = ActiveFunction.ReLU,
                .Seed = Options.Seed
            }

            Call KcatModelText.Save(prefix & ".meta.txt", meta)

            For i As Integer = 0 To _model.Layers.Count - 1
                Dim layer = _model.Layers(i)
                Dim sb As New StringBuilder()

                Call sb.AppendLine(joinNumbers(layer.Bias.Array))

                For Each row As Double() In layer.Weights.ArrayPack()
                    Call sb.AppendLine(joinNumbers(row))
                Next

                Call File.WriteAllText($"{prefix}.layer{i}.csv", sb.ToString(), Encoding.UTF8)
            Next
        End Sub

        ''' <summary>从目录恢复 MLP 的权重与结构。</summary>
        ''' <param name="directory">模型目录。</param>
        Public Sub Load(directory As String) Implements IKcatFusion.Load
            Dim prefix As String = IO.Path.Combine(directory, "fusion_mlp")
            Dim metaPath As String = prefix & ".meta.txt"

            If Not File.Exists(metaPath) Then
                Throw New FileNotFoundException("找不到 MLP 融合头元数据", metaPath)
            End If

            Dim meta As MlpFusionMeta = KcatModelText.Load(Of MlpFusionMeta)(metaPath)
            Dim activation As ActiveFunction = ActiveFunction.Parse(meta.HiddenActivation)

            _model = New MlpModel(meta.InputSize, meta.HiddenSizes, meta.OutputSize, MlpTask.Regression, activation, meta.Seed)

            For i As Integer = 0 To _model.Layers.Count - 1
                Dim path As String = $"{prefix}.layer{i}.csv"

                If Not File.Exists(path) Then
                    Throw New FileNotFoundException($"找不到第 {i} 层的权重文件", path)
                End If

                Dim lines As String() = File.ReadAllLines(path, Encoding.UTF8) _
                    .Where(Function(l) Not String.IsNullOrWhiteSpace(l)) _
                    .ToArray()

                Dim bias As Double() = parseNumbers(lines(0))
                Dim rows As Double()() = lines.Skip(1).Select(AddressOf parseNumbers).ToArray()

                _model.Layers(i).SetParameters(rows, bias)
            Next
        End Sub

        Private Shared Function joinNumbers(values As Double()) As String
            Return String.Join(",", values.Select(Function(v) v.ToString("R", CultureInfo.InvariantCulture)))
        End Function

        Private Shared Function parseNumbers(line As String) As Double()
            If String.IsNullOrWhiteSpace(line) Then Return New Double() {}

            Return line.Split(","c) _
                .Select(Function(s) Double.Parse(s, CultureInfo.InvariantCulture)) _
                .ToArray()
        End Function

        ''' <summary>返回融合头的可读描述。</summary>
        ''' <returns>包含网络结构的文本。</returns>
        Public Overrides Function ToString() As String
            If _model Is Nothing Then
                Return "MLP fusion (untrained)"
            End If

            Return _model.ToString()
        End Function

    End Class

    ''' <summary>
    ''' <see cref="MlpFusion"/> 的结构元数据，用于权重文件的持久化。
    ''' </summary>
    Public Class MlpFusionMeta

        ''' <summary>输入特征维度。</summary>
        Public Property InputSize As Integer

        ''' <summary>输出维度。</summary>
        Public Property OutputSize As Integer

        ''' <summary>隐藏层宽度数组。</summary>
        Public Property HiddenSizes As Integer()

        ''' <summary>隐藏层激活函数的表达式文本。</summary>
        Public Property HiddenActivation As String

        ''' <summary>权重初始化种子。</summary>
        Public Property Seed As Integer

    End Class

End Namespace
