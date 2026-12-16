Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.Json
Imports Ens = Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports EnsStore = Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.Persistence
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat

Namespace LightKcat

    ''' <summary>
    ''' 加权集成中的一个基回归器成员。
    ''' </summary>
    Public Class LightKcatMember

        ''' <summary>回归器算法名称。</summary>
        Public Property Name As String
        ''' <summary>已训练的回归器。</summary>
        Public Property Model As Ens.IRegressor
        ''' <summary>该成员使用的特征下标；为空表示使用完整特征向量。</summary>
        Public Property FeatureIndices As Integer()
        ''' <summary>验证集学习得到的融合权重。</summary>
        Public Property Weight As Double

    End Class

    ''' <summary>
    ''' 单个目标值的回归头：特征标准化器、多个加权基回归器与训练元数据。
    ''' </summary>
    Public Class LightKcatHead

        ''' <summary>目标名称，取值为 kcat、km 或 activity。</summary>
        Public Property Target As String
        ''' <summary>特征标准化器。</summary>
        Public Property Scaler As FeatureScaler
        ''' <summary>加权集成的基回归器成员。</summary>
        Public Property Members As New List(Of LightKcatMember)
        ''' <summary>旧版模型文件兼容字段（仅加载旧模型时使用）。</summary>
        Public Property LegacyModel As Ens.VotingRegressor
        ''' <summary>训练与测试指标。</summary>
        Public Property Info As LightKcatHeadInfo

    End Class

    ''' <summary>新版加权集成成员持久化元数据。</summary>
    Public Class LightKcatMemberMeta

        ''' <summary>回归器算法名称。</summary>
        Public Property Name As String
        ''' <summary>融合权重。</summary>
        Public Property Weight As Double
        ''' <summary>特征下标子集。</summary>
        Public Property FeatureIndices As Integer()
        ''' <summary>成员模型子目录名。</summary>
        Public Property Directory As String

    End Class

    ''' <summary>新版加权集成持久化元数据。</summary>
    Public Class LightKcatBlendMeta

        ''' <summary>成员列表。</summary>
        Public Property Members As New List(Of LightKcatMemberMeta)

    End Class

    ''' <summary>
    ''' 轻量酶动力学模型：使用紧凑序列/分子特征和多个加权回归头，
    ''' 输出与 CataPro 相同量纲的 log10 kcat、log10 Km(mM) 和 log10 activity。
    ''' </summary>
    Public Class LightKcatModel

        Private Const KcatTarget As String = "kcat"
        Private Const KmTarget As String = "km"
        Private Const ActivityTarget As String = "activity"
        Private Const WeightRegularization As Double = 0.01

        ''' <summary>模型参数。</summary>
        Public Property Options As New LightKcatOptions

        ''' <summary>特征编码器。</summary>
        Public Property Encoder As LightKcatFeatureEncoder

        ''' <summary>已训练的目标头。</summary>
        Public Property Heads As New Dictionary(Of String, LightKcatHead)(StringComparer.OrdinalIgnoreCase)

        ''' <summary>创建轻量模型。</summary>
        Public Sub New(Optional options As LightKcatOptions = Nothing)
            Me.Options = If(options, New LightKcatOptions())
            Me.Encoder = New LightKcatFeatureEncoder(Me.Options.Features)
        End Sub

        ''' <summary>是否三个目标头均已训练或装载。</summary>
        Public ReadOnly Property IsTrained As Boolean
            Get
                Return Heads.ContainsKey(KcatTarget) AndAlso Heads.ContainsKey(KmTarget) AndAlso Heads.ContainsKey(ActivityTarget)
            End Get
        End Property

        ''' <summary>返回所有目标头的元数据。</summary>
        Public Function GetHeadInfo() As LightKcatHeadInfo()
            Return Heads.Values.
                Where(Function(h) h.Info IsNot Nothing).
                Select(Function(h) h.Info).
                OrderBy(Function(i) targetOrder(i.Target)).
                ToArray()
        End Function

        ''' <summary>
        ''' 在给定数据集上训练一个目标头。fold 大于等于零时，fold 对应的样本作为测试集；
        ''' fold 小于零时使用全部样本训练，不产生独立测试集。
        ''' </summary>
        Public Function Fit(target As CataProTarget, data As CataProDataset, fold As Integer,
                            Optional log As Action(Of String) = Nothing) As LightKcatHead
            If data Is Nothing Then Throw New ArgumentNullException(NameOf(data))

            Dim [error] As String = Nothing
            If Not Options.Validate([error]) Then Throw New ArgumentException([error])

            Dim targetName As String = targetNameOf(target)
            Dim total As Integer = data.Samples.Count

            If total = 0 OrElse data.Labels.Length <> total OrElse data.Folds.Length <> total Then
                Throw New ArgumentException("数据集样本、标签和 fold 长度不一致或为空")
            End If

            Dim tuples As New List(Of sampleRow)
            Dim skipped As Integer = 0

            For i As Integer = 0 To total - 1
                Dim label As Double = data.Labels(i)

                If Double.IsNaN(label) OrElse Double.IsInfinity(label) Then
                    skipped += 1
                    Continue For
                End If

                Dim sample As CataProSample = data.Samples(i)
                Dim vector As Double() = Nothing
                Dim reason As String = Nothing

                If Not Encoder.TryEncode(sample.Sequence, sample.Smiles, vector, reason) Then
                    skipped += 1
                    Call log?.Invoke($"[{targetName}] skip sample {sample.SampleId}: {reason}")
                    Continue For
                End If

                Call tuples.Add(New sampleRow With {
                    .Features = vector,
                    .Label = label,
                    .Fold = data.Folds(i)
                })
            Next

            Dim trainRows As List(Of sampleRow)
            Dim testRows As List(Of sampleRow)

            If fold >= 0 Then
                trainRows = tuples.Where(Function(r) r.Fold <> fold).ToList()
                testRows = tuples.Where(Function(r) r.Fold = fold).ToList()
            Else
                trainRows = tuples
                testRows = New List(Of sampleRow)
            End If

            If trainRows.Count < 8 Then
                Throw New ArgumentException($"[{targetName}] 有效训练样本不足（{trainRows.Count}），至少需要 8 条")
            End If

            If fold >= 0 AndAlso testRows.Count = 0 Then
                Throw New ArgumentException($"[{targetName}] fold {fold} 下没有有效测试样本")
            End If

            Call log?.Invoke($"[{targetName}] encoding done: train={trainRows.Count} test={testRows.Count} skipped={skipped}")

            Dim dims As Integer = Encoder.FeatureDimension
            Dim scaler As New FeatureScaler(dims)
            Call scaler.Fit(trainRows.Select(Function(r) r.Features).ToArray())

            Dim xAll As Double()() = trainRows.Select(Function(r) scaler.Transform(r.Features)).ToArray()
            Dim yAll As Double() = trainRows.Select(Function(r) r.Label).ToArray()

            ' 从训练集中划出验证集，用于学习基回归器的非负融合权重
            Dim validationRatio As Double = Math.Max(0.02, Math.Min(0.4, Options.ValidationRatio))
            Dim validationCount As Integer = Math.Max(1, CInt(Math.Round(xAll.Length * validationRatio)))
            If validationCount > xAll.Length - 16 Then validationCount = Math.Max(1, xAll.Length - 16)

            Dim random As New Random(Options.Seed + 101)
            Dim order As Integer() = Enumerable.Range(0, xAll.Length).
                OrderBy(Function(i) random.Next()).
                ToArray()
            Dim validIndices As New HashSet(Of Integer)(order.Take(validationCount))
            Dim fitIndices As Integer() = order.Skip(validationCount).ToArray()
            Dim valIndices As Integer() = order.Take(validationCount).OrderBy(Function(i) i).ToArray()

            Dim xFit As Double()() = fitIndices.Select(Function(i) xAll(i)).ToArray()
            Dim yFit As Double() = fitIndices.Select(Function(i) yAll(i)).ToArray()
            Dim xVal As Double()() = valIndices.Select(Function(i) xAll(i)).ToArray()
            Dim yVal As Double() = valIndices.Select(Function(i) yAll(i)).ToArray()

            Dim targetMean As Double = yFit.Average()
            Dim targetStd As Double = 0

            For Each y As Double In yFit
                targetStd += (y - targetMean) ^ 2
            Next

            targetStd = Math.Sqrt(targetStd / yFit.Length)
            If targetStd <= 0.000000000001 OrElse Double.IsNaN(targetStd) Then targetStd = 1.0

            Dim zFit As Double() = yFit.Select(Function(y) (y - targetMean) / targetStd).ToArray()
            Dim zVal As Double() = yVal.Select(Function(y) (y - targetMean) / targetStd).ToArray()

            Dim rank As Integer() = rankFeatures(xFit, zFit)
            Dim requested As String() = normalizeRegressors(Options.Regressors)
            Dim needsSubset As Boolean = requested.Any(Function(name) Not String.Equals(name, "xgboost", StringComparison.OrdinalIgnoreCase))
            If Not needsSubset Then rank = Nothing

            Call log?.Invoke($"[{targetName}] training ensemble [{String.Join(", ", requested)}] " &
                             $"fit={xFit.Length} valid={xVal.Length} features={dims} rounds={Options.Rounds} depth={Options.MaxDepth}")

            Dim members As New List(Of LightKcatMember)
            Dim validationPreds As New List(Of Double())
            Dim warnings As New List(Of String)
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For Each name As String In requested
                If Not seen.Add(name) Then Continue For

                Select Case name
                    Case "xgboost"
                        For m As Integer = 0 To Math.Max(1, Options.EnsembleSize) - 1
                            Dim maxSamples As Integer = If(m = 0, 0, Math.Max(16, CInt(Math.Round(xFit.Length * 0.85))))
                            Dim learner As New Ens.XGBoostRegressorLearner With {
                                .Rounds = Options.Rounds,
                                .MaxDepth = Options.MaxDepth,
                                .Seed = Options.Seed + m * 131
                            }
                            Dim validPred As Double() = Nothing
                            Dim warning As String = Nothing
                            Dim member As LightKcatMember = fitOneMember(
                                "xgboost", learner, Nothing, maxSamples, Options.Seed + m * 7919,
                                xFit, zFit, xVal, validPred, warning)

                            addFittedMember(member, validPred, warning, warnings, validationPreds, members, log, targetName)
                        Next

                    Case "random_forest"
                        Dim indices As Integer() = selectFeatureIndices(rank, Options.RandomForestFeatures)
                        Dim learner As New Ens.RandomForestRegressorLearner With {
                            .TreeCount = Options.RandomForestTrees,
                            .MaxBranch = Options.RandomForestMaxBranch,
                            .Mtry = 0
                        }
                        Call fitAndAdd("random_forest", learner, indices, Options.RandomForestMaxSamples,
                                       Options.Seed + 211, xFit, zFit, xVal, zVal, warnings, validationPreds, members, log, targetName)

                    Case "svr"
                        Dim indices As Integer() = selectFeatureIndices(rank, Options.SvrFeatures)
                        Dim learner As New Ens.SvmRegressorLearner With {
                            .C = Options.SvrC,
                            .Epsilon = Options.SvrEpsilon,
                            .Gamma = Options.SvrGamma
                        }
                        Call fitAndAdd("svr", learner, indices, Options.SvrMaxSamples,
                                       Options.Seed + 307, xFit, zFit, xVal, zVal, warnings, validationPreds, members, log, targetName)

                    Case "bayesian"
                        Dim indices As Integer() = selectFeatureIndices(rank, Options.BayesianFeatures)
                        Dim learner As New Ens.BayesianRegressorLearner With {
                            .Bins = Options.BayesianBins
                        }
                        Call fitAndAdd("bayesian", learner, indices, Options.BayesianMaxSamples,
                                       Options.Seed + 401, xFit, zFit, xVal, zVal, warnings, validationPreds, members, log, targetName)

                    Case "mlr"
                        Dim indices As Integer() = selectFeatureIndices(rank, Options.LinearFeatures)
                        Dim learner As New Ens.MlrRegressorLearner()
                        Call fitAndAdd("mlr", learner, indices, Options.LinearMaxSamples,
                                       Options.Seed + 503, xFit, zFit, xVal, zVal, warnings, validationPreds, members, log, targetName)

                    Case "lasso"
                        Dim indices As Integer() = selectFeatureIndices(rank, Options.LinearFeatures)
                        Dim learner As New Ens.LassoRegressorLearner()
                        Call fitAndAdd("lasso", learner, indices, Options.LinearMaxSamples,
                                       Options.Seed + 607, xFit, zFit, xVal, zVal, warnings, validationPreds, members, log, targetName)

                    Case "ridge"
                        Dim indices As Integer() = selectFeatureIndices(rank, Options.LinearFeatures)
                        Dim learner As New Ens.RidgeRegressorLearner With {
                            .NumberOfLambdas = 100,
                            .Standardize = True
                        }
                        Call fitAndAdd("ridge", learner, indices, Options.LinearMaxSamples,
                                       Options.Seed + 701, xFit, zFit, xVal, zVal, warnings, validationPreds, members, log, targetName)
                End Select
            Next

            If members.Count = 0 Then
                Throw New InvalidOperationException($"[{targetName}] 没有成功训练任何基回归器")
            End If

            Dim weights As Double() = learnBlendWeights(validationPreds, zVal)
            Dim blendPredictions As Double() = New Double(zVal.Length - 1) {}

            For m As Integer = 0 To members.Count - 1
                members(m).Weight = weights(m)
                For i As Integer = 0 To zVal.Length - 1
                    blendPredictions(i) += weights(m) * validationPreds(m)(i)
                Next
            Next

            Dim validationR2 As Double() = members.Select(Function(member, index) validationScore(validationPreds(index), zVal)).ToArray()
            Dim blendValidationR2 As Double = validationScore(blendPredictions, zVal)

            Dim info As New LightKcatHeadInfo With {
                .Target = targetName,
                .TrainCount = trainRows.Count,
                .TestCount = testRows.Count,
                .Regressors = members.Select(Function(m) m.Name).ToArray(),
                .Weights = weights,
                .ValidationR2 = validationR2,
                .BlendValidationR2 = blendValidationR2,
                .Warnings = warnings.ToArray(),
                .StandardizedTarget = True,
                .TargetMean = targetMean,
                .TargetStd = targetStd
            }

            Dim head As New LightKcatHead With {
                .Target = targetName,
                .Scaler = scaler,
                .Members = members,
                .Info = info
            }

            For m As Integer = 0 To members.Count - 1
                Call log?.Invoke($"[{targetName}]   {members(m).Name} weight={weights(m):G4} valid_r2={validationR2(m):G5}")
            Next

            Dim trainPred As Double() = xAll.Select(Function(x) predictHead(head, x)).ToArray()
            info.Train = evaluate(yAll, trainPred)

            If testRows.Count > 0 Then
                Dim xTest As Double()() = testRows.Select(Function(r) scaler.Transform(r.Features)).ToArray()
                Dim yTest As Double() = testRows.Select(Function(r) r.Label).ToArray()
                Dim predTest As Double() = xTest.Select(Function(x) predictHead(head, x)).ToArray()

                info.Test = evaluate(yTest, predTest)
                Call log?.Invoke($"[{targetName}] blend valid_r2={blendValidationR2:G5} test rmse={info.Test.Rmse:G5} r2={info.Test.R2:G5}")
            End If

            Heads(targetName) = head
            Return head
        End Function

        Private Sub fitAndAdd(name As String, learner As Ens.IRegressorLearner, indices As Integer(),
                              maxSamples As Integer, seed As Integer,
                              xFit As Double()(), yFit As Double(), xVal As Double()(), yVal As Double(),
                              warnings As List(Of String), validationPreds As List(Of Double()),
                              members As List(Of LightKcatMember), log As Action(Of String), targetName As String)
            Dim validPred As Double() = Nothing
            Dim warning As String = Nothing
            Dim member As LightKcatMember = fitOneMember(
                name, learner, indices, maxSamples, seed, xFit, yFit, xVal, validPred, warning)

            addFittedMember(member, validPred, warning, warnings, validationPreds, members, log, targetName)
        End Sub

        Private Sub addFittedMember(member As LightKcatMember, predicted As Double(), warning As String,
                                    warnings As List(Of String), validationPreds As List(Of Double()),
                                    members As List(Of LightKcatMember), log As Action(Of String), targetName As String)
            If member Is Nothing Then
                If Not String.IsNullOrWhiteSpace(warning) Then
                    Call warnings.Add(warning)
                    Call log?.Invoke($"[{targetName}] {warning}")
                End If
                Return
            End If

            If predicted Is Nothing Then Return
            Call members.Add(member)
            Call validationPreds.Add(predicted)
        End Sub

        Private Function fitOneMember(name As String, learner As Ens.IRegressorLearner, indices As Integer(),
                                      maxSamples As Integer, seed As Integer,
                                      xFit As Double()(), yFit As Double(), xVal As Double()(),
                                      ByRef validationPred As Double(), ByRef warning As String) As LightKcatMember
            Try
                Dim trainX As Double()() = xFit
                Dim trainY As Double() = yFit

                If maxSamples > 0 AndAlso xFit.Length > maxSamples Then
                    Dim rnd As New Random(seed)
                    Dim take As Integer() = Enumerable.Range(0, xFit.Length).
                        OrderBy(Function(i) rnd.Next()).
                        Take(maxSamples).
                        ToArray()

                    trainX = take.Select(Function(i) xFit(i)).ToArray()
                    trainY = take.Select(Function(i) yFit(i)).ToArray()
                End If

                Dim predictX As Double()() = xVal

                If indices IsNot Nothing Then
                    trainX = selectColumns(trainX, indices)
                    predictX = selectColumns(predictX, indices)
                End If

                Dim model As Ens.IRegressor = learner.Fit(trainX, trainY)
                Dim pred As Double() = predictX.Select(Function(x) model.Predict(x)).ToArray()

                validationPred = pred

                Return New LightKcatMember With {
                    .Name = name,
                    .Model = model,
                    .FeatureIndices = indices,
                    .Weight = 0
                }
            Catch ex As Exception
                warning = $"{name} skipped: {ex.Message}"
                validationPred = Nothing
                Return Nothing
            End Try
        End Function

        Private Function selectFeatureIndices(rank As Integer(), k As Integer) As Integer()
            If rank Is Nothing OrElse k <= 0 OrElse k >= rank.Length Then Return Nothing
            Return rank.Take(k).OrderBy(Function(i) i).ToArray()
        End Function

        Private Shared Function selectColumns(x As Double()(), indices As Integer()) As Double()()
            Dim result(x.Length - 1)() As Double

            For i As Integer = 0 To x.Length - 1
                Dim row As Double() = New Double(indices.Length - 1) {}

                For j As Integer = 0 To indices.Length - 1
                    row(j) = x(i)(indices(j))
                Next

                result(i) = row
            Next

            Return result
        End Function

        Private Shared Function selectColumns(x As Double(), indices As Integer()) As Double()
            Dim row As Double() = New Double(indices.Length - 1) {}

            For j As Integer = 0 To indices.Length - 1
                row(j) = x(indices(j))
            Next

            Return row
        End Function

        Private Shared Function rankFeatures(x As Double()(), y As Double()) As Integer()
            If x.Length = 0 Then Return New Integer() {}

            Dim n As Integer = x.Length
            Dim dims As Integer = x(0).Length
            Dim meanY As Double = y.Average()
            Dim varY As Double = 0

            For i As Integer = 0 To n - 1
                varY += (y(i) - meanY) ^ 2
            Next

            If varY <= 0 Then
                Return Enumerable.Range(0, dims).ToArray()
            End If

            Dim score(dims - 1) As Double

            For j As Integer = 0 To dims - 1
                Dim meanX As Double = 0

                For i As Integer = 0 To n - 1
                    meanX += x(i)(j)
                Next

                meanX /= n
                Dim cov As Double = 0, varX As Double = 0

                For i As Integer = 0 To n - 1
                    Dim dx As Double = x(i)(j) - meanX
                    cov += dx * (y(i) - meanY)
                    varX += dx * dx
                Next

                If varX > 0 Then
                    score(j) = Math.Abs(cov) / Math.Sqrt(varX * varY)
                Else
                    score(j) = 0
                End If
            Next

            Return Enumerable.Range(0, dims).
                OrderByDescending(Function(j) score(j)).
                ThenBy(Function(j) j).
                ToArray()
        End Function

        Private Shared Function normalizeRegressors(names As String()) As String()
            Dim result As New List(Of String)

            For Each raw As String In names
                Dim name As String = If(raw, "").Trim().ToLowerInvariant()

                Select Case name
                    Case "xgboost", "xgb"
                        Call result.Add("xgboost")
                    Case "random_forest", "random-forest", "rf", "forest"
                        Call result.Add("random_forest")
                    Case "svr", "svm"
                        Call result.Add("svr")
                    Case "bayesian", "bayes", "bayesian_regression"
                        Call result.Add("bayesian")
                    Case "mlr", "linear", "multiple_linear"
                        Call result.Add("mlr")
                    Case "lasso", "lasso_regression"
                        Call result.Add("lasso")
                    Case "ridge", "ridge_regression"
                        Call result.Add("ridge")
                End Select
            Next

            If result.Count = 0 Then
                Throw New ArgumentException("没有可识别的回归器名称")
            End If

            Return result.ToArray()
        End Function

        Private Shared Function learnBlendWeights(preds As List(Of Double()), y As Double()) As Double()
            Dim m As Integer = preds.Count
            Dim weights(m - 1) As Double

            If m = 1 Then
                weights(0) = 1.0
                Return weights
            End If

            Dim active As New List(Of Integer)

            For j As Integer = 0 To m - 1
                Dim valid As Boolean = True

                For i As Integer = 0 To y.Length - 1
                    If Double.IsNaN(preds(j)(i)) OrElse Double.IsInfinity(preds(j)(i)) Then
                        valid = False
                        Exit For
                    End If
                Next

                If valid Then Call active.Add(j)
            Next

            If active.Count = 0 Then Return weights
            If active.Count = 1 Then
                weights(active(0)) = 1.0
                Return weights
            End If

            Dim rows As New List(Of Integer)

            For i As Integer = 0 To y.Length - 1
                Dim valid As Boolean = True

                For Each j As Integer In active
                    If Double.IsNaN(preds(j)(i)) OrElse Double.IsInfinity(preds(j)(i)) Then
                        valid = False
                        Exit For
                    End If
                Next

                If valid Then Call rows.Add(i)
            Next

            Dim n As Integer = rows.Count
            Dim k As Integer = active.Count

            If n < 4 Then
                For Each j As Integer In active
                    weights(j) = 1.0 / k
                Next
                Return weights
            End If

            Dim a(k - 1, k - 1) As Double
            Dim b(k - 1) As Double

            For j As Integer = 0 To k - 1
                For l As Integer = j To k - 1
                    Dim sum As Double = 0

                    For Each row As Integer In rows
                        sum += preds(active(j))(row) * preds(active(l))(row)
                    Next

                    a(j, l) = sum
                    a(l, j) = sum
                Next

                Dim by As Double = 0

                For Each row As Integer In rows
                    by += preds(active(j))(row) * y(row)
                Next

                b(j) = by
            Next

            ' power iteration estimates the largest eigenvalue of A / n
            Dim v(k - 1) As Double

            For j As Integer = 0 To k - 1
                v(j) = 1.0 / k
            Next

            Dim lipschitz As Double = 1.0

            For iteration As Integer = 0 To 40
                Dim w(k - 1) As Double
                Dim norm As Double = 0

                For j As Integer = 0 To k - 1
                    Dim sum As Double = 0

                    For l As Integer = 0 To k - 1
                        sum += a(j, l) * v(l)
                    Next

                    w(j) = sum
                    norm += sum * sum
                Next

                norm = Math.Sqrt(norm)
                If norm <= 0.000000000001 Then Exit For

                For j As Integer = 0 To k - 1
                    v(j) = w(j) / norm
                Next
            Next

            lipschitz = 0

            For j As Integer = 0 To k - 1
                For l As Integer = 0 To k - 1
                    lipschitz += v(j) * a(j, l) * v(l)
                Next
            Next

            lipschitz = Math.Max(0.000000001, lipschitz / n) + 2.0 * WeightRegularization
            Dim stepSize As Double = 1.0 / lipschitz
            Dim wts(k - 1) As Double
            Dim uniform As Double = 1.0 / k

            For j As Integer = 0 To k - 1
                wts(j) = uniform
            Next

            For iteration As Integer = 0 To 1500
                Dim residual(k - 1) As Double

                For Each row As Integer In rows
                    Dim predicted As Double = 0

                    For j As Integer = 0 To k - 1
                        predicted += preds(active(j))(row) * wts(j)
                    Next

                    Dim diff As Double = predicted - y(row)

                    For j As Integer = 0 To k - 1
                        residual(j) += diff * preds(active(j))(row)
                    Next
                Next

                For j As Integer = 0 To k - 1
                    Dim gradient As Double = residual(j) / n + 2.0 * WeightRegularization * (wts(j) - uniform)
                    wts(j) -= stepSize * gradient
                Next

                wts = projectSimplex(wts)
            Next

            For j As Integer = 0 To k - 1
                If wts(j) < 0.000001 Then wts(j) = 0
                weights(active(j)) = wts(j)
            Next

            Dim total As Double = weights.Sum()
            If total <= 0 Then
                For Each j As Integer In active
                    weights(j) = 1.0 / k
                Next
            Else
                For j As Integer = 0 To m - 1
                    weights(j) /= total
                Next
            End If

            Return weights
        End Function

        Private Shared Function projectSimplex(v As Double()) As Double()
            Dim n As Integer = v.Length
            Dim sorted As Double() = v.OrderByDescending(Function(x) x).ToArray()
            Dim cumulative As Double = 0
            Dim rho As Integer = -1

            For i As Integer = 0 To n - 1
                cumulative += sorted(i)
                Dim threshold As Double = (cumulative - 1.0) / (i + 1)

                If sorted(i) - threshold > 0 Then rho = i
            Next

            If rho < 0 Then
                Dim zero(n - 1) As Double
                Return zero
            End If

            Dim sum As Double = 0

            For i As Integer = 0 To rho
                sum += sorted(i)
            Next

            Dim theta As Double = (sum - 1.0) / (rho + 1)
            Dim result(n - 1) As Double

            For i As Integer = 0 To n - 1
                result(i) = Math.Max(0, v(i) - theta)
            Next

            Return result
        End Function

        Private Shared Function validationScore(predicted As Double(), observed As Double()) As Double
            Dim n As Integer = observed.Length
            If n = 0 Then Return Double.NaN

            Dim mean As Double = observed.Average()
            Dim sse As Double = 0, sst As Double = 0

            For i As Integer = 0 To n - 1
                Dim p As Double = predicted(i)
                If Double.IsNaN(p) OrElse Double.IsInfinity(p) Then Return Double.NaN

                sse += (p - observed(i)) ^ 2
                sst += (observed(i) - mean) ^ 2
            Next

            If sst <= 0 Then Return Double.NaN
            Return 1.0 - sse / sst
        End Function

        Private Shared Function predictHead(head As LightKcatHead, vector As Double()) As Double
            If head.Members IsNot Nothing AndAlso head.Members.Count > 0 Then
                Dim sum As Double = 0

                For Each member As LightKcatMember In head.Members
                    If member.Weight <= 0 Then Continue For

                    Dim input As Double() = vector

                    If member.FeatureIndices IsNot Nothing Then
                        input = selectColumns(vector, member.FeatureIndices)
                    End If

                    Dim value As Double = member.Model.Predict(input)
                    If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then Return Double.NaN

                    sum += member.Weight * value
                Next

                If head.Info IsNot Nothing AndAlso head.Info.StandardizedTarget Then
                    sum = sum * head.Info.TargetStd + head.Info.TargetMean
                End If

                Return sum
            End If

            If head.LegacyModel IsNot Nothing Then
                Return head.LegacyModel.Predict(vector)
            End If

            Return Double.NaN
        End Function

        ''' <summary>
        ''' 仅使用蛋白序列和底物 SMILES 预测三项 log10 动力学参数。
        ''' </summary>
        Public Function Predict(sequences As String(), smiles As String(),
                                Optional ids As String() = Nothing) As SMRUCC.genomics.Analysis.CataPro.CataProPredictionSet
            If sequences Is Nothing Then Throw New ArgumentNullException(NameOf(sequences))
            If smiles Is Nothing Then Throw New ArgumentNullException(NameOf(smiles))
            If sequences.Length <> smiles.Length Then
                Throw New ArgumentException("蛋白序列数量和 SMILES 数量不一致")
            End If
            If Heads.Count = 0 Then Throw New InvalidOperationException("轻量模型尚未训练或装载")

            Dim n As Integer = sequences.Length
            Dim resultIds As String() = resolveIds(ids, n)
            Dim kcat(n - 1) As Double
            Dim km(n - 1) As Double
            Dim activity(n - 1) As Double

            For i As Integer = 0 To n - 1
                kcat(i) = Double.NaN
                km(i) = Double.NaN
                activity(i) = Double.NaN

                Dim vector As Double() = Nothing
                Dim [error] As String = Nothing

                If Not Encoder.TryEncode(sequences(i), smiles(i), vector, [error]) Then Continue For

                Dim values As Double() = predictFromVector(vector)

                kcat(i) = values(0)
                km(i) = values(1)
                activity(i) = values(2)
            Next

            Return New SMRUCC.genomics.Analysis.CataPro.CataProPredictionSet With {
                .Ids = resultIds,
                .Smiles = smiles,
                .Kcat = kcat,
                .Km = km,
                .Activity = activity
            }
        End Function

        ''' <summary>
        ''' 只编码一条蛋白序列特征，用于固定底物的优化评分循环。
        ''' </summary>
        ''' <param name="sequence">酶氨基酸序列。</param>
        ''' <param name="error">编码失败时的错误说明。</param>
        ''' <returns>蛋白特征向量；编码失败时返回 <c>Nothing</c>。</returns>
        Public Function EncodeProteinFeature(sequence As String, ByRef [error] As String) As Double()
            If Encoder Is Nothing Then
                Encoder = New LightKcatFeatureEncoder(Options.Features)
            End If

            Return Encoder.EncodeProteinFeature(sequence, [error])
        End Function

        ''' <summary>
        ''' 只编码一个底物 SMILES 特征，可在固定底物的批量评分中预先计算一次。
        ''' </summary>
        ''' <param name="smiles">底物 SMILES 字符串。</param>
        ''' <param name="error">编码失败时的错误说明。</param>
        ''' <returns>底物特征向量；编码失败时返回 <c>Nothing</c>。</returns>
        Public Function EncodeSubstrateFeature(smiles As String, ByRef [error] As String) As Double()
            If Encoder Is Nothing Then
                Encoder = New LightKcatFeatureEncoder(Options.Features)
            End If

            Return Encoder.EncodeMoleculeFeature(smiles, [error])
        End Function

        ''' <summary>
        ''' 使用已编码的蛋白和底物特征预测三项 log10 动力学参数。
        ''' </summary>
        ''' <param name="proteinFeature">蛋白特征向量。</param>
        ''' <param name="substrateFeature">底物特征向量。</param>
        ''' <returns>依次为 log10 kcat、log10 Km 和 log10 activity 的长度 3 数组。</returns>
        Public Function PredictEncoded(proteinFeature As Double(), substrateFeature As Double()) As Double()
            If Encoder Is Nothing Then
                Encoder = New LightKcatFeatureEncoder(Options.Features)
            End If

            If proteinFeature Is Nothing OrElse proteinFeature.Length <> Encoder.ProteinDimension Then
                Throw New ArgumentException(
                    $"蛋白特征维度应为 {Encoder.ProteinDimension}",
                    NameOf(proteinFeature))
            End If
            If substrateFeature Is Nothing OrElse substrateFeature.Length <> Encoder.MoleculeDimension Then
                Throw New ArgumentException(
                    $"底物特征维度应为 {Encoder.MoleculeDimension}",
                    NameOf(substrateFeature))
            End If

            Dim vector(Encoder.FeatureDimension - 1) As Double

            Call Array.Copy(proteinFeature, 0, vector, 0, Encoder.ProteinDimension)
            Call Array.Copy(substrateFeature, 0, vector,
                            Encoder.ProteinDimension,
                            Encoder.MoleculeDimension)

            Return predictFromVector(vector)
        End Function

        Private Function predictFromVector(vector As Double()) As Double()
            If Heads.Count = 0 Then Throw New InvalidOperationException("轻量模型尚未训练或装载")

            Dim values As Double() = {Double.NaN, Double.NaN, Double.NaN}
            Dim head As LightKcatHead = Nothing

            If Heads.TryGetValue(KcatTarget, head) Then
                values(0) = predictHead(head, head.Scaler.Transform(vector))
            End If
            If Heads.TryGetValue(KmTarget, head) Then
                values(1) = predictHead(head, head.Scaler.Transform(vector))
            End If

            Dim kcatValid As Boolean = Not Double.IsNaN(values(0)) AndAlso Not Double.IsInfinity(values(0))
            Dim kmValid As Boolean = Not Double.IsNaN(values(1)) AndAlso Not Double.IsInfinity(values(1))

            If Options.DeriveActivity Then
                If kcatValid AndAlso kmValid Then
                    values(2) = values(0) - values(1)
                End If
            ElseIf Heads.TryGetValue(ActivityTarget, head) Then
                values(2) = predictHead(head, head.Scaler.Transform(vector))
            End If

            Return values
        End Function

        ''' <summary>把模型写入目录，包括特征参数、标准化器、各目标头基回归器和融合权重。</summary>
        Public Sub SaveModel(modelDir As String)
            If Heads.Count = 0 Then Throw New InvalidOperationException("模型尚未训练，无法保存")

            Call Directory.CreateDirectory(modelDir)
            Call File.WriteAllText(
                Path.Combine(modelDir, "options.json"),
                JsonSerializer.Serialize(Options, New JsonSerializerOptions With {.WriteIndented = True}),
                Encoding.UTF8)

            Dim targets As String() = Heads.Keys.OrderBy(Function(k) targetOrder(k)).ToArray()
            Call File.WriteAllLines(Path.Combine(modelDir, "targets.txt"), targets, Encoding.UTF8)

            For Each target As String In targets
                Dim head As LightKcatHead = Heads(target)
                Dim targetDir As String = Path.Combine(modelDir, target)

                Call Directory.CreateDirectory(targetDir)
                Call KcatModelText.Save(Path.Combine(targetDir, "scaler.txt"), head.Scaler)

                If head.Info IsNot Nothing Then
                    Call File.WriteAllText(
                        Path.Combine(targetDir, "info.json"),
                        JsonSerializer.Serialize(head.Info, New JsonSerializerOptions With {.WriteIndented = True}),
                        Encoding.UTF8)
                End If

                If head.Members IsNot Nothing AndAlso head.Members.Count > 0 Then
                    Dim membersDir As String = Path.Combine(targetDir, "members")

                    If Directory.Exists(membersDir) Then Directory.Delete(membersDir, True)
                    Call Directory.CreateDirectory(membersDir)

                    Dim meta As New LightKcatBlendMeta()

                    For i As Integer = 0 To head.Members.Count - 1
                        Dim memberDir As String = Path.Combine(membersDir, i.ToString())
                        Call EnsStore.EnsembleModelStore.Save(head.Members(i).Model, memberDir)
                        Call meta.Members.Add(New LightKcatMemberMeta With {
                            .Name = head.Members(i).Name,
                            .Weight = head.Members(i).Weight,
                            .FeatureIndices = head.Members(i).FeatureIndices,
                            .Directory = i.ToString()
                        })
                    Next

                    Call File.WriteAllText(
                        Path.Combine(targetDir, "members.json"),
                        JsonSerializer.Serialize(meta, New JsonSerializerOptions With {.WriteIndented = True}),
                        Encoding.UTF8)
                ElseIf head.LegacyModel IsNot Nothing Then
                    Call head.LegacyModel.Save(targetDir)
                Else
                    Throw New InvalidOperationException($"目标 {target} 没有可保存的回归器")
                End If
            Next
        End Sub

        ''' <summary>从目录装载模型。</summary>
        Public Sub LoadModel(modelDir As String)
            If Not Directory.Exists(modelDir) Then
                Throw New DirectoryNotFoundException($"轻量模型目录不存在：{modelDir}")
            End If

            Dim optionsPath As String = Path.Combine(modelDir, "options.json")
            Dim targetsPath As String = Path.Combine(modelDir, "targets.txt")

            If Not File.Exists(optionsPath) OrElse Not File.Exists(targetsPath) Then
                Throw New FileNotFoundException("轻量模型目录缺少 options.json 或 targets.txt", modelDir)
            End If

            Dim loadedOptions As LightKcatOptions = JsonSerializer.Deserialize(Of LightKcatOptions)(File.ReadAllText(optionsPath, Encoding.UTF8))
            If loadedOptions Is Nothing Then Throw New InvalidDataException("轻量模型参数为空")

            Dim [error] As String = Nothing
            If Not loadedOptions.Validate([error]) Then Throw New InvalidDataException([error])

            Me.Options = loadedOptions
            Me.Encoder = New LightKcatFeatureEncoder(Me.Options.Features)
            Me.Heads.Clear()

            For Each target As String In File.ReadAllLines(targetsPath, Encoding.UTF8)
                If String.IsNullOrWhiteSpace(target) Then Continue For

                Dim targetName As String = target.Trim()
                Dim targetDir As String = Path.Combine(modelDir, targetName)
                Dim scalerPath As String = Path.Combine(targetDir, "scaler.txt")
                Dim infoPath As String = Path.Combine(targetDir, "info.json")
                Dim membersPath As String = Path.Combine(targetDir, "members.json")

                If Not Directory.Exists(targetDir) Then
                    Throw New DirectoryNotFoundException($"缺少目标模型目录：{targetDir}")
                End If

                Dim scaler As FeatureScaler = KcatModelText.Load(Of FeatureScaler)(scalerPath)
                Dim info As LightKcatHeadInfo = Nothing

                If File.Exists(infoPath) Then
                    info = JsonSerializer.Deserialize(Of LightKcatHeadInfo)(File.ReadAllText(infoPath, Encoding.UTF8))
                End If

                Dim head As New LightKcatHead With {
                    .Target = targetName,
                    .Scaler = scaler,
                    .Info = info
                }

                If File.Exists(membersPath) Then
                    Dim meta As LightKcatBlendMeta = JsonSerializer.Deserialize(Of LightKcatBlendMeta)(
                        File.ReadAllText(membersPath, Encoding.UTF8))

                    If meta Is Nothing OrElse meta.Members Is Nothing Then
                        Throw New InvalidDataException($"目标 {targetName} 的融合元数据为空")
                    End If

                    For Each item As LightKcatMemberMeta In meta.Members
                        Dim memberDir As String = Path.Combine(targetDir, "members", item.Directory)
                        Dim loaded As Object = EnsStore.EnsembleModelStore.LoadModel(memberDir)
                        Dim regressor As Ens.IRegressor = TryCast(loaded, Ens.IRegressor)

                        If regressor Is Nothing Then
                            Throw New InvalidDataException($"成员 {item.Name} 不是回归器")
                        End If

                        Call head.Members.Add(New LightKcatMember With {
                            .Name = item.Name,
                            .Weight = item.Weight,
                            .FeatureIndices = item.FeatureIndices,
                            .Model = regressor
                        })
                    Next
                Else
                    Dim loaded As Ens.IRegressor = EnsStore.EnsembleModelStore.LoadRegressor(targetDir)
                    Dim voting As Ens.VotingRegressor = TryCast(loaded, Ens.VotingRegressor)

                    If voting Is Nothing Then
                        Throw New InvalidDataException($"目标 {targetName} 的旧模型不是 VotingRegressor")
                    End If

                    head.LegacyModel = voting
                End If

                Heads(targetName) = head
            Next
        End Sub

        Private Shared Function resolveIds(ids As String(), n As Integer) As String()
            If ids IsNot Nothing AndAlso ids.Length = n Then Return ids

            Dim generated(n - 1) As String

            For i As Integer = 0 To n - 1
                generated(i) = "sample" & (i + 1)
            Next

            Return generated
        End Function

        Private Shared Function targetOrder(name As String) As Integer
            Select Case If(name, "").ToLowerInvariant()
                Case KcatTarget : Return 0
                Case KmTarget : Return 1
                Case ActivityTarget : Return 2
                Case Else : Return 9
            End Select
        End Function

        Private Shared Function targetNameOf(target As CataProTarget) As String
            Select Case target
                Case CataProTarget.Kcat : Return KcatTarget
                Case CataProTarget.Km : Return KmTarget
                Case Else : Return ActivityTarget
            End Select
        End Function

        ''' <summary>计算回归指标，供训练报告和对比测试复用。</summary>
        Public Shared Function evaluate(observed As Double(), predicted As Double()) As LightKcatMetrics
            If observed Is Nothing OrElse predicted Is Nothing Then
                Throw New ArgumentNullException("observed/predicted")
            End If
            If observed.Length <> predicted.Length Then
                Throw New ArgumentException("观测值与预测值长度不一致")
            End If

            Dim n As Integer = observed.Length
            If n = 0 Then Return New LightKcatMetrics()

            Dim sse As Double = 0, sae As Double = 0, mean As Double = 0

            For i As Integer = 0 To n - 1
                Dim d As Double = predicted(i) - observed(i)
                sse += d * d
                sae += Math.Abs(d)
                mean += observed(i)
            Next

            mean /= n
            Dim sst As Double = 0

            For i As Integer = 0 To n - 1
                sst += (observed(i) - mean) ^ 2
            Next

            Return New LightKcatMetrics With {
                .Count = n,
                .Rmse = Math.Sqrt(sse / n),
                .Mae = sae / n,
                .R2 = If(sst > 0, 1.0 - sse / sst, Double.NaN),
                .Pearson = correlation(observed, predicted),
                .Spearman = correlation(ranks(observed), ranks(predicted))
            }
        End Function

        Private Shared Function correlation(a As Double(), b As Double()) As Double
            If a.Length = 0 OrElse a.Length <> b.Length Then Return Double.NaN

            Dim meanA As Double = a.Average()
            Dim meanB As Double = b.Average()
            Dim cov As Double = 0, va As Double = 0, vb As Double = 0

            For i As Integer = 0 To a.Length - 1
                Dim da As Double = a(i) - meanA
                Dim db As Double = b(i) - meanB
                cov += da * db
                va += da * da
                vb += db * db
            Next

            If va <= 0 OrElse vb <= 0 Then Return Double.NaN
            Return cov / Math.Sqrt(va * vb)
        End Function

        Private Shared Function ranks(values As Double()) As Double()
            Dim n As Integer = values.Length
            Dim order As Integer() = Enumerable.Range(0, n).OrderBy(Function(idx) values(idx)).ToArray()
            Dim result(n - 1) As Double
            Dim i As Integer = 0

            While i < n
                Dim j As Integer = i

                While j + 1 < n AndAlso values(order(j + 1)) = values(order(i))
                    j += 1
                End While

                Dim avgRank As Double = (i + j) / 2.0 + 1.0

                For k As Integer = i To j
                    result(order(k)) = avgRank
                Next

                i = j + 1
            End While

            Return result
        End Function

        Private Class sampleRow

            Public Property Features As Double()
            Public Property Label As Double
            Public Property Fold As Integer

        End Class

    End Class

End Namespace
