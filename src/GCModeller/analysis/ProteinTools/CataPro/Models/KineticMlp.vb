Imports System.IO
Imports System.Text.Json
Imports Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports MlpModel = Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron.MultilayerPerceptron

Namespace Models

    ''' <summary>
    ''' CataPro 的 kcat / Km 预测器：1959 → 256(ReLU) → 1 的回归 MLP。
    ''' </summary>
    ''' <remarks>本地 MLP 没有 BatchNorm，因此这里只复现单隐藏层骨架与 RMSE 训练目标。</remarks>
    Public Class KineticMlp

        Public Const InputDimension As Integer = 1959
        Public Const HiddenDimension As Integer = 256

        Private ReadOnly model As MlpModel

        Public Sub New(Optional seed As Integer = 42)
            model = New MlpModel(InputDimension, {HiddenDimension}, 1, MlpTask.Regression, Nothing, seed)
        End Sub

        Public Sub Fit(x As NumericMatrix, y As Double(),
                       Optional epochs As Integer = 150,
                       Optional learningRate As Double = 0.001,
                       Optional batchSize As Integer = 64)
            Dim labels As Double()() = y.Select(Function(v) New Double() {v}).ToArray()

            Call model.Fit(x, New NumericMatrix(labels), New TrainingOptions With {
                .Epochs = epochs,
                .LearningRate = learningRate,
                .BatchSize = batchSize,
                .Optimizer = OptimizerKind.Adam
            })
        End Sub

        Public Function Predict(x As NumericMatrix) As Double()
            Dim output As NumericMatrix = model.Predict(x)
            Dim result(output.RowDimension - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = output(i, 0)
            Next

            Return result
        End Function

        Public ReadOnly Property LossHistory As IReadOnlyList(Of Double)
            Get
                Return model.LossHistory
            End Get
        End Property

        Public Sub Save(path As String)
            Dim data As New ModelJson With {
                .Seed = 0,
                .Layers = model.Layers.Select(Function(layer) LayerJson.From(layer)).ToList()
            }
            Dim text As String = JsonSerializer.Serialize(data, New JsonSerializerOptions With {.WriteIndented = True})
            File.WriteAllText(path, text)
        End Sub

        Public Shared Function Load(path As String) As KineticMlp
            Dim data As ModelJson = JsonSerializer.Deserialize(Of ModelJson)(File.ReadAllText(path))
            Dim restored As New KineticMlp()

            For i As Integer = 0 To System.Math.Min(data.Layers.Count, restored.model.Layers.Count) - 1
                data.Layers(i).ApplyTo(restored.model.Layers(i))
            Next

            Return restored
        End Function

    End Class

    ''' <summary>全连接层的 JSON 表达，供 KineticMlp 与 ActivityCorrectionModel 共用。</summary>
    Friend Class LayerJson

        Public Property Weights As Double()()
        Public Property Bias As Double()

        Public Shared Function From(layer As DenseLayer) As LayerJson
            Return New LayerJson With {
                .Weights = layer.Weights.ArrayPack(),
                .Bias = DirectCast(layer.Bias.Array.Clone(), Double())
            }
        End Function

        Public Sub ApplyTo(layer As DenseLayer)
            Call layer.SetParameters(DirectCast(Weights.Clone(), Double()()), DirectCast(Bias.Clone(), Double()))
        End Sub

    End Class

    Friend Class ModelJson

        Public Property Seed As Integer
        Public Property Layers As New List(Of LayerJson)

    End Class

End Namespace
