' ============================================================================
' ResumeTest.vb
'
' 增量落盘 + 断点续训的回归用例：
'
'   1. 仓库写入器构造时就把 pfam_vocabulary.json 与一份空 index.json 落盘，
'      因此训练开始之前仓库就是可加载的；
'   2. 每完成一个表型，磁盘上的 index.json 立即包含它（不需要等到训练结束）；
'   3. 续训时只训练仓库里尚未完成的表型，新模型的文件序号接在旧记录之后；
'   4. 词表与数据集不一致时在训练前直接报错，且不破坏既有索引；
'   5. skipped（样本不足/训练失败）与模型文件缺失的记录不算完成，下次会重试；
'   6. resume_training = FALSE 时忽略既有索引、全部重训并重建索引。
'
' 用合成数据集（3 个表型、140 样本、20 维），并强制 UseIpc = FALSE，
' 以便在测试进程内完成，不依赖 batch 运行时。
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules.Ipc

Friend Module ResumeTest

    Public Sub Run()
        Dim before As Integer = Assert.Failures
        Dim root As String = Path.Combine(AppContext.BaseDirectory, "resume_models")

        If Directory.Exists(root) Then
            Call Directory.Delete(root, True)
        End If

        Call RunSafe("initial-flush", Sub() TestInitialFlush(root))
        Call RunSafe("resume-skip", Sub() TestResumeSkip(root))
        Call RunSafe("ipc-resume", Sub() TestIpcResume(root))
        Call RunSafe("vocabulary-mismatch", Sub() TestVocabularyMismatch(root))
        Call RunSafe("completed-traits", Sub() TestCompletedTraits(root))
        Call RunSafe("force-retrain", Sub() TestForceRetrain(root))

        Call Directory.Delete(root, True)

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:resume-training", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
    End Sub

    Private Sub RunSafe(name As String, test As System.Action)
        Try
            Call test()
        Catch ex As Exception
            Dim trace As String = If(ex.StackTrace, "")
            Dim brief As String = trace.Substring(0, Math.Min(600, trace.Length))

            Call Assert.Test(False, $"{name}: {ex.GetType.Name}: {ex.Message} @ {brief}")
        End Try
    End Sub

    ''' <summary>训练开始前词表与索引就必须已经在磁盘上，且空仓库可加载</summary>
    Private Sub TestInitialFlush(root As String)
        Dim dir As String = Path.Combine(root, "flush")
        Dim dataset As TraitTrainingSet = EnsembleTrainingTest.BuildSyntheticDataset()
        Dim writer As New ModelStoreWriter(dir, dataset.embedding, dataset.SampleCount(), verbose:=False)

        Call Assert.Test(File.Exists(Path.Combine(dir, ModelLoader.INDEX_FILE)),
                         "构造时就写出了 index.json")
        Call Assert.Test(File.Exists(Path.Combine(dir, ModelLoader.VOCABULARY_FILE)),
                         "训练之前就写出了 pfam_vocabulary.json")

        Dim store As ModelStoreIndex = ModelLoader.LoadIndex(dir)

        Call Assert.Test(store IsNot Nothing, "初始索引可解析")
        Call Assert.AreEqual(0, store.models.Length, "初始索引没有任何模型记录")
        Call Assert.AreEqual(dataset.embedding.GetDimensionCount(), store.dimensions, "索引记录了词表维度")

        ' 索引存在即代表仓库可用（此时模型数为 0）
        Dim loader As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False, lazy:=True)

        Call Assert.AreEqual(0, loader.Index.Length, "空仓库仍然可以正常加载")

        Dim vocabulary As PfamEmbedding = ModelLoader.LoadVocabulary(dir)

        Call Assert.Test(vocabulary IsNot Nothing AndAlso vocabulary.SameVocabulary(dataset.embedding),
                         "落盘的词表与训练集的特征空间一致")
        Call DebugAudit.Mark("resume:initial", $"{store.dimensions} dims, 0 models")
    End Sub

    ''' <summary>续训只训练剩余表型，且每完成一个就刷新磁盘索引</summary>
    Private Sub TestResumeSkip(root As String)
        Dim dir As String = Path.Combine(root, "skip")
        Dim dataset As TraitTrainingSet = EnsembleTrainingTest.BuildSyntheticDataset()
        Dim first As Integer = 0

        Call NewTrainer(topN:=1).TrainEachPersist(dataset, dir, onIndex:=Sub(record) first += 1)

        Call Assert.AreEqual(1, first, "首轮只训练 TopN = 1 个表型")
        Call Assert.AreEqual(1, ModelLoader.LoadIndex(dir).models.Length, "首轮索引有 1 条记录")

        ' 模拟 R 侧续训：用仓库里已经落盘的词表重新装配训练集
        Dim vocabulary As PfamEmbedding = ModelLoader.LoadVocabulary(dir)

        Call Assert.Test(vocabulary IsNot Nothing, "仓库里能读回词表")

        Dim resumedSet As New TraitTrainingSet With {
            .embedding = vocabulary,
            .problems = dataset.problems,
            .traits = dataset.traits
        }
        Dim second As Integer = 0
        Dim onDisk As New List(Of Integer)()

        Call NewTrainer(topN:=3).TrainEachPersist(resumedSet, dir,
            onIndex:=Sub(record)
                        second += 1
                        Call onDisk.Add(ModelLoader.LoadIndex(dir).models.Length)
                    End Sub)

        Call Assert.AreEqual(2, second, $"续训只训练剩余的 2 个表型（实际 {second}）")
        Call Assert.AreEqual(3, ModelLoader.LoadIndex(dir).models.Length, "索引合并为 3 条记录")
        Call Assert.Test(onDisk.SequenceEqual({2, 3}),
                         $"每完成一个表型索引就刷新一次（实际 {String.Join(",", onDisk)}）")

        Dim loader As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False, lazy:=False)

        Call Assert.AreEqual(3, loader.TrainedCount, "续训之后仓库可以加载全部 3 个模型")

        Dim files As String() = loader.Index _
            .Select(Function(item) If(String.IsNullOrEmpty(item.ensembleFile), item.modelFile, item.ensembleFile)) _
            .ToArray()

        Call Assert.AreEqual(3, files.Distinct().Count(), "三个模型的包名互不冲突")
        Call Assert.Test(files.Any(Function(name) name.StartsWith("00001_", StringComparison.Ordinal)),
                         $"新模型的文件序号接在旧记录之后（实际 {String.Join(",", files)}）")
        Call DebugAudit.Mark("resume:skip", $"first=1, resumed=2, files={files.Length}")
    End Sub

    ''' <summary>
    ''' IPC 子进程路径的续训：序号偏移必须穿过 problem.Index 传到子进程，
    ''' 并且主进程按绝对序号回填索引。
    ''' </summary>
    Private Sub TestIpcResume(root As String)
        If Not PhenotypeIpcTrainer.IsAvailable() Then
            Call DebugAudit.Mark("resume:ipc", "SKIPPED (batch runtime is unavailable)")
            Return
        End If

        Dim dir As String = Path.Combine(root, "ipc")
        Dim dataset As TraitTrainingSet = EnsembleTrainingTest.BuildSyntheticDataset()

        ' 首轮只剩 1 个表型：IPC 会因为「只有一个表型」自动降级到线程实现
        Call NewTrainer(topN:=1, useIpc:=True).TrainEachPersist(dataset, dir, enableFallback:=True)

        Call Assert.AreEqual(1, ModelLoader.LoadIndex(dir).models.Length, "首轮写入 1 条记录")

        Dim resumedSet As New TraitTrainingSet With {
            .embedding = ModelLoader.LoadVocabulary(dir),
            .problems = dataset.problems,
            .traits = dataset.traits
        }
        Dim second As Integer = 0

        ' 第二轮剩 2 个表型 -> 真正走 IPC，序号从 1 开始
        Call NewTrainer(topN:=3, useIpc:=True).TrainEachPersist(resumedSet, dir,
            onIndex:=Sub(record) second += 1,
            enableFallback:=True)

        Call Assert.AreEqual(2, second, $"IPC 续训只训练剩余 2 个表型（实际 {second}）")
        Call Assert.AreEqual(3, ModelLoader.LoadIndex(dir).models.Length, "IPC 续训把索引合并为 3 条")

        Dim loader As ModelLoader = ModelLoader.LoadDirectory(dir, verbose:=False, lazy:=False)
        Dim files As String() = loader.Index _
            .Select(Function(item) If(String.IsNullOrEmpty(item.ensembleFile), item.modelFile, item.ensembleFile)) _
            .ToArray()

        Call Assert.AreEqual(3, files.Distinct().Count(), "子进程写出的包名与旧记录不冲突")
        Call Assert.Test(files.Any(Function(name) name.StartsWith("00001_", StringComparison.Ordinal)),
                         $"子进程的文件序号接在旧记录之后（实际 {String.Join(",", files)}）")
        Call DebugAudit.Mark("resume:ipc", $"first=1, resumed=2, files={files.Length}")
    End Sub

    ''' <summary>词表与数据集不一致时必须在训练之前报错，且不破坏既有索引</summary>
    Private Sub TestVocabularyMismatch(root As String)
        Dim dir As String = Path.Combine(root, "mismatch")
        Dim dataset As TraitTrainingSet = EnsembleTrainingTest.BuildSyntheticDataset()

        Call NewTrainer(topN:=1).TrainEachPersist(dataset, dir)

        ' 维度相同、顺序相反：维度检查会通过，必须靠逐项比较拦住
        Dim original As PfamEmbedding = ModelLoader.LoadVocabulary(dir)
        Dim tampered As New PfamEmbedding With {
            .encoding = original.encoding,
            .minGenomes = original.minGenomes,
            .dimensionNames = original.dimensionNames.Reverse().ToArray()
        }
        Dim bad As New TraitTrainingSet With {
            .embedding = tampered,
            .problems = dataset.problems,
            .traits = dataset.traits
        }
        Dim thrown As Type = Nothing
        Dim message As String = Nothing

        Try
            Call NewTrainer(topN:=3).TrainEachPersist(bad, dir)
        Catch ex As Exception
            thrown = ex.GetType()
            message = ex.Message
        End Try

        Call Assert.Test(thrown Is GetType(InvalidOperationException),
                         $"词表不一致时抛出 InvalidOperationException（实际 {If(thrown Is Nothing, "nothing", thrown.Name)}）")
        Call Assert.Test(message IsNot Nothing AndAlso message.IndexOf("vocabulary", StringComparison.OrdinalIgnoreCase) >= 0,
                         $"错误信息指明词表不一致（实际：{message}）")
        Call Assert.AreEqual(1, ModelLoader.LoadIndex(dir).models.Length, "校验失败发生在训练之前，索引没有被改坏")
        Call DebugAudit.Mark("resume:mismatch", If(thrown Is Nothing, "not thrown", thrown.Name))
    End Sub

    ''' <summary>skipped 与文件缺失的记录都不算完成，续训序号接在既有记录之后</summary>
    Private Sub TestCompletedTraits(root As String)
        Dim dir As String = Path.Combine(root, "completed")
        Dim dataset As TraitTrainingSet = EnsembleTrainingTest.BuildSyntheticDataset()
        Dim writer As New ModelStoreWriter(dir, dataset.embedding, dataset.SampleCount(), verbose:=False)

        Call writer.SetIndex(0, New PhenotypeModelIndex With {
            .trait_name = "skipped_demo",
            .status = "skipped",
            .model_family = "ensemble"
        })
        Call writer.SetIndex(1, New PhenotypeModelIndex With {
            .trait_name = "ghost_demo",
            .status = "trained",
            .model_family = "ensemble",
            .ensembleFile = "99999_ghost_demo.ensemble.json"
        })
        Call writer.Complete()

        Dim again As New ModelStoreWriter(dir, dataset.embedding, dataset.SampleCount(),
                                          verbose:=False, resumeTraining:=True)
        Dim completed As HashSet(Of String) = again.CompletedTraits

        Call Assert.Test(Not completed.Contains("skipped_demo"), "skipped 记录不算完成，下一轮会重试")
        Call Assert.Test(Not completed.Contains("ghost_demo"), "模型文件缺失的 trained 记录不算完成")
        Call Assert.AreEqual(2, again.NextIndex, "续训序号接在 2 条既有记录之后")
        Call DebugAudit.Mark("resume:completed", $"{completed.Count} completed of 2 records")
    End Sub

    ''' <summary>resume_training = FALSE 时忽略既有索引、全部重训并重建索引</summary>
    Private Sub TestForceRetrain(root As String)
        Dim dir As String = Path.Combine(root, "force")
        Dim dataset As TraitTrainingSet = EnsembleTrainingTest.BuildSyntheticDataset()

        Call NewTrainer(topN:=1).TrainEachPersist(dataset, dir)

        Call Assert.AreEqual(1, ModelLoader.LoadIndex(dir).models.Length, "重训之前仓库里有 1 条记录")

        Dim retrained As Integer = 0

        Call NewTrainer(topN:=3, resumeTraining:=False).TrainEachPersist(dataset, dir,
            onIndex:=Sub(record) retrained += 1)

        Call Assert.AreEqual(3, retrained, $"resume_training = FALSE 时三个表型全部重训（实际 {retrained}）")
        Call Assert.AreEqual(3, ModelLoader.LoadIndex(dir).models.Length, "索引被重建为 3 条记录")
        Call DebugAudit.Mark("resume:force", $"retrained={retrained}")
    End Sub

    Private Function NewTrainer(Optional topN As Integer = 0,
                                Optional resumeTraining As Boolean = True,
                                Optional useIpc As Boolean = False) As PhenotypeEnsembleTrainer

        Return New PhenotypeEnsembleTrainer With {
            .Verbose = False,
            .Folds = 2,
            .MinSamples = 8,
            .Compact = True,
            .Parallel = False,
            .UseIpc = useIpc,
            .TopN = topN,
            .ResumeTraining = resumeTraining
        }
    End Function

End Module
