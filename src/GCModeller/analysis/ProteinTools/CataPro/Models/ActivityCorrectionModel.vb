Imports System.IO
Imports System.Text.Json
Imports Microsoft.VisualBasic.MachineLearning.ComponentModel.Activations
Imports Microsoft.VisualBasic.MachineLearning.MultilayerPerceptron
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix

Namespace Models

    ''' <summary>
    ''' CataPro 的催化效率校正器：
    ''' 1959→256→1 的校正分支 + Softmax(W h) ⊙ h 逐特征注意力，
    ''' 与固定的 kcat/Km 预测器按 alpha 加权组合。
    ''' </summary>
    Public Class ActivityCorrectionModel

        Private ReadOnly kcatModel As KineticMlp
        Private ReadOnly kmModel As KineticMlp
        Private ReadOnly hidden As DenseLayer
        Private ReadOnly attention As DenseLayer
        Private ReadOnly outputLayer As DenseLayer
        Private ReadOnly alpha As Double
        Private ReadOnly seed As Integer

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

        ''' <summary>训练校正分支；kcat/Km 预测器保持冻结（不参与前向之外的任何更新）。</summary>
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

        ''' <summary>前向： log10(kcat/Km) = (1-alpha)·(log kcat - log Km) + alpha·correction。</summary>
        Public Function Predict(x As NumericMatrix) As Double()
            Dim baseValues As Double() = ratio(x)
            Dim corrections As Double() = computeCorrection(x)
           Dim result(baseValues.Length - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = (1.0 - alpha) * baseValues(i) + alpha * corrections(i)
            Next

            Return result
        End Function

        ''' <summary>仅返回注意力校正项，便于调试。</summary>
        Public Function Correction(x As NumericMatrix) As Double()
            Return computeCorrection(x)
        End Function

        Private Function ratio(x As NumericMatrix) As Double()
            Dim kcat As Double() = kcatModel.Predict(x)
            Dim km As Double() = kmModel.Predict(x)
            Dim result(kcat.Length - 1) As Double

            For i As Integer = 0 To result.Length - 1
                result(i) = kcat(i) - km(i)
            Next

            Return result
        End Function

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

        ''' <summary>逐行 softmax 的反向：A ⊙ (dA - rowSum(A ⊙ dA))。</summary>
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

        Private Shared Sub shuffle(order As Integer(), rand As Random)
            For i As Integer = order.Length - 1 To 1 Step -1
                Dim j As Integer = rand.Next(i + 1)
                Dim tmp As Integer = order(i)
                order(i) = order(j)
                order(j) = tmp
            Next
        End Sub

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
