' ============================================================================
' CompactNaiveBayesLearner.vb
'
' 朴素贝叶斯的「压实」学习器。
'
' 背景（内存泄漏级问题）：
'   Ensemble 框架自带的 NaiveBayesClassifierLearner 在 Fit 时直接调用
'   Bayesian.Load(x, yIndex, Smoothing)，而 NaiveBayesModel 的构造器会把
'   `_features = table.features` 保存下来
'   （DataMining\Kernel\NaiveBayesModel.vb:68），目的只是为了让派生类可以在
'   构造期统计；统计完成之后这份训练矩阵其实已经没有任何用途，但对象仍然
'   持有它。
'
'   在 metaTraits 的场景中，每个表型都会由 EnsembleFeatureMatrix.ToMatrix
'   新建一份稠密矩阵（样本数 × Pfam 维度，约 38MB）。只要模型对象存在，
'   这份矩阵就无法被 GC 回收 —— 2652 个表型全部训练完成时，累计内存占用
'   会达到 100GB 量级。
'
' 解决办法：
'   Bayesian 提供了 `Restore(...)` 工厂方法（Bayesian.vb:159），它会用同样的
'   频率表/先验重建一个等价模型，并把 `_features` 置为空数组。这里在 Fit 之后
'   立即用 Restore 重建，再包装成 NaiveBayesClassifier 返回，于是模型只保留
'   「类别 × 维度」的频率表（约 3MB），不再钉住整个训练矩阵。
'
'   该写法与 NaiveBayesCodec.LoadModel 的反序列化路径完全一致，因此持久化
'   能力与预测结果都不受影响。
' ============================================================================

Imports Microsoft.VisualBasic.DataMining.Kernel.Classifier
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble

Namespace Traitar.Modules

    ''' <summary>
    ''' 训练后立即丢弃训练矩阵引用的朴素贝叶斯分类基学习器。
    ''' </summary>
    Public NotInheritable Class CompactNaiveBayesLearner : Implements IClassifierLearner

        ''' <summary>加性平滑系数（Laplace 平滑，默认 1.0）</summary>
        Public Property Smoothing As Double = 1.0R

        Public ReadOnly Property Name As String Implements IClassifierLearner.Name
            Get
                Return "naive-bayes"
            End Get
        End Property

        Public Function Fit(x As Double()(), yIndex As Integer(), classes As Double()) As IClassifier Implements IClassifierLearner.Fit
            Dim fitted As Bayesian = Bayesian.Load(x, yIndex, Smoothing)

            ' 统计完成之后重建，丢掉 _features 对训练矩阵的引用
            Dim compact As Bayesian = Bayesian.Restore(
                fitted.Classes,
                fitted.LogPriors,
                fitted.ClassCounts,
                fitted.FeatureWidth,
                fitted.SampleSize,
                fitted.Tables,
                fitted.DistinctCounts,
                fitted.Smoothing)

            Return New NaiveBayesClassifier(compact, classes)
        End Function

    End Class

End Namespace
