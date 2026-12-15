Imports System.IO
Imports System.Text.Json
Imports Microsoft.VisualBasic.MachineLearning.ComponentModel.Activations
Imports Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix

Namespace Models

    ''' <summary>
    ''' The catalytic efficiency corrector of CataPro: a 1959-to-256-to-1 correction branch with element-wise feature attention computed as Softmax(W h) * h, blended with a fixed kcat/Km ratio predictor using weight <c>alpha</c>.
    ''' </summary>
    Public Class ActivityCorrectionModel

        ''' <summary>
        ''' The frozen kcat prediction head providing the base numerator of the ratio.
        ''' </summary>
        Private ReadOnly kcatModel As KineticMlp
        ''' <summary>
        ''' The frozen Km prediction head providing the base denominator of the ratio.
        ''' </summary>
        Private ReadOnly kmModel As KineticMlp
        ''' <summary>
        ''' The hidden dense layer that projects the 1959-dimensional features to 256 dimensions.
        ''' </summary>
        Private ReadOnly hidden As DenseLayer
        ''' <summary>
        ''' The dense layer that produces attention scores over the hidden features.
        ''' </summary>
        Private ReadOnly attention As DenseLayer
        ''' <summary>
        ''' The output dense layer that produces the scalar correction value.
        ''' </summary>
        Private ReadOnly outputLayer As DenseLayer
        ''' <summary>
        ''' The blending weight of the attention correction term.
        ''' </summary>
        Private ReadOnly alpha As Double
        ''' <summary>
        ''' The random seed used for layer initialization and shuffling.
        ''' </summary>
        Private ReadOnly seed As Integer

        ''' <summary>
        ''' Initializes a new activity correction model around two frozen kinetic predictors.
        ''' </summary>
        ''' <param name="kcatPredictor">The trained kcat prediction head.</param>
        ''' <param name="kmPredictor">The trained Km prediction head.</param>
        ''' <param name="fusion">Weight of the attention correction term in the final blend; defaults to 0.4.</param>
        ''' <param name="seed">Random seed used to initialize the correction layers; defaults to 42.</param>
        ''' <exception cref="ArgumentNullException">Thrown when either predictor is Nothing.</exception>
        Public Sub New(kcatPredictor As KineticMlp, kmPredictor As KineticMlp,
                       Optional fusion As Double = 0.4,
                       Optional seed As Integer = 42)
            If kcatPredictor Is Nothing OrElse kmPredictor Is Nothing Then
                Throw New ArgumentNullException("kcatPredictor/kmPredictor", "校正器需要两个已训练的预测器")
            End If

            kcatModel = kcatPredictor
            kmModel = kmPredictor
            alpha = fusion
            Me.seed = seed
            hidden = New DenseLayer(KineticMlp.InputDimension, KineticMlp.HiddenDimension,
                                    ActiveFunction.Parse("ReLU()"), seed)
            attention = New DenseLayer(KineticMlp.HiddenDimension, KineticMlp.HiddenDimension, Nothing, seed + 1)
            outputLayer = New DenseLayer(KineticMlp.HiddenDimension, 1, Nothing, seed + 2)
        End Sub

        ''' <summary>
        ''' Trains the correction branch while keeping the kcat and Km predictors frozen.
        ''' </summary>
        ''' <param name="x">The training feature matrix.</param>
        ''' <param name="y">The target log10 catalytic efficiency labels.</param>
        ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
        ''' <param name="learningRate">Adam learning rate; defaults to 0.001.</param>
        ''' <param name="batchSize">Mini-batch size; defaults to 64.</param>
        Public Sub Fit(x As NumericMatrix, y As Double(),
                       Optional epochs As Integer = 150,
                       Optional learningRate As Double = 0.001,
                       Optional batchSize As Integer = 64)
            Dim options As New TrainingOptions With {
                .Epochs = epochs,
                .LearningRate = learningRate,
                .BatchSize = batchSize,
                .Optimizer = OptimizerKind.Adam
            }
            Dim order As Integer() = Enumerable.Range(0, x.RowDimension).ToArray()
            Dim rand As New Random(seed)

            For epoch As Integer = 1 To epochs
                shuffle(order, rand)
                Dim offset As Integer = 0

                While offset < order.Length
                    Dim count As Integer = System.Math.Min(batchSize, order.Length - offset)
                    Dim batchX As Double()() = New Double(count - 1)() {}
                    Dim batchY As Double()() = New Double(count - 1)() {}

                    For i As Integer = 0 To count - 1
                        Dim index As Integer = order(offset + i)
                        batchX(i) = Enumerable.Range(0, KineticMlp.InputDimension).Select(Function(j) x(index, j)).ToArray()
                        batchY(i) = New Double() {y(index)}
                    Next

                    Call trainBatch(New NumericMatrix(batchX), New NumericMatrix(batchY), options, epoch * 100000 + offset)
                    offset += count
                End While
            Next
        End Sub

        ''' <summary>
        ''' Predicts log10(kcat/Km) as <c>(1 - alpha) * (log kcat - log Km) + alpha * correction</c>.
        ''' </summary>
        ''' <param name="x">The feature matrix to evaluate.</param>
        ''' <returns>An array of predicted log10(kcat/Km) values, one per row of <paramref name="x"/>.</returns>
        Public Function Predict(x As NumericMatrix) As Double()
            Dim baseValues As Double() = ratio(x)
            Dim corrections As Double() = computeCorrection(x)
           Dim result(baseValues.Length - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = (1.0 - alpha) * baseValues(i) + alpha * corrections(i)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Returns only the attention correction term for the given feature matrix, which is useful for debugging.
        ''' </summary>
        ''' <param name="x">The feature matrix to evaluate.</param>
        ''' <returns>An array of correction values, one per row of <paramref name="x"/>.</returns>
        Public Function Correction(x As NumericMatrix) As Double()
            Return computeCorrection(x)
        End Function

        ''' <summary>
        ''' Computes the base log10(kcat/Km) ratio as the difference between the kcat head and the Km head predictions.
        ''' </summary>
        ''' <param name="x">The feature matrix to evaluate.</param>
        ''' <returns>An array of base ratio values, one per row.</returns>
        Private Function ratio(x As NumericMatrix) As Double()
            Dim kcat As Double() = kcatModel.Predict(x)
            Dim km As Double() = kmModel.Predict(x)
            Dim result(kcat.Length - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = kcat(i) - km(i)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Runs the correction branch forward pass: hidden projection, softmax attention over hidden features, element-wise weighting, and linear output.
        ''' </summary>
        ''' <param name="x">The feature matrix to evaluate.</param>
        ''' <returns>An array of raw correction values, one per row.</returns>
        Private Function computeCorrection(x As NumericMatrix) As Double()
            Dim h As NumericMatrix = hidden.Forward(x)
            Dim scores As NumericMatrix = attention.Forward(h)

            Call LossFunctions.Softmax(scores)

            Dim hArray As Double()() = h.ArrayPack()
            Dim aArray As Double()() = scores.ArrayPack()
            Dim weighted As Double()() = elementwiseMultiply(hArray, aArray)
            Dim prediction As NumericMatrix = outputLayer.Forward(New NumericMatrix(weighted))
            Dim result(prediction.RowDimension - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = prediction(i, 0)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Performs one forward and backward pass on a mini-batch and updates all correction layers.
        ''' </summary>
        ''' <param name="x">The mini-batch feature matrix.</param>
        ''' <param name="y">The mini-batch target matrix.</param>
        ''' <param name="options">Training options controlling the optimizer and learning rate.</param>
        ''' <param name="updateStep">Global update step used by adaptive optimizers.</param>
        Private Sub trainBatch(x As NumericMatrix, y As NumericMatrix, options As TrainingOptions, updateStep As Integer)
            Dim h As NumericMatrix = hidden.Forward(x)
            Dim scores As NumericMatrix = attention.Forward(h)

            Call LossFunctions.Softmax(scores)

            Dim hArray As Double()() = h.ArrayPack()
            Dim aArray As Double()() = scores.ArrayPack()
            Dim weighted As Double()() = elementwiseMultiply(hArray, aArray)
            Dim prediction As NumericMatrix = outputLayer.Forward(New NumericMatrix(weighted))
            Dim delta As Double()() = LossFunctions.OutputDelta(prediction, y, MlpTask.Regression)

            For i As Integer = 0 To delta.Length - 1
                delta(i)(0) *= alpha
            Next

            Dim dWeighted As Double()() = outputLayer.BackPropagation(delta)
            Dim dScores As Double()() = softmaxBackward(aArray, elementwiseMultiply(dWeighted, hArray))
            Dim dHiddenFromAttention As Double()() = attention.BackPropagation(dScores)
            Dim dHidden As Double()() = elementwiseAdd(elementwiseMultiply(dWeighted, aArray), dHiddenFromAttention)

            Call hidden.BackPropagation(dHidden)
            Call outputLayer.Update(options, updateStep)
            Call attention.Update(options, updateStep)
            Call hidden.Update(options, updateStep)
        End Sub

        ''' <summary>
        ''' Multiplies two ragged matrices element by element.
        ''' </summary>
        ''' <param name="a">The first matrix.</param>
        ''' <param name="b">The second matrix with the same shape as <paramref name="a"/>.</param>
        ''' <returns>The element-wise product matrix.</returns>
        Private Shared Function elementwiseMultiply(a As Double()(), b As Double()()) As Double()()
            Dim result(a.Length - 1)() As Double

            For i As Integer = 0 To a.Length - 1
                result(i) = New Double(a(i).Length - 1) {}

                For j As Integer = 0 To a(i).Length - 1
                    result(i)(j) = a(i)(j) * b(i)(j)
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Adds two ragged matrices element by element.
        ''' </summary>
        ''' <param name="a">The first matrix.</param>
        ''' <param name="b">The second matrix with the same shape as <paramref name="a"/>.</param>
        ''' <returns>The element-wise sum matrix.</returns>
        Private Shared Function elementwiseAdd(a As Double()(), b As Double()()) As Double()()
            Dim result(a.Length - 1)() As Double

            For i As Integer = 0 To a.Length - 1
                result(i) = New Double(a(i).Length - 1) {}

                For j As Integer = 0 To a(i).Length - 1
                    result(i)(j) = a(i)(j) + b(i)(j)
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Computes the row-wise softmax backward pass.
        ''' </summary>
        ''' <param name="a">The softmax output matrix.</param>
        ''' <param name="dA">The gradient with respect to the softmax output.</param>
        ''' <returns>The gradient with respect to the pre-softmax scores.</returns>
        ''' <remarks>The backward formula is <c>A * (dA - rowSum(A * dA))</c> for each row.</remarks>
        Private Shared Function softmaxBackward(a As Double()(), dA As Double()()) As Double()()
            Dim result(a.Length - 1)() As Double

            For i As Integer = 0 To a.Length - 1
                result(i) = New Double(a(i).Length - 1) {}
                Dim sum As Double = 0

                For j As Integer = 0 To a(i).Length - 1
                    sum += a(i)(j) * dA(i)(j)
                Next

                For j As Integer = 0 To a(i).Length - 1
                    result(i)(j) = a(i)(j) * (dA(i)(j) - sum)
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Shuffles an index array in place using the Fisher-Yates algorithm.
        ''' </summary>
        ''' <param name="order">The index array to shuffle.</param>
        ''' <param name="rand">The random number generator used for shuffling.</param>
        Private Shared Sub shuffle(order As Integer(), rand As Random)
            For i As Integer = order.Length - 1 To 1 Step -1
                Dim j As Integer = rand.Next(i + 1)
                Dim tmp As Integer = order(i)
                order(i) = order(j)
                order(j) = tmp
            Next
        End Sub

        ''' <summary>
        ''' Serializes the three correction layers to a JSON file.
        ''' </summary>
        ''' <param name="path">Destination JSON file path.</param>
        Public Sub Save(path As String)
            Dim data As New ModelJson With {
                .Seed = seed,
                .Layers = New List(Of LayerJson) From {
                    LayerJson.From(hidden), LayerJson.From(attention), LayerJson.From(outputLayer)
                }
            }
            Dim text As String = JsonSerializer.Serialize(data, New JsonSerializerOptions With {.WriteIndented = True})
            File.WriteAllText(path, text)
        End Sub

        ''' <summary>
        ''' Loads a correction model from a JSON file and associates it with the given kcat and Km predictors.
        ''' </summary>
        ''' <param name="path">Path to the JSON file written by <see cref="Save"/>.</param>
        ''' <param name="kcatPredictor">The kcat prediction head used by the correction model.</param>
        ''' <param name="kmPredictor">The Km prediction head used by the correction model.</param>
        ''' <returns>The restored <see cref="ActivityCorrectionModel"/>.</returns>
        ''' <exception cref="InvalidDataException">Thrown when the file does not contain exactly three dense layers.</exception>
        Public Shared Function Load(path As String, kcatPredictor As KineticMlp, kmPredictor As KineticMlp) As ActivityCorrectionModel
            Dim data As ModelJson = JsonSerializer.Deserialize(Of ModelJson)(File.ReadAllText(path))
            Dim restored As New ActivityCorrectionModel(kcatPredictor, kmPredictor, seed:=data.Seed)

            If data.Layers.Count <> 3 Then
                Throw New InvalidDataException("校正器权重应包含 3 个全连接层")
            End If

            Call data.Layers(0).ApplyTo(restored.hidden)
            Call data.Layers(1).ApplyTo(restored.attention)
            Call data.Layers(2).ApplyTo(restored.outputLayer)

            Return restored
        End Function

    End Class

End Namespace
