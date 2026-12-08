Imports Microsoft.VisualBasic.DeepLearning.LLM
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Transformer = Microsoft.VisualBasic.MachineLearning.Transformer

Namespace T5

    ''' <summary>T5 门控前馈：<c>y = (GELU(x·wi_0) ⊙ (x·wi_1))·wo</c>，无 bias。</summary>
    Public Class T5GatedFeedForward

        Public Property Wi0 As Tensor
        Public Property Wi1 As Tensor
        Public Property Wo As Tensor

        Private ReadOnly _i0Opt As AdamW
        Private ReadOnly _i1Opt As AdamW
        Private ReadOnly _oOpt As AdamW

        Public Sub New(dModel As Integer, dff As Integer, Optional seed As Integer = 42)
            Transformer.TensorOps.Seed = seed
            Wi0 = Transformer.TensorOps.HeNormalInit(New Integer() {dModel, dff})
            Transformer.TensorOps.Seed = seed + 1
            Wi1 = Transformer.TensorOps.HeNormalInit(New Integer() {dModel, dff})
            Transformer.TensorOps.Seed = seed + 2
            Wo = Transformer.TensorOps.HeNormalInit(New Integer() {dff, dModel})
            _i0Opt = New AdamW(Wi0)
            _i1Opt = New AdamW(Wi1)
            _oOpt = New AdamW(Wo)
        End Sub

        Public Class Cache
            Public Property Input As Tensor
            Public Property Gate As Tensor
            Public Property Up As Tensor
            Public Property Activation As Tensor
        End Class

        Private _lastCache As Cache

        Public ReadOnly Property LastCache As Cache
            Get
                Return _lastCache
            End Get
        End Property

        Public Function Forward(x As Tensor) As Tensor
            Dim gate = Transformer.TensorOps.BatchedMatMul(x, Wi0)
            Dim up = Transformer.TensorOps.BatchedMatMul(x, Wi1)
            Dim gelu = Transformer.TensorOpsEx.Gelu(gate)
            Dim a = gelu.Data
            Dim u = up.Data
            Dim resultActivation = New Tensor(gate.Shape)
            Dim dst = resultActivation.Data

            For i As Integer = 0 To a.Length - 1
                dst(i) = a(i) * u(i)
            Next

            Call resultActivation.MarkHostModified()

            Dim y = Transformer.TensorOps.BatchedMatMul(resultActivation, Wo)

            _lastCache = New Cache With {
                .Input = x,
                .Gate = gate,
                .Up = up,
                .Activation = resultActivation
            }

            Return y
        End Function

        Public Function Backward(cache As Cache, dOut As Tensor) As Tensor
            If cache Is Nothing Then cache = _lastCache
            If cache Is Nothing Then Throw New InvalidOperationException("必须先执行前向传播")

            Dim dActivation As Tensor = Nothing, dWo As Tensor = Nothing
            Call Transformer.TensorOps.BatchedMatMulBackward(dOut, cache.Activation, Wo, dActivation, dWo)
            Call LLMTensorOps.Accumulate(_oOpt.Gradient, dWo)

            Dim dAct = dActivation.Data
            Dim gate = cache.Gate
            Dim up = cache.Up
            Dim g = gate.Data
            Dim u = up.Data
            Dim gelu = Transformer.TensorOpsEx.Gelu(gate)
            Dim geluData = gelu.Data
            Dim dGatePre = New Tensor(gate.Shape)
            Dim dUpTensor = New Tensor(up.Shape)
            Dim dGateData = dGatePre.Data
            Dim dUpData = dUpTensor.Data

            For i As Integer = 0 To dAct.Length - 1
                dUpData(i) = dAct(i) * geluData(i)
                dGateData(i) = dAct(i) * u(i)
            Next

            Call dGatePre.MarkHostModified()
            Call dUpTensor.MarkHostModified()

            Dim dGate = Transformer.TensorOpsEx.GeluBackward(dGatePre, gate)
            Dim dX0 As Tensor = Nothing, dWi0 As Tensor = Nothing
            Dim dX1 As Tensor = Nothing, dWi1 As Tensor = Nothing
            Call Transformer.TensorOps.BatchedMatMulBackward(dGate, cache.Input, Wi0, dX0, dWi0)
            Call Transformer.TensorOps.BatchedMatMulBackward(dUpTensor, cache.Input, Wi1, dX1, dWi1)
            Call LLMTensorOps.Accumulate(_i0Opt.Gradient, dWi0)
            Call LLMTensorOps.Accumulate(_i1Opt.Gradient, dWi1)

            Call LLMTensorOps.Accumulate(dX0, dX1)
            Return dX0
        End Function

        Public Sub ZeroGradients()
            _i0Opt.ZeroGrad()
            _i1Opt.ZeroGrad()
            _oOpt.ZeroGrad()
        End Sub

        Public Sub Update(learningRate As Double, updateStep As Integer)
            _i0Opt.MakeTrainingStep(learningRate, updateStep, Wi0)
            _i1Opt.MakeTrainingStep(learningRate, updateStep, Wi1)
            _oOpt.MakeTrainingStep(learningRate, updateStep, Wo)
        End Sub

    End Class

End Namespace
