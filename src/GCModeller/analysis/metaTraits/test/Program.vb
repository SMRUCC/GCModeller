Imports System
Imports System.Collections.Generic
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging

Module Program

    Sub Main(args As String())
        Dim stdout As TextWriter = Console.Out
        Dim stderr As TextWriter = Console.Error
        Dim only As String = getOption(args, "--only")

        Call DebugAudit.Reset()
        Call Assert.Reset()
        Call DebugAudit.Mark("metaTraits-ensemble", "start")

        ' 训练期间底层库会对空集合/秩亏矩阵产生大量提示，先抑制 console 噪声
        Call Console.SetOut(TextWriter.Null)
        Call Console.SetError(TextWriter.Null)

        Try
            If runSuite(only, "synthetic") Then
                Try
                    Call EnsembleTrainingTest.Run()
                Catch ex As Exception
                    Call Assert.Test(False, $"synthetic suite threw: {ex.GetType.Name}: {ex.Message}")
                End Try
            End If

            If runSuite(only, "realdata") Then
                Try
                    Call RealDataTrainingTest.Run()
                Catch ex As Exception
                    Call Assert.Test(False, $"real-data suite threw: {ex.GetType.Name}: {ex.Message}")
                End Try
            End If
        Finally
            Call Console.SetOut(stdout)
            Call Console.SetError(stderr)
        End Try

        ' 内存审计需要往控制台输出测量结果，因此放在恢复输出之后再跑
        If runSuite(only, "memory") Then
            Try
                Call MemoryProfileTest.Run()
            Catch ex As Exception
                Call Assert.Test(False, $"memory profile suite threw: {ex.GetType.Name}: {ex.Message}")
            End Try
        End If

        ' 流式训练 / 流式预测回归用例
        If runSuite(only, "streaming") Then
            Try
                Call StreamingPipelineTest.Run()
            Catch ex As Exception
                Call Assert.Test(False, $"streaming pipeline suite threw: {ex.GetType.Name}: {ex.Message}")
            End Try
        End If

        ' 增量落盘 / 断点续训
        If runSuite(only, "resume") Then
            Try
                Call ResumeTest.Run()
            Catch ex As Exception
                Call Assert.Test(False, $"resume suite threw: {ex.GetType.Name}: {ex.Message}")
            End Try
        End If

        ' 多核利用率基准（串行 vs 自动并行）
        If runSuite(only, "parallel") Then
            Try
                Call ParallelBenchmarkTest.Run()
            Catch ex As Exception
                Call Assert.Test(False, $"parallel benchmark suite threw: {ex.GetType.Name}: {ex.Message}")
            End Try
        End If

        ' 各基学习器的并行扩展性探针（定位瓶颈，只记录不判定）
        If runSuite(only, "scaling") Then
            Try
                Call ParallelScalingProbe.Run()
            Catch ex As Exception
                Call Assert.Test(False, $"parallel scaling probe threw: {ex.GetType.Name}: {ex.Message}")
            End Try
        End If

        ' IPC 多进程训练（一表型一 batch 子进程）与多线程路径的一致性回归
        If runSuite(only, "ipc") Then
            Try
                Call IpcTrainingTest.Run()
            Catch ex As Exception
                Call Assert.Test(False, $"ipc training suite threw: {ex.GetType.Name}: {ex.Message}")
            End Try
        End If

        Console.WriteLine()
        Console.WriteLine(DebugAudit.Dump(includeRecords:=False))
        Console.WriteLine()

        Dim report As String = Path.Combine(AppContext.BaseDirectory, "metaTraits_ensemble_test_report.json")

        Call DebugAudit.SaveReport(report)

        Console.WriteLine($"report: {report}")
        Console.WriteLine($"assertion failures: {Assert.Failures}")

        For Each message As String In Assert.Messages
            Console.WriteLine($"  FAILED: {message}")
        Next

        Console.WriteLine(If(Assert.Failures = 0, "ALL TESTS PASSED", "TESTS FAILED"))

        Environment.ExitCode = If(Assert.Failures = 0, 0, 1)
    End Sub

    ''' <summary>读取 <c>--only=name</c> 形式的命令行选项</summary>
    Private Function getOption(args As String(), name As String) As String
        If args Is Nothing Then
            Return Nothing
        End If

        For Each arg As String In args
            If arg Is Nothing Then
                Continue For
            End If

            Dim prefix As String = name & "="

            If arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then
                Return arg.Substring(prefix.Length).Trim()
            End If
        Next

        Return Nothing
    End Function

    ''' <summary>
    ''' 判断某个测试套件是否应当执行：未指定 <c>--only</c> 时全部执行，
    ''' 否则只执行名字匹配的套件（支持逗号分隔的多选）
    ''' </summary>
    Private Function runSuite(only As String, name As String) As Boolean
        If String.IsNullOrEmpty(only) Then
            Return True
        End If

        For Each item As String In only.Split(","c)
            If String.Equals(item.Trim(), name, StringComparison.OrdinalIgnoreCase) Then
                Return True
            End If
        Next

        Return False
    End Function

End Module

''' <summary>
''' 测试断言计数器。DebugAudit 是全局模块，底层库对空集合的提示也会写入
''' FailureCount，因此在测试侧单独统计自身的断言结果，避免误判。
''' </summary>
Friend Module Assert

    Public Property Failures As Integer = 0
    Public ReadOnly Property Messages As New List(Of String)()

    Public Sub Reset()
        Failures = 0
        Call Messages.Clear()
    End Sub

    Public Sub Test(condition As Boolean, message As String)
        If Not condition Then
            Failures += 1
            Call Messages.Add(message)
        End If

        Call DebugAudit.Test(condition, message)
    End Sub

    Public Sub AreEqual(Of T)(expected As T, actual As T, message As String)
        If Not EqualityComparer(Of T).Default.Equals(expected, actual) Then
            Failures += 1
            Call Messages.Add($"{message}: expected '{expected}', actual '{actual}'")
        End If

        Call DebugAudit.AreEqual(expected, actual, message)
    End Sub

End Module
