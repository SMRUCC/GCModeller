' ============================================================================
' TraitTrainingTasks.vb
'
' batch 子进程侧的任务入口。
'
' Darwinism.HPC.Parallel 通过「方法名 + 声明类型」在子进程里反射还原任务，
' 因此这里必须是：
'   * 位于 Module（VB 模块 = 静态类）之中；
'   * Public / Shared；
'   * 方法名是普通标识符并且在目标类型内唯一；
'   * 所在程序集在子进程的可探测路径之内（同机场景下由主进程给出的
'     IDelegate.filepath 父目录直接命中 assembly 目录）。
'
' 返回值刻意使用 String（PhenotypeModelIndex 的 JSON 文本）：String 属于
' StreamEmit 的内置基元处理器，跨进程零风险；模型本身由子进程直接落盘，
' 因为 IClassifier/IRegressor 是纯运行时对象，无法跨进程序列化。
' ============================================================================

Imports Darwinism.HPC.Parallel
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Traitar.Modules.Ipc

    ''' <summary>
    ''' 运行在 batch 子进程之中的表型训练任务
    ''' </summary>
    Public Module TraitTrainingTasks

        ''' <summary>
        ''' 训练单个生物表型：还原集成学习训练器 -> 训练 -> 直接落盘 -> 回传索引 JSON
        ''' </summary>
        ''' <param name="problem">主进程装配好的单表型训练载荷</param>
        ''' <returns><see cref="PhenotypeModelIndex"/> 的 JSON 文本</returns>
        <EmitStream(GetType(TraitTrainingProblemFile), Target:=GetType(TraitTrainingProblem))>
        Public Function TrainTraitModel(problem As TraitTrainingProblem) As String
            If problem Is Nothing Then
                Throw New ArgumentNullException(NameOf(problem))
            End If

            Dim trait As PhenotypeTrait = problem.GetTrait()
            Dim model As Models.PhenotypeModel

            Try
                model = TrainModel(problem, trait)
            Catch ex As Exception
                ' 单个表型训练失败不应该让子进程崩溃：把失败状态带回去，
                ' 让主进程在 index.json 之中记录 skipped 以及失败原因
                model = New Models.PhenotypeModel With {
                    .Trait = trait,
                    .Status = "skipped",
                    .SampleCount = problem.SampleCount,
                    .ErrorMessage = $"{ex.GetType.Name}: {ex.Message}"
                }
            End Try

            ' 模型包（EnsembleModelStore）需要在写出之前注册自定义二进制编解码器
            Call ScaledSvmCodecRegistration.EnsureRegistered()

            Dim record As PhenotypeModelIndex = ModelLoader.SaveOne(
                problem.Repository, trait.trait_name, problem.Index, model)

            If problem.Verbose Then
                Call Console.WriteLine($"[pid={Environment.ProcessId}] trait '{record.trait_name}': {record.status}")
            End If

            Return record.GetJson
        End Function

        Private Function TrainModel(problem As TraitTrainingProblem, trait As PhenotypeTrait) As Models.PhenotypeModel
            ' 一个子进程只跑一个表型，表型级并行在子进程内部没有意义；
            ' innerDegree <= 1 说明本进程只应占用一个线程，此时再放开底层数值库的
            ' 内部分块并行会造成跨进程的线程超订
            Dim disableNested As Boolean = problem.InnerDegree <= 1
            Dim innerDegree As Integer = Math.Max(1, problem.InnerDegree)
            Dim trainer As New PhenotypeEnsembleTrainer With {
                .Folds = problem.Folds,
                .Seed = problem.Seed,
                .AutoWeight = problem.AutoWeight,
                .ManualWeights = problem.ManualWeights,
                .MinSamples = problem.MinSamples,
                .Compact = problem.Compact,
                .Verbose = problem.Verbose,
                .Parallel = False,
                .DisableNestedParallelism = disableNested,
                .TargetInnerDegree = innerDegree,
                .MaxDegreeOfParallelism = innerDegree
            }

            Return trainer.TrainMatrix(trait, problem.X, problem.Labels, problem.Dims,
                                       Math.Max(1, problem.InnerDegree))
        End Function

    End Module

End Namespace
