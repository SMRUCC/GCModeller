' ---------------------------------------------------------------------------
' T5 编码器的混合精度执行路径：
'   * 热点 GEMM（Q/K/V/O 投影、FFN、注意力分数与 P·V 加权）走 FP32：
'       - CUDA 可用：CudaTensorF.MatMul（权重钉住常驻显存）；
'       - 否则：SIMD(FP32)+Parallel；
'   * 其余非热点计算（Embedding 查表、RMSNorm、相对位置偏置、mask、softmax、
'     残差加法、ReLU / GELU 激活、最终归一化）保持 FP64。
'
' 该实现与 T5Model.Encode 的数学语义逐项对齐，供 ProtT5 / MolT5 特征提供器在推理期调用；
' 训练路径仍使用原 T5Model.Forward/TrainStep，保持双精度参数与梯度更新不受影响。
' ---------------------------------------------------------------------------

Imports System.Numerics
Imports System.Threading.Tasks
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Transformer.T5

Namespace T5

    ''' <summary>
    ''' T5 编码器的混合精度推理实现：热点矩阵乘使用 FP32（GPU CUDA / SIMD+Parallel），其余算子保持 FP64。
    ''' </summary>
    Public Module T5MixedPrecisionEncoder

        Private Const ParallelThreshold As Integer = 32768
        Private Const GeluCubic As Double = 0.044715
        Private ReadOnly GeluC As Double = System.Math.Sqrt(2.0 / System.Math.PI)

        ''' <summary>
        ''' 对一批 token id 执行 T5 编码器前向，返回 <c>[B, S, d_model]</c> 的 last_hidden_state。
        ''' </summary>
        ''' <param name="model">已加载权重的 T5 模型（仅使用编码器部分）。</param>
        ''' <param name="ids">输入 token id 矩阵，形状 <c>[B, S]</c>。</param>
        ''' <param name="mask">与 <paramref name="ids"/> 同形的有效 token 掩码。</param>
        ''' <returns>最终归一化后的编码器输出张量。</returns>
        Public Function Encode(model As T5Model, ids As Integer(,), mask As Boolean(,)) As Tensor
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            If ids Is Nothing Then Throw New ArgumentNullException(NameOf(ids))

            Dim batch As Integer = ids.GetLength(0)
            Dim seqLen As Integer = ids.GetLength(1)

            Dim encoded As Tensor = model.Embedding.Forward(ids)
            Dim biasCache = model.EncoderBias.Build(batch, seqLen, False)

            For Each layer As T5EncoderLayer In model.EncoderLayers
                encoded = encodeLayer(layer, encoded, mask, biasCache)
            Next

            Return model.EncoderNorm.Forward(encoded)
        End Function

        ''' <summary>T5 编码器单层：Pre-Norm 注意力 + Pre-Norm 前馈 + 残差。</summary>
        Private Function encodeLayer(layer As T5EncoderLayer, x As Tensor, mask As Boolean(,),
                                     biasCache As T5RelativePositionBias.Cache) As Tensor
            Dim norm1 As Tensor = layer.Norm1.Forward(x)
            Dim attention As Tensor = attentionForward(layer.SelfAttention, layer.Bias, norm1, mask, biasCache)
            Dim sum1 As Tensor = addDouble(x, attention)
            Dim norm2 As Tensor = layer.Norm2.Forward(sum1)
            Dim ff As Tensor = feedForward(layer.FeedForward, norm2)
            Dim output As Tensor = addDouble(sum1, ff)

            Return output
        End Function

        ''' <summary>自注意力前向：逐头 FP32 投影/打分/加权，O 投影与拼接使用 FP32。</summary>
        Private Function attentionForward(attention As T5Attention, bias As T5RelativePositionBias,
                                          x As Tensor, mask As Boolean(,),
                                          biasCache As T5RelativePositionBias.Cache) As Tensor
            Dim shape = x.Shape
            Dim batch As Integer = shape(0)
            Dim seqLen As Integer = shape(1)
            Dim dModel As Integer = shape(2)
            Dim nHeads As Integer = attention.NumHeads
            Dim dKv As Integer = attention.HeadSize
            Dim innerDim As Integer = nHeads * dKv
            Dim xF32 As Fp32Buffer = MixedPrecisionGemm.ToFp32(x.Data, {batch * seqLen, dModel})
            Dim concat(batch * seqLen * innerDim - 1) As Double

            For h As Integer = 0 To nHeads - 1
                Dim q As Tensor = projectForward(attention.QueryWeights(h), xF32, batch, seqLen, dModel, dKv)
                Dim k As Tensor = projectForward(attention.KeyWeights(h), xF32, batch, seqLen, dModel, dKv)
                Dim v As Tensor = projectForward(attention.ValueWeights(h), xF32, batch, seqLen, dModel, dKv)

                Dim scoresData As Double() = scoresFp32(q, k, batch, seqLen, dKv)
                Dim scores As Tensor = Tensor.Wrap(scoresData, {batch, seqLen, seqLen})

                If bias IsNot Nothing AndAlso biasCache IsNot Nothing Then
                    Call bias.Apply(scores, biasCache, h)
                End If

                Call applyMask(scores, mask, mask, batch, seqLen)
                Call softmaxLastDimInPlace(scores.Data, batch * seqLen, seqLen)
                Call weightedInto(scores.Data, v, concat, batch, seqLen, dKv, h, innerDim)
            Next

            Dim concatF32 As Fp32Buffer = MixedPrecisionGemm.ToFp32(concat, {batch * seqLen, innerDim})
            Dim result As Tensor = projectForward(attention.OutputWeights, concatF32, batch, seqLen, innerDim, dModel)

            Return result
        End Function

        ''' <summary>前馈网络前向：ReLU（ProtT5）或 gated-GELU（MolT5）变体，投影走 FP32、激活保持 FP64。</summary>
        Private Function feedForward(ff As T5FeedForward, x As Tensor) As Tensor
            Dim shape = x.Shape
            Dim batch As Integer = shape(0)
            Dim seqLen As Integer = shape(1)
            Dim dModel As Integer = shape(2)
            Dim dff As Integer = ff.Wi0.Shape(1)
            Dim rows As Integer = batch * seqLen
            Dim xF32 As Fp32Buffer = MixedPrecisionGemm.ToFp32(x.Data, {rows, dModel})
            Dim pre As Tensor = projectForward(ff.Wi0, xF32, batch, seqLen, dModel, dff)

            If ff.Kind = T5FeedForwardKind.Relu Then
                Call reluInPlace(pre.Data)
                Dim activated As Fp32Buffer = MixedPrecisionGemm.ToFp32(pre.Data, {rows, dff})
                Return projectForward(ff.Wo, activated, batch, seqLen, dff, dModel)
            End If

            Dim up As Tensor = projectForward(ff.Wi1, xF32, batch, seqLen, dModel, dff)
            Dim preData = pre.Data
            Dim upData = up.Data
            Dim gated(preData.Length - 1) As Double

            If preData.Length >= ParallelThreshold Then
                Dim chunks As Integer = System.Math.Max(1, System.Math.Min(Environment.ProcessorCount, preData.Length \ 16384))
                Dim chunkSize As Integer = (preData.Length + chunks - 1) \ chunks

                Parallel.For(0, chunks,
                    Sub(c)
                        Dim s = c * chunkSize
                        Dim e = System.Math.Min(preData.Length, s + chunkSize)

                        For i As Integer = s To e - 1
                            gated(i) = geluScalar(preData(i)) * upData(i)
                        Next
                    End Sub)
            Else
                For i As Integer = 0 To preData.Length - 1
                    gated(i) = geluScalar(preData(i)) * upData(i)
                Next
            End If

            Dim gatedF32 As Fp32Buffer = MixedPrecisionGemm.ToFp32(gated, {rows, dff})
            Return projectForward(ff.Wo, gatedF32, batch, seqLen, dff, dModel)
        End Function

        ''' <summary>标准投影 <c>y = x · W</c>，W 形状 <c>[k, n]</c>。</summary>
        Private Function projectForward(w As Tensor, xF32 As Fp32Buffer,
                                        batch As Integer, seqLen As Integer,
                                        k As Integer, n As Integer) As Tensor
            Dim wBuf As Fp32Buffer = MixedPrecisionGemm.GetWeightBuffer(w.Data, w.Shape, w.Version)
            Dim y As Double() = MixedPrecisionGemm.MatMul(xF32, wBuf, batch * seqLen, k, n)

            Return Tensor.Wrap(y, {batch, seqLen, n})
        End Function

        ''' <summary>逐头注意力分数 <c>scores[b, i, j] = q[b, i] · k[b, j]</c>（FP32 SIMD+Parallel）。</summary>
        Private Function scoresFp32(q As Tensor, k As Tensor, batch As Integer,
                                    seqLen As Integer, dKv As Integer) As Double()
            Dim result(batch * seqLen * seqLen - 1) As Double
            Dim qData = q.Data
            Dim kData = k.Data
            Dim blockSize As Integer = seqLen * dKv

            If batch = 1 Then
                Dim q32 As Fp32Buffer = MixedPrecisionGemm.ToFp32(qData, {seqLen, dKv})
                Dim k32 As Fp32Buffer = MixedPrecisionGemm.ToFp32(kData, {seqLen, dKv})

                Call MixedPrecisionGemm.MatMulTransposedTo(q32.Data, 0, k32.Data, 0, result, 0,
                                                           seqLen, seqLen, dKv)
            Else
                For b As Integer = 0 To batch - 1
                    Dim offset As Integer = b * blockSize
                    Dim q32 As New Fp32Buffer(sliceToSingle(qData, offset, blockSize), {seqLen, dKv})
                    Dim k32 As New Fp32Buffer(sliceToSingle(kData, offset, blockSize), {seqLen, dKv})

                    Call MixedPrecisionGemm.MatMulTransposedTo(q32.Data, 0, k32.Data, 0, result,
                                                               b * seqLen * seqLen,
                                                               seqLen, seqLen, dKv)
                Next
            End If

            Return result
        End Function

        ''' <summary>
        ''' 将概率矩阵与 V 加权后的逐头结果写入拼接缓冲 <paramref name="concat"/> 的对应头列区间。
        ''' </summary>
        Private Sub weightedInto(probs As Double(), v As Tensor, concat As Double(),
                                 batch As Integer, seqLen As Integer, dKv As Integer,
                                 head As Integer, innerDim As Integer)
            Dim vData = v.Data
            Dim probBlock As Integer = seqLen * seqLen
            Dim vBlock As Integer = seqLen * dKv

            For b As Integer = 0 To batch - 1
                Dim probBuf As Fp32Buffer
                Dim vBuf As Fp32Buffer

                If batch = 1 Then
                    probBuf = MixedPrecisionGemm.ToFp32(probs, {seqLen, seqLen})
                    vBuf = MixedPrecisionGemm.ToFp32(vData, {seqLen, dKv})
                Else
                    probBuf = New Fp32Buffer(sliceToSingle(probs, b * probBlock, probBlock), {seqLen, seqLen})
                    vBuf = New Fp32Buffer(sliceToSingle(vData, b * vBlock, vBlock), {seqLen, dKv})
                End If

                Dim weighted As Double() = MixedPrecisionGemm.MatMul(probBuf, vBuf, seqLen, seqLen, dKv)

                For t As Integer = 0 To seqLen - 1
                    Dim dstOffset As Integer = (b * seqLen + t) * innerDim + head * dKv
                    Call Array.Copy(weighted, t * dKv, concat, dstOffset, dKv)
                Next
            Next
        End Sub

        ''' <summary>复现 T5Attention.applyMask 的填充掩码语义（FP64）。</summary>
        Private Sub applyMask(scores As Tensor, queryMask As Boolean(,), keyMask As Boolean(,),
                              batch As Integer, seqLen As Integer)
            If queryMask Is Nothing AndAlso keyMask Is Nothing Then Return

            Dim data = scores.Data

            For b As Integer = 0 To batch - 1
                For i As Integer = 0 To seqLen - 1
                    Dim queryValid As Boolean = queryMask Is Nothing OrElse queryMask(b, i)
                    Dim rowOffset As Integer = (b * seqLen + i) * seqLen

                    For j As Integer = 0 To seqLen - 1
                        Dim valid As Boolean = queryValid AndAlso
                                               (keyMask Is Nothing OrElse keyMask(b, j))

                        If Not valid Then
                            data(rowOffset + j) = If(queryValid, Double.NegativeInfinity, 0.0)
                        End If
                    Next
                Next
            Next
        End Sub

        ''' <summary>沿最后一维原地 softmax（FP64）：先减最大值稳定，再 exp / 归一化。</summary>
        Private Sub softmaxLastDimInPlace(data As Double(), rows As Integer, rowLength As Integer)
            If rows <= 0 OrElse rowLength <= 0 Then Return

            If data.Length >= ParallelThreshold Then
                Parallel.For(0, rows, Sub(r) softmaxRow(data, r * rowLength, rowLength))
            Else
                For r As Integer = 0 To rows - 1
                    Call softmaxRow(data, r * rowLength, rowLength)
                Next
            End If
        End Sub

        Private Sub softmaxRow(data As Double(), offset As Integer, length As Integer)
            Dim maxValue As Double = data(offset)

            For j As Integer = 1 To length - 1
                Dim v As Double = data(offset + j)

                If v > maxValue Then maxValue = v
            Next

            Dim sum As Double = 0.0

            For j As Integer = 0 To length - 1
                Dim e As Double = System.Math.Exp(data(offset + j) - maxValue)
                data(offset + j) = e
                sum += e
            Next

            If sum <= 0.0 OrElse Double.IsNaN(sum) Then sum = 1.0

            For j As Integer = 0 To length - 1
                data(offset + j) /= sum
            Next
        End Sub

        ''' <summary>向量化 FP64 残差加法。</summary>
        Private Function addDouble(a As Tensor, b As Tensor) As Tensor
            Dim aData = a.Data
            Dim bData = b.Data
            Dim length As Integer = aData.Length
            Dim dst(length - 1) As Double
            Dim width As Integer = Vector(Of Double).Count

            If length >= 65536 Then
                Dim chunks As Integer = System.Math.Max(1, System.Math.Min(Environment.ProcessorCount * 2, length \ 32768))
                Dim chunkSize As Integer = (length + chunks - 1) \ chunks

                Parallel.For(0, chunks,
                    Sub(c)
                        Dim s = c * chunkSize
                        Dim e = System.Math.Min(length, s + chunkSize)
                        Dim i As Integer = s

                        While i <= e - width
                            Dim v = Vector.Add(New Vector(Of Double)(aData, i),
                                               New Vector(Of Double)(bData, i))
                            v.CopyTo(dst, i)
                            i += width
                        End While

                        While i < e
                            dst(i) = aData(i) + bData(i)
                            i += 1
                        End While
                    End Sub)
            Else
                Dim i As Integer = 0

                While i <= length - width
                    Dim v = Vector.Add(New Vector(Of Double)(aData, i),
                                       New Vector(Of Double)(bData, i))
                    v.CopyTo(dst, i)
                    i += width
                End While

                While i < length
                    dst(i) = aData(i) + bData(i)
                    i += 1
                End While
            End If

            Return Tensor.Wrap(dst, a.Shape)
        End Function

        ''' <summary>FP64 原地 ReLU（等价于 Heaviside 掩码相乘）。</summary>
        Private Sub reluInPlace(data As Double())
            Dim length As Integer = data.Length
            Dim width As Integer = Vector(Of Double).Count

            If length >= ParallelThreshold Then
                Dim chunks As Integer = System.Math.Max(1, System.Math.Min(Environment.ProcessorCount, length \ 16384))
                Dim chunkSize As Integer = (length + chunks - 1) \ chunks

                Parallel.For(0, chunks,
                    Sub(c)
                        Dim s = c * chunkSize
                        Dim e = System.Math.Min(length, s + chunkSize)
                        Dim i As Integer = s
                        Dim zero = Vector(Of Double).Zero

                        While i <= e - width
                            Dim v = New Vector(Of Double)(data, i)
                            Vector.Max(v, zero).CopyTo(data, i)
                            i += width
                        End While

                        While i < e
                            If data(i) < 0.0 Then data(i) = 0.0
                            i += 1
                        End While
                    End Sub)
            Else
                For i As Integer = 0 To length - 1
                    If data(i) < 0.0 Then data(i) = 0.0
                Next
            End If
        End Sub

        Private Function geluScalar(x As Double) As Double
            Dim v As Double = GeluC * (x + GeluCubic * x * x * x)
            Return 0.5 * x * (1.0 + System.Math.Tanh(v))
        End Function

        Private Function sliceToSingle(source As Double(), offset As Integer, count As Integer) As Single()
            Dim result(count - 1) As Single

            For i As Integer = 0 To count - 1
                result(i) = CSng(source(offset + i))
            Next

            Return result
        End Function

    End Module

End Namespace
