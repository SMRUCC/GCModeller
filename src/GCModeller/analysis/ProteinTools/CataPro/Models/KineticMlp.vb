Imports System.IO
Imports System.Text.Json
Imports Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports MlpModel = Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron.MultilayerPerceptron

Namespace Models

    ''' <summary>
    ''' The kcat and Km regression predictor of CataPro, implemented as a 1959-to-256 (ReLU) to 1 multilayer perceptron.
    ''' </summary>
    ''' <remarks>The local MLP does not include BatchNorm, so only the single-hidden-layer architecture and RMSE training objective are reproduced.</remarks>
    Public Class KineticMlp

        ''' <summary>
        ''' The number of input features (1959).
        ''' </summary>
        Public Const InputDimension As Integer = 1959
        ''' <summary>
        ''' The number of hidden units (256).
        ''' </summary>
        Public Const HiddenDimension As Integer = 256

        ''' <summary>
        ''' The underlying multilayer perceptron implementing the regression model.
        ''' </summary>
        Private ReadOnly model As MlpModel

        ''' <summary>
        ''' Initializes a new kinetic predictor with a single hidden layer.
        ''' </summary>
        ''' <param name="seed">Random seed used to initialize the MLP weights; defaults to 42.</param>
        Public Sub New(Optional seed As Integer = 42)
            model = New MlpModel(InputDimension, {HiddenDimension}, 1, MlpTask.Regression, Nothing, seed)
        End Sub

        ''' <summary>
        ''' Trains the regression MLP on the given feature matrix and scalar labels using the Adam optimizer.
        ''' </summary>
        ''' <param name="x">The training feature matrix.</param>
        ''' <param name="y">The training target labels.</param>
        ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
        ''' <param name="learningRate">Adam learning rate; defaults to 0.001.</param>
        ''' <param name="batchSize">Mini-batch size; defaults to 64.</param>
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

        ''' <summary>
        ''' Predicts one scalar output for each row of the feature matrix.
        ''' </summary>
        ''' <param name="x">The feature matrix to evaluate.</param>
        ''' <returns>An array of predicted values, one per row of <paramref name="x"/>.</returns>
        Public Function Predict(x As NumericMatrix) As Double()
            Dim output As NumericMatrix = model.Predict(x)
            Dim result(output.RowDimension - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = output(i, 0)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Gets the training loss recorded for each epoch.
        ''' </summary>
        Public ReadOnly Property LossHistory As IReadOnlyList(Of Double)
            Get
                Return model.LossHistory
            End Get
        End Property

        ''' <summary>
        ''' Serializes the MLP layers to a JSON file.
        ''' </summary>
        ''' <param name="path">Destination JSON file path.</param>
        Public Sub Save(path As String)
            Dim data As New ModelJson With {
                .Seed = 0,
                .Layers = model.Layers.Select(Function(layer) LayerJson.From(layer)).ToList()
            }
            Dim text As String = JsonSerializer.Serialize(data, New JsonSerializerOptions With {.WriteIndented = True})
            File.WriteAllText(path, text)
        End Sub

        ''' <summary>
        ''' Loads an MLP from a JSON file written by <see cref="Save"/>.
        ''' </summary>
        ''' <param name="path">Path to the JSON model file.</param>
        ''' <returns>A <see cref="KineticMlp"/> restored from the file.</returns>
        Public Shared Function Load(path As String) As KineticMlp
            Dim data As ModelJson = JsonSerializer.Deserialize(Of ModelJson)(File.ReadAllText(path))
            Dim restored As New KineticMlp()

            For i As Integer = 0 To System.Math.Min(data.Layers.Count, restored.model.Layers.Count) - 1
                data.Layers(i).ApplyTo(restored.model.Layers(i))
            Next

            Return restored
        End Function

    End Class

    ''' <summary>
    ''' The JSON representation of a fully connected layer, shared by <see cref="KineticMlp"/> and <see cref="ActivityCorrectionModel"/>.
    ''' </summary>
    Friend Class LayerJson

        ''' <summary>
        ''' The layer weight matrix stored as a two-dimensional jagged array.
        ''' </summary>
        Public Property Weights As Double()()
        ''' <summary>
        ''' The layer bias vector.
        ''' </summary>
        Public Property Bias As Double()

        ''' <summary>
        ''' Creates a JSON layer representation from a dense layer's current parameters.
        ''' </summary>
        ''' <param name="layer">The dense layer to serialize.</param>
        ''' <returns>A <see cref="LayerJson"/> containing copies of the weights and bias.</returns>
        Public Shared Function From(layer As DenseLayer) As LayerJson
            Return New LayerJson With {
                .Weights = layer.Weights.ArrayPack(),
                .Bias = DirectCast(layer.Bias.Array.Clone(), Double())
            }
        End Function

        ''' <summary>
        ''' Applies the stored weights and bias to a dense layer.
        ''' </summary>
        ''' <param name="layer">The destination dense layer.</param>
        Public Sub ApplyTo(layer As DenseLayer)
            Call layer.SetParameters(DirectCast(Weights.Clone(), Double()()), DirectCast(Bias.Clone(), Double()))
        End Sub

    End Class

    ''' <summary>
    ''' The JSON container used to persist a seeded list of dense layers.
    ''' </summary>
    Friend Class ModelJson

        ''' <summary>
        ''' The random seed associated with the model.
        ''' </summary>
        Public Property Seed As Integer
        ''' <summary>
        ''' The serialized dense layers in order.
        ''' </summary>
        Public Property Layers As New List(Of LayerJson)

    End Class

End Namespace
