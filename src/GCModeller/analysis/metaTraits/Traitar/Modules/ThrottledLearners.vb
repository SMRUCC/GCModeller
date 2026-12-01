' ============================================================================
' ThrottledLearners.vb
'
' 一部分基学习器「天生不擅长并行」：XGBoost（TGBoost）在每一个分裂点上都会
' 用 minLength:=1 发起全核分块并行，随机森林同样会在建树时铺满线程。
' 实测（见 test\ParallelScalingProbe.vb）：
'
'   SVM       16 并发 → 8.4x 加速
'   Logistic  16 并发 → 6.6x 加速
'   XGBoost   16 并发 → 1.0~1.2x（关掉内部分块并行后甚至 0.72x）
'
' 也就是说：这类学习器**并发越多越慢**。它们必须被限流到少量车道，
' 剩下的核交给 SVM / 逻辑回归 / 朴素贝叶斯，才能把整机吃满。
'
' 这里用「包装学习器 + 全局信号量」实现限流，包装之后的类型仍然实现
' IClassifierLearner / IRegressorLearner，因此对训练器完全透明。
' ============================================================================

Imports System
Imports System.Threading
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble

Namespace Traitar.Modules

    ''' <summary>并发车道控制</summary>
    Public Module LearnerLanes

        ''' <summary>不擅长并行的学习器最多允许同时训练多少个</summary>
        ''' <remarks>
        ''' 取值不宜过小：被限流的学习器会阻塞调用线程，车道太少会让并行槽位
        ''' 全部卡在信号量上，反而降低整机利用率。24 核 → 6 条车道。
        ''' </remarks>
        Public ReadOnly Property NonScalingLanes As Integer
            Get
                Return Math.Max(2, Environment.ProcessorCount \ 4)
            End Get
        End Property

        Friend ReadOnly gate As New SemaphoreSlim(NonScalingLanes, NonScalingLanes)

    End Module

    ''' <summary>限流型分类基学习器</summary>
    Public NotInheritable Class ThrottledClassifierLearner : Implements IClassifierLearner

        Private ReadOnly wrapped As IClassifierLearner

        Public Sub New(wrapped As IClassifierLearner)
            If wrapped Is Nothing Then
                Throw New ArgumentNullException(NameOf(wrapped))
            End If

            Me.wrapped = wrapped
        End Sub

        ''' <summary>被包装的学习器</summary>
        Public ReadOnly Property Inner As IClassifierLearner
            Get
                Return wrapped
            End Get
        End Property

        Public ReadOnly Property Name As String Implements IClassifierLearner.Name
            Get
                Return wrapped.Name
            End Get
        End Property

        Public Function Fit(x As Double()(), yIndex As Integer(), classes As Double()) As IClassifier Implements IClassifierLearner.Fit
            Call LearnerLanes.gate.Wait()

            Try
                Return wrapped.Fit(x, yIndex, classes)
            Finally
                Call LearnerLanes.gate.Release()
            End Try
        End Function

    End Class

    ''' <summary>限流型回归基学习器</summary>
    Public NotInheritable Class ThrottledRegressorLearner : Implements IRegressorLearner

        Private ReadOnly wrapped As IRegressorLearner

        Public Sub New(wrapped As IRegressorLearner)
            If wrapped Is Nothing Then
                Throw New ArgumentNullException(NameOf(wrapped))
            End If

            Me.wrapped = wrapped
        End Sub

        Public ReadOnly Property Inner As IRegressorLearner
            Get
                Return wrapped
            End Get
        End Property

        Public ReadOnly Property Name As String Implements IRegressorLearner.Name
            Get
                Return wrapped.Name
            End Get
        End Property

        Public Function Fit(x As Double()(), y As Double()) As IRegressor Implements IRegressorLearner.Fit
            Call LearnerLanes.gate.Wait()

            Try
                Return wrapped.Fit(x, y)
            Finally
                Call LearnerLanes.gate.Release()
            End Try
        End Function

    End Class

End Namespace
