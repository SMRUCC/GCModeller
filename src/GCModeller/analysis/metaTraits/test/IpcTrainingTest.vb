' ============================================================================
' IpcTrainingTest.vb
'
' IPC 多进程训练回归用例：
'   1. batch 运行时探测（batch.dll + batch.runtimeconfig.json）；
'   2. 同一份合成数据集分别用「IPC 多进程」与「进程内多线程」训练，
'      比较模型数量、索引条目、状态分布与模型文件名；
'   3. IPC 产物可以被 ModelLoader 正常还原并用于预测；
'   4. batch 运行时缺失时必须自动回退到多线程实现而不是抛异常。
'
' 测试结果通过 DebugAudit 记录（sciBASIC# 的
' Microsoft.VisualBasic.Core\src\ApplicationServices\Debugger\DebugAudit.vb）。
' ============================================================================

Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Models
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar.Modules.Ipc

Friend Module IpcTrainingTest

    Private Const DIMS As Integer = 20
    Private Const FOLDS As Integer = 3

    Public Sub Run()
        Dim dataset As TraitTrainingSet = BuildSyntheticDataset()
        Dim root As String = Path.Combine(AppContext.BaseDirectory, "ipc_training_test")

        Call DebugAudit.Mark("ipc:dataset",
                             $"{dataset.problems.vectors.Length} samples, {dataset.embedding.GetDimensionCount()} dims, {dataset.traits.Length} traits")

        If Directory.Exists(root) Then
            Call Directory.Delete(root, recursive:=True)
        End If
        Call Directory.CreateDirectory(root)

        Dim before As Integer = Assert.Failures

        Try
            Call RunSafe("batch-runtime", Sub() TestBatchRuntime(dataset, root))
            Call RunSafe("fallback", Sub() TestFallback(dataset, root))
            Call RunSafe("contract", Sub() TestContract(dataset, root))
            Call RunSafe("file-name-safety", Sub() TestFileNameSafety())
            Call RunSafe("sparse-payload", Sub() TestSparsePayload())
        Finally
            ' 清理测试产物（保留失败现场没有意义，模型仓库体积不小）
            Try
                If Directory.Exists(root) Then
                    Call Directory.Delete(root, recursive:=True)
                End If
            Catch ex As Exception
                ' 清理失败不影响判定
            End Try
        End Try

        Dim delta As Integer = Assert.Failures - before

        Call DebugAudit.Mark("case:ipc-training", If(delta = 0, "PASS", $"FAIL ({delta} assertion(s))"))
    End Sub

    ''' <summary>batch 运行时探测 + IPC / 多线程双路径一致性</summary>
    Private Sub TestBatchRuntime(dataset As TraitTrainingSet, root As String)
        Dim batchPath As String = FindBatchRuntime()

        Call DebugAudit.Mark("ipc:batch-runtime", If(batchPath, "<missing>"))

        If batchPath Is Nothing Then
            Call Assert.Test(False,
                             "找不到 batch 运行时（batch.dll + batch.runtimeconfig.json），" &
                             "请先构建 GCModeller.slnx 并确认 R# 的 App\net10.0 目录完整")
            Return
        End If

        Call Assert.Test(PhenotypeIpcTrainer.IsAvailable(batchPath), $"batch 运行时可用：{batchPath}")

        Dim ipcDir As String = Path.Combine(root, "ipc_models")
        Dim thrDir As String = Path.Combine(root, "thread_models")
        Dim ipcOutput As String = Nothing
        Dim thrOutput As String = Nothing
        Dim ipcElapsed As Long = 0
        Dim thrElapsed As Long = 0
        Dim ipcLoader As ModelLoader = Nothing
        Dim thrLoader As ModelLoader = Nothing

        Dim ipcTrainer As New PhenotypeEnsembleTrainer With {
            .UseIpc = True,
            .IpcBatchPath = batchPath,
            .IpcProcessCount = 3,
            .Folds = FOLDS,
            .MinSamples = 8,
            .AutoWeight = True,
            .Compact = True,
            .Verbose = True
        }
        Dim thrTrainer As New PhenotypeEnsembleTrainer With {
            .UseIpc = False,
            .Folds = FOLDS,
            .MinSamples = 8,
            .AutoWeight = True,
            .Compact = True,
            .Verbose = True
        }

        Call DebugAudit.Mark("ipc:requested", $"useIpc={ipcTrainer.UseIpc}, batchPath='{ipcTrainer.IpcBatchPath}', resolved='{PhenotypeIpcTrainer.ResolveBatchPath(ipcTrainer.IpcBatchPath)}'")

        Dim watch As Stopwatch = Stopwatch.StartNew()

        ' 记录索引回填顺序：ThreadTask 是「谁先算完谁先回填」，顺序由任务自带序号还原
        Dim completionOrder As New List(Of String)()
        Dim orderLocker As New Object()

        ipcLoader = captureConsole(
            Function() ipcTrainer.TrainEachPersist(
                dataset, ipcDir,
                Sub(record As PhenotypeModelIndex)
                    SyncLock orderLocker
                        Call completionOrder.Add(record.trait_name)
                    End SyncLock
                End Sub),
            ipcOutput)

        Call watch.Stop()
        ipcElapsed = watch.ElapsedMilliseconds

        watch = Stopwatch.StartNew()

        thrLoader = captureConsole(Function() thrTrainer.TrainEachPersist(dataset, thrDir), thrOutput)

        Call watch.Stop()
        thrElapsed = watch.ElapsedMilliseconds

        Call DebugAudit.Mark("ipc:elapsed", $"{ipcElapsed}ms (ipc) vs {thrElapsed}ms (threads)")
        Call DebugAudit.Mark("ipc:console", $"ipc={If(ipcOutput, "").Length} char(s), threads={If(thrOutput, "").Length} char(s)")

        ' --- 1. 确认走的确实是 IPC 而不是静默回退 ---
        Call Assert.Test(outputContains(ipcOutput, "[phenotype/ipc] done"),
                         "IPC 模式实际执行了多进程训练（输出含 [phenotype/ipc] done）")
        Call Assert.Test(Not outputContains(ipcOutput, "fallback to the multi-thread implementation"),
                         "IPC 模式没有发生回退")

        ' --- 1b. 调度器（ThreadTask 池）工作正常 ---
        ' 每个表型都必须回填一次索引：结果按完成先后 yield，由任务自带序号还原顺序
        Call Assert.AreEqual(dataset.traits.Length, completionOrder.Count,
                             $"每个表型都应回填一次索引（完成顺序：{String.Join(" -> ", completionOrder)}）")
        Call DebugAudit.Mark("ipc:completion-order", String.Join(" -> ", completionOrder))
        Call Assert.Test(outputContains(ipcOutput, "[phenotype/ipc] scheduler: tasks=3, slots=3"),
                         "调度器打印了 tasks/slots 摘要（ThreadTask 池已启用）")
        Call Assert.Test(outputContains(ipcOutput, "startInterval=100ms"),
                         "调度器使用了默认的任务启动间隔 100ms")

        ' --- 2. 两条路径的产物结构一致 ---
        Call Assert.Test(ipcLoader IsNot Nothing, "IPC 训练返回了模型加载器")
        Call Assert.Test(thrLoader IsNot Nothing, "多线程训练返回了模型加载器")

        If ipcLoader Is Nothing OrElse thrLoader Is Nothing Then
            Return
        End If

        Call Assert.AreEqual(3, ipcLoader.Index.Length, "IPC 索引记录数量")
        Call Assert.AreEqual(3, thrLoader.Index.Length, "多线程索引记录数量")

        Dim ipcNames As String() = ipcLoader.Index.Select(Function(m) m.trait_name).ToArray()
        Dim thrNames As String() = thrLoader.Index.Select(Function(m) m.trait_name).ToArray()

        Call Assert.Test(ipcNames.SequenceEqual(thrNames),
                         $"两条路径的表型顺序一致：ipc=[{String.Join(",", ipcNames)}] threads=[{String.Join(",", thrNames)}]")

        For i As Integer = 0 To Math.Min(ipcLoader.Index.Length, thrLoader.Index.Length) - 1
            Dim ipcRecord As PhenotypeModelIndex = ipcLoader.Index(i)
            Dim thrRecord As PhenotypeModelIndex = thrLoader.Index(i)

            Call Assert.AreEqual(thrRecord.status, ipcRecord.status, $"表型 '{ipcRecord.trait_name}' 的训练状态一致")
            Call Assert.AreEqual(thrRecord.sampleCount, ipcRecord.sampleCount, $"表型 '{ipcRecord.trait_name}' 的样本数一致")
            Call Assert.AreEqual(thrRecord.ensembleFile, ipcRecord.ensembleFile, $"表型 '{ipcRecord.trait_name}' 的模型文件名一致")
            Call Assert.AreEqual("ensemble", ipcRecord.model_family, $"表型 '{ipcRecord.trait_name}' 的模型家族")
        Next

        Call Assert.Test(ipcLoader.Index.All(Function(m) m.status = "trained"), "全部表型在 IPC 模式下训练成功")

        ' --- 3. IPC 产物可加载、可预测 ---
        Call Assert.Test(File.Exists(Path.Combine(ipcDir, ModelLoader.INDEX_FILE)), "IPC 仓库写出了 index.json")
        Call Assert.Test(File.Exists(Path.Combine(ipcDir, ModelLoader.VOCABULARY_FILE)), "IPC 仓库写出了 pfam_vocabulary.json")

        Dim restored As ModelLoader = ModelLoader.LoadDirectory(ipcDir, verbose:=False)

        Call Assert.AreEqual(3, restored.Models.Count, "从 IPC 仓库还原的模型数量")
        Call Assert.Test(restored.Models.Values.All(Function(m) m.IsTrained()), "还原后的模型全部处于 trained 状态")

        Dim binary As PhenotypeModel = Nothing

        If restored.Models.TryGetValue("demo_binary", binary) AndAlso binary IsNot Nothing Then
            Dim labeled As SupportVector() = dataset.problems.vectors _
                .Where(Function(v) v.labels.ContainsKey("demo_binary")) _
                .ToArray()
            Dim correct As Integer = 0

            For Each row As SupportVector In labeled
                Dim pred As TraitPrediction = binary.Predict(row.Properties, dataset.embedding)

                If String.Equals(pred.predict, row.labels("demo_binary"), StringComparison.OrdinalIgnoreCase) Then
                    correct += 1
                End If
            Next

            Dim accuracy As Double = correct / Math.Max(1, labeled.Length)

            Call DebugAudit.Mark("ipc:accuracy", accuracy.ToString("F4", CultureInfo.InvariantCulture))
            Call Assert.Test(accuracy >= 0.8, $"IPC 还原模型在训练集上的二分类准确率 {accuracy:F3} >= 0.8")
        Else
            Call Assert.Test(False, "IPC 仓库中缺少 demo_binary 模型")
        End If

        ' --- 4. 没有残留的 SocketRef 载荷临时文件 ---
        Dim leaks As Integer = 0
        Dim tempDevice As String = Path.GetTempPath()

        Try
            leaks = Directory.GetFiles(tempDevice, "Parallel-*.sock", SearchOption.TopDirectoryOnly).Length
        Catch ex As Exception
            leaks = 0
        End Try

        Call DebugAudit.Mark("ipc:temp-sock", $"{leaks} file(s) under {tempDevice}")
        Call Assert.Test(leaks < 64, $"临时载荷文件没有被大量残留（当前 {leaks} 个）")
    End Sub

    ''' <summary>batch 运行时不可用时必须自动回退到多线程实现</summary>
    Private Sub TestFallback(dataset As TraitTrainingSet, root As String)
        Dim dir As String = Path.Combine(root, "fallback_models")
        Dim output As String = Nothing
        Dim loader As ModelLoader = Nothing

        ' IpcBatchPath 指向一个不存在的目录，强制触发降级
        Dim deadBatchPath As String = Path.Combine(root, "no_such_batch_runtime")
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .UseIpc = True,
            .IpcBatchPath = deadBatchPath,
            .Folds = FOLDS,
            .MinSamples = 8,
            .Compact = True,
            .Verbose = True
        }

        ' enableFallback = True 才是「静默降级」；默认 False 是硬失败（见 TestContract）
        loader = captureConsole(Function() trainer.TrainEachPersist(dataset, dir, Nothing, enableFallback:=True), output)

        Call Assert.Test(loader IsNot Nothing, "回退路径仍然返回模型加载器")
        Call Assert.AreEqual(3, If(loader Is Nothing, 0, loader.Index.Length), "回退路径的索引记录数量")
        Call Assert.Test(outputContains(output, "fallback to the multi-thread implementation"),
                         "batch 运行时缺失时打印了回退日志")
    End Sub

    ''' <summary>
    ''' 落盘文件名必须是跨平台安全的：Linux 上合法的 ':' '?' '"' 等在 Windows 上非法
    ''' </summary>
    ''' <remarks>
    ''' 表型名里普遍带冒号（<c>enzyme activity: beta-galactosidase (EC3.2.1.23)</c>），
    ''' 若直接用作文件名，在 Linux 上训练出来的仓库在 Windows 上完全无法打开。
    ''' </remarks>
    Private Sub TestFileNameSafety()
        Dim invalid As Char() = {"\"c, "/"c, ":"c, "*"c, "?"c, """"c, "<"c, ">"c, "|"c}
        Dim dirty As String() = {
            "enzyme activity: beta-galactosidase (EC3.2.1.23)",
            "oxygen tolerance: aerobic*",
            "motility: yes/no\maybe",
            "GC percentage? <high>|""low""",
            "trailing dot and space. ",
            "control" & ControlChars.Tab & "char"
        }

        For Each name As String In dirty
            Dim safe As String = ModelLoader.SafeFileName(name, 134, "ensemble")

            For Each c As Char In invalid
                Call Assert.Test(safe.IndexOf(c) < 0,
                                 $"文件名 '{safe}' 不应包含非法字符 '{c}'")
            Next

            For Each c As Char In safe
                Call Assert.Test(c >= " "c, $"文件名 '{safe}' 不应包含控制字符 0x{ASCW(c):X2}")
            Next

            Call Assert.Test(safe.StartsWith("00134_"), $"文件名 '{safe}' 保留了序号前缀")
            Call Assert.Test(safe.EndsWith(".ensemble.json"), $"文件名 '{safe}' 保留了后缀")
        Next

        ' 净化后的名字不能再以点号或空格结尾（Windows 会静默截断）
        Dim sanitized As String = "name with tail. ".SanitizeFileName(alphabetOnly:=False, niceName:=True)

        Call Assert.Test(sanitized = "name with tail", $"SanitizeFileName 去掉了结尾的点号与空格，实际：'{sanitized}'")
        Call Assert.Test(sanitized.Length > 0, "SanitizeFileName 对普通文本保持不变")

        ' 冒号被替换成下划线
        Call Assert.Test(ModelLoader.SafeFileName("enzyme activity: x", 1).Contains("activity_"),
                         "冒号被替换为下划线")
    End Sub

    ''' <summary>
    ''' 载荷编解码：稀疏（float32）往返一致、v1 稠密格式仍可读、体积超限有明确报错
    ''' </summary>
    ''' <remarks>
    ''' 全量训练时单表型稠密载荷可达 2.7 GB，超过 IPC 框架 2 GB 的流上限，
    ''' 表现为含糊的 <c>IOException: Stream was too long</c>；改为稀疏后
    ''' 载荷降到几百 MB，且超限时抛出可执行的 <see cref="TraitPayloadTooLargeException"/>。
    ''' </remarks>
    Private Sub TestSparsePayload()
        Dim dims As Integer = 128
        Dim samples As Integer = 5
        Dim sparse As SparseFeatureRow() = New SparseFeatureRow(samples - 1) {}

        ' 第 0 行全零（必须能原样往返），其余行给出不同的非零分布
        sparse(0) = SparseFeatureRow.Empty

        For i As Integer = 1 To samples - 1
            Dim indices As New List(Of Integer)()
            Dim values As New List(Of Single)()

            For k As Integer = 0 To i * 3
                Call indices.Add((k * 7 + i) Mod dims)
                Call values.Add(CSng(k) / 10.0F + i)
            Next

            ' 去重并升序（真实数据由 ToSparseRow 保证，这里显式构造）
            Dim pairs As New SortedDictionary(Of Integer, Single)()

            For k As Integer = 0 To indices.Count - 1
                pairs(indices(k)) = values(k)
            Next

            Dim slots As Integer() = New Integer(pairs.Count - 1) {}
            Dim numbers As Single() = New Single(pairs.Count - 1) {}
            Dim n As Integer = 0

            For Each pair As KeyValuePair(Of Integer, Single) In pairs
                slots(n) = pair.Key
                numbers(n) = pair.Value
                n += 1
            Next

            sparse(i) = New SparseFeatureRow With {
                .Indices = slots,
                .Values = numbers
            }
        Next

        Dim problem As New TraitTrainingProblem With {
            .Repository = "repo",
            .TraitName = "sparse demo",
            .DataType = "boolean",
            .Dims = dims,
            .Sparse = sparse,
            .Labels = {"true", "false", "true", "false", "true"},
            .Folds = 2,
            .MinSamples = 2,
            .InnerDegree = 1
        }

        Dim codec As New TraitTrainingProblemFile()
        Dim estimated As Long = TraitTrainingProblemFile.EstimatePayloadBytes(problem)

        Call Assert.Test(estimated > 0 AndAlso estimated < 64 * 1024, $"稀疏载荷的估算体积很小（{estimated} B）")

        Dim buffer As Stream = codec.WriteBuffer(problem)
        Dim decoded As TraitTrainingProblem = DirectCast(codec.ReadBuffer(buffer), TraitTrainingProblem)

        Call Assert.AreEqual(samples, decoded.SampleCount, "往返之后样本数不变")
        Call Assert.AreEqual(dims, decoded.Dims, "往返之后维度数不变")
        Call Assert.Test(decoded.Sparse Is Nothing, "子进程侧不再保留稀疏副本")
        Call Assert.AreEqual("sparse demo", decoded.TraitName, "表型名往返一致")

        ' 逐元素比较：非零位等于原值（float32 精度），其余位为 0
        Dim mismatch As Integer = 0
        Dim expected As Double()() = New Double(samples - 1)() {}

        For i As Integer = 0 To samples - 1
            expected(i) = New Double(dims - 1) {}

            For k As Integer = 0 To sparse(i).Count - 1
                expected(i)(sparse(i).Indices(k)) = sparse(i).Values(k)
            Next
        Next

        For i As Integer = 0 To samples - 1
            Dim row As Double() = decoded.X(i)

            If row Is Nothing OrElse row.Length <> dims Then
                mismatch += 1
                Continue For
            End If

            For k As Integer = 0 To dims - 1
                If Math.Abs(row(k) - expected(i)(k)) > 0.0001R Then
                    mismatch += 1
                End If
            Next
        Next

        Call Assert.AreEqual(0, mismatch, "稀疏行展开成稠密矩阵之后逐元素一致")

        ' v1（纯稠密、没有 layout 字节）必须仍然能读
        Call AssertV1Compatibility(dims)

        ' 体积守卫：样本 × 维度超过上限时必须抛出可执行的异常
        Dim huge As New TraitTrainingProblem With {
            .TraitName = "too large",
            .Dims = 13220,
            .X = New Double()() {},
            .Labels = New String(20000 - 1) {}
        }
        Dim caught As Exception = Nothing

        Try
            Call codec.WriteBuffer(huge)
        Catch ex As Exception
            caught = ex
        End Try

        Call Assert.Test(TypeOf caught Is TraitPayloadTooLargeException,
                         $"载荷超限时必须抛出 TraitPayloadTooLargeException，实际：{If(caught Is Nothing, "<no exception>", caught.GetType.Name)}")
        Call Assert.Test(caught IsNot Nothing AndAlso caught.Message.Contains("minGenomes"),
                         "载荷超限的报错给出了可执行的处置建议")
    End Sub

    ''' <summary>手工构造 v1 稠密载荷，验证读端仍兼容旧格式</summary>
    Private Sub AssertV1Compatibility(dims As Integer)
        Dim samples As Integer = 2
        Dim dense As Double()() = {
            New Double(dims - 1) {},
            New Double(dims - 1) {}
        }

        dense(0)(1) = 0.5
        dense(1)(dims - 1) = 1.0

        Dim raw As New MemoryStream()

        Using writer As New BinaryWriter(raw, Text.Encoding.UTF8, leaveOpen:=True)
            Call writer.Write(TraitTrainingProblemFile.MAGIC)
            Call writer.Write(1)          ' v1：没有 layout 字节
            Call writeV1String(writer, "repo")
            Call writeV1String(writer, "v1 demo")
            Call writeV1String(writer, "boolean")
            Call writeV1String(writer, Nothing)
            Call writeV1String(writer, Nothing)
            Call writeV1String(writer, Nothing)
            Call writer.Write(0)          ' Index
            Call writer.Write(dims)
            Call writer.Write(samples)
            Call writer.Write(2)          ' Folds
            Call writer.Write(1)          ' Seed
            Call writer.Write(2)          ' MinSamples
            Call writer.Write(1)          ' InnerDegree
            Call writer.Write(CByte(1))   ' AutoWeight
            Call writer.Write(CByte(0))   ' Compact
            Call writer.Write(CByte(0))   ' Verbose
            Call writer.Write(-1)         ' 没有 manual weights

            Dim rowBytes As Byte() = New Byte(dims * 8 - 1) {}

            For i As Integer = 0 To samples - 1
                Call Array.Clear(rowBytes, 0, rowBytes.Length)
                Call System.Buffer.BlockCopy(dense(i), 0, rowBytes, 0, rowBytes.Length)
                Call writer.Write(rowBytes)
            Next

            Call writeV1String(writer, "true")
            Call writeV1String(writer, "false")
        End Using

        Call raw.Seek(0, SeekOrigin.Begin)

        Dim decoded As TraitTrainingProblem =
            DirectCast(New TraitTrainingProblemFile().ReadBuffer(raw), TraitTrainingProblem)

        Call Assert.AreEqual(samples, decoded.SampleCount, "v1 载荷的样本数读取正确")
        Call Assert.Test(decoded.X IsNot Nothing AndAlso decoded.X(0)(1) = 0.5 AndAlso decoded.X(1)(dims - 1) = 1.0,
                         "v1 稠密载荷逐元素一致")
    End Sub

    Private Sub writeV1String(writer As BinaryWriter, value As String)
        If value Is Nothing Then
            Call writer.Write(-1)
            Return
        End If

        Dim bytes As Byte() = Text.Encoding.UTF8.GetBytes(value)

        Call writer.Write(bytes.Length)
        Call writer.Write(bytes)
    End Sub

    ''' <summary>
    ''' 契约校验：模型仓库目录必填；IPC 不可用时默认硬失败，只有显式
    ''' <c>enableFallback = True</c> 才降级
    ''' </summary>
    Private Sub TestContract(dataset As TraitTrainingSet, root As String)
        Dim trainer As New PhenotypeEnsembleTrainer With {
            .UseIpc = True,
            .Verbose = False
        }
        Dim caught As Exception = Nothing

        Try
            Call trainer.TrainEachPersist(dataset, "")
        Catch ex As Exception
            caught = ex
        End Try

        Call Assert.Test(TypeOf caught Is ArgumentException,
                         $"IPC 模式下未指定模型仓库目录时必须抛出 ArgumentException，实际：{If(caught Is Nothing, "<no exception>", caught.GetType.Name)}")

        ' 默认 enableFallback = False：IPC 不可用时必须抛错，不能静默降级
        Dim strict As New PhenotypeEnsembleTrainer With {
            .UseIpc = True,
            .IpcBatchPath = Path.Combine(root, "no_such_batch_runtime"),
            .Folds = FOLDS,
            .MinSamples = 8,
            .Compact = True,
            .Verbose = False
        }
        Dim strictError As Exception = Nothing

        Try
            Call strict.TrainEachPersist(dataset, Path.Combine(root, "strict_models"))
        Catch ex As Exception
            strictError = ex
        End Try

        Call Assert.Test(TypeOf strictError Is InvalidProgramException,
                         $"enableFallback = False 时 batch 运行时缺失必须抛 InvalidProgramException，实际：{If(strictError Is Nothing, "<no exception>", strictError.GetType.Name)}")
    End Sub

    Private Sub RunSafe(name As String, test As System.Action)
        Try
            Call test()
        Catch ex As Exception
            Dim trace As String = If(ex.StackTrace, "")
            Dim brief As String = trace.Substring(0, Math.Min(800, trace.Length))

            Call Assert.Test(False, $"{name}: {ex.GetType.Name}: {ex.Message} @ {brief}")
        End Try
    End Sub

    ''' <summary>执行闭包并把控制台输出抓取到 <paramref name="output"/></summary>
    Private Function captureConsole(Of T)(action As Func(Of T), ByRef output As String) As T
        Dim stdout As TextWriter = Console.Out
        Dim buffer As New StringWriter()
        Dim result As T = Nothing

        Try
            Call Console.SetOut(buffer)
            result = action()
        Finally
            Call Console.SetOut(stdout)
            output = buffer.ToString()
        End Try

        Return result
    End Function

    Private Function outputContains(output As String, token As String) As Boolean
        If output Is Nothing Then
            Return False
        End If

        Return output.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ''' <summary>
    ''' 寻找同时包含 batch.dll 与 batch.runtimeconfig.json 的目录。
    ''' </summary>
    ''' <remarks>
    ''' 测试宿主（test\bin\...）只会拷贝 batch.dll，不会拷贝它的 runtimeconfig，
    ''' 因此这里再从执行目录向上回溯源码树里的 R# 运行时目录。
    ''' </remarks>
    Private Function FindBatchRuntime() As String
        Dim resolved As String = PhenotypeIpcTrainer.ResolveBatchPath()

        If resolved IsNot Nothing Then
            Return resolved
        End If

        Dim probe As String = AppContext.BaseDirectory

        For i As Integer = 0 To 12
            Dim candidate As String = Path.Combine(probe, "R-sharp", "App", "net10.0")

            If File.Exists(Path.Combine(candidate, PhenotypeIpcTrainer.BATCH_ASSEMBLY)) AndAlso
               File.Exists(Path.Combine(candidate, PhenotypeIpcTrainer.BATCH_RUNTIME_CONFIG)) Then

                Return candidate
            End If

            Dim parent As String = Path.GetFullPath(Path.Combine(probe, ".."))

            If String.Equals(parent, probe, StringComparison.OrdinalIgnoreCase) Then
                Exit For
            End If

            probe = parent
        Next

        Return Nothing
    End Function

    Private Function BuildSyntheticDataset() As TraitTrainingSet
        Dim random As New Random(20261202)
        Dim names As String() = Enumerable.Range(1, DIMS).Select(Function(i) $"PF{i:00000}").ToArray()
        Dim vectors As New List(Of SupportVector)()

        ' 二分类
        For i As Integer = 0 To 39
            Dim label As String = If(i Mod 2 = 0, "true", "false")
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                Dim value As Double = random.NextDouble()

                If label = "true" AndAlso j < 4 Then value += 1.5
                If label = "false" AndAlso j >= 4 AndAlso j < 8 Then value += 1.5

                profile(names(j)) = value
            Next

            vectors.Add(New SupportVector With {
                .id = $"binary_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {{"demo_binary", label}}
            })
        Next

        ' 三分类
        For i As Integer = 0 To 59
            Dim cls As Integer = i Mod 3
            Dim profile As New Dictionary(Of String, Double)()

            For j As Integer = 0 To DIMS - 1
                Dim value As Double = random.NextDouble()

                If cls = 0 AndAlso j < 4 Then value += 2.0
                If cls = 1 AndAlso j >= 4 AndAlso j < 8 Then value += 2.0
                If cls = 2 AndAlso j >= 8 AndAlso j < 12 Then value += 2.0

                profile(names(j)) = value
            Next

            vectors.Add(New SupportVector With {
                .id = $"multi_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {{"demo_multi", $"class{cls}"}}
            })
        Next

        ' 回归
        For i As Integer = 0 To 39
            Dim profile As New Dictionary(Of String, Double)()
            Dim y As Double = 0

            For j As Integer = 0 To DIMS - 1
                Dim value As Double = random.NextDouble()

                profile(names(j)) = value

                If j < 5 Then y += value * (j + 1)
            Next

            vectors.Add(New SupportVector With {
                .id = $"numeric_{i}",
                .Properties = profile,
                .labels = New Dictionary(Of String, String) From {
                    {"demo_numeric", y.ToString("F6", CultureInfo.InvariantCulture)}
                }
            })
        Next

        Dim embedding As New PfamEmbedding With {
            .dimensionNames = names,
            .encoding = PfamEncoding.NormalizedCount,
            .minGenomes = 1
        }
        Dim table As New ProblemTable With {
            .dimensionNames = names,
            .vectors = vectors.ToArray()
        }
        Dim traits As PhenotypeTrait() = {
            New PhenotypeTrait With {
                .trait_name = "demo_binary", .data_type = "boolean", .unit = "boolean",
                .group_1_category = "Demo", .group_2_subcategory = "Binary"
            },
            New PhenotypeTrait With {
                .trait_name = "demo_multi", .data_type = "categorical", .unit = "class",
                .group_1_category = "Demo", .group_2_subcategory = "Multi"
            },
            New PhenotypeTrait With {
                .trait_name = "demo_numeric", .data_type = "numeric (continuous)", .unit = "value",
                .group_1_category = "Demo", .group_2_subcategory = "Regression"
            }
        }

        Return New TraitTrainingSet With {
            .embedding = embedding,
            .problems = table,
            .traits = traits
        }
    End Function

End Module
