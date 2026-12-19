Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.ND
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Runtime

Namespace Model

    Public NotInheritable Class DiffusionConditioningResult
        Public Property SingleCond As TensorF
        Public Property PairCond As TensorF
    End Class

    Public NotInheritable Class Af3SamplePrediction
        Public Property TokenAtomCoordinates As Single()
        Public Property PredictedLddt As Single()
    End Class

    Public NotInheritable Class Af3ModelOutput
        Public Property Samples As Af3SamplePrediction()
    End Class

    Partial Public NotInheritable Class Af3Model

        Private Const DiffusionSmax As Double = 160.0
        Private Const DiffusionSmin As Double = 0.0004
        Private Const DiffusionP As Double = 7.0
        Private Const Gamma0 As Single = 0.8F
        Private Const GammaMin As Single = 1.0F
        Private Const NoiseScale As Single = 1.003F
        Private Const StepScale As Single = 1.5F

        Private Function NoiseEmbeddings(sigmaScaledNoiseLevel As Single) As TensorF
            Dim transformed As Double = 0.25 * System.Math.Log(CDbl(sigmaScaledNoiseLevel))
            Dim data(255) As Single
            Dim cw As Single() = NoiseLevelEmbeddingsConstants.Weight
            Dim cb As Single() = NoiseLevelEmbeddingsConstants.Bias
            For i As Integer = 0 To 255
                Dim v As Double = transformed * CDbl(cw(i)) + CDbl(cb(i))
                data(i) = CSng(System.Math.Cos(2.0 * System.Math.PI * v))
            Next
            Return Wrap(data, 256)
        End Function

        Private Function DiffusionConditioning(pairEmbedding As TensorF, singleEmbedding As TensorF,
                                               targetFeat As TensorF, noiseLevel As Single) As DiffusionConditioningResult
            Dim headBase As String = "diffuser/~/diffusion_head"
            Dim rel As TensorF = BuildRelativeEncoding()
            Dim feats2d As TensorF = Concat(-1, pairEmbedding, rel) ' [N,N,267]
            Dim pairCond As TensorF = Linear(
                LayerNorm(feats2d, headBase, "pair_cond_initial_norm", -1, -1, -1,
                          createScale:=True, createOffset:=False, fastVariance:=False),
                headBase, "pair_cond_initial_projection")

            For idx As Integer = 0 To 1
                Dim prefix As String = $"pair_transition_{idx}ffw_"
                Dim tr As TensorF = DiffusionTransitionBlock(pairCond, Nothing, headBase, prefix, -1, -1, 2)
                pairCond = Add(pairCond, tr)
            Next

            Dim feats1d As TensorF = Concat(-1, singleEmbedding, targetFeat) ' [N,831]
            Dim singleCond As TensorF = Linear(
                LayerNorm(feats1d, headBase, "single_cond_initial_norm", -1, -1, -1,
                          createScale:=True, createOffset:=False, fastVariance:=False),
                headBase, "single_cond_initial_projection")

            Dim noiseEmb As TensorF = NoiseEmbeddings(noiseLevel / SigmA_Data)
            Dim noiseTerm As TensorF = Linear(
                LayerNorm(noiseEmb, headBase, "noise_embedding_initial_norm", -1, -1, -1,
                          createScale:=True, createOffset:=False, fastVariance:=False),
                headBase, "noise_embedding_initial_projection")
            singleCond = Add(singleCond, noiseTerm)

            For idx As Integer = 0 To 1
                Dim prefix As String = $"single_transition_{idx}ffw_"
                Dim tr As TensorF = DiffusionTransitionBlock(singleCond, Nothing, headBase, prefix, -1, -1, 2)
                singleCond = Add(singleCond, tr)
            Next

            Return New DiffusionConditioningResult With {.PairCond = pairCond, .SingleCond = singleCond}
        End Function

        Private Function DiffusionTransformer(act As TensorF, mask As TensorF,
                                              singleCond As TensorF, pairCond As TensorF) As TensorF
            Dim transformerBase As String = "diffuser/~/diffusion_head/transformer"
            Dim pairStackBase As String = transformerBase & "/__layer_stack_with_per_layer"
            Dim stackBase As String = pairStackBase & "/__layer_stack_with_per_layer"

            Dim pairNorm As TensorF = LayerNorm(pairCond, transformerBase, "pair_input_layer_norm", -1, -1, -1,
                                               createScale:=True, createOffset:=False, fastVariance:=False)

            For sb As Integer = 0 To 5
                Dim pairLogits As TensorF = Linear(pairNorm, pairStackBase, "pair_logits_projection", False, sb, -1)
                pairLogits = Transpose(pairLogits, 2, 3, 0, 1) ' [4 blocks,16 heads,N,N]
                For block As Integer = 0 To 3
                    Dim blockLogits As TensorF = SliceAxis0(pairLogits, block)
                    Dim attn As TensorF = SelfAttention(act, mask, blockLogits, stackBase, "transformer",
                                                        sb, block, 16, 768, 768, singleCond)
                    act = Add(act, attn)
                    Dim tr As TensorF = DiffusionTransitionBlock(act, singleCond, stackBase,
                                                                 "transformerffw_", sb, block, 2)
                    act = Add(act, tr)
                Next
            Next

            Return act
        End Function

        Private Function DiffusionDenoiser(positionsNoisy As TensorF, noiseLevel As Single,
                                           embeddings As EvoformerEmbeddings) As TensorF
            Dim headBase As String = "diffuser/~/diffusion_head"
            Dim n As Integer = F.NumTokens
            Dim d As Integer = 24

            Dim cond As DiffusionConditioningResult = DiffusionConditioning(
                embeddings.Pair, embeddings.SingleAct, embeddings.TargetFeat, noiseLevel)

            Dim atomMaskData(n * d - 1) As Single
            For i As Integer = 0 To atomMaskData.Length - 1
                atomMaskData(i) = If(F.PredDenseAtomMask(i), 1.0F, 0.0F)
            Next
            Dim atomMask As TensorF = Wrap(atomMaskData, n, d)

            Dim denom As Single = CSng(System.Math.Sqrt(CDbl(noiseLevel) * CDbl(noiseLevel) + 16.0 * 16.0))
            Dim actPos As TensorF = Mul(positionsNoisy, ExpandDims(atomMask, -1))
            actPos = ScaleTensor(actPos, 1.0F / denom)

            Dim enc As AtomCrossAttEncoderOutput = AtomCrossAttEncoder(tokenAtomsInput:=actPos,
                                          trunkSingleCond:=embeddings.SingleAct,
                                          trunkPairCond:=cond.PairCond,
                                          moduleBase:=headBase, prefix:="diffusion",
                                          perTokenChannels:=768, perAtomChannels:=128, perAtomPairChannels:=16)
            Dim tokenAct As TensorF = enc.TokenAct

            Dim scProj As TensorF = Linear(
                LayerNorm(embeddings.SingleAct, headBase, "single_cond_embedding_norm", -1, -1, -1,
                          createScale:=True, createOffset:=False, fastVariance:=False),
                headBase, "single_cond_embedding_projection")
            tokenAct = Add(tokenAct, scProj)

            Dim seqMask As TensorF = BoolToFloat(F.SeqMask)
            Dim transformed As TensorF = DiffusionTransformer(tokenAct, seqMask, cond.SingleCond, cond.PairCond)

            Dim normed As TensorF = LayerNorm(transformed, headBase, "output_norm", -1, -1, -1,
                                             createScale:=True, createOffset:=False, fastVariance:=False)
            Dim positionUpdate As TensorF = AtomCrossAttDecoder(normed, enc, headBase, "diffusion")

            Dim skipScaling As Single = CSng(256.0 / (CDbl(noiseLevel) * CDbl(noiseLevel) + 256.0))
            Dim outScaling As Single = CSng(CDbl(noiseLevel) * 16.0 / System.Math.Sqrt(CDbl(noiseLevel) * CDbl(noiseLevel) + 256.0))
            Dim blended As TensorF = Add(ScaleTensor(positionsNoisy, skipScaling), ScaleTensor(positionUpdate, outScaling))
            Return Mul(blended, ExpandDims(atomMask, -1))
        End Function

        Private Function NoiseSchedule(t As Double) As Single
            Dim sminRoot As Double = System.Math.Pow(DiffusionSmin, 1.0 / DiffusionP)
            Dim smaxRoot As Double = System.Math.Pow(DiffusionSmax, 1.0 / DiffusionP)
            Dim v As Double = DiffusionSmax * 0.0
            Dim inner As Double = smaxRoot + t * (sminRoot - smaxRoot)
            Return CSng(16.0 * System.Math.Pow(inner, DiffusionP))
        End Function

        Private Shared Function IsRotationAugment(positions As Single(), mask As Single(), n As Integer,
                                                  d As Integer, rng As Af3Random) As Single()
            Dim totalMask As Double = 0
            For i As Integer = 0 To mask.Length - 1
                totalMask += mask(i)
            Next
            Dim denom As Double = System.Math.Max(totalMask, 1.0E-6)
            Dim cx As Double = 0, cy As Double = 0, cz As Double = 0
            For i As Integer = 0 To n * d - 1
                Dim w As Double = mask(i)
                If w = 0 Then Continue For
                cx += w * positions(i * 3)
                cy += w * positions(i * 3 + 1)
                cz += w * positions(i * 3 + 2)
            Next
            cx /= denom
            cy /= denom
            cz /= denom

            Dim rot As Geometry.Rot3 = rng.NextRotation()
            Dim t As Geometry.Vec3 = rng.NextGaussianVector3()
            Dim result(positions.Length - 1) As Single
            For i As Integer = 0 To n * d - 1
                Dim px As Double = positions(i * 3) - cx
                Dim py As Double = positions(i * 3 + 1) - cy
                Dim pz As Double = positions(i * 3 + 2) - cz
                ' return x @ rot (transpose application) like jnp.einsum('...i,ij->...j', x, rot)
                Dim ox As Double = px * rot.M00 + py * rot.M10 + pz * rot.M20
                Dim oy As Double = px * rot.M01 + py * rot.M11 + pz * rot.M21
                Dim oz As Double = px * rot.M02 + py * rot.M12 + pz * rot.M22
                Dim w As Single = mask(i)
                result(i * 3) = CSng(ox + t.X) * w
                result(i * 3 + 1) = CSng(oy + t.Y) * w
                result(i * 3 + 2) = CSng(oz + t.Z) * w
            Next
            Return result
        End Function

        Private Function SampleDiffusion(embeddings As EvoformerEmbeddings) As List(Of Single())
            Dim n As Integer = F.NumTokens
            Dim d As Integer = 24
            Dim steps As Integer = System.Math.Max(1, Opt.DiffusionSteps)
            Dim numSamples As Integer = System.Math.Max(1, Opt.NumSamples)

            Dim schedule(steps) As Single
            For i As Integer = 0 To steps
                schedule(i) = NoiseSchedule(CDbl(i) / CDbl(steps))
            Next

            Dim maskData(n * d - 1) As Single
            For i As Integer = 0 To maskData.Length - 1
                maskData(i) = If(F.PredDenseAtomMask(i), 1.0F, 0.0F)
            Next

            Dim results As New List(Of Single())()

            For sampleIdx As Integer = 0 To numSamples - 1
                Dim rng As New Af3Random(Opt.Seed + sampleIdx * 104729)
                Dim positions(n * d * 3 - 1) As Single
                Dim initial As Single() = rng.NextGaussianArray(positions.Length)
                Dim scale0 As Single = schedule(0)
                For i As Integer = 0 To positions.Length - 1
                    positions(i) = initial(i) * scale0
                Next
                Dim noiseLevelPrev As Single = schedule(0)

                For stepIdx As Integer = 1 To steps
                    Dim noiseLevel As Single = schedule(stepIdx)
                    positions = IsRotationAugment(positions, maskData, n, d, rng)

                    Dim gamma As Single = If(noiseLevel > GammaMin, Gamma0, 0.0F)
                    Dim tHat As Single = noiseLevelPrev * (1.0F + gamma)
                    Dim noiseScaleValue As Single = NoiseScale * CSng(System.Math.Sqrt(System.Math.Max(CDbl(tHat) * CDbl(tHat) - CDbl(noiseLevelPrev) * CDbl(noiseLevelPrev), 0.0)))
                    Dim noiseGauss As Single() = rng.NextGaussianArray(positions.Length)
                    Dim positionsNoisy(positions.Length - 1) As Single
                    For i As Integer = 0 To positions.Length - 1
                        positionsNoisy(i) = positions(i) + noiseScaleValue * noiseGauss(i)
                    Next

                    Dim noisyT As TensorF = Wrap(CType(positionsNoisy.Clone(), Single()), n, d, 3)
                    Dim denoisedT As TensorF = DiffusionDenoiser(noisyT, tHat, embeddings)
                    Dim denoised As Single() = denoisedT.Data
                    Dim dT As Single = noiseLevel - tHat
                    Dim positionsOut(positions.Length - 1) As Single
                    For i As Integer = 0 To positions.Length - 1
                        Dim grad As Single = (positionsNoisy(i) - denoised(i)) / tHat
                        positionsOut(i) = positionsNoisy(i) + StepScale * dT * grad
                    Next
                    positions = positionsOut
                    noiseLevelPrev = noiseLevel
                Next

                Call results.Add(positions)
            Next

            Return results
        End Function

        ' ---------- confidence head (pLDDT branch) ----------

        Private Function DgramFromPositions(positions As TensorF, pairMask As TensorF) As TensorF
            Dim n As Integer = F.NumTokens
            Dim numBins As Integer = 39
            Dim minBin As Double = 3.25
            Dim maxBin As Double = 50.75
            Dim lower(numBins - 1) As Double
            Dim upper(numBins - 1) As Double
            For i As Integer = 0 To numBins - 1
                Dim v As Double = minBin + (maxBin - minBin) * CDbl(i) / CDbl(numBins - 1)
                lower(i) = v * v
            Next
            For i As Integer = 0 To numBins - 2
                upper(i) = lower(i + 1)
            Next
            upper(numBins - 1) = 1.0E+8

            Dim data(n * n * numBins - 1) As Single
            For i As Integer = 0 To n - 1
                For j As Integer = 0 To n - 1
                    Dim dx As Double = positions.Data(i * 3) - positions.Data(j * 3)
                    Dim dy As Double = positions.Data(i * 3 + 1) - positions.Data(j * 3 + 1)
                    Dim dz As Double = positions.Data(i * 3 + 2) - positions.Data(j * 3 + 2)
                    Dim dist2 As Double = dx * dx + dy * dy + dz * dz
                    Dim maskVal As Single = pairMask.Data(i * n + j)
                    For b As Integer = 0 To numBins - 1
                        Dim v As Single = If(dist2 > lower(b) AndAlso dist2 < upper(b), 1.0F, 0.0F)
                        data((i * n + j) * numBins + b) = v * maskVal
                    Next
                Next
            Next
            Return Wrap(data, n, n, numBins)
        End Function

        Private Function ComputePredictedLddt(denseAtomPositions As TensorF,
                                              embeddings As EvoformerEmbeddings) As TensorF
            Dim n As Integer = F.NumTokens
            Dim d As Integer = 24
            Dim confBase As String = "diffuser/confidence_head"
            Dim seqMask As TensorF = BoolToFloat(F.SeqMask)
            Dim pairMask As TensorF = BuildPairMask(seqMask)

            Dim targetFeat As TensorF = embeddings.TargetFeat
            Dim leftOut As TensorF = Linear(targetFeat, confBase, "left_target_feat_project")
            Dim rightOut As TensorF = Linear(targetFeat, confBase, "right_target_feat_project")
            Dim pairBias As TensorF = Add(ExpandDims(leftOut, 0), ExpandDims(rightOut, 1)) ' [N,N,128]

            Dim positions As TensorF = GatherConvert(denseAtomPositions, F.TokenAtomsToPseudoBeta, 0, 2) ' [N,3]
            Dim dgram As TensorF = DgramFromPositions(positions, pairMask)
            Dim dgramProj As TensorF = Linear(dgram, confBase, "distogram_feat_project")
            pairBias = Add(pairBias, dgramProj)

            Dim pairAct As TensorF = Add(embeddings.Pair, pairBias)
            Dim singleAct As TensorF = embeddings.SingleAct
            Dim confBaseLayer As String = confBase & "/__layer_stack_no_per_layer/confidence_pairformer"
            For layer As Integer = 0 To 3
                PairFormerIteration(pairAct, singleAct, pairMask, seqMask, confBaseLayer, layer, withSingle:=True)
            Next

            Dim plddtLogits As TensorF = Linear(
                LayerNorm(singleAct, confBase, "plddt_logits_ln", -1, -1, -1),
                confBase, "plddt_logits") ' [N,24,50]
            Dim probs As TensorF = Softmax(plddtLogits, -1)
            ' weighted sum with bin centers 0.5/50 + k/50
            Dim binWidth As Single = 1.0F / 50.0F
            Dim centers(49) As Single
            For k As Integer = 0 To 49
                centers(k) = 0.5F * binWidth + k * binWidth
            Next
            Dim centersT As TensorF = Wrap(centers, 1, 1, 50)
            Dim weighted As TensorF = Mul(probs, centersT)
            Dim lddt As TensorF = ScaleTensor(Sum(weighted, {2}), 100.0F) ' [N,24]
            Return lddt
        End Function

        Public Function Run() As Af3ModelOutput
            Dim n As Integer = F.NumTokens
            Dim targetFeat As TensorF = CreateTargetFeatEmbedding()

            Dim prevPair As TensorF = TensorF.Zeros({n, n, 128})
            Dim prevSingle As TensorF = TensorF.Zeros({n, 384})
            Dim embeddings As EvoformerEmbeddings = Nothing

            For recycle As Integer = 0 To Opt.NumRecycles
                embeddings = EvoformerCall(prevPair, prevSingle, targetFeat)
                prevPair = embeddings.Pair
                prevSingle = embeddings.SingleAct
            Next

            Dim coordSamples As List(Of Single()) = SampleDiffusion(embeddings)
            Dim samples(coordSamples.Count - 1) As Af3SamplePrediction

            For i As Integer = 0 To coordSamples.Count - 1
                Dim coords As Single() = coordSamples(i)
                Dim posT As TensorF = Wrap(CType(coords.Clone(), Single()), n, 24, 3)
                Dim lddtT As TensorF = ComputePredictedLddt(posT, embeddings)
                samples(i) = New Af3SamplePrediction With {
                    .TokenAtomCoordinates = coords,
                    .PredictedLddt = CType(lddtT.Data.Clone(), Single())
                }
            Next

            Return New Af3ModelOutput With {.Samples = samples}
        End Function

    End Class

End Namespace
