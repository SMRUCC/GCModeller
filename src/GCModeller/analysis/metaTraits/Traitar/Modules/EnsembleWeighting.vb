' ============================================================================
' EnsembleWeighting.vb
'
' 评估每个基学习器的表现，再把评估指标归一化为投票权重：
'   分类 -> 准确率
'   回归 -> R²（负值截断为 0）
' 全部指标都小于等于 0 时退化为等权，避免除零。
'
' 评估方式（见 EnsembleWeightMode）：
'   HoldOut（默认）     单次 80/20 留出，每个学习器只训练一次；总训练量 M
'   CrossValidation     K 折交叉验证，每个学习器训练 F 次；总训练量 M×F
' 样本数少于 MinHoldOutSamples 时一律退回交叉验证。
' ============================================================================

Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports EnsembleCV = Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.CrossValidation

Namespace Traitar.Modules

    ''' <summary>一次性返回原始评估指标与归一化权重</summary>
    Public Class EnsembleWeightResult

        ''' <summary>交叉验证原始指标（分类准确率 / 回归 R²）</summary>
        Public Property Scores As Double()
        ''' <summary>归一化之后的投票权重，与 <see cref="Scores"/> 顺序对齐</summary>
        Public Property Weights As Double()

    End Class

    ''' <summary>
    ''' 权重估计方式
    ''' </summary>
    Public Enum EnsembleWeightMode

        ''' <summary>
        ''' 单次 80/20 留出法（默认）：每个基学习器只训练一次，
        ''' 在留出的 20% 样本上打分。总训练量从 <c>M×F</c> 降到 <c>M</c>。
        ''' </summary>
        <EnumNames("hold-out")> HoldOut = 0

        ''' <summary>
        ''' K 折交叉验证：每个基学习器训练 <c>F</c> 次，指标更稳但耗时是留出法的 F 倍。
        ''' </summary>
        <EnumNames("cv", "crossvalidation", "cross-validation", "kfold", "k-fold")> CrossValidation = 1

    End Enum

    ''' <summary>集成学习基模型的交叉验证加权</summary>
    Public Module EnsembleWeighting

        ''' <summary>
        ''' 留出法把数据切成几份；取第 0 份（1/N）作为测试集。
        ''' </summary>
        Public Const HoldOutPartitions As Integer = 5

        ''' <summary>
        ''' 低于这个样本数时强制退回 K 折交叉验证。
        ''' </summary>
        ''' <remarks>
        ''' 20% 留出在 n=100 时只有 20 个样本，二分类每类可能只剩几个，
        ''' 指标噪声会完全主导权重；此时多折交叉验证更可靠。
        ''' </remarks>
        Public Const MinHoldOutSamples As Integer = 200

        ''' <summary>
        ''' 决定实际使用的权重估计方式：小样本一律走交叉验证。
        ''' </summary>
        Public Function ResolveMode(n As Integer, requested As EnsembleWeightMode) As EnsembleWeightMode
            If n < MinHoldOutSamples Then
                Return EnsembleWeightMode.CrossValidation
            End If

            Return requested
        End Function

        ''' <summary>
        ''' 估计每个分类基学习器的准确率，并归一化为权重。
        ''' </summary>
        ''' <param name="learners">分类基学习器</param>
        ''' <param name="x">0-based 稠密特征矩阵</param>
        ''' <param name="yIndex">0-based 类别索引</param>
        ''' <param name="classes">类别标签值（0..K-1）</param>
        ''' <param name="folds">交叉验证模式下的期望折数，内部会按样本数自适应</param>
        ''' <param name="seed">随机种子</param>
        ''' <param name="mode">评估方式；小样本（n &lt; <see cref="MinHoldOutSamples"/>）自动退回交叉验证</param>
        Public Function EstimateClassifierWeights(learners As IClassifierLearner(),
                                                  x As Double()(),
                                                  yIndex As Integer(),
                                                  classes As Double(),
                                                  folds As Integer,
                                                  Optional seed As Integer = 42,
                                                  Optional degree As Integer = 1,
                                                  Optional mode As EnsembleWeightMode = EnsembleWeightMode.HoldOut) As EnsembleWeightResult

            Dim scores As Double() = New Double(learners.Length - 1) {}

            If x Is Nothing OrElse x.Length = 0 Then
                Return EqualWeights(scores)
            End If

            Dim n As Integer = x.Length
            Dim testFolds As Integer()()

            If ResolveMode(n, mode) = EnsembleWeightMode.HoldOut Then
                ' 单次留出：按类别分层切 5 份，只保留第 0 份作为测试集
                Dim split As Integer()() = EnsembleCV.StratifiedKFold(yIndex, HoldOutPartitions, seed)

                testFolds = New Integer()() {split(0)}
            Else
                Dim cvFolds As Integer = Math.Max(2, Math.Min(Math.Max(folds, 2), Math.Max(2, n \ 2)))

                testFolds = EnsembleCV.StratifiedKFold(yIndex, cvFolds, seed)
            End If

            Dim foldCount As Integer = testFolds.Length
            Dim jobCount As Integer = learners.Length * foldCount
            Dim jobLearner As Integer() = New Integer(jobCount - 1) {}
            Dim jobFold As Integer() = New Integer(jobCount - 1) {}
            Dim corrects As Integer() = New Integer(jobCount - 1) {}
            Dim totals As Integer() = New Integer(jobCount - 1) {}
            Dim k As Integer = 0

            For l As Integer = 0 To learners.Length - 1
                For f As Integer = 0 To foldCount - 1
                    jobLearner(k) = l
                    jobFold(k) = f
                    k += 1
                Next
            Next

            ' 以「学习器 × 测试集」为最小任务粒度：任务之间互不依赖，
            ' 并行粒度足够细才能把任务铺满多核。留出法下每个学习器只有 1 个任务，
            ' 交叉验证下为 F 个任务。
            Call ParallelJobs(jobCount, degree,
                Sub(j)
                    Dim l As Integer = jobLearner(j)
                    Dim testIndex As Integer() = testFolds(jobFold(j))
                    Dim trainIndex As Integer() = EnsembleCV.Complement(n, testIndex)
                    Dim model As IClassifier = Nothing

                    Try
                        model = learners(l).Fit(
                            BootstrapSampler.Resample(x, trainIndex),
                            BootstrapSampler.Resample(yIndex, trainIndex),
                            classes)
                    Catch ex As Exception
                        ' 单个折训练失败（例如类别缺失）不应中断整个加权过程
                        Return
                    End Try

                    Dim correct As Integer = 0
                    Dim total As Integer = 0

                    For Each i As Integer In testIndex
                        Dim predicted As Double = ProbabilityMath.PredictClass(model, x(i))

                        If predicted = classes(yIndex(i)) Then
                            correct += 1
                        End If

                        total += 1
                    Next

                    corrects(j) = correct
                    totals(j) = total
                End Sub)

            Dim sums As New Dictionary(Of Integer, Integer)()
            Dim counts As New Dictionary(Of Integer, Integer)()

            For j As Integer = 0 To jobCount - 1
                Dim l As Integer = jobLearner(j)

                If Not sums.ContainsKey(l) Then
                    sums(l) = 0
                    counts(l) = 0
                End If

                sums(l) += corrects(j)
                counts(l) += totals(j)
            Next

            For l As Integer = 0 To learners.Length - 1
                scores(l) = If(counts(l) > 0, sums(l) / counts(l), 0.0R)
            Next

            Return CreateResult(scores)
        End Function

        ''' <summary>
        ''' 估计每个回归基学习器的 R²，并归一化为权重。
        ''' </summary>
        ''' <param name="learners">回归基学习器</param>
        ''' <param name="x">0-based 稠密特征矩阵</param>
        ''' <param name="y">连续目标值</param>
        ''' <param name="folds">交叉验证模式下的期望折数，内部会按样本数自适应</param>
        ''' <param name="seed">随机种子</param>
        ''' <param name="mode">评估方式；小样本（n &lt; <see cref="MinHoldOutSamples"/>）自动退回交叉验证</param>
        Public Function EstimateRegressorWeights(learners As IRegressorLearner(),
                                                 x As Double()(),
                                                 y As Double(),
                                                 folds As Integer,
                                                 Optional seed As Integer = 42,
                                                 Optional degree As Integer = 1,
                                                 Optional mode As EnsembleWeightMode = EnsembleWeightMode.HoldOut) As EnsembleWeightResult

            Dim scores As Double() = New Double(learners.Length - 1) {}

            If x Is Nothing OrElse x.Length = 0 Then
                Return EqualWeights(scores)
            End If

            Dim n As Integer = x.Length
            Dim holdOut As Boolean = ResolveMode(n, mode) = EnsembleWeightMode.HoldOut
            Dim testFolds As Integer()()

            If holdOut Then
                ' 单次留出：均匀切 5 份，只保留第 0 份作为测试集
                Dim split As Integer()() = EnsembleCV.KFold(n, HoldOutPartitions, seed)

                testFolds = New Integer()() {split(0)}
            Else
                Dim cvFolds As Integer = Math.Max(2, Math.Min(Math.Max(folds, 2), Math.Max(2, n \ 2)))

                testFolds = EnsembleCV.KFold(n, cvFolds, seed)
            End If

            Dim foldCount As Integer = testFolds.Length

            ' R² 的 SST 必须与被打分的样本集一致：留出法只在测试子集上计算
            Dim scoreIndex As Integer() = If(holdOut, testFolds(0), Enumerable.Range(0, n).ToArray())
            Dim mean As Double = scoreIndex.Average(Function(i) y(i))
            Dim sst As Double = scoreIndex.Sum(Function(i) (y(i) - mean) ^ 2)
            Dim jobCount As Integer = learners.Length * foldCount
            Dim jobLearner As Integer() = New Integer(jobCount - 1) {}
            Dim jobFold As Integer() = New Integer(jobCount - 1) {}
            Dim squareErrors As Double() = New Double(jobCount - 1) {}
            Dim totals As Integer() = New Integer(jobCount - 1) {}
            Dim k As Integer = 0

            For l As Integer = 0 To learners.Length - 1
                For f As Integer = 0 To foldCount - 1
                    jobLearner(k) = l
                    jobFold(k) = f
                    k += 1
                Next
            Next

            Call ParallelJobs(jobCount, degree,
                Sub(j)
                    Dim l As Integer = jobLearner(j)
                    Dim testIndex As Integer() = testFolds(jobFold(j))
                    Dim trainIndex As Integer() = EnsembleCV.Complement(n, testIndex)
                    Dim model As IRegressor = Nothing

                    Try
                        model = learners(l).Fit(
                            BootstrapSampler.Resample(x, trainIndex),
                            BootstrapSampler.Resample(y, trainIndex))
                    Catch ex As Exception
                        Return
                    End Try

                    Dim sumSquared As Double = 0
                    Dim total As Integer = 0

                    For Each i As Integer In testIndex
                        Dim predicted As Double = model.Predict(x(i))

                        If Double.IsNaN(predicted) OrElse Double.IsInfinity(predicted) Then
                            Continue For
                        End If

                        sumSquared += (predicted - y(i)) ^ 2
                        total += 1
                    Next

                    squareErrors(j) = sumSquared
                    totals(j) = total
                End Sub)

            Dim sums As New Dictionary(Of Integer, Double)()
            Dim counts As New Dictionary(Of Integer, Integer)()

            For j As Integer = 0 To jobCount - 1
                Dim l As Integer = jobLearner(j)

                If Not sums.ContainsKey(l) Then
                    sums(l) = 0
                    counts(l) = 0
                End If

                sums(l) += squareErrors(j)
                counts(l) += totals(j)
            Next

            For l As Integer = 0 To learners.Length - 1
                If counts(l) > 0 AndAlso sst > 0 Then
                    scores(l) = Math.Max(0.0R, 1.0R - sums(l) / sst)
                Else
                    scores(l) = 0.0R
                End If
            Next

            Return CreateResult(scores)
        End Function

        ''' <summary>
        ''' 执行独立的评估任务：<paramref name="degree"/> 大于 1 时并行。
        ''' </summary>
        ''' <remarks>
        ''' 每个「学习器 × 折」任务是独立的（各自在自己的切片上训练与预测），
        ''' 任务之间共享同一个只读的 <c>x</c> 矩阵，切片只复制行引用，因此并行安全。
        ''' </remarks>
        Private Sub ParallelJobs(count As Integer, degree As Integer, body As Action(Of Integer))
            If degree <= 1 OrElse count <= 1 Then
                For i As Integer = 0 To count - 1
                    Call body(i)
                Next

                Return
            End If

            Dim options As New System.Threading.Tasks.ParallelOptions With {
                .MaxDegreeOfParallelism = Math.Min(degree, count)
            }

            Call System.Threading.Tasks.Parallel.For(0, count, options, Sub(i) Call body(i))
        End Sub

        ''' <summary>把一组指标归一化为权重；全为 0 时等权</summary>
        Public Function CreateResult(scores As Double()) As EnsembleWeightResult
            If scores Is Nothing OrElse scores.Length = 0 Then
                Return New EnsembleWeightResult With {
                    .Scores = New Double() {},
                    .Weights = New Double() {}
                }
            End If

            Dim weights As Double()

            If scores.All(Function(v) v <= 0.0R) Then
                weights = Enumerable.Repeat(1.0R / scores.Length, scores.Length).ToArray()
            Else
                weights = ProbabilityMath.NormalizeWeights(scores, scores.Length)
            End If

            Return New EnsembleWeightResult With {
                .Scores = CType(scores.Clone(), Double()),
                .Weights = weights
            }
        End Function

        Private Function EqualWeights(scores As Double()) As EnsembleWeightResult
            If scores.Length = 0 Then
                Return CreateResult(scores)
            End If

            Return New EnsembleWeightResult With {
                .Scores = CType(scores.Clone(), Double()),
                .Weights = Enumerable.Repeat(1.0R / scores.Length, scores.Length).ToArray()
            }
        End Function

    End Module
End Namespace
