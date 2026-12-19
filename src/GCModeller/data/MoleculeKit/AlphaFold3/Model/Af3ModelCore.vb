Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.ND
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Features
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Parameters
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Runtime

Namespace Model

    ''' <summary>
    ''' CPU FP32 reference implementation of the AlphaFold3 inference forward pass.
    ''' </summary>
    Partial Public NotInheritable Class Af3Model

        Private ReadOnly Weights As Af3Weights
        Private ReadOnly F As Af3Features
        Private ReadOnly Opt As Af3Options

        Public ReadOnly Property Features As Af3Features
            Get
                Return F
            End Get
        End Property

        Public Sub New(weights As Af3Weights, features As Af3Features, options As Af3Options)
            Me.Weights = weights
            Me.F = features
            Me.Opt = options
        End Sub

        ' ---------- tensor helpers ----------

        Private Shared Function Wrap(data As Single(), ParamArray shape As Integer()) As TensorF
            Return TensorF.Wrap(data, shape)
        End Function

        Private Shared Function ShapeOf(t As TensorF) As Integer()
            Return CType(t.Shape.Clone(), Integer())
        End Function

        Private Shared Function Prod(dims As IEnumerable(Of Integer)) As Integer
            Dim n As Long = 1
            For Each d As Integer In dims
                n *= d
            Next
            Return CInt(n)
        End Function

        Private Function Linear(x As TensorF, basePath As String, leaf As String,
                                Optional transpose As Boolean = False,
                                Optional l0 As Integer = -1, Optional l1 As Integer = -1,
                                Optional concatenatedPrefix As String = Nothing) As TensorF
            Dim w As Single() = Weights.GetSingle(basePath, leaf, "weights", l0, l1)
            Dim wShape As Integer() = Weights.GetShape(basePath, leaf, "weights", l0, l1)
            Dim xShape As Integer() = ShapeOf(x)
            If xShape.Length = 0 Then Throw New InvalidOperationException($"Linear input for {basePath}/{leaf} has no shape")

            Dim inDim As Integer = xShape(xShape.Length - 1)
            Dim outShape As Integer()
            Dim bMatrix As Single()

            If transpose Then
                If wShape(wShape.Length - 1) <> inDim Then
                    Throw New InvalidOperationException($"Linear {basePath}/{leaf} transpose weight last dim {wShape(wShape.Length - 1)} != input {inDim}")
                End If
                outShape = wShape.Take(wShape.Length - 1).ToArray()
                Dim outSize As Integer = Prod(outShape)
                Dim b(outSize * inDim - 1) As Single
                For o As Integer = 0 To outSize - 1
                    Dim wOff As Integer = o * inDim
                    For i As Integer = 0 To inDim - 1
                        b(i * outSize + o) = w(wOff + i)
                    Next
                Next
                bMatrix = b
            Else
                If wShape(0) <> inDim Then
                    Throw New InvalidOperationException($"Linear {basePath}/{leaf} weight first dim {wShape(0)} != input {inDim}")
                End If
                outShape = wShape.Skip(1).ToArray()
                bMatrix = w
            End If

            Dim outSize2 As Integer = Prod(outShape)
            Dim prefix As Integer() = xShape.Take(xShape.Length - 1).ToArray()
            Dim rows As Integer = Prod(prefix)

            Dim a2 As TensorF = Wrap(x.Data, rows, inDim)
            Dim b2 As TensorF = Wrap(bMatrix, inDim, outSize2)
            Dim c2 As TensorF = TensorF.computeKernelF.MatMul(a2, b2)
            Dim result As Single() = c2.Data

            Dim bias As Single() = Weights.TryGetSingle(basePath, leaf, "bias", l0, l1)
            If bias IsNot Nothing Then
                If bias.Length <> outSize2 Then
                    Throw New InvalidOperationException($"Linear {basePath}/{leaf} bias length {bias.Length} != output size {outSize2}")
                End If
                For r As Integer = 0 To rows - 1
                    For o As Integer = 0 To outSize2 - 1
                        result(r * outSize2 + o) += bias(o)
                    Next
                Next
            End If

            Dim outFullShape As Integer() = prefix.Concat(outShape).ToArray()
            Return Wrap(result, outFullShape)
        End Function

        ''' <summary>Haiku Linear with <c>num_input_dims=0</c> (scalar fast path).</summary>
        Private Function LinearScalar(x As TensorF, basePath As String, leaf As String,
                                      Optional l0 As Integer = -1, Optional l1 As Integer = -1) As TensorF
            Dim w As Single() = Weights.GetSingle(basePath, leaf, "weights", l0, l1)
            Dim outCh As Integer = w.Length
            Dim xShape As Integer() = ShapeOf(x)
            Dim n As Integer = x.Length
            Dim dst(n * outCh - 1) As Single
            For i As Integer = 0 To n - 1
                Dim v As Single = x.Data(i)
                For c As Integer = 0 To outCh - 1
                    dst(i * outCh + c) = v * w(c)
                Next
            Next
            Return Wrap(dst, xShape.Concat({outCh}).ToArray())
        End Function

        Private Function LayerNorm(x As TensorF, basePath As String, leaf As String,
                                   Optional axis As Integer = -1,
                                   Optional l0 As Integer = -1, Optional l1 As Integer = -1,
                                   Optional createScale As Boolean = True,
                                   Optional createOffset As Boolean = True,
                                   Optional eps As Double = 1.0E-5,
                                   Optional fastVariance As Boolean = False) As TensorF
            Dim scale As TensorF = Nothing
            Dim offset As TensorF = Nothing
            If createScale Then
                Dim s As Single() = Weights.GetSingle(basePath, leaf, "scale", l0, l1)
                scale = Wrap(s, s.Length)
            End If
            If createOffset Then
                Dim o As Single() = Weights.GetSingle(basePath, leaf, "offset", l0, l1)
                offset = Wrap(o, o.Length)
            End If
            Return NNF.layer_norm(x, scale, offset, axis, eps, fastVariance)
        End Function

        Private Shared Function Add(a As TensorF, b As TensorF) As TensorF
            Return OpsF.add(a, b)
        End Function

        Private Shared Function Subtract(a As TensorF, b As TensorF) As TensorF
            Return OpsF.subtract(a, b)
        End Function

        Private Shared Function Mul(a As TensorF, b As TensorF) As TensorF
            Return OpsF.multiply(a, b)
        End Function

        Private Shared Function Div(a As TensorF, b As TensorF) As TensorF
            Return OpsF.divide(a, b)
        End Function

        Private Shared Function Neg(t As TensorF) As TensorF
            Return OpsF.negate(t)
        End Function

        Private Shared Function Relu(t As TensorF) As TensorF
            Return NNF.relu(t)
        End Function

        Private Shared Function Sigmoid(t As TensorF) As TensorF
            Return NNF.sigmoid(t)
        End Function

        Private Shared Function Swish(t As TensorF) As TensorF
            Return NNF.silu(t)
        End Function

        Private Shared Function Softmax(t As TensorF, axis As Integer) As TensorF
            Return NNF.softmax(t, axis)
        End Function

        Private Shared Function Transpose(t As TensorF, ParamArray perm As Integer()) As TensorF
            Return OpsF.transpose(t, perm)
        End Function

        Private Shared Function SwapAxes(t As TensorF, axis1 As Integer, axis2 As Integer) As TensorF
            Return OpsF.swapaxes(t, axis1, axis2)
        End Function

        Private Shared Function Reshape(t As TensorF, ParamArray shape As Integer()) As TensorF
            Return OpsF.reshape(t, shape)
        End Function

        Private Shared Function Concat(axis As Integer, ParamArray tensors As TensorF()) As TensorF
            Return OpsF.concatenate(tensors, axis)
        End Function

        Private Shared Function ExpandDims(t As TensorF, axis As Integer) As TensorF
            Return OpsF.expand_dims(t, axis)
        End Function

        Private Shared Function Squeeze(t As TensorF, axis As Integer) As TensorF
            Return OpsF.squeeze(t, axis)
        End Function

        Private Shared Function Sum(t As TensorF, axes As Integer(), Optional keepdims As Boolean = False) As TensorF
            Return OpsF.sum(t, axes, keepdims)
        End Function

        Private Shared Function Mean(t As TensorF, axes As Integer(), Optional keepdims As Boolean = False) As TensorF
            Return OpsF.mean(t, axes, keepdims)
        End Function

        Private Shared Function Max(t As TensorF, axes As Integer()) As TensorF
            Return OpsF.max(t, axes, keepdims:=False)
        End Function

        Private Shared Function Maximum(a As TensorF, b As TensorF) As TensorF
            Return OpsF.maximum(a, b)
        End Function

        Private Shared Function Minimum(a As TensorF, b As TensorF) As TensorF
            Return OpsF.minimum(a, b)
        End Function

        Private Shared Function Sqrt(t As TensorF) As TensorF
            Return OpsF.sqrt(t)
        End Function

        Private Shared Function Sqr(t As TensorF) As TensorF
            Return OpsF.square(t)
        End Function

        Private Shared Function Abs(t As TensorF) As TensorF
            Return OpsF.abs(t)
        End Function

        Private Shared Function Clip(t As TensorF, low As Single, high As Single) As TensorF
            Return OpsF.clip(t, low, high)
        End Function

        Private Shared Function Where(cond As TensorF, x As TensorF, y As TensorF) As TensorF
            Return OpsF.where(cond, x, y)
        End Function

        Private Shared Function Einsum(eq As String, ParamArray ops As TensorF()) As TensorF
            ' AF3 equations such as "...qhc,...khc->...hqk" are also used with zero ellipsis dims
            ' (rank equals explicit label count). ND.EinsumPlan rejects an output ellipsis in that case.
            If eq.Contains("...") AndAlso ops.Length > 0 Then
                Dim lhs As String = eq.Substring(0, eq.IndexOf("->", StringComparison.Ordinal))
                Dim firstOperand As String = lhs.Split(","c)(0).Replace(" ", "")
                Dim explicitLabels As Integer = firstOperand.Replace(".", "").Length
                If ops(0).Rank = explicitLabels Then
                    eq = eq.Replace("...", "")
                End If
            End If
            Return EinsumF.einsum(eq, ops)
        End Function

        ''' <summary>Converts a tensor through an AF3 atom-layout gather.</summary>
        Private Shared Function GatherConvert(t As TensorF, gather As GatherInfo,
                                             layoutAxesBegin As Integer, layoutAxesCount As Integer) As TensorF
            Dim s As Integer() = ShapeOf(t)
            Dim data As Single() = Af3LayoutOps.ConvertFloat(gather, t.Data, s, layoutAxesBegin, layoutAxesCount)
            Dim outShape As New List(Of Integer)()
            For i As Integer = 0 To layoutAxesBegin - 1
                Call outShape.Add(s(i))
            Next
            Call outShape.AddRange(gather.Shape)
            Dim endIdx As Integer = layoutAxesBegin + layoutAxesCount
            For i As Integer = endIdx To s.Length - 1
                Call outShape.Add(s(i))
            Next
            Return Wrap(data, outShape.ToArray())
        End Function

        Private Shared Function SafeSqrt(x As TensorF, eps As Single) As TensorF
            Return Sqrt(Maximum(x, TensorF.Filled(x.Shape, eps)))
        End Function

        Private Shared Function SqrtScalar(x As TensorF) As TensorF
            Return OpsF.sqrt(x)
        End Function

        ''' <summary>Broadcasted scalar add on a TensorF.</summary>
        Private Shared Function AddScalar(t As TensorF, v As Single) As TensorF
            Return OpsF.add_scalar(t, v)
        End Function

        Private Shared Function ScaleTensor(t As TensorF, v As Single) As TensorF
            Return OpsF.multiply_scalar(t, v)
        End Function

        ''' <summary>Elementwise gating helper sigmoid(a) * b with equal shapes.</summary>
        Private Shared Function Gated(a As TensorF, b As TensorF) As TensorF
            Return Mul(Sigmoid(a), b)
        End Function

        ''' <summary>Apply a host callback to each row of shape [..., C] returning [..., C].</summary>
        Private Shared Function MapRows(t As TensorF, fn As Func(Of Single(), Single())) As TensorF
            Dim s As Integer() = ShapeOf(t)
            Dim c As Integer = s(s.Length - 1)
            Dim rows As Integer = t.Length \ c
            Dim dst(t.Length - 1) As Single
            For r As Integer = 0 To rows - 1
                Dim row(c - 1) As Single
                Array.Copy(t.Data, r * c, row, 0, c)
                Dim outRow As Single() = fn(row)
                Array.Copy(outRow, 0, dst, r * c, c)
            Next
            Return Wrap(dst, s)
        End Function

    End Class

End Namespace
