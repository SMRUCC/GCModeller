Imports Microsoft.VisualBasic.DeepLearning.LLM
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Transformer = Microsoft.VisualBasic.MachineLearning.Transformer

Namespace T5

    ''' <summary>T5 相对位置偏置：每个头一张 [numBuckets, nHeads] 表，按 T5 分桶规则展开。</summary>
    Public Class T5RelativePositionBias

        Public Property Table As Tensor
        Private ReadOnly _optimizer As AdamW
        Private ReadOnly _numBuckets As Integer
        Private ReadOnly _nHeads As Integer
        Private ReadOnly _maxDistance As Integer

        Public Sub New(numBuckets As Integer, nHeads As Integer, maxDistance As Integer, Optional seed As Integer = 42)
            If numBuckets < 2 Then Throw New ArgumentException("numBuckets 至少为 2")
            _numBuckets = numBuckets
            _nHeads = nHeads
            _maxDistance = System.Math.Max(maxDistance, numBuckets)

            Table = Tensor.Random(New Integer() {numBuckets, nHeads}, -0.02, 0.02, seed)
            _optimizer = New AdamW(Table)
        End Sub

        Public ReadOnly Property Gradient As Tensor
            Get
                Return _optimizer.Gradient
            End Get
        End Property

        ''' <summary>一次前向的偏置快照，反向时按同一组桶号累加梯度。</summary>
        Public Class Cache
            Public Property PerHead As Double()()
            Public Property Buckets As Integer(,)
            Public Property Batch As Integer
            Public Property SeqLen As Integer
        End Class

        ''' <summary>展开为每个头 [B,S,S] 的偏置值。</summary>
        Public Function Build(batch As Integer, seqLen As Integer, causal As Boolean) As Cache
            Dim buckets(seqLen - 1, seqLen - 1) As Integer

            For i As Integer = 0 To seqLen - 1
                For j As Integer = 0 To seqLen - 1
                    buckets(i, j) = bucketOf(i, j, causal)
                Next
            Next

            Dim perHead(_nHeads - 1)() As Double

            For h As Integer = 0 To _nHeads - 1
                Dim values As Double() = New Double(batch * seqLen * seqLen - 1) {}

                For b As Integer = 0 To batch - 1
                    For i As Integer = 0 To seqLen - 1
                        For j As Integer = 0 To seqLen - 1
                            values((b * seqLen + i) * seqLen + j) = Table.Data(buckets(i, j) * _nHeads + h)
                        Next
                    Next
                Next

                perHead(h) = values
            Next

            Return New Cache With {
                .PerHead = perHead,
                .Buckets = buckets,
                .Batch = batch,
                .SeqLen = seqLen
            }
        End Function

        ''' <summary>把注意力分数梯度累加回 [numBuckets, nHeads] 表。</summary>
        Public Sub Accumulate(cache As Cache, head As Integer, dScores As Tensor)
            Dim grad = _optimizer.Gradient.Data
            Dim values = dScores.Data
            Dim seqLen = cache.SeqLen

            For b As Integer = 0 To cache.Batch - 1
                For i As Integer = 0 To seqLen - 1
                    For j As Integer = 0 To seqLen - 1
                        Dim bucket As Integer = cache.Buckets(i, j)
                        grad(bucket * _nHeads + head) += values((b * seqLen + i) * seqLen + j)
                    Next
                Next
            Next

            Call _optimizer.Gradient.MarkHostModified()
        End Sub

        Public Sub ZeroGradient()
            _optimizer.ZeroGrad()
        End Sub

        Public Sub Update(learningRate As Double, updateStep As Integer)
            _optimizer.MakeTrainingStep(learningRate, updateStep, Table)
        End Sub

        Private Function bucketOf(i As Integer, j As Integer, causal As Boolean) As Integer
            Dim relative As Integer = j - i
            Dim buckets As Integer = _numBuckets
            Dim offset As Integer = 0

            If causal Then
                relative = -System.Math.Min(relative, 0)
            Else
                buckets \= 2
                offset = If(relative > 0, buckets, 0)
                relative = System.Math.Abs(relative)
            End If

            Dim maxExact As Integer = buckets \ 2

            If relative < maxExact Then Return relative + offset

            Dim ratio As Double = System.Math.Log(relative / CDbl(maxExact)) /
                                  System.Math.Log(_maxDistance / CDbl(maxExact))
            Dim large As Integer = maxExact + CInt(ratio * (buckets - maxExact))

            large = System.Math.Min(large, buckets - 1)

            Return large + offset
        End Function

    End Class

End Namespace
