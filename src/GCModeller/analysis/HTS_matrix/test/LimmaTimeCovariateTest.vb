Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.ApplicationServices.Terminal
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Analysis.HTS.DataFrame
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner
Imports std = System.Math

''' <summary>
''' 时间协变量 limma (<see cref="LimmaTimeCovariate.LmFitTimeCovariate"/>) 与 GNU R 的对拍测试。
''' </summary>
''' <remarks>
''' <para>
''' 构造一份 600 基因 × 12 样本的时间序列 counts 矩阵（6 control / 6 treat，两组的取样时间
''' 并不均衡，且同时包含纯时间效应基因与纯生物学分组效应基因）。分别用
''' <c>Rscript test/R/limma_time_covariate_reference.R</c> 的 <c>limma::lmFit(~ group + time)</c>
''' 与本项目实现计算结果并逐值比较。
''' </para>
''' <para>
''' 同时验证：消除时间协变量之后的分组 logFC 与不校正时间的两组比较结果存在明显差异，
''' 说明时间因素确实被模型分离了出去。测试结果通过 <see cref="DebugAudit"/> 记录，
''' JSON 报告写到 <c>report/limma_time_covariate.json</c>。
''' </para>
''' </remarks>
Friend Module LimmaTimeCovariateTest

    Const DefaultRscript As String = "C:\Program Files\R\R-4.5.0\bin\Rscript.exe"
    Const ReportName As String = "limma_time_covariate.json"

    Private failed As Integer = 0
    Private cases As Integer = 0

    ''' <summary>
    ''' 执行时间协变量 limma 的全部对拍用例
    ''' </summary>
    ''' <returns>失败的断言数量</returns>
    Friend Function Run() As Integer
        Dim originMute As Boolean = VBDebugger.Mute

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 8192
        VBDebugger.Mute = True
        failed = 0
        cases = 0

        Call DebugAudit.Mark("limma.time_covariate.audit_started")

        Try
            Call runImpl()
        Catch ex As Exception
            Call check(False, $"time covariate limma audit threw {ex.GetType().Name}: {ex.Message}")
        Finally
            VBDebugger.Mute = originMute
        End Try

        Call Directory.CreateDirectory("report")
        Call DebugAudit.SaveReport(Path.Combine("report", ReportName))
        Call Console.WriteLine($"   [audit] limma time covariate: {DebugAudit.FailureCount} failure(s)")

        Return DebugAudit.FailureCount
    End Function

    Private Sub runImpl()
        Dim rscript As String = Environment.GetEnvironmentVariable("RSCRIPT_EXE")

        If String.IsNullOrEmpty(rscript) Then
            rscript = DefaultRscript
        End If

        If Not File.Exists(rscript) Then
            Call DebugAudit.Mark("limma.time_covariate", $"skipped: Rscript not found at '{rscript}'")
            Return
        End If

        Dim script As String = findUp(Path.Combine("R", "limma_time_covariate_reference.R"))

        If script Is Nothing Then
            Call check(False, "the R reference script 'test/R/limma_time_covariate_reference.R' could not be located")
            Return
        End If

        Dim folder As String = Path.Combine(
            Path.GetTempPath(),
            "hts_matrix_time_covariate_" & Guid.NewGuid().ToString("N").Substring(0, 8)
        )
        Dim inputDir As String = Path.Combine(folder, "input")
        Dim outputDir As String = Path.Combine(folder, "output")

        Call Directory.CreateDirectory(inputDir)

        Try
            Call DebugAudit.Mark("limma.time_covariate.script", script)

            Dim dataset = buildTimeSeriesCounts()
            Dim counts As Matrix = dataset.counts
            Dim sampleInfo As SampleInfo() = dataset.samples
            Dim design As New DataAnalysis(sampleInfo)

            Call DebugAudit.Mark("limma.time_covariate.design", design.ToString())

            ' 写 R 输入：counts.csv + metadata.csv（sample, group, time）
            Call counts.SaveMatrix(Path.Combine(inputDir, "counts.csv"))

            Using writer As New StreamWriter(Path.Combine(inputDir, "metadata.csv"), append:=False, New UTF8Encoding(False))
                Call writer.WriteLine("sample,group,time")

                For i As Integer = 0 To counts.sample_count - 1
                    Dim id As String = counts.sampleID(i)
                    Dim info As SampleInfo = sampleInfo.First(Function(s) s.ID = id)
                    Dim timeHours As Double = parseHours(info.metadata("time"))

                    Call writer.WriteLine($"{id},{info.sample_info},{timeHours.ToString(CultureInfo.InvariantCulture)}")
                Next
            End Using

            Dim result = runRscript(rscript, script, inputDir, outputDir)

            If result.exitCode <> 0 Then
                Call check(False, $"Rscript failed (exit={result.exitCode}): {result.output}")
                Return
            End If

            Dim reference As Matrix = readMatrix(Path.Combine(outputDir, "limma_time.csv"))

            If reference Is Nothing Then
                Call check(False, "time covariate limma reference matrix is missing")
                Return
            End If

            Call crossCheckTimeCovariate(counts, design, sampleInfo, reference)
            Call verifyTimeEffectRemoved(counts, design, sampleInfo)
        Finally
            Try
                Call Directory.Delete(folder, recursive:=True)
            Catch innerEx As Exception
                ' 清理失败不影响测试结论
            End Try
        End Try
    End Sub

    ''' <summary>
    ''' 构造带有时间效应与生物学分组效应的时间序列 counts 数据。
    ''' </summary>
    Private Function buildTimeSeriesCounts() As (counts As Matrix, samples As SampleInfo())
        Const nGene As Integer = 600
        Dim ids As String() = {
            "ctrl_t0", "ctrl_t2", "ctrl_t4", "ctrl_t8", "ctrl_t12", "ctrl_t16",
            "treat_t4", "treat_t8", "treat_t12", "treat_t16", "treat_t20", "treat_t24"
        }
        Dim isTreat As Boolean() = {
            False, False, False, False, False, False,
            True, True, True, True, True, True
        }
        Dim timeHours As Double() = {0, 2, 4, 8, 12, 16, 4, 8, 12, 16, 20, 24}
        Dim depth As Double() = {1.0, 1.25, 0.9, 1.1, 1.35, 0.95, 1.1, 0.85, 1.3, 1.05, 1.2, 0.92}

        Dim rnd As New Random(20261219)
        Dim rows As DataFrameRow() = New DataFrameRow(nGene - 1) {}

        For i As Integer = 0 To nGene - 1
            Dim baseline As Double = 80.0 + rnd.NextDouble() * 4000.0
            Dim timeSlope As Double = 0.0

            If i Mod 4 = 0 Then
                Dim sign As Double = If(i Mod 8 = 0, 1.0, -1.0)
                timeSlope = sign * (0.05 + rnd.NextDouble() * 0.05)
            End If

            Dim groupEffect As Double = 0.0

            If i Mod 10 = 0 Then
                groupEffect = 1.8
            ElseIf i Mod 10 = 5 Then
                groupEffect = -1.8
            End If

            Dim values As Double() = New Double(ids.Length - 1) {}

            For j As Integer = 0 To ids.Length - 1
                Dim log2Mu As Double = timeSlope * timeHours(j) + groupEffect * If(isTreat(j), 1.0, 0.0)
                Dim mu As Double = baseline * depth(j) * (2.0 ^ log2Mu)
                Dim noise As Double = 0.9 + rnd.NextDouble() * 0.2
                Dim value As Double = std.Round(mu * noise)

                If value < 1 Then
                    value = 1
                End If

                values(j) = value
            Next

            rows(i) = New DataFrameRow With {
                .geneID = $"gene_{i + 1}",
                .experiments = values
            }
        Next

        Dim counts As New Matrix With {
            .tag = "limma_time_covariate",
            .sampleID = ids,
            .expression = rows
        }

        ' 让 treat 成为 DataAnalysis.experiment：CreateDataGroups 按首次出现的顺序排列分组
        Dim sampleInfo As New List(Of SampleInfo)

        For Each groupName As String In {"treat", "control"}
            For i As Integer = 0 To ids.Length - 1
                Dim belongs As Boolean = If(groupName = "treat", isTreat(i), Not isTreat(i))

                If belongs Then
                    Dim info As New SampleInfo(ids(i), groupName)

                    ' 刻意使用带单位的字符串，验证计算端对时间 metadata 的解析
                    Call info.setMetadata("time", $"{timeHours(i).ToString(CultureInfo.InvariantCulture)}h")
                    Call sampleInfo.Add(info)
                End If
            Next
        Next

        Return (counts:=counts, samples:=sampleInfo.ToArray)
    End Function

    Private Function parseHours(text As String) As Double
        Dim value As String = text.Trim().TrimEnd("h"c, "H"c)

        Return Double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture)
    End Function

    ' ==================== 对拍 ====================

    Private Sub crossCheckTimeCovariate(counts As Matrix,
                                        design As DataAnalysis,
                                        sampleInfo As SampleInfo(),
                                        reference As Matrix)

        Dim tables As LimmaTable() = counts.LmFitTimeCovariate(design, sampleInfo).ToArray
        Dim columns As String() = {"logFC", "AveExpr", "t", "P.Value", "adj.P.Val", "B"}
        Dim tolerances As Double() = {1.0E-08, 1.0E-08, 1.0E-06, 1.0E-06, 1.0E-06, 1.0E-05}
        Dim mismatches As Integer() = New Integer(columns.Length - 1) {}
        Dim worst As Double() = New Double(columns.Length - 1) {}

        cases += 1

        For Each table As LimmaTable In tables
            Dim rowIndex As Integer = -1

            For i As Integer = 0 To reference.size - 1
                If reference.expression(i).geneID = table.id Then
                    rowIndex = i
                    Exit For
                End If
            Next

            If rowIndex < 0 Then
                Call check(False, $"time covariate limma reference does not contain gene '{table.id}'")
                Continue For
            End If

            Dim values As Double() = {
                table.logFC, table.AveExpr, table.t, table.P_Value, table.adj_P_Val, table.B
            }

            For k As Integer = 0 To values.Length - 1
                Dim expect As Double = reference.expression(rowIndex).experiments(k)
                Dim deviation As Double = relativeDeviation(values(k), expect)

                If deviation > worst(k) Then
                    worst(k) = deviation
                End If
                If deviation > tolerances(k) Then
                    mismatches(k) += 1
                End If
            Next
        Next

        For k As Integer = 0 To columns.Length - 1
            Call DebugAudit.Mark($"limma.time_covariate.{columns(k)}.worst", worst(k))
            Call check(
                mismatches(k) = 0,
                $"time covariate limma {columns(k)} ({mismatches(k)}/{tables.Length} mismatch(es), worst relative deviation {worst(k):R})"
            )
        Next

        ' 结构一致性：显著基因数量
        Dim significant As Integer = tables.Count(Function(t) t.adj_P_Val < 0.05)
        Dim expectedSignificant As Integer = 0

        For i As Integer = 0 To reference.size - 1
            If reference.expression(i).experiments(4) < 0.05 Then
                expectedSignificant += 1
            End If
        Next

        Call check(
            significant = expectedSignificant,
            $"time covariate limma significant gene count: expected {expectedSignificant} but actually is {significant}"
        )
    End Sub

    ''' <summary>
    ''' 验证时间协变量确实分离了时间效应：校正前后分组 logFC 存在明显差异，
    ''' 且纯时间效应基因校正后的分组效应远小于未校正结果。
    ''' </summary>
    Private Sub verifyTimeEffectRemoved(counts As Matrix, design As DataAnalysis, sampleInfo As SampleInfo())
        Dim adjusted As LimmaTable() = counts.LmFitTimeCovariate(design, sampleInfo).ToArray
        Dim unadjusted As LimmaTable() = counts.LmFit(design).ToArray
        Dim unadjustedByGene As Dictionary(Of String, LimmaTable) = unadjusted.ToDictionary(Function(t) t.id)
        Dim maxLogFcShift As Double = 0
        Dim pureTimeCount As Integer = 0
        Dim pureTimeShrunk As Integer = 0

        For i As Integer = 0 To adjusted.Length - 1
            Dim index As Integer = Integer.Parse(adjusted(i).id.Substring("gene_".Length)) - 1
            Dim shift As Double = std.Abs(adjusted(i).logFC - unadjustedByGene(adjusted(i).id).logFC)

            If shift > maxLogFcShift Then
                maxLogFcShift = shift
            End If

            ' 下标从 0 开始：index Mod 4 = 0 为纯时间效应基因，index Mod 5 <> 0 不携带分组效应
            If index Mod 4 = 0 AndAlso index Mod 5 <> 0 Then
                pureTimeCount += 1

                If std.Abs(adjusted(i).logFC) < std.Abs(unadjustedByGene(adjusted(i).id).logFC) Then
                    pureTimeShrunk += 1
                End If
            End If
        Next

        cases += 1

        Call DebugAudit.Mark("limma.time_covariate.max_logfc_shift", maxLogFcShift)
        Call check(
            maxLogFcShift > 0.2,
            $"time covariate should alter the group logFC estimate (max |adjusted - unadjusted| = {maxLogFcShift:R})"
        )
        Call check(
            pureTimeShrunk > pureTimeCount / 2,
            $"pure time-effect genes should have smaller adjusted group logFC ({pureTimeShrunk}/{pureTimeCount})"
        )
    End Sub

    Private Sub check(ok As Boolean, msg As String)
        If Not ok Then
            failed += 1
        End If

        Call DebugAudit.Test(ok, msg)
    End Sub

    ''' <summary>
    ''' 相对偏差：<c>|a − b| / max(1, |b|)</c>
    ''' </summary>
    Private Function relativeDeviation(actual As Double, expected As Double) As Double
        If Double.IsNaN(actual) AndAlso Double.IsNaN(expected) Then
            Return 0
        End If
        If Double.IsNaN(actual) OrElse Double.IsNaN(expected) Then
            Return Double.PositiveInfinity
        End If

        Return std.Abs(actual - expected) / std.Max(1.0, std.Abs(expected))
    End Function

    Private Function readMatrix(path As String) As Matrix
        If Not File.Exists(path) Then
            Return Nothing
        End If

        Return Document.LoadMatrixDocument(path, DirectCast(Nothing, Index(Of String)), tqdm:=False)
    End Function

    Private Function runRscript(rscript As String, script As String, inputDir As String, outputDir As String) As (exitCode As Integer, output As String)
        Dim info As New ProcessStartInfo(rscript) With {
            .UseShellExecute = False,
            .RedirectStandardOutput = True,
            .RedirectStandardError = True,
            .CreateNoWindow = True
        }

        Call info.ArgumentList.Add(script)
        Call info.ArgumentList.Add(inputDir)
        Call info.ArgumentList.Add(outputDir)

        Using process As Process = Process.Start(info)
            Dim stdout As String = process.StandardOutput.ReadToEnd()
            Dim stderr As String = process.StandardError.ReadToEnd()

            Call process.WaitForExit()

            Return (process.ExitCode, stdout & stderr)
        End Using
    End Function

    Private Function findUp(relativePath As String) As String
        Dim folder As New DirectoryInfo(AppContext.BaseDirectory)

        For level As Integer = 0 To 6
            If folder Is Nothing Then
                Exit For
            End If

            Dim candidate As String = Path.Combine(folder.FullName, relativePath)

            If File.Exists(candidate) Then
                Return candidate
            End If

            folder = folder.Parent
        Next

        Return Nothing
    End Function

End Module
