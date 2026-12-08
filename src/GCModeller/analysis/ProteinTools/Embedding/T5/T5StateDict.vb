Imports Microsoft.VisualBasic.MachineLearning.TensorFlow

Namespace T5

    ''' <summary>T5 权重的命名导出/导入，使用本仓 PtFile 的二进制 state_dict 格式。</summary>
    Public Module T5StateDict

        Public Function Export(model As T5Model) As Dictionary(Of String, Tensor)
            Dim result As New Dictionary(Of String, Tensor)(StringComparer.Ordinal)
            result("shared.weight") = model.Embedding.Weights
            result("encoder.bias") = model.EncoderBias.Table
            result("decoder.bias") = model.DecoderBias.Table
            result("encoder.norm") = model.EncoderNorm.Gamma
            result("decoder.norm") = model.DecoderNorm.Gamma

            For i As Integer = 0 To model.EncoderLayers.Count - 1
                Dim layer = model.EncoderLayers(i)
                Dim prefix As String = "encoder.layers." & i

                For h As Integer = 0 To layer.SelfAttention.QueryWeights.Length - 1
                    result(prefix & ".attn.q." & h) = layer.SelfAttention.QueryWeights(h)
                    result(prefix & ".attn.k." & h) = layer.SelfAttention.KeyWeights(h)
                    result(prefix & ".attn.v." & h) = layer.SelfAttention.ValueWeights(h)
                Next

                result(prefix & ".attn.o") = layer.SelfAttention.OutputWeights
                result(prefix & ".ffn.wi0") = layer.FeedForward.Wi0
                result(prefix & ".ffn.wi1") = layer.FeedForward.Wi1
                result(prefix & ".ffn.wo") = layer.FeedForward.Wo
                result(prefix & ".norm1") = layer.Norm1.Gamma
                result(prefix & ".norm2") = layer.Norm2.Gamma
            Next

            For i As Integer = 0 To model.DecoderLayers.Count - 1
                Dim layer = model.DecoderLayers(i)
                Dim prefix As String = "decoder.layers." & i

                For h As Integer = 0 To layer.SelfAttention.QueryWeights.Length - 1
                    result(prefix & ".self_attn.q." & h) = layer.SelfAttention.QueryWeights(h)
                    result(prefix & ".self_attn.k." & h) = layer.SelfAttention.KeyWeights(h)
                    result(prefix & ".self_attn.v." & h) = layer.SelfAttention.ValueWeights(h)
                    result(prefix & ".cross_attn.q." & h) = layer.CrossAttention.QueryWeights(h)
                    result(prefix & ".cross_attn.k." & h) = layer.CrossAttention.KeyWeights(h)
                    result(prefix & ".cross_attn.v." & h) = layer.CrossAttention.ValueWeights(h)
                Next

                result(prefix & ".self_attn.o") = layer.SelfAttention.OutputWeights
                result(prefix & ".cross_attn.o") = layer.CrossAttention.OutputWeights
                result(prefix & ".ffn.wi0") = layer.FeedForward.Wi0
                result(prefix & ".ffn.wi1") = layer.FeedForward.Wi1
                result(prefix & ".ffn.wo") = layer.FeedForward.Wo
                result(prefix & ".norm1") = layer.Norm1.Gamma
                result(prefix & ".norm2") = layer.Norm2.Gamma
                result(prefix & ".norm3") = layer.Norm3.Gamma
            Next

            Return result
        End Function

        Public Sub Import(model As T5Model, tensors As IDictionary(Of String, Tensor), Optional strict As Boolean = True)
            copy(tensors, "shared.weight", model.Embedding.Weights, strict)
            copy(tensors, "encoder.bias", model.EncoderBias.Table, strict)
            copy(tensors, "decoder.bias", model.DecoderBias.Table, strict)
            copy(tensors, "encoder.norm", model.EncoderNorm.Gamma, strict)
            copy(tensors, "decoder.norm", model.DecoderNorm.Gamma, strict)

            For i As Integer = 0 To model.EncoderLayers.Count - 1
                Dim layer = model.EncoderLayers(i)
                Dim prefix As String = "encoder.layers." & i

                For h As Integer = 0 To layer.SelfAttention.QueryWeights.Length - 1
                    copy(tensors, prefix & ".attn.q." & h, layer.SelfAttention.QueryWeights(h), strict)
                    copy(tensors, prefix & ".attn.k." & h, layer.SelfAttention.KeyWeights(h), strict)
                    copy(tensors, prefix & ".attn.v." & h, layer.SelfAttention.ValueWeights(h), strict)
                Next

                copy(tensors, prefix & ".attn.o", layer.SelfAttention.OutputWeights, strict)
                copy(tensors, prefix & ".ffn.wi0", layer.FeedForward.Wi0, strict)
                copy(tensors, prefix & ".ffn.wi1", layer.FeedForward.Wi1, strict)
                copy(tensors, prefix & ".ffn.wo", layer.FeedForward.Wo, strict)
                copy(tensors, prefix & ".norm1", layer.Norm1.Gamma, strict)
                copy(tensors, prefix & ".norm2", layer.Norm2.Gamma, strict)
            Next

            For i As Integer = 0 To model.DecoderLayers.Count - 1
                Dim layer = model.DecoderLayers(i)
                Dim prefix As String = "decoder.layers." & i

                For h As Integer = 0 To layer.SelfAttention.QueryWeights.Length - 1
                    copy(tensors, prefix & ".self_attn.q." & h, layer.SelfAttention.QueryWeights(h), strict)
                    copy(tensors, prefix & ".self_attn.k." & h, layer.SelfAttention.KeyWeights(h), strict)
                    copy(tensors, prefix & ".self_attn.v." & h, layer.SelfAttention.ValueWeights(h), strict)
                    copy(tensors, prefix & ".cross_attn.q." & h, layer.CrossAttention.QueryWeights(h), strict)
                    copy(tensors, prefix & ".cross_attn.k." & h, layer.CrossAttention.KeyWeights(h), strict)
                    copy(tensors, prefix & ".cross_attn.v." & h, layer.CrossAttention.ValueWeights(h), strict)
                Next

                copy(tensors, prefix & ".self_attn.o", layer.SelfAttention.OutputWeights, strict)
                copy(tensors, prefix & ".cross_attn.o", layer.CrossAttention.OutputWeights, strict)
                copy(tensors, prefix & ".ffn.wi0", layer.FeedForward.Wi0, strict)
                copy(tensors, prefix & ".ffn.wi1", layer.FeedForward.Wi1, strict)
                copy(tensors, prefix & ".ffn.wo", layer.FeedForward.Wo, strict)
                copy(tensors, prefix & ".norm1", layer.Norm1.Gamma, strict)
                copy(tensors, prefix & ".norm2", layer.Norm2.Gamma, strict)
                copy(tensors, prefix & ".norm3", layer.Norm3.Gamma, strict)
            Next
        End Sub

        Private Sub copy(tensors As IDictionary(Of String, Tensor), name As String,
                         target As Tensor, strict As Boolean)
            Dim source As Tensor = Nothing

            If Not tensors.TryGetValue(name, source) Then
                If strict Then Throw New KeyNotFoundException("缺少 T5 权重键：" & name)
                Return
            End If

            If Not source.Shape.SequenceEqual(target.Shape) Then
                Throw New InvalidOperationException($"权重 {name} 形状不匹配：{String.Join("x", source.Shape)} vs {String.Join("x", target.Shape)}")
            End If

            Array.Copy(source.Data, target.Data, target.Length)
            Call target.MarkHostModified()
        End Sub

    End Module

End Namespace
