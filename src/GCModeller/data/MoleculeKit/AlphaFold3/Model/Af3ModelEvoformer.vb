Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.ND

Namespace Model

    Public NotInheritable Class EvoformerEmbeddings
        Public Property Pair As TensorF
        Public Property SingleAct As TensorF
        Public Property TargetFeat As TensorF
    End Class

    Partial Public NotInheritable Class Af3Model

        Private Shared Function ClampInt(v As Integer, lo As Integer, hi As Integer) As Integer
            If v < lo Then Return lo
            If v > hi Then Return hi
            Return v
        End Function

        ' ---------- basic evoformer blocks ----------

        Private Function EvoformerTransitionBlock(x As TensorF, layerBasePath As String, leafModule As String,
                                                  l0 As Integer) As TensorF
            Dim pre As String = leafModule & "/"
            Dim y As TensorF = LayerNorm(x, layerBasePath, pre & "input_layer_norm", -1, l0, -1)
            Dim proj As TensorF = Linear(y, layerBasePath, pre & "transition1", False, l0, -1)
            Dim parts As TensorF() = SplitLastHalf(proj)
            Dim c As TensorF = Mul(Swish(parts(0)), parts(1))
            Return Linear(c, layerBasePath, pre & "transition2", False, l0, -1)
        End Function

        Private Function TriangleMultiplication(act As TensorF, mask As TensorF,
                                               layerBasePath As String, leafName As String,
                                               l0 As Integer, equation As String) As TensorF
            Dim n As Integer = act.Shape(0)
            Dim c As Integer = act.Shape(2)
            Dim mask3 As TensorF = ExpandDims(mask, 0) ' [1, N, N]

            Dim inputAct As TensorF = LayerNorm(act, layerBasePath, leafName & "/left_norm_input", -1, l0, -1)
            Dim projection As TensorF = Linear(inputAct, layerBasePath, leafName & "/projection", False, l0, -1)
            Dim gate As TensorF = Linear(inputAct, layerBasePath, leafName & "/gate", False, l0, -1)
            projection = Mul(projection, Sigmoid(gate))

            ' transpose (2,0,1): [N,N,2C] -> [2C,N,N]
            Dim projT As TensorF = Transpose(projection, 2, 0, 1)
            projT = Mul(projT, mask3)

            Dim spatial As Integer = n * n
            Dim a(spatial * c - 1) As Single
            Dim b(spatial * c - 1) As Single
            For ch As Integer = 0 To c - 1
                Dim srcEven As Integer = (2 * ch) * spatial
                Dim srcOdd As Integer = (2 * ch + 1) * spatial
                Dim dst As Integer = ch * spatial
                Array.Copy(projT.Data, srcEven, a, dst, spatial)
                Array.Copy(projT.Data, srcOdd, b, dst, spatial)
            Next

            Dim aT As TensorF = Wrap(a, c, n, n)
            Dim bT As TensorF = Wrap(b, c, n, n)
            Dim outT As TensorF = Einsum(equation, aT, bT) ' [C, N, N]

            outT = LayerNorm(outT, layerBasePath, leafName & "/center_norm", 0, l0, -1)
            outT = Transpose(outT, 1, 2, 0) ' [N, N, C]

            Dim outAct As TensorF = Linear(outT, layerBasePath, leafName & "/output_projection", False, l0, -1)
            Dim gateOut As TensorF = Linear(inputAct, layerBasePath, leafName & "/gating_linear", False, l0, -1)
            Return Mul(outAct, Sigmoid(gateOut))
        End Function

        Private Function OuterProductMean(msaAct As TensorF, msaMask As TensorF,
                                          layerBasePath As String, l0 As Integer,
                                          outputChannels As Integer) As TensorF
            Dim m As Integer = msaAct.Shape(0)
            Dim n As Integer = msaAct.Shape(1)
            Dim outerCh As Integer = 32
            Dim mask3 As TensorF = ExpandDims(msaMask, -1) ' [M,N,1]
            Dim actNorm As TensorF = LayerNorm(msaAct, layerBasePath, "outer_product_mean/layer_norm_input", -1, l0, -1)
            Dim left As TensorF = Mul(mask3, Linear(actNorm, layerBasePath, "outer_product_mean/left_projection", False, l0, -1))
            Dim right As TensorF = Mul(mask3, Linear(actNorm, layerBasePath, "outer_product_mean/right_projection", False, l0, -1))

            Dim w As Single() = Weights.GetSingle(layerBasePath, "outer_product_mean", "output_w", l0, -1)
            Dim b As Single() = Weights.GetSingle(layerBasePath, "outer_product_mean", "output_b", l0, -1)
            Dim wT As TensorF = Wrap(w, outerCh, outerCh, outputChannels)
            Dim outAct As TensorF = Einsum("abc,ade,cef->bdf", left, right, wT)
            outAct = Add(outAct, Wrap(b, outputChannels))

            Dim norm As TensorF = Einsum("abc,adc->bdc", mask3, mask3) ' [N,N,1]
            Dim denom As TensorF = AddScalar(norm, 0.001F)
            Return Div(outAct, denom)
        End Function

        Private Function MSAAttention(msaAct As TensorF, msaMask As TensorF, pairAct As TensorF,
                                      layerBasePath As String, l0 As Integer) As TensorF
            Dim m As Integer = msaAct.Shape(0)
            Dim n As Integer = msaAct.Shape(1)
            Dim c As Integer = msaAct.Shape(2)
            Dim numHead As Integer = 8
            Dim valueDim As Integer = c \ numHead

            Dim actNorm As TensorF = LayerNorm(msaAct, layerBasePath, "msa_attention1/act_norm", -1, l0, -1)
            Dim pairNorm As TensorF = LayerNorm(pairAct, layerBasePath, "msa_attention1/pair_norm", -1, l0, -1)
            Dim logits As TensorF = Linear(pairNorm, layerBasePath, "msa_attention1/pair_logits", False, l0, -1)
            logits = Transpose(logits, 2, 0, 1) ' [8, N, N]

            ' mask logits: max(mask, axis=0)-1 broadcast over key dimension
            Dim maskMax As TensorF = OpsF.max(msaMask, {0}, keepdims:=False) ' [N]
            Dim keyBias As TensorF = ScaleTensor(AddScalar(maskMax, -1.0F), 1.0E+9F)
            logits = Add(logits, keyBias)
            Dim weights As TensorF = Softmax(logits, -1) ' [8,N,N]

            Dim v As TensorF = Linear(actNorm, layerBasePath, "msa_attention1/v_projection", False, l0, -1)
            Dim vAvg As TensorF = Einsum("hqk,bkhc->bqhc", weights, v) ' [M,N,8,8]
            vAvg = Reshape(vAvg, m, n, numHead * valueDim)

            Dim gate As TensorF = Linear(actNorm, layerBasePath, "msa_attention1/gating_query", False, l0, -1)
            vAvg = Mul(vAvg, Sigmoid(gate))
            Return Linear(vAvg, layerBasePath, "msa_attention1/output_projection", False, l0, -1)
        End Function

        Private Function GridSelfAttention(act As TensorF, pairMask As TensorF,
                                           layerBasePath As String, leafName As String,
                                           l0 As Integer, transposeFlag As Boolean) As TensorF
            Dim n As Integer = act.Shape(0)
            Dim c As Integer = act.Shape(2)
            Dim numHead As Integer = 4
            Dim qkvDim As Integer = System.Math.Max(c \ numHead, 16)

            Dim maskT As TensorF = SwapAxes(pairMask, 0, 1) ' [N,N]
            Dim actNorm As TensorF = LayerNorm(act, layerBasePath, leafName & "/act_norm", -1, l0, -1)
            Dim bias As TensorF = Linear(actNorm, layerBasePath, leafName & "/pair_bias_projection", False, l0, -1)
            bias = Transpose(bias, 2, 0, 1) ' [H,N,N]

            Dim work As TensorF = If(transposeFlag, SwapAxes(actNorm, 0, 1), actNorm)

            Dim q As TensorF = Linear(work, layerBasePath, leafName & "/q_projection", True, l0, -1)
            Dim k As TensorF = Linear(work, layerBasePath, leafName & "/k_projection", True, l0, -1)
            Dim v As TensorF = Linear(work, layerBasePath, leafName & "/v_projection", False, l0, -1)

            Dim logits As TensorF = Einsum("...qhc,...khc->...hqk", q, k) ' [N0, H, N1, N1]
            logits = Add(logits, ExpandDims(bias, 0)) ' [1,H,N0,N1] broadcast

            ' boolean key mask [N0,1,1,N1], additive -1e9 where false
            Dim maskData(n * n - 1) As Single
            For i As Integer = 0 To n * n - 1
                maskData(i) = 1.0E+9F * (maskT.Data(i) - 1.0F)
            Next
            Dim maskBias As TensorF = Wrap(maskData, n, 1, 1, n)
            logits = Add(logits, maskBias)

            Dim weights As TensorF = Softmax(logits, -1)
            Dim weighted As TensorF = Einsum("...hqk,...khc->...qhc", weights, v)
            weighted = MultiHeadReshape(weighted, numHead, qkvDim)

            Dim gateVals As TensorF = Linear(work, layerBasePath, leafName & "/gating_query", True, l0, -1)
            weighted = Mul(weighted, Sigmoid(gateVals))
            Dim outAct As TensorF = Linear(weighted, layerBasePath, leafName & "/output_projection", False, l0, -1)
            If transposeFlag Then outAct = SwapAxes(outAct, 0, 1)
            Return outAct
        End Function

        Private Sub PairFormerIteration(ByRef pairAct As TensorF, ByRef singleAct As TensorF,
                                        pairMask As TensorF, seqMask As TensorF,
                                        layerBasePath As String, l0 As Integer,
                                        withSingle As Boolean)
            pairAct = Add(pairAct, TriangleMultiplication(pairAct, pairMask, layerBasePath,
                                                          "triangle_multiplication_outgoing", l0, "cik,cjk->cij"))
            pairAct = Add(pairAct, TriangleMultiplication(pairAct, pairMask, layerBasePath,
                                                          "triangle_multiplication_incoming", l0, "ckj,cki->cij"))
            pairAct = Add(pairAct, GridSelfAttention(pairAct, pairMask, layerBasePath, "pair_attention1", l0, False))
            pairAct = Add(pairAct, GridSelfAttention(pairAct, pairMask, layerBasePath, "pair_attention2", l0, True))
            pairAct = Add(pairAct, EvoformerTransitionBlock(pairAct, layerBasePath, "pair_transition", l0))

            If withSingle Then
                Dim pairLogits As TensorF = Linear(
                    LayerNorm(pairAct, layerBasePath, "single_pair_logits_norm", -1, l0, -1),
                    layerBasePath, "single_pair_logits_projection", False, l0, -1)
                pairLogits = Transpose(pairLogits, 2, 0, 1)
                Dim singleOut As TensorF = SelfAttention(singleAct, seqMask, pairLogits,
                                                         layerBasePath, "single_attention_", l0, -1,
                                                         16, 384, 384, Nothing)
                singleAct = Add(singleAct, singleOut)
                singleAct = Add(singleAct, EvoformerTransitionBlock(singleAct, layerBasePath, "single_transition", l0))
            End If
        End Sub

        Private Sub EvoformerIteration(ByRef msaAct As TensorF, ByRef pairAct As TensorF,
                                       msaMask As TensorF, pairMask As TensorF,
                                       layerBasePath As String, l0 As Integer)
            pairAct = Add(pairAct, OuterProductMean(msaAct, msaMask, layerBasePath, l0, pairAct.Shape(2)))
            msaAct = Add(msaAct, MSAAttention(msaAct, msaMask, pairAct, layerBasePath, l0))
            msaAct = Add(msaAct, EvoformerTransitionBlock(msaAct, layerBasePath, "msa_transition", l0))
            pairAct = Add(pairAct, TriangleMultiplication(pairAct, pairMask, layerBasePath,
                                                          "triangle_multiplication_outgoing", l0, "cik,cjk->cij"))
            pairAct = Add(pairAct, TriangleMultiplication(pairAct, pairMask, layerBasePath,
                                                          "triangle_multiplication_incoming", l0, "ckj,cki->cij"))
            pairAct = Add(pairAct, GridSelfAttention(pairAct, pairMask, layerBasePath, "pair_attention1", l0, False))
            pairAct = Add(pairAct, GridSelfAttention(pairAct, pairMask, layerBasePath, "pair_attention2", l0, True))
            pairAct = Add(pairAct, EvoformerTransitionBlock(pairAct, layerBasePath, "pair_transition", l0))
        End Sub

        ' ---------- template embedding (4 blank templates collapsed to one) ----------

        Private Function TemplateEmbedding(queryEmbedding As TensorF, paddingMask As TensorF) As TensorF
            Dim n As Integer = F.NumTokens
            Dim basePath As String = "diffuser/evoformer/template_embedding"
            Dim singleBase As String = basePath & "/single_template_embedding"

            Dim queryNorm As TensorF = LayerNorm(queryEmbedding, singleBase, "query_embedding_norm", -1, -1, -1)

            Dim aatypeHotData(n * 31 - 1) As Single
            For i As Integer = 0 To n - 1
                aatypeHotData(i * 31) = 1.0F
            Next
            Dim leftAAType As TensorF = Wrap(aatypeHotData, 1, n, 31)
            Dim rightAAType As TensorF = Wrap(aatypeHotData, n, 1, 31)
            Dim termLeft As TensorF = Linear(leftAAType, singleBase, "template_pair_embedding_2")
            Dim termRight As TensorF = Linear(rightAAType, singleBase, "template_pair_embedding_3")
            Dim termQuery As TensorF = Linear(queryNorm, singleBase, "template_pair_embedding_8")

            Dim act As TensorF = Add(termLeft, termRight) ' [1,N,64] + [N,1,64] -> [N,N,64]
            act = Add(act, termQuery)

            For layer As Integer = 0 To 1
                Dim singleAct As TensorF = Nothing
                PairFormerIteration(act, singleAct, paddingMask, Nothing,
                                    singleBase & "/__layer_stack_no_per_layer/template_embedding_iteration",
                                    layer, withSingle:=False)
            Next

            act = LayerNorm(act, singleBase, "output_layer_norm", -1, -1, -1)
            ' 4 identical blank templates are summed and divided by 4 + 1e-7 in AF3.
            act = ScaleTensor(act, CSng(4.0 / (4.0 + 1.0E-7)))
            act = Relu(act)
            Return Linear(act, basePath, "output_linear")
        End Function

        ' ---------- evoformer features ----------

        Private Function BuildRelativeEncoding() As TensorF
            Dim n As Integer = F.NumTokens
            Dim maxRelIdx As Integer = 32
            Dim maxRelChain As Integer = 2
            Dim dimCount As Integer = 139
            Dim data(n * n * dimCount - 1) As Single

            For i As Integer = 0 To n - 1
                For j As Integer = 0 To n - 1
                    Dim baseOff As Integer = (i * n + j) * dimCount
                    Dim asymSame As Boolean = F.AsymId(i) = F.AsymId(j)
                    Dim residueSame As Boolean = asymSame AndAlso F.ResidueIndex(i) = F.ResidueIndex(j)
                    Dim entitySame As Boolean = F.EntityId(i) = F.EntityId(j)

                    Dim off As Integer = F.ResidueIndex(i) - F.ResidueIndex(j)
                    Dim clipped As Integer = ClampInt(off + maxRelIdx, 0, 2 * maxRelIdx)
                    Dim finalOff As Integer = If(asymSame, clipped, 2 * maxRelIdx + 1)
                    Dim posIdx As Integer = baseOff + finalOff
                    If posIdx < baseOff + 66 Then data(posIdx) = 1.0F

                    Dim toff As Integer = F.TokenIndex(i) - F.TokenIndex(j)
                    Dim clippedT As Integer = ClampInt(toff + maxRelIdx, 0, 2 * maxRelIdx)
                    Dim finalTOff As Integer = If(residueSame, clippedT, 2 * maxRelIdx + 1)
                    data(baseOff + 66 + finalTOff) = 1.0F

                    If entitySame Then data(baseOff + 132) = 1.0F

                    Dim relSym As Integer = F.SymId(i) - F.SymId(j)
                    Dim clippedChain As Integer = ClampInt(relSym + maxRelChain, 0, 2 * maxRelChain)
                    Dim finalChain As Integer = If(entitySame, clippedChain, 2 * maxRelChain + 1)
                    data(baseOff + 133 + finalChain) = 1.0F
                Next
            Next

            Return Wrap(data, n, n, dimCount)
        End Function

        Private Function BuildTargetFeatRaw() As TensorF
            Dim n As Integer = F.NumTokens
            Dim aatypeHot As TensorF = OneHot(F.Aatype, {n}, 31)
            Dim profile As TensorF = Wrap(F.Profile, n, 31)
            Dim delMean As TensorF = Wrap(F.DeletionMean, n, 1)
            Return Concat(-1, aatypeHot, profile, delMean)
        End Function

        Private Function CreateTargetFeatEmbedding() As TensorF
            Dim n As Integer = F.NumTokens
            Dim raw As TensorF = BuildTargetFeatRaw() ' [N, 63]
            Dim cond As AtomCrossAttEncoderOutput = AtomCrossAttEncoder(
                tokenAtomsInput:=Nothing, trunkSingleCond:=Nothing, trunkPairCond:=Nothing,
                moduleBase:="diffuser", prefix:="evoformer_conditioning",
                perTokenChannels:=384, perAtomChannels:=128, perAtomPairChannels:=16)
            Return Concat(-1, raw, cond.TokenAct) ' [N, 447]
        End Function

        Private Function BuildPairMask(seqMask As TensorF) As TensorF
            Return Mul(ExpandDims(seqMask, 1), ExpandDims(seqMask, 0))
        End Function

        Private Function EvoformerCall(prevPair As TensorF, prevSingle As TensorF,
                                       targetFeat As TensorF) As EvoformerEmbeddings
            Dim n As Integer = F.NumTokens
            Dim seqMask As TensorF = BoolToFloat(F.SeqMask)
            Dim pairMask As TensorF = BuildPairMask(seqMask)

            Dim leftSingle As TensorF = Linear(targetFeat, "diffuser/evoformer", "left_single")
            Dim rightSingle As TensorF = Linear(targetFeat, "diffuser/evoformer", "right_single")
            Dim pairAct As TensorF = Add(ExpandDims(leftSingle, 1), ExpandDims(rightSingle, 0)) ' [N,N,128]

            Dim prevPairProj As TensorF = Linear(
                LayerNorm(prevPair, "diffuser/evoformer", "prev_embedding_layer_norm", -1, -1, -1),
                "diffuser/evoformer", "prev_embedding")
            pairAct = Add(pairAct, prevPairProj)

            Dim rel As TensorF = BuildRelativeEncoding()
            pairAct = Add(pairAct, Linear(rel, "diffuser/evoformer", "~_relative_encoding/position_activations"))

            ' Empty protein-only bond contact matrix (all zeros) mapped through bond_embedding.
            Dim contact As TensorF = Wrap(New Single(n * n - 1) {}, n, n, 1)
            pairAct = Add(pairAct, Linear(contact, "diffuser/evoformer", "bond_embedding"))

            pairAct = Add(pairAct, TemplateEmbedding(pairAct, pairMask))

            ' MSA path uses only the two valid query rows; masked-out rows cannot contribute to pair/single.
            Dim m As Integer = 2
            Dim msaFeat(m * n * 34 - 1) As Single
            Dim msaMaskData(m * n - 1) As Single
            For row As Integer = 0 To m - 1
                For col As Integer = 0 To n - 1
                    Dim raw As Integer = F.MsaRows(row * n + col)
                    Dim cluster As Integer = If(raw >= 0 AndAlso raw < 32, raw, 0)
                    msaFeat((row * n + col) * 34 + cluster) = 1.0F
                    msaMaskData(row * n + col) = If(F.MsaMask(row * n + col), 1.0F, 0.0F)
                Next
            Next
            Dim msaFeatT As TensorF = Wrap(msaFeat, m, n, 34)
            Dim msaMaskT As TensorF = Wrap(msaMaskData, m, n)
            Dim msaAct As TensorF = Linear(msaFeatT, "diffuser/evoformer", "msa_activations") ' [2,N,64]
            Dim extraMsa As TensorF = Linear(targetFeat, "diffuser/evoformer", "extra_msa_target_feat")
            msaAct = Add(msaAct, ExpandDims(extraMsa, 0))

            Dim msaStackBase As String = "diffuser/evoformer/__layer_stack_no_per_layer/msa_stack"
            For layer As Integer = 0 To 3
                EvoformerIteration(msaAct, pairAct, msaMaskT, pairMask, msaStackBase, layer)
            Next

            Dim singleAct As TensorF = Linear(targetFeat, "diffuser/evoformer", "single_activations")
            Dim prevSingleProj As TensorF = Linear(
                LayerNorm(prevSingle, "diffuser/evoformer", "prev_single_embedding_layer_norm", -1, -1, -1),
                "diffuser/evoformer", "prev_single_embedding")
            singleAct = Add(singleAct, prevSingleProj)

            Dim trunkBase As String = "diffuser/evoformer/__layer_stack_no_per_layer_1/trunk_pairformer"
            For layer As Integer = 0 To 47
                PairFormerIteration(pairAct, singleAct, pairMask, seqMask, trunkBase, layer, withSingle:=True)
            Next

            Return New EvoformerEmbeddings With {.Pair = pairAct, .SingleAct = singleAct, .TargetFeat = targetFeat}
        End Function

    End Class

End Namespace
