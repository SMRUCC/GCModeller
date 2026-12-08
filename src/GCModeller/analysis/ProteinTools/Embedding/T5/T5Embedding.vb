Imports Microsoft.VisualBasic.DeepLearning.LLM
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow

Namespace T5

    ''' <summary>T5 共享词嵌入（编码器/解码器/输出层共享同一张 [vocab, d_model] 矩阵，不加位置编码）。</summary>
    Public Class T5Embedding

        Public Property Weights As Tensor
        Private ReadOnly _optimizer As AdamW
        Private ReadOnly _dModel As Integer

        Public Sub New(vocabSize As Integer, dModel As Integer, Optional seed As Integer = 42)
            Weights = Tensor.Random(New Integer() {vocabSize, dModel}, -0.02, 0.02, seed)
            _optimizer = New AdamW(Weights)
            _dModel = dModel
        End Sub

        Public ReadOnly Property VocabularySize As Integer
            Get
                Return Weights.Shape(0)
            End Get
        End Property

        Public Function Forward(ids As Integer(,)) As Tensor
            Dim batch As Integer = ids.GetLength(0)
            Dim seqLen As Integer = ids.GetLength(1)
            Dim result As New Tensor(batch, seqLen, _dModel)
            Dim dst = result.Data
            Dim src = Weights.Data

            For b As Integer = 0 To batch - 1
                For t As Integer = 0 To seqLen - 1
                    Dim baseIndex = ids(b, t) * _dModel
                    Dim outIndex = (b * seqLen + t) * _dModel

                    For d As Integer = 0 To _dModel - 1
                        dst(outIndex + d) = src(baseIndex + d)
                    Next
                Next
            Next

            Call result.MarkHostModified()
            Return result
        End Function

        ''' <summary>把 [B,S,d] 的梯度散射回词表行，累加到 AdamW 梯度。</summary>
        Public Sub Backward(dOut As Tensor, ids As Integer(,))
            Dim grad = _optimizer.Gradient.Data
            Dim src = dOut.Data
            Dim batch As Integer = dOut.Shape(0)
            Dim seqLen As Integer = dOut.Shape(1)

            For b As Integer = 0 To batch - 1
                For t As Integer = 0 To seqLen - 1
                    Dim inIndex = (b * seqLen + t) * _dModel

                    For d As Integer = 0 To _dModel - 1
                        grad(ids(b, t) * _dModel + d) += src(inIndex + d)
                    Next
                Next
            Next

            Call _optimizer.Gradient.MarkHostModified()
        End Sub

        ''' <summary>把输出层（与词嵌入共享权重）的梯度累加进来。</summary>
        Public Sub AccumulateWeightGradient(dShared As Tensor)
            Call LLMTensorOps.Accumulate(_optimizer.Gradient, dShared)
        End Sub

        Public Sub ZeroGradients()
            _optimizer.ZeroGrad()
        End Sub

        Public Sub Update(learningRate As Double, updateStep As Integer)
            _optimizer.MakeTrainingStep(learningRate, updateStep, Weights)
        End Sub

    End Class

End Namespace
