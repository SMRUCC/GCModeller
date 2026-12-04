' ============================================================================
' EnsembleLearnerFactory.vb
'
' 按表型的数据类型与类别数量动态组合基学习器：
'
'   boolean / 二分类 categorical -> 朴素贝叶斯 + SVM + 逻辑回归 + XGBoost
'   多分类 categorical           -> 朴素贝叶斯 + SVM
'   numeric                      -> 随机森林 + 岭回归 + MLR + 贝叶斯回归 + SVR + XGBoost
'
' 逻辑回归与 XGBoost 的分类适配器只支持二分类，随机森林没有分类适配器，
' 因此必须在工厂层面按 classCount 守卫。
' ============================================================================

Imports System.Collections.Generic
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble

Namespace Traitar.Modules

    ''' <summary>参与集成的基学习器算法</summary>
    Public Enum EnsembleAlgorithm

        NaiveBayes = 0
        Logistic = 1
        Svm = 2
        XGBoost = 3
        RandomForest = 4
        BayesianRegression = 5
        Ridge = 6
        Mlr = 7
        Lasso = 8

    End Enum

    ''' <summary>
    ''' 一个基学习器的完整描述：算法标识、学习器实例与超参数（超参会写入模型元数据）。
    ''' </summary>
    Public Class EnsembleLearnerSpec

        Public Property Algorithm As EnsembleAlgorithm
        ''' <summary>算法名称，作为持久化 DTO 的 algorithm 字段</summary>
        Public Property Name As String
        ''' <summary>分类学习器（<see cref="Regressor"/> 为空时有效）</summary>
        Public Property Classifier As IClassifierLearner
        ''' <summary>回归学习器（<see cref="Classifier"/> 为空时有效）</summary>
        Public Property Regressor As IRegressorLearner
        ''' <summary>本次训练使用的超参数快照</summary>
        Public Property Parameters As Dictionary(Of String, Double)
        ''' <summary>
        ''' 该学习器是否「不擅长并行」（内部会铺满全部线程，或者并发下明显变慢）。
        ''' 这类学习器会被 <see cref="ThrottledClassifierLearner"/> /
        ''' <see cref="ThrottledRegressorLearner"/> 限流到少量车道。
        ''' </summary>
        Public Property SequentialFit As Boolean

        Public ReadOnly Property IsClassifier As Boolean
            Get
                Return Classifier IsNot Nothing
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return $"{Name} ({If(IsClassifier, "classifier", "regressor")})"
        End Function

    End Class

    ''' <summary>按表型类型组合基学习器</summary>
    Public Module EnsembleLearnerFactory

        ''' <summary>
        ''' 规模基准：样本数不超过这个值时保持原有的树数与 boosting 轮数。
        ''' </summary>
        ''' <remarks>
        ''' 随机森林与 XGBoost 的单次训练成本都近似 <c>规模 × 样本数 × 维度</c>，
        ''' 全量数据（2.6 万样本）时按原参数要跑几分钟，而它们还要参与权重估计与
        ''' 最终训练。超过基准规模之后让规模与样本数成反比，把成本压回常数级。
        ''' </remarks>
        Private Const ScalingBaseline As Integer = 4000
        ''' <summary>随机森林树数的下界</summary>
        Private Const MinTrees As Integer = 50
        ''' <summary>XGBoost 轮数的下界</summary>
        Private Const MinRounds As Integer = 15

        ''' <summary>按样本数收缩随机森林的树数（树数 × 样本数大致恒定）</summary>
        Private Function ScaleTrees(base As Integer, samples As Integer) As Integer
            If samples <= ScalingBaseline Then
                Return base
            End If

            Return Math.Min(base, Math.Max(MinTrees, base * ScalingBaseline \ samples))
        End Function

        ''' <summary>按样本数收缩 XGBoost 的 boosting 轮数</summary>
        Private Function ScaleRounds(base As Integer, samples As Integer) As Integer
            If samples <= ScalingBaseline Then
                Return base
            End If

            Return Math.Min(base, Math.Max(MinRounds, base * ScalingBaseline \ samples))
        End Function

        ''' <summary>
        ''' 分类基学习器组合。
        ''' </summary>
        ''' <param name="classCount">类别数量；等于 2 时追加逻辑回归与 XGBoost</param>
        ''' <param name="dims">特征维度，用于推导 SVM 的默认 gamma</param>
        ''' <param name="compact">精简模式：降低 XGBoost 轮数，便于小样本快速评估</param>
        ''' <param name="samples">本次训练的样本数，用于按规模收缩 XGBoost 轮数</param>
        Public Function CreateClassifiers(classCount As Integer,
                                          Optional dims As Integer = 0,
                                          Optional compact As Boolean = False,
                                          Optional samples As Integer = 0) As EnsembleLearnerSpec()

            Dim list As New List(Of EnsembleLearnerSpec)()
            ' SVM 已改为「不做 RangeTransform 缩放」（详见 ScaledSvmLearners.vb 文件头），
            ' 因此默认 gamma 需要放大 4 倍才能与旧模型的核宽度等价
            Dim gamma As Double = If(dims > 0, ScaledSvmHelper.UnscaledGammaFactor / dims, 0.5R)

            ' 使用压实版本：训练后立即丢弃对训练矩阵的引用，避免每个表型的稠密
            ' 特征矩阵被模型对象长期钉在内存里
            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.NaiveBayes,
                .Name = "naive-bayes",
                .Classifier = New CompactNaiveBayesLearner With {.Smoothing = 1.0R},
                .Parameters = New Dictionary(Of String, Double) From {{"smoothing", 1.0R}}
            })
            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.Svm,
                .Name = "svm",
                .Classifier = New ScaledSvmClassifierLearner With {
                    .C = 1.0R,
                    .Gamma = gamma,
                    .FeatureOffset = 1
                },
                .Parameters = New Dictionary(Of String, Double) From {
                    {"C", 1.0R},
                    {"gamma", gamma},
                    {"featureOffset", 1.0R}
                }
            })

            If classCount = 2 Then
                Dim rounds As Integer = ScaleRounds(If(compact, 10, 30), samples)
                Dim iterations As Integer = If(compact, 500, 2000)

                Call list.Add(New EnsembleLearnerSpec With {
                    .Algorithm = EnsembleAlgorithm.Logistic,
                    .Name = "logistic",
                    .Classifier = New LogisticClassifierLearner With {
                        .Rate = 0.1R,
                        .Iterations = iterations,
                        .Tolerance = 0.0000001R
                    },
                    .Parameters = New Dictionary(Of String, Double) From {
                        {"rate", 0.1R},
                        {"iterations", iterations}
                    }
                })
                Call list.Add(New EnsembleLearnerSpec With {
                    .Algorithm = EnsembleAlgorithm.XGBoost,
                    .Name = "xgboost",
                    .SequentialFit = True,
                    .Classifier = New ThrottledClassifierLearner(
                        New XGBoostClassifierLearner With {
                            .Rounds = rounds,
                            .MaxDepth = 6,
                            .Seed = 42
                        }),
                    .Parameters = New Dictionary(Of String, Double) From {
                        {"rounds", rounds},
                        {"maxDepth", 6.0R},
                        {"seed", 42.0R}
                    }
                })
            End If

            Return list.ToArray()
        End Function

        ''' <summary>
        ''' 回归基学习器组合。
        ''' </summary>
        ''' <param name="dims">特征维度，用于推导 SVM 的默认 gamma</param>
        ''' <param name="compact">精简模式：减少随机森林树数与 XGBoost 轮数</param>
        ''' <param name="samples">
        ''' 参与训练的样本数量。MLR 会在 dims × dims 的矩阵上求解正规方程，
        ''' 当特征维度大于样本数时必然秩亏、解不稳定，而且单次分配约 dims²×8 字节
        ''' （8000 维即 512MB），因此这种情况下直接跳过 MLR。
        ''' </param>
        Public Function CreateRegressors(Optional dims As Integer = 0,
                                         Optional compact As Boolean = False,
                                         Optional samples As Integer = 0) As EnsembleLearnerSpec()

            Dim list As New List(Of EnsembleLearnerSpec)()
            Dim gamma As Double = If(dims > 0, ScaledSvmHelper.UnscaledGammaFactor / dims, 0.5R)
            Dim trees As Integer = ScaleTrees(If(compact, 30, 100), samples)
            Dim rounds As Integer = ScaleRounds(If(compact, 10, 30), samples)

            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.RandomForest,
                .Name = "random-forest",
                .SequentialFit = True,
                .Regressor = New ThrottledRegressorLearner(
                    New RandomForestRegressorLearner With {
                        .TreeCount = trees,
                        .MaxBranch = 2000,
                        .Mtry = 0,
                        .UseGini = False
                    }),
                .Parameters = New Dictionary(Of String, Double) From {
                    {"treeCount", trees},
                    {"maxBranch", 2000.0R}
                }
            })
            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.Ridge,
                .Name = "ridge",
                .Regressor = New RidgeRegressorLearner With {
                    .NumberOfLambdas = 100,
                    .Standardize = True
                },
                .Parameters = New Dictionary(Of String, Double) From {
                    {"numberOfLambdas", 100.0R},
                    {"standardize", 1.0R}
                }
            })
            ' 宽特征（dims >= 样本数）时 MLR 必然秩亏，且会在 d×d 矩阵上分配约
            ' 512MB（8000 维）之后才失败，所以按样本数量直接跳过
            If Not (samples > 0 AndAlso dims >= samples) Then
                Call list.Add(New EnsembleLearnerSpec With {
                    .Algorithm = EnsembleAlgorithm.Mlr,
                    .Name = "mlr",
                    .Regressor = New MlrRegressorLearner(),
                    .Parameters = New Dictionary(Of String, Double)()
                })
            End If
            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.BayesianRegression,
                .Name = "bayesian-regression",
                .Regressor = New BayesianRegressorLearner With {
                    .Bins = 10,
                    .Smoothing = 1.0R,
                    .VarianceFloor = 0.000000001R
                },
                .Parameters = New Dictionary(Of String, Double) From {
                    {"bins", 10.0R},
                    {"smoothing", 1.0R}
                }
            })
            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.Svm,
                .Name = "svr",
                .Regressor = New ScaledSvmRegressorLearner With {
                    .C = 1.0R,
                    .Gamma = gamma,
                    .Epsilon = 0.1R,
                    .FeatureOffset = 1
                },
                .Parameters = New Dictionary(Of String, Double) From {
                    {"C", 1.0R},
                    {"gamma", gamma},
                    {"epsilon", 0.1R}
                }
            })
            Call list.Add(New EnsembleLearnerSpec With {
                .Algorithm = EnsembleAlgorithm.XGBoost,
                .Name = "xgboost",
                .SequentialFit = True,
                .Regressor = New ThrottledRegressorLearner(
                    New XGBoostRegressorLearner With {
                        .Rounds = rounds,
                        .MaxDepth = 6,
                        .Seed = 42
                    }),
                .Parameters = New Dictionary(Of String, Double) From {
                    {"rounds", rounds},
                    {"maxDepth", 6.0R},
                    {"seed", 42.0R}
                }
            })

            Return list.ToArray()
        End Function

    End Module
End Namespace
