Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Kcat

    ''' <summary>
    ''' 酶催化常数 kcat 的融合预测模型：蛋白分支与代谢物分支各自用 2D CNN 提取特征，
    ''' 拼接之后由 MLP 或 XGBoost 融合回归输出 kcat、Vmax、Km。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 训练采用二阶段后期融合：先让两个卷积分支各自回归三个目标（得到与动力学相关的局部模式），
    ''' 再把分支的嵌入层激活拼接起来训练融合头。这样既绕开了现有 CNN 实现不支持多输入图结构的限制，
    ''' 又能让两路特征在同一个目标空间里对齐。
    ''' </para>
    ''' <para>
    ''' 特征拼接的顺序固定为「蛋白嵌入在前、代谢物嵌入在后」，与 <see cref="FeatureScaler"/> 的分块标准化
    ''' 以及模型持久化保持一致；模型目录内保存了目标变换参数与标准化参数，装载后可直接用于预测。
    ''' </para>
    ''' </remarks>
    Public Class KcatFusionModel

        ''' <summary>模型配置。</summary>
        Public Property Options As KcatOptions

        ''' <summary>蛋白序列编码器。</summary>
        Public Property ProteinEncoder As ProteinGridEncoder

        ''' <summary>代谢物结构编码器。</summary>
        Public Property MoleculeEncoder As MoleculeGridEncoder

        ''' <summary>蛋白卷积分支。</summary>
        Public Property ProteinBranch As CnnBranch

        ''' <summary>代谢物卷积分支。</summary>
        Public Property MoleculeBranch As CnnBranch

        ''' <summary>融合回归头。</summary>
        Public Property Fusion As IKcatFusion

        ''' <summary>目标值的变换参数。</summary>
        Public Property Transform As KcatTargetTransform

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
                Return ProteinBranch IsNot Nothing AndAlso
                       MoleculeBranch IsNot Nothing AndAlso
                       Fusion IsNot Nothing AndAlso Fusion.IsFitted AndAlso
                       Transform IsNot Nothing AndAlso Scaler IsNot Nothing
            End Get
        End Property

        ''' <summary>创建模型实例；未指定参数时使用默认配置。</summary>
        ''' <param name="options">整体配置。</param>
        Public Sub New(Optional options As KcatOptions = Nothing)
            Me.Options = If(options, New KcatOptions())

            Call resetEncoders()
        End Sub

        ''' <summary>
        ''' 端到端训练：编码 → 分支训练 → 嵌入抽取 → 融合头训练。
        ''' </summary>
        ''' <param name="samples">训练样本集合。</param>
        ''' <param name="log">可选的训练日志回调。</param>
        ''' <returns>训练报告，包含损失曲线与训练集指标。</returns>
        Public Function Train(samples As IEnumerable(Of KcatSample), Optional log As Action(Of String) = Nothing) As KcatTrainingReport
            Call PrepareFeatures(samples, log)

            Return FitFusion(log)
        End Function

        ''' <summary>
        ''' 第一阶段：编码全部样本、训练两个卷积分支并抽取拼接特征。
        ''' </summary>
        ''' <remarks>
        ''' 该步骤与融合后端无关，因此可以先执行一次，再分别用 MLP 与 XGBoost 训练融合头做对比，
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
            Dim molecules As Double()() = New Double(valid.Count - 1)() {}
            Dim targets As Double()() = New Double(valid.Count - 1)() {}

            For i As Integer = 0 To valid.Count - 1
                proteins(i) = ProteinEncoder.Encode(valid(i).Sequence)
                molecules(i) = MoleculeEncoder.Encode(valid(i).Smiles)
                targets(i) = valid(i).TargetVector()
            Next

            ' 1) 拟合目标变换：kcat/Km 取对数，全部目标再 z-score
            Dim transform As KcatTargetTransform = If(Options.Transform, KcatTargetTransform.CreateDefault())

            Call transform.Fit(targets)

            Me.Transform = transform
            Me.Options.Transform = transform

            Dim normalized As Double()() = transform.Transform(targets)

            ' 2) 分别训练两个卷积分支
            Call log?.Invoke($"training protein branch: {ProteinBranch}")

            Dim proteinLoss As Double() = ProteinBranch.Train(proteins, normalized, Options.Seed, log)

            Call log?.Invoke($"training molecule branch: {MoleculeBranch}")

            Dim moleculeLoss As Double() = MoleculeBranch.Train(molecules, normalized, Options.Seed + 1, log)

            ' 3) 抽取嵌入并拼接
            Call log?.Invoke("extracting branch embeddings")

            Dim proteinEmbedding As Double()() = ProteinBranch.EncodeBatch(proteins)
            Dim moleculeEmbedding As Double()() = MoleculeBranch.EncodeBatch(molecules)
            Dim proteinSize As Integer = Options.ProteinBranch.EmbeddingSize
            Dim moleculeSize As Integer = Options.MoleculeBranch.EmbeddingSize
            Dim features As Double()() = concat(proteinEmbedding, moleculeEmbedding, proteinSize, moleculeSize)

            ' 4) 分块标准化
            Dim scaler As New FeatureScaler()

            Call scaler.Fit(features, New Integer()() {
                New Integer() {0, proteinSize},
                New Integer() {proteinSize, moleculeSize}
            })

            Me.Scaler = scaler

            Dim featureSet As New KcatFeatureSet With {
                .SampleCount = valid.Count,
                .Skipped = skipped,
                .Samples = valid.ToArray(),
                .ProteinEmbedding = proteinEmbedding,
                .MoleculeEmbedding = moleculeEmbedding,
                .Features = features,
                .ScaledFeatures = scaler.Transform(features),
                .Targets = targets,
                .NormalizedTargets = normalized,
                .ProteinLoss = proteinLoss,
                .MoleculeLoss = moleculeLoss
            }

            m_features = featureSet

            Return featureSet
        End Function

        ''' <summary>
        ''' 第二阶段：用当前 <see cref="KcatOptions.Fusion"/> 配置训练融合头。
        ''' </summary>
        ''' <param name="log">可选的训练日志回调。</param>
        ''' <returns>训练报告，包含损失曲线与训练集指标。</returns>
        Public Function FitFusion(Optional log As Action(Of String) = Nothing) As KcatTrainingReport
            If lastFeatures Is Nothing Then
                Throw New InvalidOperationException("请先调用 PrepareFeatures 抽取分支特征")
            End If

            Me.Fusion = createFusion(Options.Fusion.Backend, Options.Fusion)

            Call log?.Invoke($"training fusion head: {Fusion.Name}")

            Call Fusion.Fit(lastFeatures.ScaledFeatures, lastFeatures.NormalizedTargets)

            Dim predicted As Double()() = Transform.Inverse(Fusion.Predict(lastFeatures.ScaledFeatures))
            Dim metrics As KcatMetric() = KcatEvaluation.Evaluate(predicted, lastFeatures.Targets)

            Return New KcatTrainingReport With {
                .SampleCount = lastFeatures.SampleCount,
                .Skipped = lastFeatures.Skipped,
                .Backend = Fusion.Name,
                .ProteinEmbeddingSize = Options.ProteinBranch.EmbeddingSize,
                .MoleculeEmbeddingSize = Options.MoleculeBranch.EmbeddingSize,
                .ProteinLoss = lastFeatures.ProteinLoss,
                .MoleculeLoss = lastFeatures.MoleculeLoss,
                .FusionLoss = If(TypeOf Fusion Is MlpFusion, DirectCast(Fusion, MlpFusion).LossHistory, New Double() {}),
                .Metrics = metrics,
                .Options = Options.DeepClone()
            }
        End Function

        ''' <summary>
        ''' 对一条「蛋白质序列 + 代谢物 SMILES」输入进行预测。
        ''' </summary>
        ''' <param name="sequence">蛋白质氨基酸序列。</param>
        ''' <param name="smiles">代谢物 SMILES 结构式。</param>
        ''' <param name="proteinId">可选的蛋白质标识，仅用于结果标注。</param>
        ''' <returns>已还原到原始量纲的预测结果。</returns>
        Public Function Predict(sequence As String, smiles As String, Optional proteinId As String = Nothing) As KcatPrediction
            If Not IsTrained Then
                Throw New InvalidOperationException("模型尚未训练或装载，无法预测")
            End If

            Dim vector As Double() = embedAndScale(sequence, smiles)
            Dim predicted As Double()() = Fusion.Predict(New Double()() {vector})
            Dim raw As Double() = Transform.Inverse(predicted(0))

            Return New KcatPrediction With {
                .ProteinId = proteinId,
                .Smiles = smiles,
                .Kcat = raw(KcatTargetIndex.KCAT),
                .Vmax = raw(KcatTargetIndex.VMAX),
                .Km = raw(KcatTargetIndex.KM)
            }
        End Function

        ''' <summary>对一批样本进行预测。</summary>
        ''' <param name="samples">待预测样本；样本的标签字段会被忽略。</param>
        ''' <returns>与输入顺序一致的预测结果。</returns>
        Public Function PredictBatch(samples As IEnumerable(Of KcatSample)) As KcatPrediction()
            Dim result As New List(Of KcatPrediction)

            For Each sample As KcatSample In samples
                Call result.Add(Predict(sample.Sequence, sample.Smiles, sample.ProteinId))
            Next

            Return result.ToArray()
        End Function

        ''' <summary>
        ''' 获取拼接之后的原始嵌入向量（未标准化），可用于下游的特征分析。
        ''' </summary>
        ''' <param name="sequence">蛋白质氨基酸序列。</param>
        ''' <param name="smiles">代谢物 SMILES 结构式。</param>
        ''' <returns>长度为蛋白嵌入维度加上代谢物嵌入维度的向量。</returns>
        Public Function Embed(sequence As String, smiles As String) As Double()
            If Not IsTrained Then
                Throw New InvalidOperationException("模型尚未训练或装载，无法提取嵌入")
            End If

            Dim protein As Double() = ProteinBranch.Encode(ProteinEncoder.Encode(sequence))
            Dim molecule As Double() = MoleculeBranch.Encode(MoleculeEncoder.Encode(smiles))

            Return protein.Concat(molecule).ToArray()
        End Function

        ''' <summary>把模型保存到目录。</summary>
        ''' <param name="directory">模型目录，不存在时会被创建。</param>
        Public Sub SaveModel(directory As String)
            If Not IsTrained Then
                Throw New InvalidOperationException("模型尚未训练，无法保存")
            End If

            Call IO.Directory.CreateDirectory(directory)

            Call KcatModelText.Save(Path.Combine(directory, "options.txt"), Options)
            Call KcatModelText.Save(Path.Combine(directory, "transform.txt"), Transform)
            Call KcatModelText.Save(Path.Combine(directory, "scaler.txt"), Scaler)

            Call File.WriteAllText(Path.Combine(directory, "manifest.txt"),
                                   $"backend={Options.Fusion.Backend}{vbCrLf}fusion={Fusion.Name}{vbCrLf}",
                                   Encoding.UTF8)

            Call ProteinBranch.Save(Path.Combine(directory, "protein.cnn"))
            Call MoleculeBranch.Save(Path.Combine(directory, "molecule.cnn"))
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

            Dim transformPath As String = Path.Combine(directory, "transform.txt")

            Me.Transform = If(File.Exists(transformPath),
                              KcatModelText.Load(Of KcatTargetTransform)(transformPath),
                              If(Options.Transform, KcatTargetTransform.CreateDefault()))

            Me.Options.Transform = Transform

            Dim scalerPath As String = Path.Combine(directory, "scaler.txt")

            If Not File.Exists(scalerPath) Then
                Throw New FileNotFoundException("找不到特征标准化参数", scalerPath)
            End If

            Me.Scaler = KcatModelText.Load(Of FeatureScaler)(scalerPath)

            Call resetEncoders()

            Call ProteinBranch.Load(Path.Combine(directory, "protein.cnn"))
            Call MoleculeBranch.Load(Path.Combine(directory, "molecule.cnn"))

            Me.Fusion = createFusion(Options.Fusion.Backend, Options.Fusion)

            Call Fusion.Load(directory)
        End Sub

        ''' <summary>按当前配置重建编码器与未训练的卷积分支。</summary>
        Private Sub resetEncoders()
            ProteinEncoder = New ProteinGridEncoder(Options.Protein)
            MoleculeEncoder = New MoleculeGridEncoder(Options.Molecule)

            ProteinBranch = New CnnBranch("protein",
                                          Options.Protein.GridSize,
                                          Options.Protein.GridSize,
                                          Options.Protein.ChannelCount,
                                          Options.ProteinBranch)

            MoleculeBranch = New CnnBranch("molecule",
                                           Options.Molecule.GridSize,
                                           Options.Molecule.GridSize,
                                           Options.Molecule.ChannelCount,
                                           Options.MoleculeBranch)
        End Sub

        Private Function embedAndScale(sequence As String, smiles As String) As Double()
            Return Scaler.Transform(Embed(sequence, smiles))
        End Function

        Private Shared Function concat(protein As Double()(), molecule As Double()(),
                                       proteinSize As Integer, moleculeSize As Integer) As Double()()
            Dim result As Double()() = New Double(protein.Length - 1)() {}

            For i As Integer = 0 To protein.Length - 1
                Dim row As Double() = New Double(proteinSize + moleculeSize - 1) {}

                Array.Copy(protein(i), 0, row, 0, Math.Min(proteinSize, protein(i).Length))
                Array.Copy(molecule(i), 0, row, proteinSize, Math.Min(moleculeSize, molecule(i).Length))

                result(i) = row
            Next

            Return result
        End Function

        Private Shared Function createFusion(backend As KcatFusionBackend, options As FusionOptions) As IKcatFusion
            Select Case backend
                Case KcatFusionBackend.MLP
                    Return New MlpFusion(options)
                Case KcatFusionBackend.XGBoost
                    Return New XGBoostFusion(options)
                Case Else
                    Throw New NotSupportedException($"不支持的融合后端：{backend}")
            End Select
        End Function

    End Class

    ''' <summary>
    ''' 分支特征抽取的结果：包含两个卷积分支的嵌入、拼接后的特征以及目标矩阵。
    ''' </summary>
    Public Class KcatFeatureSet

        ''' <summary>参与特征抽取的样本数量。</summary>
        Public Property SampleCount As Integer

        ''' <summary>被跳过的无效样本数量。</summary>
        Public Property Skipped As Integer

        ''' <summary>参与特征抽取的样本。</summary>
        Public Property Samples As KcatSample()

        ''' <summary>蛋白分支的嵌入矩阵，形状为 [样本数, 蛋白嵌入维度]。</summary>
        Public Property ProteinEmbedding As Double()()

        ''' <summary>代谢物分支的嵌入矩阵，形状为 [样本数, 代谢物嵌入维度]。</summary>
        Public Property MoleculeEmbedding As Double()()

        ''' <summary>拼接之后的原始特征矩阵（未标准化）。</summary>
        Public Property Features As Double()()

        ''' <summary>标准化之后的拼接特征矩阵。</summary>
        Public Property ScaledFeatures As Double()()

        ''' <summary>原始量纲的目标矩阵，形状为 [样本数, 3]。</summary>
        Public Property Targets As Double()()

        ''' <summary>目标变换空间下的标签矩阵，形状为 [样本数, 3]。</summary>
        Public Property NormalizedTargets As Double()()

        ''' <summary>蛋白分支每一轮的损失。</summary>
        Public Property ProteinLoss As Double()

        ''' <summary>代谢物分支每一轮的损失。</summary>
        Public Property MoleculeLoss As Double()

        ''' <summary>返回特征维度的描述文本。</summary>
        ''' <returns>包含两路嵌入维度与拼接维度的文本。</returns>
        Public Overrides Function ToString() As String
            Dim proteinSize As Integer = If(ProteinEmbedding IsNot Nothing AndAlso ProteinEmbedding.Length > 0,
                                            ProteinEmbedding(0).Length, 0)
            Dim moleculeSize As Integer = If(MoleculeEmbedding IsNot Nothing AndAlso MoleculeEmbedding.Length > 0,
                                             MoleculeEmbedding(0).Length, 0)

            Return $"features n={SampleCount} protein={proteinSize} molecule={moleculeSize} concat={proteinSize + moleculeSize}"
        End Function

    End Class

    ''' <summary>
    ''' kcat 融合模型的训练报告。
    ''' </summary>
    Public Class KcatTrainingReport

        ''' <summary>参与训练的有效样本数量。</summary>
        Public Property SampleCount As Integer

        ''' <summary>被跳过的无效样本数量。</summary>
        Public Property Skipped As Integer

        ''' <summary>融合后端名称。</summary>
        Public Property Backend As String

        ''' <summary>蛋白嵌入的维度。</summary>
        Public Property ProteinEmbeddingSize As Integer

        ''' <summary>代谢物嵌入的维度。</summary>
        Public Property MoleculeEmbeddingSize As Integer

        ''' <summary>蛋白分支每一轮的损失。</summary>
        Public Property ProteinLoss As Double()

        ''' <summary>代谢物分支每一轮的损失。</summary>
        Public Property MoleculeLoss As Double()

        ''' <summary>融合头每一轮的损失（XGBoost 后端为空数组）。</summary>
        Public Property FusionLoss As Double()

        ''' <summary>训练集上的三项指标。</summary>
        Public Property Metrics As KcatMetric()

        ''' <summary>训练所用的完整配置快照。</summary>
        Public Property Options As KcatOptions

        ''' <summary>训练集上三个目标 R² 的平均值。</summary>
        Public ReadOnly Property MeanR2 As Double
            Get
                Return KcatEvaluation.MeanR2(Metrics)
            End Get
        End Property

        ''' <summary>把训练报告渲染为多行文本。</summary>
        ''' <returns>包含样本数量、损失终值与指标的文本。</returns>
        Public Function FormatSummary() As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"backend      : {Backend}")
            Call sb.AppendLine($"samples      : {SampleCount} (skipped {Skipped})")
            Call sb.AppendLine($"embedding    : protein={ProteinEmbeddingSize}, molecule={MoleculeEmbeddingSize}, concat={ProteinEmbeddingSize + MoleculeEmbeddingSize}")

            If ProteinLoss IsNot Nothing AndAlso ProteinLoss.Length > 0 Then
                Call sb.AppendLine($"protein loss : {ProteinLoss(0):G5} -> {ProteinLoss(ProteinLoss.Length - 1):G5}")
            End If

            If MoleculeLoss IsNot Nothing AndAlso MoleculeLoss.Length > 0 Then
                Call sb.AppendLine($"molecule loss: {MoleculeLoss(0):G5} -> {MoleculeLoss(MoleculeLoss.Length - 1):G5}")
            End If

            If FusionLoss IsNot Nothing AndAlso FusionLoss.Length > 0 Then
                Call sb.AppendLine($"fusion loss  : {FusionLoss(0):G5} -> {FusionLoss(FusionLoss.Length - 1):G5}")
            End If

            Call sb.AppendLine("training set metrics:")
            Call sb.Append(KcatEvaluation.FormatTable(Metrics))

            Return sb.ToString()
        End Function

        ''' <summary>返回训练报告的摘要文本。</summary>
        ''' <returns>包含后端与平均 R² 的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Backend} samples={SampleCount} meanR2={MeanR2:F4}"
        End Function

    End Class

End Namespace
