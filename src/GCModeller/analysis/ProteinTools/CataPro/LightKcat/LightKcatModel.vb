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
    ''' 单个目标值的回归头：标准化器 + 单模型集成包装的 XGBoost 回归器 + 元数据。
    ''' </summary>
    Public Class LightKcatHead

        ''' <summary>目标名称，取值为 kcat、km 或 activity。</summary>
        Public Property Target As String
        ''' <summary>特征标准化器。</summary>
        Public Property Scaler As FeatureScaler
        ''' <summary>已训练的回归模型。</summary>
        Public Property Model As Ens.VotingRegressor
        ''' <summary>训练与测试指标。</summary>
        Public Property Info As LightKcatHeadInfo

    End Class

    ''' <summary>
    ''' 轻量酶动力学模型：使用紧凑序列/分子特征和三个独立的 XGBoost 回归头，
    ''' 输出与 CataPro 相同量纲的 log10 kcat、log10 Km(mM) 和 log10 activity。
    ''' </summary>
    Public Class LightKcatModel

        Private Const KcatTarget As String = "kcat"
        Private Const KmTarget As String = "km"
        Private Const ActivityTarget As String = "activity"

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

            Dim xTrain As Double()() = trainRows.Select(Function(r) scaler.Transform(r.Features)).ToArray()
            Dim yTrain As Double() = trainRows.Select(Function(r) r.Label).ToArray()

            Call log?.Invoke($"[{targetName}] training xgboost rounds={Options.Rounds} depth={Options.MaxDepth} ensemble={Options.EnsembleSize} features={dims}")

            Dim ensembleSize As Integer = Math.Max(1, Options.EnsembleSize)
            Dim fitted As New List(Of Ens.IRegressor)

            For m As Integer = 0 To ensembleSize - 1
                Dim fitX As Double()() = xTrain
                Dim fitY As Double() = yTrain

                If m > 0 Then
                    Dim random As New Random(Options.Seed + m * 7919)
                    Dim count As Integer = Math.Max(8, CInt(Math.Round(xTrain.Length * 0.85)))
                    Dim indices As Integer() = Enumerable.Range(0, xTrain.Length).
                        OrderBy(Function(i) random.Next()).
                        Take(Math.Min(count, xTrain.Length)).
                        ToArray()

                    fitX = indices.Select(Function(i) xTrain(i)).ToArray()
                    fitY = indices.Select(Function(i) yTrain(i)).ToArray()
                End If

                Dim learner As New Ens.XGBoostRegressorLearner With {
                    .Rounds = Options.Rounds,
                    .MaxDepth = Options.MaxDepth,
                    .Seed = Options.Seed + m * 131
                }

                Call fitted.Add(learner.Fit(fitX, fitY))
            Next

            Dim weights As Double() = Enumerable.Repeat(1.0, fitted.Count).ToArray()
            Dim model As New Ens.VotingRegressor(fitted.ToArray(), weights, dims)

            Dim trainPred As Double() = xTrain.Select(Function(x) model.Predict(x)).ToArray()
            Dim info As New LightKcatHeadInfo With {
                .Target = targetName,
                .TrainCount = trainRows.Count,
                .TestCount = testRows.Count,
                .Train = evaluate(yTrain, trainPred)
            }

            If testRows.Count > 0 Then
                Dim xTest As Double()() = testRows.Select(Function(r) scaler.Transform(r.Features)).ToArray()
                Dim yTest As Double() = testRows.Select(Function(r) r.Label).ToArray()
                Dim predTest As Double() = xTest.Select(Function(x) model.Predict(x)).ToArray()

                info.Test = evaluate(yTest, predTest)
                Call log?.Invoke($"[{targetName}] test rmse={info.Test.Rmse:G5} r2={info.Test.R2:G5}")
            End If

            Dim head As New LightKcatHead With {
                .Target = targetName,
                .Scaler = scaler,
                .Model = model,
                .Info = info
            }

            Heads(targetName) = head
            Return head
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
        ''' <param name="proteinFeature">长度为 <see cref="LightKcatFeatureEncoder.ProteinDimension"/> 的蛋白特征。</param>
        ''' <param name="substrateFeature">长度为 <see cref="LightKcatFeatureEncoder.MoleculeDimension"/> 的底物特征。</param>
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
                values(0) = head.Model.Predict(head.Scaler.Transform(vector))
            End If
            If Heads.TryGetValue(KmTarget, head) Then
                values(1) = head.Model.Predict(head.Scaler.Transform(vector))
            End If

            Dim kcatValid As Boolean = Not Double.IsNaN(values(0)) AndAlso Not Double.IsInfinity(values(0))
            Dim kmValid As Boolean = Not Double.IsNaN(values(1)) AndAlso Not Double.IsInfinity(values(1))

            If Options.DeriveActivity Then
                If kcatValid AndAlso kmValid Then
                    values(2) = values(0) - values(1)
                End If
            ElseIf Heads.TryGetValue(ActivityTarget, head) Then
                values(2) = head.Model.Predict(head.Scaler.Transform(vector))
            End If

            Return values
        End Function

        ''' <summary>把模型写入目录，包括特征参数、标准化器和三个树模型。</summary>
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

                Call head.Model.Save(targetDir)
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

                Dim targetDir As String = Path.Combine(modelDir, target.Trim())
                Dim scalerPath As String = Path.Combine(targetDir, "scaler.txt")
                Dim infoPath As String = Path.Combine(targetDir, "info.json")

                If Not Directory.Exists(targetDir) Then
                    Throw New DirectoryNotFoundException($"缺少目标模型目录：{targetDir}")
                End If

                Dim scaler As FeatureScaler = KcatModelText.Load(Of FeatureScaler)(scalerPath)
                Dim loaded As Ens.IRegressor = EnsStore.EnsembleModelStore.LoadRegressor(targetDir)
                Dim voting As Ens.VotingRegressor = TryCast(loaded, Ens.VotingRegressor)

                If voting Is Nothing Then
                    Throw New InvalidDataException($"目标 {target} 的模型不是 VotingRegressor")
                End If

                Dim info As LightKcatHeadInfo = Nothing

                If File.Exists(infoPath) Then
                    info = JsonSerializer.Deserialize(Of LightKcatHeadInfo)(File.ReadAllText(infoPath, Encoding.UTF8))
                End If

                Heads(target.Trim()) = New LightKcatHead With {
                    .Target = target.Trim(),
                    .Scaler = scaler,
                    .Model = voting,
                    .Info = info
                }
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
