Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Kcat

    ''' <summary>
    ''' 酶催化反应预测模型：酶序列、底物 SMILES、产物 SMILES 三路 2D CNN 各自提取特征，
    ''' 拼接之后由集成学习（Ensemble）融合，输出 kcat / Vmax / Km、反应方向与 EC 一级分类。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 训练采用二阶段后期融合：先让三路卷积分支各自回归 11 列混合目标（连续动力学参数 +
    ''' 方向 + EC one-hot），使卷积核朝着与反应相关的局部模式收敛；再把三路嵌入层的激活
    ''' 拼接起来，训练集成融合层。这样既绕开了现有 CNN 实现不支持多输入图结构的限制，
    ''' 又能让三路特征在同一个目标空间里对齐。
    ''' </para>
    ''' <para>
    ''' 特征拼接的顺序固定为「酶嵌入 → 底物嵌入 → 产物嵌入」，与 <see cref="FeatureScaler"/>
    ''' 的分块标准化以及模型持久化保持一致；模型目录内保存了目标编解码参数、标准化参数、
    ''' 三路 CNN 与五个集成子模型，装载后可直接用于预测。
    ''' </para>
    ''' </remarks>
    Public Class KcatFusionModel

        ''' <summary>模型配置。</summary>
        Public Property Options As KcatOptions

        ''' <summary>酶序列编码器。</summary>
        Public Property ProteinEncoder As ProteinGridEncoder

        ''' <summary>底物结构编码器。</summary>
        Public Property SubstrateEncoder As MoleculeGridEncoder

        ''' <summary>产物结构编码器。</summary>
        Public Property ProductEncoder As MoleculeGridEncoder

        ''' <summary>酶序列的卷积分支。</summary>
        Public Property EnzymeBranch As CnnBranch

        ''' <summary>底物的卷积分支。</summary>
        Public Property SubstrateBranch As CnnBranch

        ''' <summary>产物的卷积分支。</summary>
        Public Property ProductBranch As CnnBranch

        ''' <summary>集成学习融合层。</summary>
        Public Property Fusion As EnsembleKcatFusion

        ''' <summary>11 列混合目标的编解码器。</summary>
        Public Property Encoder As KcatTargetEncoder

        ''' <summary>拼接特征的标准化参数。</summary>
        Public Property Scaler As FeatureScaler

        ''' <summary>训练过程中被跳过的无效样本数量。</summary>
        Public Property SkippedSamples As Integer

        Private m_features As KcatFeatureSet

        ''' <summary>最近一次特征抽取的结果；未执行过 <see cref="PrepareFeatures"/> 时为 <c>Nothing</c>。</summary>
        Public ReadOnly Property LastFeatures As KcatFeatureSet
            Get
                Return m_features
            End Get
        End Property

        ''' <summary>模型是否已经训练完成或从磁盘装载。</summary>
        Public ReadOnly Property IsTrained As Boolean
            Get
                Return EnzymeBranch IsNot Nothing AndAlso
                       SubstrateBranch IsNot Nothing AndAlso
                       ProductBranch IsNot Nothing AndAlso
                       Fusion IsNot Nothing AndAlso Fusion.IsFitted AndAlso
                       Encoder IsNot Nothing AndAlso Scaler IsNot Nothing
            End Get
        End Property

        ''' <summary>创建模型实例；未指定参数时使用默认配置。</summary>
        ''' <param name="options">整体配置。</param>
        Public Sub New(Optional options As KcatOptions = Nothing)
            Me.Options = If(options, New KcatOptions())

            Call resetEncoders()
        End Sub

        ''' <summary>
        ''' 端到端训练：编码 → 三路分支训练 → 嵌入抽取 → 集成融合层训练。
        ''' </summary>
        ''' <param name="samples">训练样本集合。</param>
        ''' <param name="log">可选的训练日志回调。</param>
        ''' <returns>训练报告，包含损失曲线与训练集指标。</returns>
        Public Function Train(samples As IEnumerable(Of KcatSample), Optional log As Action(Of String) = Nothing) As KcatTrainingReport
            Call PrepareFeatures(samples, log)

            Return FitFusion(log)
        End Function

        ''' <summary>
        ''' 第一阶段：编码全部样本、训练三路卷积分支并抽取拼接特征。
        ''' </summary>
        ''' <remarks>
        ''' 该步骤与融合层的配置无关，因此可以先执行一次，再用不同的集成参数反复训练融合层，
        ''' 避免重复计算代价最高的卷积训练。
        ''' </remarks>
        ''' <param name="samples">训练样本集合。</param>
        ''' <param name="log">可选的训练日志回调。</param>
        ''' <returns>抽取得到的特征集合。</returns>
        Public Function PrepareFeatures(samples As IEnumerable(Of KcatSample), Optional log As Action(Of String) = Nothing) As KcatFeatureSet
            If samples Is Nothing Then
                Throw New ArgumentNullException(NameOf(samples))
            End If

            Dim [error] As String = Nothing

            If Not Options.Validate([error]) Then
                Throw New ArgumentException([error])
            End If

            ' 允许调用方在构造之后修改配置，这里按最新配置重建编码器与分支
            Call resetEncoders()

            Dim valid As New List(Of KcatSample)
            Dim skipped As Integer = 0

            For Each sample As KcatSample In samples
                Dim reason As String = Nothing

                If sample IsNot Nothing AndAlso sample.Validate(requireLabel:=True, [error]:=reason) Then
                    Call valid.Add(sample)
                Else
                    skipped += 1
                    Call log?.Invoke($"skip sample: {sample?.ID} {reason}")
                End If
            Next

            If valid.Count < 16 Then
                Throw New ArgumentException($"有效样本数量过少（{valid.Count}），至少需要 16 条才能训练融合模型")
            End If

            SkippedSamples = skipped
            Call log?.Invoke($"encoding {valid.Count} samples (skipped {skipped})")

            Dim proteins As Double()() = New Double(valid.Count - 1)() {}
            Dim substrates As Double()() = New Double(valid.Count - 1)() {}
            Dim products As Double()() = New Double(valid.Count - 1)() {}
            Dim targets As Double()() = New Double(valid.Count - 1)() {}
            Dim missingProducts As Integer = 0

            For i As Integer = 0 To valid.Count - 1
                Dim sample As KcatSample = valid(i)
                Dim parsed As Boolean

                proteins(i) = ProteinEncoder.Encode(sample.Sequence)
                substrates(i) = SubstrateEncoder.EncodeOrZeros(sample.Smiles, parsed)
                products(i) = ProductEncoder.EncodeOrZeros(sample.ProductSmiles, parsed)
                targets(i) = sample.TargetVector()

                If Not parsed Then missingProducts += 1
            Next

            If missingProducts > 0 Then
                Call log?.Invoke($"{missingProducts} sample(s) have no usable product SMILES, a zero image is used instead")
            End If

            ' 1) 拟合 11 列目标的编解码器：连续量取对数加 z-score，离散量按 AuxScale 放大
            Dim encoder As New KcatTargetEncoder With {
                .Continuous = If(Options.Transform, KcatTargetTransform.CreateDefault()),
                .AuxScale = Options.Ensemble.AuxScale
            }

            Call encoder.Fit(targets)

            For Each warning As String In encoder.Warnings
                Call log?.Invoke("target warning: " & warning)
            Next

            Me.Encoder = encoder
            Me.Options.Transform = encoder.Continuous

            Dim encoded As Double()() = encoder.EncodeBatch(targets)

            ' 2) 分别训练三路卷积分支
            Call log?.Invoke($"training enzyme branch: {EnzymeBranch}")

            Dim enzymeLoss As Double() = EnzymeBranch.Train(proteins, encoded, Options.Seed, log)

            Call log?.Invoke($"training substrate branch: {SubstrateBranch}")

            Dim substrateLoss As Double() = SubstrateBranch.Train(substrates, encoded, Options.Seed + 1, log)

            Call log?.Invoke($"training product branch: {ProductBranch}")

            Dim productLoss As Double() = ProductBranch.Train(products, encoded, Options.Seed + 2, log)

            ' 3) 抽取嵌入并拼接
            Call log?.Invoke("extracting branch embeddings")

            Dim enzymeEmbedding As Double()() = EnzymeBranch.EncodeBatch(proteins)
            Dim substrateEmbedding As Double()() = SubstrateBranch.EncodeBatch(substrates)
            Dim productEmbedding As Double()() = ProductBranch.EncodeBatch(products)
            Dim sizes As Integer() = New Integer() {
                Options.ProteinBranch.EmbeddingSize,
                Options.MoleculeBranch.EmbeddingSize,
                Options.ProductBranch.EmbeddingSize
            }
            Dim features As Double()() = concat({enzymeEmbedding, substrateEmbedding, productEmbedding}, sizes)

            ' 4) 分块标准化
            Dim scaler As New FeatureScaler()

            Call scaler.Fit(features, buildBlocks(sizes))

            Me.Scaler = scaler

            Dim featureSet As New KcatFeatureSet With {
                .SampleCount = valid.Count,
                .Skipped = skipped,
                .MissingProducts = missingProducts,
                .Samples = valid.ToArray(),
                .EnzymeEmbedding = enzymeEmbedding,
                .SubstrateEmbedding = substrateEmbedding,
                .ProductEmbedding = productEmbedding,
                .Features = features,
                .ScaledFeatures = scaler.Transform(features),
                .Targets = targets,
                .EncodedTargets = encoded,
                .EnzymeLoss = enzymeLoss,
                .SubstrateLoss = substrateLoss,
                .ProductLoss = productLoss
            }

            m_features = featureSet

            Return featureSet
        End Function

        ''' <summary>
        ''' 第二阶段：用当前 <see cref="KcatOptions.Ensemble"/> 配置训练集成融合层。
        ''' </summary>
        ''' <param name="log">可选的训练日志回调。</param>
        ''' <returns>训练报告，包含损失曲线与训练集指标。</returns>
        Public Function FitFusion(Optional log As Action(Of String) = Nothing) As KcatTrainingReport
            If m_features Is Nothing Then
                Throw New InvalidOperationException("请先调用 PrepareFeatures 抽取分支特征")
            End If

            Me.Fusion = New EnsembleKcatFusion(Encoder, Options.Ensemble)

            Call log?.Invoke($"training fusion layer: {EnsembleKcatFusion.Name} " &
                             $"features={m_features.ScaledFeatures(0).Length} " &
                             $"targets={KcatTargetIndex.Count} " &
                             $"samples={m_features.ScaledFeatures.Length}")

            Call Fusion.Fit(m_features.ScaledFeatures, m_features.Targets)

            Call log?.Invoke($"fusion layer fitted: {Fusion}")

            For Each warning As String In Fusion.Warnings
                Call log?.Invoke("fusion warning: " & warning)
            Next

            Dim predictions As KcatPrediction() = Fusion.PredictBatch(m_features.ScaledFeatures)
            Dim metrics As KcatMetric() = KcatEvaluation.Evaluate(predictions, m_features.Targets)
            Dim direction As KcatClassificationMetric = KcatEvaluation.EvaluateDirection(predictions, m_features.Targets)
            Dim ec As KcatEcMetric = KcatEvaluation.EvaluateEc(predictions, m_features.Targets)

            Return New KcatTrainingReport With {
                .SampleCount = m_features.SampleCount,
                .Skipped = m_features.Skipped,
                .MissingProducts = m_features.MissingProducts,
                .Backend = EnsembleKcatFusion.Name,
                .EnzymeEmbeddingSize = Options.ProteinBranch.EmbeddingSize,
                .SubstrateEmbeddingSize = Options.MoleculeBranch.EmbeddingSize,
                .ProductEmbeddingSize = Options.ProductBranch.EmbeddingSize,
                .EnzymeLoss = m_features.EnzymeLoss,
                .SubstrateLoss = m_features.SubstrateLoss,
                .ProductLoss = m_features.ProductLoss,
                .Metrics = metrics,
                .DirectionMetric = direction,
                .EcMetric = ec,
                .Warnings = Fusion.Warnings,
                .Options = Options.DeepClone()
            }
        End Function

        ''' <summary>
        ''' 对一条「酶序列 + 底物 SMILES + 产物 SMILES」输入进行预测。
        ''' </summary>
        ''' <param name="sequence">酶的氨基酸序列。</param>
        ''' <param name="smiles">底物 SMILES 结构式。</param>
        ''' <param name="productSmiles">产物 SMILES 结构式；为空时使用全零图像。</param>
        ''' <param name="proteinId">可选的酶标识，仅用于结果标注。</param>
        ''' <returns>已还原到原始量纲的预测结果。</returns>
        Public Function Predict(sequence As String, smiles As String,
                                Optional productSmiles As String = Nothing,
                                Optional proteinId As String = Nothing) As KcatPrediction
            If Not IsTrained Then
                Throw New InvalidOperationException("模型尚未训练或装载，无法预测")
            End If

            Dim vector As Double() = embedAndScale(sequence, smiles, productSmiles)
            Dim prediction As KcatPrediction = Fusion.Predict(vector)

            prediction.ProteinId = proteinId
            prediction.Smiles = smiles
            prediction.ProductSmiles = productSmiles

            Return prediction
        End Function

        ''' <summary>对一批样本进行预测。</summary>
        ''' <param name="samples">待预测样本；样本的标签字段会被忽略。</param>
        ''' <returns>与输入顺序一致的预测结果。</returns>
        Public Function PredictBatch(samples As IEnumerable(Of KcatSample)) As KcatPrediction()
            Dim result As New List(Of KcatPrediction)

            For Each sample As KcatSample In samples
                Call result.Add(Predict(sample.Sequence, sample.Smiles, sample.ProductSmiles, sample.ProteinId))
            Next

            Return result.ToArray()
        End Function

        ''' <summary>
        ''' 获取拼接之后的原始嵌入向量（未标准化），可用于下游的特征分析。
        ''' </summary>
        ''' <param name="sequence">酶的氨基酸序列。</param>
        ''' <param name="smiles">底物 SMILES 结构式。</param>
        ''' <param name="productSmiles">产物 SMILES 结构式。</param>
        ''' <returns>长度为三路嵌入维度之和的向量。</returns>
        Public Function Embed(sequence As String, smiles As String, Optional productSmiles As String = Nothing) As Double()
            If Not IsTrained Then
                Throw New InvalidOperationException("模型尚未训练或装载，无法提取嵌入")
            End If

            Dim enzyme As Double() = EnzymeBranch.Encode(ProteinEncoder.Encode(sequence))
            Dim parsed As Boolean
            Dim substrate As Double() = SubstrateBranch.Encode(SubstrateEncoder.EncodeOrZeros(smiles, parsed))
            Dim product As Double() = ProductBranch.Encode(ProductEncoder.EncodeOrZeros(productSmiles, parsed))

            Return enzyme.Concat(substrate).Concat(product).ToArray()
        End Function

        ''' <summary>把模型保存到目录。</summary>
        ''' <param name="directory">模型目录，不存在时会被创建。</param>
        Public Sub SaveModel(directory As String)
            If Not IsTrained Then
                Throw New InvalidOperationException("模型尚未训练，无法保存")
            End If

            Call IO.Directory.CreateDirectory(directory)

            Dim manifest As New KcatModelManifest With {
                .Fusion = EnsembleKcatFusion.Name,
                .TargetCount = KcatTargetIndex.Count,
                .ContinuousCount = KcatTargetIndex.ContinuousCount,
                .EcCount = KcatTargetIndex.EcCount,
                .Branches = New String() {"enzyme", "substrate", "product"},
                .BranchFiles = New String() {"enzyme.cnn", "substrate.cnn", "product.cnn"},
                .EmbeddingSizes = New Integer() {
                    Options.ProteinBranch.EmbeddingSize,
                    Options.MoleculeBranch.EmbeddingSize,
                    Options.ProductBranch.EmbeddingSize
                },
                .FeatureCount = Scaler.Dimension,
                .HasDirectionModel = Fusion.DirectionModel IsNot Nothing,
                .HasEcModel = Fusion.EcModel IsNot Nothing,
                .DirectionConstant = Fusion.DirectionConstant,
                .CreatedAt = DateTime.UtcNow.ToString("o")
            }

            Call KcatModelText.Save(Path.Combine(directory, "options.txt"), Options)
            Call KcatModelText.Save(Path.Combine(directory, "manifest.txt"), manifest)
            Call KcatModelText.Save(Path.Combine(directory, "targets.txt"), Encoder)
            Call KcatModelText.Save(Path.Combine(directory, "scaler.txt"), Scaler)

            Call EnzymeBranch.Save(Path.Combine(directory, "enzyme.cnn"))
            Call SubstrateBranch.Save(Path.Combine(directory, "substrate.cnn"))
            Call ProductBranch.Save(Path.Combine(directory, "product.cnn"))
            Call Fusion.Save(directory)
        End Sub

        ''' <summary>从目录装载模型。</summary>
        ''' <param name="directory">模型目录。</param>
        Public Sub LoadModel(directory As String)
            Dim optionsPath As String = Path.Combine(directory, "options.txt")

            If Not File.Exists(optionsPath) Then
                Throw New FileNotFoundException("找不到模型配置文件", optionsPath)
            End If

            Me.Options = KcatModelText.Load(Of KcatOptions)(optionsPath)

            Dim manifestPath As String = Path.Combine(directory, "manifest.txt")

            If Not File.Exists(manifestPath) Then
                Throw New FileNotFoundException("找不到模型清单文件", manifestPath)
            End If

            Dim manifest As KcatModelManifest = KcatModelText.Load(Of KcatModelManifest)(manifestPath)
            Dim [error] As String = Nothing

            If Not manifest.Validate([error]) Then
                Throw New InvalidDataException($"模型清单校验失败：{[error]}")
            End If

            Dim targetsPath As String = Path.Combine(directory, "targets.txt")

            If Not File.Exists(targetsPath) Then
                Throw New FileNotFoundException("找不到目标编解码参数", targetsPath)
            End If

            Me.Encoder = KcatModelText.Load(Of KcatTargetEncoder)(targetsPath)
            Me.Options.Transform = Encoder.Continuous

            Dim scalerPath As String = Path.Combine(directory, "scaler.txt")

            If Not File.Exists(scalerPath) Then
                Throw New FileNotFoundException("找不到特征标准化参数", scalerPath)
            End If

            Me.Scaler = KcatModelText.Load(Of FeatureScaler)(scalerPath)

            Call resetEncoders()

            ' 分支的输入尺寸必须与清单记录的嵌入维度一致，否则装载后的特征空间会错位
            Call assertBranchShape("enzyme", EnzymeBranch, manifest.EmbeddingSizes(0))
            Call assertBranchShape("substrate", SubstrateBranch, manifest.EmbeddingSizes(1))
            Call assertBranchShape("product", ProductBranch, manifest.EmbeddingSizes(2))

            For Each fileName As String In manifest.BranchFiles
                Dim branchPath As String = Path.Combine(directory, fileName)

                If Not File.Exists(branchPath) Then
                    Throw New FileNotFoundException($"找不到卷积分支模型文件：{branchPath}", branchPath)
                End If
            Next

            Call EnzymeBranch.Load(Path.Combine(directory, "enzyme.cnn"))
            Call SubstrateBranch.Load(Path.Combine(directory, "substrate.cnn"))
            Call ProductBranch.Load(Path.Combine(directory, "product.cnn"))

            Me.Fusion = New EnsembleKcatFusion(Encoder, Options.Ensemble)

            Call Fusion.Load(directory, Encoder, Options.Ensemble,
                             expectDirection:=manifest.HasDirectionModel,
                             expectEc:=manifest.HasEcModel,
                             directionConstant:=manifest.DirectionConstant)

            If manifest.FeatureCount > 0 AndAlso Scaler.Dimension <> manifest.FeatureCount Then
                Throw New InvalidDataException(
                    $"特征维度与清单不一致：清单 {manifest.FeatureCount}，标准化器 {Scaler.Dimension}")
            End If
        End Sub

        ''' <summary>按当前配置重建编码器与未训练的卷积分支。</summary>
        Private Sub resetEncoders()
            ProteinEncoder = New ProteinGridEncoder(Options.Protein)
            SubstrateEncoder = New MoleculeGridEncoder(Options.Molecule)
            ProductEncoder = New MoleculeGridEncoder(Options.Product)

            EnzymeBranch = New CnnBranch("enzyme",
                                         Options.Protein.GridSize,
                                         Options.Protein.GridSize,
                                         Options.Protein.ChannelCount,
                                         Options.ProteinBranch)

            SubstrateBranch = New CnnBranch("substrate",
                                            Options.Molecule.GridSize,
                                            Options.Molecule.GridSize,
                                            Options.Molecule.ChannelCount,
                                            Options.MoleculeBranch)

            ProductBranch = New CnnBranch("product",
                                          Options.Product.GridSize,
                                          Options.Product.GridSize,
                                          Options.Product.ChannelCount,
                                          Options.ProductBranch)
        End Sub

        Private Shared Sub assertBranchShape(name As String, branch As CnnBranch, expected As Integer)
            If expected > 0 AndAlso branch.EmbeddingSize <> expected Then
                Throw New InvalidDataException(
                    $"分支 {name} 的嵌入维度与清单不一致：清单 {expected}，配置 {branch.EmbeddingSize}")
            End If
        End Sub

        Private Function embedAndScale(sequence As String, smiles As String, productSmiles As String) As Double()
            Return Scaler.Transform(Embed(sequence, smiles, productSmiles))
        End Function

        ''' <summary>把三路嵌入按顺序横向拼接。</summary>
        Private Shared Function concat(parts As Double()()(), sizes As Integer()) As Double()()
            Dim count As Integer = parts(0).Length
            Dim width As Integer = sizes.Sum()
            Dim result As Double()() = New Double(count - 1)() {}

            For i As Integer = 0 To count - 1
                Dim row As Double() = New Double(width - 1) {}
                Dim offset As Integer = 0

                For p As Integer = 0 To parts.Length - 1
                    Array.Copy(parts(p)(i), 0, row, offset, Math.Min(sizes(p), parts(p)(i).Length))
                    offset += sizes(p)
                Next

                result(i) = row
            Next

            Return result
        End Function

        ''' <summary>按三路嵌入维度构造 <see cref="FeatureScaler"/> 的分块定义。</summary>
        Private Shared Function buildBlocks(sizes As Integer()) As Integer()()
            Dim blocks As Integer()() = New Integer(sizes.Length - 1)() {}
            Dim offset As Integer = 0

            For i As Integer = 0 To sizes.Length - 1
                blocks(i) = New Integer() {offset, sizes(i)}
                offset += sizes(i)
            Next

            Return blocks
        End Function

    End Class

    ''' <summary>
    ''' 分支特征抽取的结果：包含三路卷积的嵌入、拼接后的特征以及目标矩阵。
    ''' </summary>
    Public Class KcatFeatureSet

        ''' <summary>参与特征抽取的样本数量。</summary>
        Public Property SampleCount As Integer

        ''' <summary>被跳过的无效样本数量。</summary>
        Public Property Skipped As Integer

        ''' <summary>产物 SMILES 缺失（使用零图像）的样本数量。</summary>
        Public Property MissingProducts As Integer

        ''' <summary>参与特征抽取的样本。</summary>
        Public Property Samples As KcatSample()

        ''' <summary>酶分支的嵌入矩阵，形状为 [样本数, 酶嵌入维度]。</summary>
        Public Property EnzymeEmbedding As Double()()

        ''' <summary>底物分支的嵌入矩阵，形状为 [样本数, 底物嵌入维度]。</summary>
        Public Property SubstrateEmbedding As Double()()

        ''' <summary>产物分支的嵌入矩阵，形状为 [样本数, 产物嵌入维度]。</summary>
        Public Property ProductEmbedding As Double()()

        ''' <summary>拼接之后的原始特征矩阵（未标准化）。</summary>
        Public Property Features As Double()()

        ''' <summary>标准化之后的拼接特征矩阵。</summary>
        Public Property ScaledFeatures As Double()()

        ''' <summary>原始量纲的目标矩阵，形状为 [样本数, 11]。</summary>
        Public Property Targets As Double()()

        ''' <summary>CNN 辅助头训练空间下的目标矩阵，形状为 [样本数, 11]。</summary>
        Public Property EncodedTargets As Double()()

        ''' <summary>酶分支每一轮的损失。</summary>
        Public Property EnzymeLoss As Double()

        ''' <summary>底物分支每一轮的损失。</summary>
        Public Property SubstrateLoss As Double()

        ''' <summary>产物分支每一轮的损失。</summary>
        Public Property ProductLoss As Double()

        ''' <summary>返回特征维度的描述文本。</summary>
        ''' <returns>包含三路嵌入维度与拼接维度的文本。</returns>
        Public Overrides Function ToString() As String
            Dim sizeOf As Func(Of Double()(), Integer) = Function(m) If(m IsNot Nothing AndAlso m.Length > 0, m(0).Length, 0)

            Dim enzyme As Integer = sizeOf(EnzymeEmbedding)
            Dim substrate As Integer = sizeOf(SubstrateEmbedding)
            Dim product As Integer = sizeOf(ProductEmbedding)

            Return $"features n={SampleCount} enzyme={enzyme} substrate={substrate} product={product} " &
                   $"concat={enzyme + substrate + product}"
        End Function

    End Class

    ''' <summary>
    ''' 酶催化反应模型的训练报告。
    ''' </summary>
    Public Class KcatTrainingReport

        ''' <summary>参与训练的有效样本数量。</summary>
        Public Property SampleCount As Integer

        ''' <summary>被跳过的无效样本数量。</summary>
        Public Property Skipped As Integer

        ''' <summary>产物 SMILES 缺失（使用零图像）的样本数量。</summary>
        Public Property MissingProducts As Integer

        ''' <summary>融合层名称。</summary>
        Public Property Backend As String

        ''' <summary>酶嵌入的维度。</summary>
        Public Property EnzymeEmbeddingSize As Integer

        ''' <summary>底物嵌入的维度。</summary>
        Public Property SubstrateEmbeddingSize As Integer

        ''' <summary>产物嵌入的维度。</summary>
        Public Property ProductEmbeddingSize As Integer

        ''' <summary>酶分支每一轮的损失。</summary>
        Public Property EnzymeLoss As Double()

        ''' <summary>底物分支每一轮的损失。</summary>
        Public Property SubstrateLoss As Double()

        ''' <summary>产物分支每一轮的损失。</summary>
        Public Property ProductLoss As Double()

        ''' <summary>训练集上三个连续目标的指标。</summary>
        Public Property Metrics As KcatMetric()

        ''' <summary>训练集上的反应方向分类指标。</summary>
        Public Property DirectionMetric As KcatClassificationMetric

        ''' <summary>训练集上的 EC 一级分类指标。</summary>
        Public Property EcMetric As KcatEcMetric

        ''' <summary>融合层给出的数据质量与降级告警。</summary>
        Public Property Warnings As String()

        ''' <summary>训练所用的完整配置快照。</summary>
        Public Property Options As KcatOptions

        ''' <summary>训练集上三个连续目标 R² 的平均值。</summary>
        Public ReadOnly Property MeanR2 As Double
            Get
                Return KcatEvaluation.MeanR2(Metrics)
            End Get
        End Property

        ''' <summary>把训练报告渲染为多行文本。</summary>
        ''' <returns>包含样本数量、损失终值与各类指标的文本。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"backend      : {Backend}")
            Call sb.AppendLine($"samples      : {SampleCount} (skipped {Skipped}, no product {MissingProducts})")
            Call sb.AppendLine($"embedding    : enzyme={EnzymeEmbeddingSize}, substrate={SubstrateEmbeddingSize}, " &
                               $"product={ProductEmbeddingSize}, " &
                               $"concat={EnzymeEmbeddingSize + SubstrateEmbeddingSize + ProductEmbeddingSize}")

            Call appendLoss(sb, "enzyme loss  ", EnzymeLoss)
            Call appendLoss(sb, "substrate los", SubstrateLoss)
            Call appendLoss(sb, "product loss ", ProductLoss)

            Call sb.AppendLine("training set metrics:")
            Call sb.Append(KcatEvaluation.FormatTable(Metrics))

            If DirectionMetric IsNot Nothing Then
                Call sb.AppendLine(DirectionMetric.ToString())
            End If
            If EcMetric IsNot Nothing Then
                Call sb.AppendLine(EcMetric.ToString())
            End If

            If Warnings IsNot Nothing AndAlso Warnings.Length > 0 Then
                Call sb.AppendLine("warnings:")

                For Each warning As String In Warnings
                    Call sb.AppendLine("  - " & warning)
                Next
            End If

            Return sb.ToString()
        End Function

        Private Shared Sub appendLoss(sb As StringBuilder, label As String, history As Double())
            If history IsNot Nothing AndAlso history.Length > 0 Then
                Call sb.AppendLine($"{label} : {history(0):G5} -> {history(history.Length - 1):G5}")
            End If
        End Sub

        ''' <summary>返回训练报告的摘要文本。</summary>
        ''' <returns>包含后端与平均 R² 的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Backend} samples={SampleCount} meanR2={MeanR2:F4}"
        End Function

    End Class

End Namespace
