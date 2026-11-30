Imports System.IO
Imports System.Linq
Imports Ens = Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports EnsStore = Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.Persistence

Namespace Kcat

    ''' <summary>
    ''' 基于集成学习（Ensemble）的融合层：三路 CNN 嵌入拼接之后，由 5 个集成模型共同给出
    ''' 酶催化反应的完整预测（kcat / Vmax / Km 回归、反应方向二分类、EC 一级分类 7 分类）。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 集成模块的 <c>IRegressor.Predict</c> 与 <c>IClassifier</c> 都是单输出契约，因此回归端
    ''' 必须「按目标拆模型」：kcat / Vmax / Km 各训练一个 <see cref="Ens.VotingRegressor"/>，
    ''' 每个投票器内部是随机森林 + XGBoost + SVR 的加权平均。
    ''' </para>
    ''' <para>
    ''' 分类端的选择受基学习器能力限制：<c>LogisticClassifierLearner</c> 与
    ''' <c>XGBoostClassifierLearner</c> 只支持二分类，因此反应方向使用这两者，
    ''' 而 7 类的 EC 一级分类必须使用支持多类的 SVM 与朴素贝叶斯。
    ''' </para>
    ''' <para>
    ''' 持久化：五个子模型各自写成一个 <c>EnsembleModelStore</c> 模型包
    ''' （<c>fusion/kcat</c>、<c>fusion/vmax</c>、<c>fusion/km</c>、<c>fusion/direction</c>、<c>fusion/ec</c>），
    ''' 装载过程是零重训的。
    ''' </para>
    ''' </remarks>
    Public Class EnsembleKcatFusion

        ''' <summary>融合方式的标识，写入模型清单用于快速识别。</summary>
        Public Const Name As String = "ensemble-voting"

        ''' <summary>回归目标的子目录名称，顺序与 <see cref="KcatTargetIndex"/> 的前三列一致。</summary>
        Public Shared ReadOnly ContinuousNames As String() = New String() {"kcat", "vmax", "km"}

        ''' <summary>方向分类器子模型的目录名。</summary>
        Public Const DirectionFolder As String = "direction"

        ''' <summary>EC 分类器子模型的目录名。</summary>
        Public Const EcFolder As String = "ec"

        ''' <summary>目标编解码器，提供连续目标的逆变换与 EC one-hot 的解析。</summary>
        Public Property Encoder As KcatTargetEncoder

        ''' <summary>集成层参数。</summary>
        Public Property Options As EnsembleOptions

        ''' <summary>三个连续目标的回归投票器，顺序为 <c>kcat, Vmax, Km</c>。</summary>
        Public Property ContinuousModels As Ens.VotingRegressor()

        ''' <summary>反应方向的二分类投票器；训练集方向类别不足时为 <c>Nothing</c>。</summary>
        Public Property DirectionModel As Ens.VotingClassifier

        ''' <summary>EC 一级分类的投票器；可用类别不足时为 <c>Nothing</c>。</summary>
        Public Property EcModel As Ens.VotingClassifier

        ''' <summary>方向分类器被禁用时使用的常数输出。</summary>
        Public Property DirectionConstant As Integer = -1

        ''' <summary>
        ''' 每个连续目标上各基学习器的训练集 R²，行对应目标、列对应基学习器
        ''' （随机森林 / XGBoost / SVR）。用于诊断某个算法是否被性能守卫剔除。
        ''' </summary>
        Public Property BaseScores As Double()()

        ''' <summary>训练数据质量问题与降级说明。</summary>
        Public Property Warnings As String() = New String() {}

        ''' <summary>融合层输入的特征维度。</summary>
        Public Property FeatureCount As Integer

        ''' <summary>融合层是否已经训练完成或从模型目录装载。</summary>
        Public ReadOnly Property IsFitted As Boolean
            Get
                If ContinuousModels Is Nothing OrElse ContinuousModels.Length <> KcatTargetIndex.ContinuousCount Then
                    Return False
                End If
                If ContinuousModels.Any(Function(m) m Is Nothing) Then
                    Return False
                End If

                Return True
            End Get
        End Property

        ''' <summary>创建一个未训练的融合层。</summary>
        ''' <param name="encoder">目标编解码器；为空时使用未拟合的默认实例。</param>
        ''' <param name="options">集成层参数；为空时使用默认参数。</param>
        Public Sub New(Optional encoder As KcatTargetEncoder = Nothing, Optional options As EnsembleOptions = Nothing)
            Me.Encoder = If(encoder, New KcatTargetEncoder())
            Me.Options = If(options, New EnsembleOptions())
        End Sub

        ''' <summary>
        ''' 在标准化后的拼接特征与原始量纲的 11 列标签上训练全部集成子模型。
        ''' </summary>
        ''' <param name="features">形状为 [样本数, 特征维] 的标准化特征矩阵。</param>
        ''' <param name="labels">形状为 [样本数, 11] 的原始量纲标签矩阵。</param>
        ''' <returns>当前实例。</returns>
        Public Function Fit(features As Double()(), labels As Double()()) As EnsembleKcatFusion
            If features Is Nothing OrElse features.Length = 0 Then
                Throw New ArgumentException("特征矩阵不能为空", NameOf(features))
            End If
            If labels Is Nothing OrElse labels.Length <> features.Length Then
                Throw New ArgumentException("特征与标签的样本数量不一致")
            End If

            Dim warnings As New List(Of String)

            Me.FeatureCount = features(0).Length
            Me.Encoder = If(Encoder, New KcatTargetEncoder())

            If Encoder.Continuous Is Nothing Then
                Encoder.Continuous = KcatTargetTransform.CreateDefault()
            End If

            ' ---- 1. 连续目标：三个独立的投票回归器 ----
            ' 编码后的前三列就是 log10 + z-score 空间里的目标值，与原来训练 MLP 的目标空间一致
            Dim encoded As Double()() = Encoder.EncodeBatch(labels)

            Me.ContinuousModels = New Ens.VotingRegressor(KcatTargetIndex.ContinuousCount - 1) {}
            Me.BaseScores = New Double(KcatTargetIndex.ContinuousCount - 1)() {}

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim column As Integer = j
                Dim y As Double() = encoded.Select(Function(row) row(column)).ToArray()
                Dim scores As Double() = Nothing

                ContinuousModels(j) = fitRegressor(features, y, KcatTargetIndex.Names(column), warnings, scores)
                BaseScores(j) = scores
            Next

            ' ---- 2. 反应方向：二分类投票 ----
            Call fitDirection(features, labels, warnings)

            ' ---- 3. EC 一级分类：7 分类投票 ----
            Call fitEc(features, labels, warnings)

            Me.Warnings = warnings.ToArray()

            Return Me
        End Function

        ''' <summary>对一条标准化后的拼接特征做完整预测。</summary>
        ''' <param name="features">长度等于 <see cref="FeatureCount"/> 的标准化特征向量。</param>
        ''' <returns>已还原到原始量纲的预测结果。</returns>
        Public Function Predict(features As Double()) As KcatPrediction
            If Not IsFitted Then
                Throw New InvalidOperationException("融合层尚未训练或装载，无法预测")
            End If

            Dim z As Double() = New Double(KcatTargetIndex.ContinuousCount - 1) {}

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                z(j) = ContinuousModels(j).Predict(features)
            Next

            Dim raw As Double() = Encoder.DecodeContinuous(z)
            Dim probability As Double() = predictEcProbability(features)

            Return New KcatPrediction With {
                .Kcat = raw(KcatTargetIndex.KCAT),
                .Vmax = raw(KcatTargetIndex.VMAX),
                .Km = raw(KcatTargetIndex.KM),
                .Direction = predictDirection(features),
                .EcProbability = probability,
                .EcOneHot = crispOneHot(probability)
            }
        End Function

        ''' <summary>对一批标准化特征做完整预测。</summary>
        ''' <param name="features">形状为 [样本数, 特征维] 的标准化特征矩阵。</param>
        ''' <returns>与输入顺序一致的预测结果。</returns>
        Public Function PredictBatch(features As Double()()) As KcatPrediction()
            Dim result As KcatPrediction() = New KcatPrediction(features.Length - 1) {}

            For i As Integer = 0 To features.Length - 1
                result(i) = Predict(features(i))
            Next

            Return result
        End Function

        ''' <summary>把五个集成子模型保存到模型目录的 <c>fusion</c> 子目录。</summary>
        ''' <param name="modelDir">模型根目录。</param>
        Public Sub Save(modelDir As String)
            If Not IsFitted Then
                Throw New InvalidOperationException("融合层尚未训练，无法保存")
            End If

            Dim fusionDir As String = Path.Combine(modelDir, "fusion")

            Call prepareDirectory(fusionDir)

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim target As String = Path.Combine(fusionDir, ContinuousNames(j))

                Call prepareDirectory(target)
                Call ContinuousModels(j).Save(target)
            Next

            If DirectionModel IsNot Nothing Then
                Dim target As String = Path.Combine(fusionDir, DirectionFolder)

                Call prepareDirectory(target)
                Call DirectionModel.Save(target)
            End If

            If EcModel IsNot Nothing Then
                Dim target As String = Path.Combine(fusionDir, EcFolder)

                Call prepareDirectory(target)
                Call EcModel.Save(target)
            End If
        End Sub

        ''' <summary>
        ''' 从模型目录的 <c>fusion</c> 子目录恢复融合层（零重训）。
        ''' </summary>
        ''' <param name="modelDir">模型根目录。</param>
        ''' <param name="encoder">已经装载的目标编解码器。</param>
        ''' <param name="options">已经装载的集成层参数。</param>
        ''' <param name="expectDirection">清单声明是否包含方向模型。</param>
        ''' <param name="expectEc">清单声明是否包含 EC 模型。</param>
        ''' <param name="directionConstant">方向分类器被禁用时的常数输出。</param>
        Public Sub Load(modelDir As String, encoder As KcatTargetEncoder, options As EnsembleOptions,
                        Optional expectDirection As Boolean = True, Optional expectEc As Boolean = True,
                        Optional directionConstant As Integer = -1)
            Dim fusionDir As String = Path.Combine(modelDir, "fusion")

            If Not Directory.Exists(fusionDir) Then
                Throw New DirectoryNotFoundException($"找不到融合层的模型目录：{fusionDir}")
            End If

            Me.Encoder = If(encoder, New KcatTargetEncoder())
            Me.Options = If(options, New EnsembleOptions())
            Me.DirectionConstant = directionConstant

            Me.ContinuousModels = New Ens.VotingRegressor(KcatTargetIndex.ContinuousCount - 1) {}

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                Dim target As String = Path.Combine(fusionDir, ContinuousNames(j))
                Dim model As Ens.IRegressor = EnsStore.EnsembleModelStore.LoadRegressor(target)
                Dim voting As Ens.VotingRegressor = TryCast(model, Ens.VotingRegressor)

                If voting Is Nothing Then
                    Throw New InvalidDataException(
                        $"融合子模型 '{target}' 的类型不是 VotingRegressor，实际为 {model.GetType().FullName}")
                End If

                ContinuousModels(j) = voting
                Me.FeatureCount = voting.FeatureWidth
            Next

            Me.DirectionModel = Nothing

            If expectDirection Then
                Dim target As String = Path.Combine(fusionDir, DirectionFolder)

                If Not Directory.Exists(target) Then
                    Throw New DirectoryNotFoundException($"模型清单声明包含方向模型，但缺少目录：{target}")
                End If

                Me.DirectionModel = loadClassifier(target)
            End If

            Me.EcModel = Nothing

            If expectEc Then
                Dim target As String = Path.Combine(fusionDir, EcFolder)

                If Not Directory.Exists(target) Then
                    Throw New DirectoryNotFoundException($"模型清单声明包含 EC 模型，但缺少目录：{target}")
                End If

                Me.EcModel = loadClassifier(target)
            End If
        End Sub

        ''' <summary>返回融合层当前基模型数量的描述。</summary>
        ''' <returns>包含回归器与分类器数量的文本。</returns>
        Public Overrides Function ToString() As String
            Dim regressors As Integer = If(ContinuousModels Is Nothing, 0, ContinuousModels.Sum(Function(m) If(m Is Nothing, 0, m.BaseModelCount)))
            Dim classifiers As Integer = 0

            If DirectionModel IsNot Nothing Then classifiers += DirectionModel.BaseModelCount
            If EcModel IsNot Nothing Then classifiers += EcModel.BaseModelCount

            Return $"{Name} regressors={regressors} classifiers={classifiers} features={FeatureCount}"
        End Function

        ''' <summary>训练一个「随机森林 + XGBoost + SVR」的加权投票回归器。</summary>
        ''' <param name="x">标准化后的特征矩阵。</param>
        ''' <param name="y">该目标列的训练空间标签。</param>
        ''' <param name="target">目标名称，仅用于告警文本。</param>
        ''' <param name="warnings">告警收集列表。</param>
        ''' <param name="scores">返回各基学习器的训练集 R²。</param>
        Private Function fitRegressor(x As Double()(), y As Double(), target As String,
                                      warnings As List(Of String), ByRef scores As Double()) As Ens.VotingRegressor
            Dim learners As Ens.IRegressorLearner() = New Ens.IRegressorLearner() {
                New Ens.RandomForestRegressorLearner With {
                    .TreeCount = Options.ForestTrees,
                    .MaxBranch = Options.ForestMaxBranch
                },
                New Ens.XGBoostRegressorLearner With {
                    .Rounds = Options.XGBoostRounds,
                    .MaxDepth = Options.XGBoostMaxDepth,
                    .Seed = Options.Seed
                },
                New Ens.SvmRegressorLearner With {
                    .C = Options.SvrC,
                    .Epsilon = Options.SvrEpsilon,
                    .Gamma = Options.SvrGamma
                }
            }

            ' 逐个训练基学习器：训练之后才能在训练集上评估各自的表观拟合能力
            Dim trained As Ens.IRegressor() = New Ens.IRegressor(learners.Length - 1) {}
            scores = New Double(learners.Length - 1) {}

            For i As Integer = 0 To learners.Length - 1
                Dim fitX As Double()() = x
                Dim fitY As Double() = y

                ' 只有核方法做行数上限，其余学习器始终使用全部样本
                If TypeOf learners(i) Is Ens.SvmRegressorLearner Then
                    Call randomSubset(x, y, Options.MaxKernelSamples, fitX, fitY)
                End If

                trained(i) = learners(i).Fit(fitX, fitY)
                scores(i) = r2(trained(i), x, y)
            Next

            Dim weights As Double() = CType(Options.RegressionWeights.Clone(), Double())

            If weights.Length <> learners.Length Then
                weights = New Double(learners.Length - 1) {}

                For i As Integer = 0 To weights.Length - 1
                    weights(i) = 1.0
                Next
            End If

            If Options.GuardBaseModels Then
                Dim usable As Integer = 0

                For i As Integer = 0 To scores.Length - 1
                    If scores(i) < Options.MinBaseR2 Then
                        weights(i) = 0.0

                        Call warnings.Add(
                            $"base regressor {learners(i).Name} on '{target}' is dropped: " &
                            $"training R2={scores(i):G4} < {Options.MinBaseR2:G4}")
                    Else
                        usable += 1
                    End If
                Next

                ' 全部基学习器都不达标时保留表现最好的那一个，避免出现「零权重」的空投票
                If usable = 0 Then
                    Dim best As Integer = 0

                    For i As Integer = 1 To scores.Length - 1
                        If scores(i) > scores(best) Then best = i
                    Next

                    weights(best) = 1.0

                    Call warnings.Add(
                        $"all base regressors on '{target}' are below MinBaseR2, " &
                        $"only {learners(best).Name} is kept")
                End If
            End If

            Return New Ens.VotingRegressor(trained, weights, x(0).Length)
        End Function

        ''' <summary>计算单个基回归器在给定数据上的决定系数。</summary>
        Private Shared Function r2(model As Ens.IRegressor, x As Double()(), y As Double()) As Double
            Dim mean As Double = y.Average()
            Dim ssTotal As Double = 0
            Dim ssResidual As Double = 0

            For i As Integer = 0 To y.Length - 1
                Dim predicted As Double = model.Predict(x(i))
                Dim residual As Double = predicted - y(i)

                ssTotal += (y(i) - mean) * (y(i) - mean)
                ssResidual += residual * residual
            Next

            If ssTotal <= 0.000000001 Then Return 0.0
            If Double.IsNaN(ssResidual) OrElse Double.IsInfinity(ssResidual) Then Return Double.MinValue

            Return 1.0 - ssResidual / ssTotal
        End Function

        ''' <summary>
        ''' 按行数上限随机抽取训练数据；不超过上限时原样返回。
        ''' </summary>
        ''' <param name="x">完整特征矩阵。</param>
        ''' <param name="y">完整标签向量。</param>
        ''' <param name="limit">行数上限；小于等于 0 表示不限。</param>
        ''' <param name="subsetX">抽取之后的特征矩阵。</param>
        ''' <param name="subsetY">抽取之后的标签向量。</param>
        Private Sub randomSubset(x As Double()(), y As Double(), limit As Integer,
                                 ByRef subsetX As Double()(), ByRef subsetY As Double())
            If limit <= 0 OrElse x.Length <= limit Then
                subsetX = x
                subsetY = y
                Return
            End If

            Dim random As New Random(Options.Seed)
            Dim index As Integer() = Enumerable.Range(0, x.Length) _
                .OrderBy(Function(i) random.Next()) _
                .Take(limit) _
                .ToArray()

            subsetX = index.Select(Function(i) x(i)).ToArray()
            subsetY = index.Select(Function(i) y(i)).ToArray()
        End Sub

        ''' <summary>
        ''' 按类别分层抽取训练行，每个类别至少保留 1 条，避免截断把小类别整类删掉。
        ''' </summary>
        ''' <param name="index">待抽取的行下标。</param>
        ''' <param name="level">每一行对应的类别号。</param>
        ''' <param name="limit">行数上限；小于等于 0 表示不限。</param>
        ''' <returns>抽取之后的行下标。</returns>
        Private Function stratifiedSubset(index As Integer(), level As Integer(), limit As Integer) As Integer()
            If limit <= 0 OrElse index.Length <= limit Then Return index

            Dim random As New Random(Options.Seed)
            Dim picked As New List(Of Integer)

            For Each bucket In index.GroupBy(Function(i) level(i))
                Dim items As Integer() = bucket.OrderBy(Function(i) random.Next()).ToArray()
                Dim quota As Integer = Math.Max(1, CInt(Math.Round(items.Length * limit / CDbl(index.Length))))

                Call picked.AddRange(items.Take(Math.Min(quota, items.Length)))
            Next

            Return picked.ToArray()
        End Function

        ''' <summary>训练反应方向的二分类投票器，必要时降级为常数输出。</summary>
        Private Sub fitDirection(x As Double()(), labels As Double()(), warnings As List(Of String))
            Dim index As Integer() = Enumerable.Range(0, labels.Length) _
                .Where(Function(i) labels(i)(KcatTargetIndex.Direction) >= 0) _
                .ToArray()

            Me.DirectionModel = Nothing
            Me.DirectionConstant = -1

            If index.Length = 0 Then
                Call warnings.Add("no sample carries a reaction direction label, the direction head is disabled")

                Return
            End If

            Dim y As Double() = index.Select(Function(i) If(labels(i)(KcatTargetIndex.Direction) >= 0.5, 1.0, 0.0)).ToArray()
            Dim positives As Integer = y.Count(Function(v) v >= 0.5)
            Dim negatives As Integer = y.Length - positives

            If positives = 0 OrElse negatives = 0 Then
                Me.DirectionConstant = If(positives > 0, 1, 0)
                Call warnings.Add(
                    $"the direction labels contain a single class only, the direction head is disabled (constant={DirectionConstant})")

                Return
            End If

            Dim features As Double()() = index.Select(Function(i) x(i)).ToArray()
            Dim learners As New List(Of Ens.IClassifierLearner) From {
                New Ens.LogisticClassifierLearner(),
                New Ens.XGBoostClassifierLearner With {
                    .Rounds = Options.ClassifierRounds,
                    .MaxDepth = Options.ClassifierMaxDepth,
                    .Seed = Options.Seed
                }
            }
            Dim voting As New Ens.VotingClassifier(learners, Options.DirectionWeights, Ens.VotingMode.Soft)

            Call voting.Train(features, y)

            Me.DirectionModel = voting
        End Sub

        ''' <summary>
        ''' 训练 EC 一级分类的投票器；样本数不足的类别会被剔除，类别少于两个时降级为禁用状态。
        ''' </summary>
        Private Sub fitEc(x As Double()(), labels As Double()(), warnings As List(Of String))
            Me.EcModel = Nothing

            Dim level As Integer() = labels.Select(Function(row) KcatTargetEncoder.EcLevelOfOneHotOf(row)).ToArray()
            Dim accepted As New HashSet(Of Integer)

            For Each bucket In Enumerable.Range(0, level.Length).GroupBy(Function(i) level(i))
                If bucket.Key < 1 OrElse bucket.Key > KcatTargetIndex.EcCount Then Continue For

                If bucket.Count() < Options.MinSamplesPerClass Then
                    Call warnings.Add(
                        $"EC level {bucket.Key} has only {bucket.Count()} sample(s) (< {Options.MinSamplesPerClass}), it is excluded")
                    Continue For
                End If

                Call accepted.Add(bucket.Key)
            Next

            If accepted.Count < 2 Then
                Call warnings.Add("not enough EC level-1 classes to train the EC head, the EC head is disabled")

                Return
            End If

            Dim index As Integer() = Enumerable.Range(0, level.Length) _
                .Where(Function(i) accepted.Contains(level(i))) _
                .ToArray()

            If accepted.Count < KcatTargetIndex.EcCount Then
                Dim missing As String = String.Join(",", Enumerable.Range(1, KcatTargetIndex.EcCount).Where(Function(k) Not accepted.Contains(k)))

                Call warnings.Add($"EC level(s) without enough samples are not predictable: {missing}")
            End If

            ' 核方法的训练代价随样本量平方增长，这里按类别分层截断，保证每个类别都仍有代表
            Dim kept As Integer() = stratifiedSubset(index, level, Options.MaxKernelSamples)
            Dim features As Double()() = kept.Select(Function(i) x(i)).ToArray()
            Dim y As Double() = kept.Select(Function(i) CDbl(level(i))).ToArray()
            Dim learners As New List(Of Ens.IClassifierLearner) From {
                New Ens.SvmClassifierLearner With {.C = 8.0, .IndexOffset = 1},
                New Ens.NaiveBayesClassifierLearner With {.Smoothing = 1.0}
            }

            If kept.Length < index.Length Then
                Call warnings.Add(
                    $"EC classifier is trained on a stratified subset of {kept.Length}/{index.Length} samples " &
                    $"(MaxKernelSamples={Options.MaxKernelSamples})")
            End If
            Dim voting As New Ens.VotingClassifier(learners, Options.EcWeights, Options.EcVoting)

            Call voting.Train(features, y)

            Me.EcModel = voting
        End Sub

        ''' <summary>预测反应方向。</summary>
        Private Function predictDirection(features As Double()) As Integer
            If DirectionModel Is Nothing Then
                Return DirectionConstant
            End If

            Dim label As Double = DirectionModel.PredictLabel(features)

            Return If(label >= 0.5, 1, 0)
        End Function

        ''' <summary>预测 EC 一级分类的 7 维概率向量（下标 0 对应 EC 1）。</summary>
        Private Function predictEcProbability(features As Double()) As Double()
            Dim probability As Double() = New Double(KcatTargetIndex.EcCount - 1) {}

            If EcModel Is Nothing Then
                Return probability
            End If

            Dim raw As Double() = EcModel.PredictProbability(features)
            Dim classes As Double() = EcModel.Classes

            For k As Integer = 0 To Math.Min(raw.Length, classes.Length) - 1
                Dim level As Integer = CInt(Math.Round(classes(k)))

                If level >= 1 AndAlso level <= KcatTargetIndex.EcCount Then
                    probability(level - 1) += raw(k)
                End If
            Next

            Return probability
        End Function

        ''' <summary>把概率向量转成 crisp one-hot（取最大概率的类别）。</summary>
        Private Shared Function crispOneHot(probability As Double()) As Double()
            Dim oneHot As Double() = New Double(KcatTargetIndex.EcCount - 1) {}
            Dim best As Integer = -1
            Dim bestValue As Double = 0

            For k As Integer = 0 To probability.Length - 1
                If probability(k) > bestValue Then
                    bestValue = probability(k)
                    best = k
                End If
            Next

            If best >= 0 Then
                oneHot(best) = 1.0
            End If

            Return oneHot
        End Function

        ''' <summary>从模型包目录恢复一个投票分类器。</summary>
        Private Shared Function loadClassifier(directory As String) As Ens.VotingClassifier
            Dim model As Ens.IClassifier = EnsStore.EnsembleModelStore.LoadClassifier(directory)
            Dim voting As Ens.VotingClassifier = TryCast(model, Ens.VotingClassifier)

            If voting Is Nothing Then
                Throw New InvalidDataException(
                    $"分类子模型 '{directory}' 的类型不是 VotingClassifier，实际为 {model.GetType().FullName}")
            End If

            Return voting
        End Function

        ''' <summary>
        ''' 清空并重建一个模型子目录，避免上一次保存的残留文件与新模型混在一起。
        ''' 只清理传入目录内部的内容，绝不触碰父目录。
        ''' </summary>
        Private Shared Sub prepareDirectory(folder As String)
            If String.IsNullOrWhiteSpace(folder) Then
                Throw New ArgumentException("模型子目录不能为空", NameOf(folder))
            End If

            Dim full As String = Path.GetFullPath(folder)
            Dim root As String = Path.GetPathRoot(full)

            If Not String.IsNullOrEmpty(root) AndAlso
               String.Equals(root.TrimEnd(Path.DirectorySeparatorChar), full.TrimEnd(Path.DirectorySeparatorChar)) Then
                Throw New InvalidOperationException($"拒绝清理磁盘根目录：{full}")
            End If

            If Not Directory.Exists(full) Then
                Call Directory.CreateDirectory(full)
                Return
            End If

            For Each item As String In Directory.GetFiles(full)
                Call File.Delete(item)
            Next

            For Each child As String In Directory.GetDirectories(full)
                Call Directory.Delete(child, recursive:=True)
            Next
        End Sub

    End Class

End Namespace
