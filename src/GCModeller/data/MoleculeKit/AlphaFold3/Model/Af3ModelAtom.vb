Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.ND
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Features

Namespace Model

    Public NotInheritable Class AtomCrossAttEncoderOutput
        Public Property TokenAct As TensorF
        Public Property SkipConnection As TensorF
        Public Property QueriesMask As TensorF
        Public Property QueriesSingleCond As TensorF
        Public Property KeysMask As TensorF
        Public Property KeysSingleCond As TensorF
        Public Property PairCond As TensorF
    End Class

    Partial Public NotInheritable Class Af3Model

        Private Const SigmA_Data As Single = 16.0F

        ' ---------- one-hot / tensor construction helpers ----------

        Private Shared Function OneHot(indices As Integer(), srcShape As Integer(), depth As Integer) As TensorF
            Dim n As Integer = indices.Length
            Dim dst(n * depth - 1) As Single
            For i As Integer = 0 To n - 1
                Dim v As Integer = indices(i)
                If v >= 0 AndAlso v < depth Then dst(i * depth + v) = 1.0F
            Next
            Dim shape As Integer() = srcShape.Concat({depth}).ToArray()
            Return Wrap(dst, shape)
        End Function

        Private Shared Function OneHot1D(indices As Integer(), depth As Integer) As TensorF
            Return OneHot(indices, {indices.Length}, depth)
        End Function

        Private Shared Function BoolToFloat(mask As Boolean()) As TensorF
            Dim data(mask.Length - 1) As Single
            For i As Integer = 0 To mask.Length - 1
                data(i) = If(mask(i), 1.0F, 0.0F)
            Next
            Return Wrap(data, {mask.Length})
        End Function

        Private Shared Function SliceAxis0(t As TensorF, index As Integer) As TensorF
            Dim s As Integer() = ShapeOf(t)
            If index < 0 OrElse index >= s(0) Then Throw New ArgumentOutOfRangeException(NameOf(index))
            Dim inner As Integer = t.Length \ s(0)
            Dim data(inner - 1) As Single
            Array.Copy(t.Data, index * inner, data, 0, inner)
            Dim newShape As Integer() = If(s.Length = 1, {1}, s.Skip(1).ToArray())
            Return Wrap(data, newShape)
        End Function

        Private Shared Function SplitLastHalf(t As TensorF) As TensorF()
            Dim s As Integer() = ShapeOf(t)
            Dim total As Integer = s(s.Length - 1)
            If total Mod 2 <> 0 Then Throw New InvalidOperationException("last dimension is not even")
            Dim half As Integer = total \ 2
            Dim rows As Integer = t.Length \ total
            Dim a(rows * half - 1) As Single
            Dim b(rows * half - 1) As Single
            For r As Integer = 0 To rows - 1
                Array.Copy(t.Data, r * total, a, r * half, half)
                Array.Copy(t.Data, r * total + half, b, r * half, half)
            Next
            Dim shapeOut As Integer() = s.Take(s.Length - 1).Concat({half}).ToArray()
            Return {Wrap(a, shapeOut), Wrap(b, shapeOut)}
        End Function

        Private Shared Function MultiHeadReshape(t As TensorF, heads As Integer, headDim As Integer) As TensorF
            Dim s As Integer() = ShapeOf(t)
            Dim newShape As Integer() = s.Take(s.Length - 2).Concat({heads * headDim}).ToArray()
            Return Wrap(t.Data, newShape)
        End Function

        Private Shared Function BiasFromKeyMask(mask As TensorF) As TensorF
            Dim n As Integer = mask.Length
            Dim data(n - 1) As Single
            For i As Integer = 0 To n - 1
                data(i) = 1.0E+9F * (mask.Data(i) - 1.0F)
            Next
            Return Wrap(data, {1, 1, n})
        End Function

        Private Shared Function CrossAttentionBias(maskQ As TensorF, maskK As TensorF) As TensorF
            Dim s As Integer = maskQ.Shape(0)
            Dim q As Integer = maskQ.Shape(1)
            Dim k As Integer = maskK.Shape(1)
            Dim data(s * q * k - 1) As Single
            For bi As Integer = 0 To s - 1
                For qi As Integer = 0 To q - 1
                    Dim qm As Single = 1.0E+9F * (maskQ.Data(bi * q + qi) - 1.0F)
                    For ki As Integer = 0 To k - 1
                        data((bi * q + qi) * k + ki) = qm * (1.0E+9F * (maskK.Data(bi * k + ki) - 1.0F))
                    Next
                Next
            Next
            Return Wrap(data, {s, 1, q, k})
        End Function

        ' ---------- adaptive layers / diffusion transition ----------

        Private Function AdaptiveLayerNorm(x As TensorF, singleCond As TensorF,
                                           basePath As String, leafPrefix As String,
                                           l0 As Integer, l1 As Integer) As TensorF
            If singleCond Is Nothing Then
                Return LayerNorm(x, basePath, leafPrefix & "layer_norm", -1, l0, l1,
                                 createScale:=True, createOffset:=True, fastVariance:=False)
            End If

            Dim xNorm As TensorF = NNF.layer_norm(x, Nothing, Nothing, -1, 1.0E-5, False)
            Dim scNorm As TensorF = LayerNorm(singleCond, basePath, leafPrefix & "single_cond_layer_norm", -1, l0, l1,
                                              createScale:=True, createOffset:=False, fastVariance:=False)
            Dim scale As TensorF = Linear(scNorm, basePath, leafPrefix & "single_cond_scale", False, l0, l1)
            Dim bias As TensorF = Linear(scNorm, basePath, leafPrefix & "single_cond_bias", False, l0, l1)
            Return Add(Mul(Sigmoid(scale), xNorm), bias)
        End Function

        Private Function AdaptiveZeroInit(x As TensorF, numChannels As Integer, singleCond As TensorF,
                                          basePath As String, leafPrefix As String,
                                          l0 As Integer, l1 As Integer) As TensorF
            Dim output As TensorF = Linear(x, basePath, leafPrefix & "transition2", False, l0, l1)
            If singleCond Is Nothing Then Return output
            Dim cond As TensorF = Linear(singleCond, basePath, leafPrefix & "adaptive_zero_cond", False, l0, l1)
            Return Mul(Sigmoid(cond), output)
        End Function

        Private Function DiffusionTransitionBlock(x As TensorF, singleCond As TensorF,
                                                  basePath As String, leafPrefix As String,
                                                  l0 As Integer, l1 As Integer,
                                                  numIntermediateFactor As Integer) As TensorF
            ' leafPrefix is the full name prefix for the ffw_ submodule (e.g., "transformerffw_")
            Dim c As Integer = x.Shape(x.Rank - 1)
            Dim xNorm As TensorF = AdaptiveLayerNorm(x, singleCond, basePath, leafPrefix, l0, l1)
            Dim proj As TensorF = Linear(xNorm, basePath, leafPrefix & "transition1", False, l0, l1)
            Dim parts As TensorF() = SplitLastHalf(proj)
            Dim gate As TensorF = Swish(parts(0))
            Dim val As TensorF = parts(1)
            Dim cAct As TensorF = Mul(gate, val)
            Return AdaptiveZeroInit(cAct, c, singleCond, basePath, leafPrefix, l0, l1)
        End Function

        ' ---------- self / cross attention ----------

        Private Function SelfAttention(x As TensorF, mask As TensorF, pairLogits As TensorF,
                                       basePath As String, leafPrefix As String,
                                       l0 As Integer, l1 As Integer,
                                       numHead As Integer, keyDimTotal As Integer, valueDimTotal As Integer,
                                       singleCond As TensorF) As TensorF
            Dim numChannels As Integer = x.Shape(x.Rank - 1)
            Dim keyDim As Integer = keyDimTotal \ numHead
            Dim valueDim As Integer = valueDimTotal \ numHead

            Dim xNorm As TensorF = AdaptiveLayerNorm(x, singleCond, basePath, leafPrefix, l0, l1)
            Dim q As TensorF = Linear(xNorm, basePath, leafPrefix & "q_projection", False, l0, l1)
            Dim k As TensorF = Linear(xNorm, basePath, leafPrefix & "k_projection", False, l0, l1)
            Dim v As TensorF = Linear(xNorm, basePath, leafPrefix & "v_projection", False, l0, l1)

            Dim logits As TensorF = Einsum("...qhc,...khc->...hqk",
                                           ScaleTensor(q, CSng(1.0 / System.Math.Sqrt(CDbl(keyDim)))), k)
            Dim bias As TensorF = BiasFromKeyMask(mask)
            logits = Add(logits, bias)
            If pairLogits IsNot Nothing Then logits = Add(logits, pairLogits)
            Dim weights As TensorF = Softmax(logits, -1)
            Dim weighted As TensorF = Einsum("...hqk,...khc->...qhc", weights, v)
            weighted = MultiHeadReshape(weighted, numHead, valueDim)

            Dim gate As TensorF = Linear(xNorm, basePath, leafPrefix & "gating_query", False, l0, l1)
            weighted = Mul(weighted, Sigmoid(gate))
            Return AdaptiveZeroInit(weighted, numChannels, singleCond, basePath, leafPrefix, l0, l1)
        End Function

        Private Function CrossAttention(xQ As TensorF, xK As TensorF,
                                        maskQ As TensorF, maskK As TensorF,
                                        pairLogits As TensorF,
                                        singleCondQ As TensorF, singleCondK As TensorF,
                                        basePath As String, leafPrefix As String,
                                        l0 As Integer, l1 As Integer,
                                        numHead As Integer, keyDimTotal As Integer, valueDimTotal As Integer) As TensorF
            Dim qCh As Integer = xQ.Shape(xQ.Rank - 1)
            Dim keyDim As Integer = keyDimTotal \ numHead
            Dim valueDim As Integer = valueDimTotal \ numHead

            Dim qNorm As TensorF = AdaptiveLayerNorm(xQ, singleCondQ, basePath, leafPrefix & "q", l0, l1)
            Dim kNorm As TensorF = AdaptiveLayerNorm(xK, singleCondK, basePath, leafPrefix & "k", l0, l1)
            Dim q As TensorF = Linear(qNorm, basePath, leafPrefix & "q_projection", False, l0, l1)
            Dim k As TensorF = Linear(kNorm, basePath, leafPrefix & "k_projection", False, l0, l1)
            Dim v As TensorF = Linear(kNorm, basePath, leafPrefix & "v_projection", False, l0, l1)

            Dim logits As TensorF = Einsum("...qhc,...khc->...hqk",
                                           ScaleTensor(q, CSng(1.0 / System.Math.Sqrt(CDbl(keyDim)))), k)
            logits = Add(logits, CrossAttentionBias(maskQ, maskK))
            If pairLogits IsNot Nothing Then logits = Add(logits, pairLogits)
            Dim weights As TensorF = Softmax(logits, -1)
            Dim weighted As TensorF = Einsum("...hqk,...khc->...qhc", weights, v)
            weighted = MultiHeadReshape(weighted, numHead, valueDim)

            Dim gate As TensorF = Linear(qNorm, basePath, leafPrefix & "gating_query", False, l0, l1)
            weighted = Mul(weighted, Sigmoid(gate))
            Return AdaptiveZeroInit(weighted, qCh, singleCondQ, basePath, leafPrefix, l0, l1)
        End Function

        ' ---------- atom cross attention ----------

        Private Function PerAtomConditioning(basePath As String, prefix As String) As TensorF
            ' Returns token_atoms_single_cond [N, 24, 128]; per-atom pair condition is unused by encoder.
            Dim n As Integer = F.NumTokens
            Dim d As Integer = 24

            Dim refPos As TensorF = Wrap(F.RefPositions, n, d, 3)
            Dim act As TensorF = Linear(refPos, basePath, prefix & "_embed_ref_pos")

            Dim maskF(n * d - 1) As Single
            For i As Integer = 0 To maskF.Length - 1
                maskF(i) = If(F.RefMask(i), 1.0F, 0.0F)
            Next
            Dim mask3 As TensorF = Wrap(maskF, n, d, 1)
            act = Add(act, Linear(mask3, basePath, prefix & "_embed_ref_mask"))

            Dim elemHot As TensorF = OneHot(F.RefElement, {n, d}, 128)
            act = Add(act, Linear(elemHot, basePath, prefix & "_embed_ref_element"))

            Dim chargeData(F.RefCharge.Length - 1) As Single
            For i As Integer = 0 To chargeData.Length - 1
                chargeData(i) = CSng(System.Math.Asinh(F.RefCharge(i)))
            Next
            Dim charge3 As TensorF = Wrap(chargeData, n, d, 1)
            act = Add(act, Linear(charge3, basePath, prefix & "_embed_ref_charge"))

            Dim charsHotData(n * d * 4 * 64 - 1) As Single
            For i As Integer = 0 To n * d * 4 - 1
                Dim v As Integer = F.RefAtomNameChars(i)
                If v >= 0 AndAlso v < 64 Then charsHotData(i * 64 + v) = 1.0F
            Next
            Dim chars2 As TensorF = Wrap(charsHotData, n, d, 256)
            act = Add(act, Linear(chars2, basePath, prefix & "_embed_ref_atom_name"))

            act = Mul(act, Wrap(maskF, n, d, 1))
            Return act
        End Function

        Private Function CrossAttTransformer(queriesAct As TensorF,
                                             queriesMask As TensorF,
                                             queriesToKeys As GatherInfo,
                                             keysMask As TensorF,
                                             queriesSingleCond As TensorF,
                                             keysSingleCond As TensorF,
                                             pairCond As TensorF,
                                             moduleBase As String,
                                             moduleName As String,
                                             numBlocks As Integer,
                                             numHead As Integer,
                                             keyDim As Integer,
                                             valueDim As Integer) As TensorF
            If String.IsNullOrEmpty(moduleName) Then moduleName = moduleBase.Substring(moduleBase.LastIndexOf("/"c) + 1)
            Dim stackBase As String = moduleBase & "/__layer_stack_with_per_layer"
            Dim pairNorm As TensorF = LayerNorm(pairCond, moduleBase, "pair_input_layer_norm",
                                               -1, -1, -1, createScale:=True, createOffset:=False, fastVariance:=False)
            Dim pairLogits As TensorF = Linear(pairNorm, moduleBase, "pair_logits_projection")
            ' [S, 32, 128, numBlocks, numHead] -> [numBlocks, S, numHead, 32, 128]
            pairLogits = Transpose(pairLogits, 3, 0, 4, 1, 2)

            For block As Integer = 0 To numBlocks - 1
                Dim blockLogits As TensorF = SliceAxis0(pairLogits, block)
                Dim keysAct As TensorF = GatherConvert(queriesAct, queriesToKeys, 0, 2)
                Dim attn As TensorF = CrossAttention(queriesAct, keysAct, queriesMask, keysMask, blockLogits,
                                                     queriesSingleCond, keysSingleCond,
                                                     stackBase, moduleName, block, -1,
                                                     numHead, keyDim, valueDim)
                queriesAct = Add(queriesAct, attn)
                Dim ffwPrefix As String = moduleName & "ffw_"
                Dim trans As TensorF = DiffusionTransitionBlock(queriesAct, queriesSingleCond,
                                                               stackBase, ffwPrefix, block, -1, 2)
                queriesAct = Add(queriesAct, trans)
            Next

            Return queriesAct
        End Function

        Private Function AtomCrossAttEncoder(tokenAtomsInput As TensorF,
                                            trunkSingleCond As TensorF,
                                            trunkPairCond As TensorF,
                                            moduleBase As String,
                                            prefix As String,
                                            perTokenChannels As Integer,
                                            perAtomChannels As Integer,
                                            perAtomPairChannels As Integer) As AtomCrossAttEncoderOutput
            Dim n As Integer = F.NumTokens
            Dim d As Integer = 24

            Dim tokenAtomsSingleCond As TensorF = PerAtomConditioning(moduleBase, prefix)
            Dim queriesSingleCond As TensorF = GatherConvert(tokenAtomsSingleCond, F.TokenAtomsToQueries, 0, 2)
            Dim maskF(n * d - 1) As Single
            For i As Integer = 0 To maskF.Length - 1
                maskF(i) = If(F.PredDenseAtomMask(i), 1.0F, 0.0F)
            Next
            Dim mask2 As TensorF = Wrap(maskF, n, d)
            Dim queriesMask As TensorF = GatherConvert(mask2, F.TokenAtomsToQueries, 0, 2)

            If trunkSingleCond IsNot Nothing Then
                Dim scNorm As TensorF = LayerNorm(trunkSingleCond, moduleBase, prefix & "_lnorm_trunk_single_cond",
                                                  -1, -1, -1, createScale:=True, createOffset:=False, fastVariance:=False)
                Dim scProj As TensorF = Linear(scNorm, moduleBase, prefix & "_embed_trunk_single_cond")
                Dim scQueries As TensorF = GatherConvert(scProj, F.TokensToQueries, 0, 1)
                queriesSingleCond = Add(queriesSingleCond, scQueries)
            End If

            Dim queriesAct As TensorF
            If tokenAtomsInput Is Nothing Then
                queriesAct = queriesSingleCond
            Else
                queriesAct = GatherConvert(tokenAtomsInput, F.TokenAtomsToQueries, 0, 2)
                queriesAct = Linear(queriesAct, moduleBase, prefix & "_atom_positions_to_features")
                queriesAct = Mul(queriesAct, ExpandDims(queriesMask, -1))
                queriesAct = Add(queriesAct, queriesSingleCond)
            End If

            Dim keysSingleCond As TensorF = GatherConvert(queriesSingleCond, F.QueriesToKeys, 0, 2)
            Dim keysMask As TensorF = GatherConvert(queriesMask, F.QueriesToKeys, 0, 2)

            Dim rowAct As TensorF = Linear(Relu(queriesSingleCond), moduleBase, prefix & "_single_to_pair_cond_row")
            Dim keyInput As TensorF = GatherConvert(queriesSingleCond, F.QueriesToKeys, 0, 2)
            Dim colAct As TensorF = Linear(Relu(keyInput), moduleBase, prefix & "_single_to_pair_cond_col")
            Dim rowB As TensorF = ExpandDims(rowAct, 2)
            Dim colB As TensorF = ExpandDims(colAct, 1)
            Dim pairAct As TensorF = Add(rowB, colB) ' [S,32,128,16]

            If trunkPairCond IsNot Nothing Then
                Dim tpNorm As TensorF = LayerNorm(trunkPairCond, moduleBase, prefix & "_lnorm_trunk_pair_cond",
                                                  -1, -1, -1, createScale:=True, createOffset:=False, fastVariance:=False)
                Dim tpProj As TensorF = Linear(tpNorm, moduleBase, prefix & "_embed_trunk_pair_cond")
                                Dim sSub As Integer = F.TokensToQueries.Shape(0)
                Dim qCount As Integer = F.TokensToQueries.Shape(1)
                Dim kCount As Integer = F.TokensToKeys.Shape(1)
                Dim gatherShape As Integer() = {sSub, qCount, kCount}
                Dim gather As New GatherInfo With {.Shape = gatherShape}
                Dim gIdx(sSub * qCount * kCount - 1) As Integer
                Dim gMask(sSub * qCount * kCount - 1) As Boolean
                For s As Integer = 0 To sSub - 1
                    For qi As Integer = 0 To qCount - 1
                        Dim tq As Integer = F.TokensToQueries.GatherIdxs(s * qCount + qi)
                        Dim mq As Boolean = F.TokensToQueries.GatherMask(s * qCount + qi)
                        For ki As Integer = 0 To kCount - 1
                            Dim tk As Integer = F.TokensToKeys.GatherIdxs(s * kCount + ki)
                            Dim mk As Boolean = F.TokensToKeys.GatherMask(s * kCount + ki)
                            Dim pos As Integer = (s * qCount + qi) * kCount + ki
                            gIdx(pos) = n * tq + tk
                            gMask(pos) = mq AndAlso mk
                        Next
                    Next
                Next
                gather.GatherIdxs = gIdx
                gather.GatherMask = gMask
                gather.InputShape = {n, n}
                pairAct = Add(pairAct, GatherConvert(tpProj, gather, 0, 2))
            End If

            ' Pairwise reference offsets inside the same reference space.
            Dim refPos As TensorF = Wrap(F.RefPositions, n, d, 3)
            Dim queriesRefPos As TensorF = GatherConvert(refPos, F.TokenAtomsToQueries, 0, 2)
            Dim qSpaceUid As Integer() = ConvertInts(F.TokenAtomsToQueries, F.RefSpaceUid)
            Dim keysRefPos As TensorF = GatherConvert(queriesRefPos, F.QueriesToKeys, 0, 2)
            Dim queriesUid As TensorF = Wrap(ToSingleArray(ConvertInts(F.TokenAtomsToQueries, F.RefSpaceUid)), F.TokenAtomsToQueries.Shape)
            Dim keyQsUid As Integer() = ConvertInts(F.TokenAtomsToQueries, F.RefSpaceUid)
            Dim keysUidInt As Integer() = ConvertInts(F.QueriesToKeys, keyQsUid)
            Dim keysUid As TensorF = Wrap(ToSingleArray(keysUidInt), F.QueriesToKeys.Shape)

            Dim sSubset As Integer = F.TokenAtomsToQueries.Shape(0)
            Dim qLen As Integer = F.TokenAtomsToQueries.Shape(1)
            Dim kLen As Integer = F.QueriesToKeys.Shape(1)
            Dim validData(sSubset * qLen * kLen - 1) As Single
            For s As Integer = 0 To sSubset - 1
                For qi As Integer = 0 To qLen - 1
                    Dim qu As Single = queriesUid.Data(s * qLen + qi)
                    For ki As Integer = 0 To kLen - 1
                        Dim ku As Single = keysUid.Data(s * kLen + ki)
                        validData((s * qLen + qi) * kLen + ki) = If(qu = ku, 1.0F, 0.0F)
                    Next
                Next
            Next
            Dim offsetsValid As TensorF = Wrap(validData, sSubset, qLen, kLen)

            Dim offsets As TensorF = Subtract(ExpandDims(queriesRefPos, 2), ExpandDims(keysRefPos, 1)) ' [S,32,128,3]
            Dim offProj As TensorF = Linear(offsets, moduleBase, prefix & "_embed_pair_offsets")
            pairAct = Add(pairAct, Mul(offProj, ExpandDims(offsetsValid, -1)))

            Dim sqDists As TensorF = Sum(Sqr(offsets), {-1}) ' [S,32,128]
            Dim invDist As TensorF = Div(TensorF.Ones({sSubset, qLen, kLen}), AddScalar(sqDists, 1.0F))
            Dim distProj As TensorF = Linear(ExpandDims(invDist, -1), moduleBase, prefix & "_embed_pair_distances")
            pairAct = Add(pairAct, Mul(distProj, ExpandDims(offsetsValid, -1)))

            Dim validMaskProj As TensorF = Linear(ExpandDims(offsetsValid, -1), moduleBase, prefix & "_embed_pair_offsets_valid")
            pairAct = Add(pairAct, validMaskProj)

            Dim pairAct2 As TensorF = Linear(Relu(pairAct), moduleBase, prefix & "_pair_mlp_1")
            pairAct2 = Linear(Relu(pairAct2), moduleBase, prefix & "_pair_mlp_2")
            pairAct = Add(pairAct, Linear(Relu(pairAct2), moduleBase, prefix & "_pair_mlp_3"))

            Dim transformerBase As String = moduleBase & "/" & prefix & "_atom_transformer_encoder"
            queriesAct = CrossAttTransformer(queriesAct, queriesMask, F.QueriesToKeys, keysMask,
                                             queriesSingleCond, keysSingleCond, pairAct,
                                             transformerBase, prefix & "_atom_transformer_encoder", 3, 4, 128, 128)
            queriesAct = Mul(queriesAct, ExpandDims(queriesMask, -1))
            Dim skipConnection As TensorF = queriesAct

            queriesAct = Linear(queriesAct, moduleBase, prefix & "_project_atom_features_for_aggr")
            Dim tokenAtomsFeature As TensorF = GatherConvert(queriesAct, F.QueriesToTokenAtoms, 0, 2)
            tokenAtomsFeature = Relu(tokenAtomsFeature)
            Dim tokenAct As TensorF = MaskedMean(ExpandDims(mask2, -1), tokenAtomsFeature, 1)

            Return New AtomCrossAttEncoderOutput With {
                .TokenAct = tokenAct,
                .SkipConnection = skipConnection,
                .QueriesMask = queriesMask,
                .QueriesSingleCond = queriesSingleCond,
                .KeysMask = keysMask,
                .KeysSingleCond = keysSingleCond,
                .PairCond = pairAct
            }
        End Function

        Private Function AtomCrossAttDecoder(tokenAct As TensorF, enc As AtomCrossAttEncoderOutput,
                                             moduleBase As String, prefix As String) As TensorF
            ' tokenAct [N, per_token_channels]
            Dim n As Integer = F.NumTokens
            Dim d As Integer = 24

            Dim proj As TensorF = Linear(tokenAct, moduleBase, prefix & "_project_token_features_for_broadcast")
            Dim atomC As Integer = proj.Shape(proj.Rank - 1)
            Dim shaped As TensorF = Reshape(proj, n, 1, atomC)
            Dim bcast As TensorF = OpsF.broadcast_to(shaped, {n, d, atomC})
            Dim queriesAct As TensorF = GatherConvert(bcast, F.TokenAtomsToQueries, 0, 2)
            queriesAct = Add(queriesAct, enc.SkipConnection)
            queriesAct = Mul(queriesAct, ExpandDims(enc.QueriesMask, -1))

            Dim transformerBase As String = moduleBase & "/" & prefix & "_atom_transformer_decoder"
            queriesAct = CrossAttTransformer(queriesAct, enc.QueriesMask, F.QueriesToKeys, enc.KeysMask,
                                             enc.QueriesSingleCond, enc.KeysSingleCond, enc.PairCond,
                                             transformerBase, prefix & "_atom_transformer_decoder", 3, 4, 128, 128)
            queriesAct = Mul(queriesAct, ExpandDims(enc.QueriesMask, -1))

            Dim norm As TensorF = LayerNorm(queriesAct, moduleBase, prefix & "_atom_features_layer_norm",
                                            -1, -1, -1, createScale:=True, createOffset:=False, fastVariance:=False)
            Dim update As TensorF = Linear(norm, moduleBase, prefix & "_atom_features_to_position_update")
            Return GatherConvert(update, F.QueriesToTokenAtoms, 0, 2)
        End Function

        Private Shared Function MaskedMean(mask As TensorF, value As TensorF, axis As Integer) As TensorF
            Dim maskB As TensorF = If(NDShape.ShapeEquals(mask.Shape, value.Shape), mask, OpsF.broadcast_to(mask, value.Shape))
            Dim num As TensorF = OpsF.sum(OpsF.multiply(maskB, value), {axis}, keepdims:=False)
            Dim den As TensorF = OpsF.maximum(OpsF.sum(maskB, {axis}, keepdims:=False),
                                              TensorF.Filled(num.Shape, 1.0E-10F))
            Return OpsF.divide(num, den)
        End Function

        Private Shared Function ToSingleArray(values As Integer()) As Single()
            Dim result(values.Length - 1) As Single
            For i As Integer = 0 To values.Length - 1
                result(i) = CSng(values(i))
            Next
            Return result
        End Function

        Private Shared Function ConvertInts(gather As GatherInfo, source As Integer()) As Integer()
            Return Af3LayoutOps.ConvertInts(gather, source)
        End Function

        Private Shared Function ToBoolFloat(bools As Boolean()) As Single()
            Dim result(bools.Length - 1) As Single
            For i As Integer = 0 To bools.Length - 1
                result(i) = If(bools(i), 1.0F, 0.0F)
            Next
            Return result
        End Function

    End Class

End Namespace
