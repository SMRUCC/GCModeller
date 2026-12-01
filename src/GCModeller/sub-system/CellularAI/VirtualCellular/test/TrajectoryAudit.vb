Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.VirtualCellular.IO
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

''' <summary>
''' 伪时间轨迹审计：验证"松弛层收敛到合成终态"这条核心契约。
''' </summary>
''' <remarks>
''' <para>
''' 关键断言：
''' </para>
''' <list type="number">
''' <item><description><b>不动点</b>：松弛层的迭代终态 <c>x(∞)</c> 必须等于目标 <c>z*</c>
''' （偏置 <c>b</c> 反解正确，否则轨迹末步与合成细胞对不上）；</description></item>
''' <item><description><b>基线</b>：<c>t = 0</c> 的均值恒为 0（干预前），样本向量回到对照水平；</description></item>
''' <item><description><b>末态一致</b>：<c>t = steps</c> 的样本均值等于真正合成出来的细胞均值；</description></item>
''' <item><description><b>收敛性</b>：残差单调下降、无 <c>NaN</c>、形状规整；</description></item>
''' <item><description><b>降级路径</b>：模型没有应答分层视图（<c>W = 0</c>）时退化为一阶弛豫而不是崩掉。</description></item>
''' </list>
''' <para>
''' 报告写 <c>virtualcellular-trajectory-report.json</c>；导出的文件落在临时目录，审计结束即删除。
''' </para>
''' </remarks>
Public Module TrajectoryAudit

    Private Const Cells As Integer = 120
    Private Const Seed As Integer = 20261202

    ''' <summary>
    ''' 步数覆盖"收敛率 <c>(1−ω) + ω·α‖W‖ ≈ 0.62</c>"这条实测曲线：
    ''' 40 步把 8 个 log2 的初偏差压到 1E-8 量级，足够断言"末帧 = 合成细胞"。
    ''' </summary>
    Private Const Steps As Integer = 40

    ''' <summary>与 <see cref="CellularAIPerturbation.DefaultOmega"/> 保持一致。</summary>
    Private Const Omega As Double = 0.5

    ''' <summary>与 <see cref="CellularAIPerturbation.DefaultTolerance"/> 保持一致。</summary>
    Private Const Eps As Double = 0.001

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "virtualcellular-trajectory-report.json")
        Dim folder As String = Path.Combine(Path.GetTempPath(), "vc-trajectory-audit")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 8192
        Call DebugAudit.Mark("virtualcellular trajectory audit started")

        Try
            Dim model As VirtualCellModel = PerturbAudit.SyntheticModel(1200, 200)
            Dim gene As String = model.Genes(0)
            Dim experiment As New CellularAIPerturbation(model, Seed) With {
                .DefaultCells = Cells
            }

            Call DebugAudit.Mark("traj.model", model.ToString())
            Call DebugAudit.Mark("traj.target", gene)

            Call CheckRelaxationFixedPoint(experiment, model)
            Call CheckInterfaceValidation()

            Dim trajectory As PerturbationTrajectory = CheckTrajectory(experiment, gene, model)

            If trajectory IsNot Nothing Then
                Call CheckDegrade(experiment, gene)
                Call CheckExporter(trajectory, folder)
            End If

            Return DebugAudit.FailureCount
        Catch ex As Exception
            Call DebugAudit.Mark("traj.crash", ex.ToString())
            Call DebugAudit.Test(False, $"the trajectory audit should not throw: {ex.Message}")

            Return DebugAudit.FailureCount
        Finally
            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")

            Try
                If Directory.Exists(folder) Then
                    Call Directory.Delete(folder, recursive:=True)
                End If
            Catch ex As Exception
                Call DebugAudit.Mark("traj.cleanup", ex.Message)
            End Try
        End Try
    End Function

    ''' <summary>
    ''' 松弛层的不动点性质：迭代到稳态必须等于目标 <c>z*</c>。
    ''' </summary>
    ''' <remarks>
    ''' 这条断言是整个轨迹方案的地基——偏置 <c>b = f⁻¹(z*) − W·z*</c> 一旦算错，
    ''' 轨迹的末步就会偏离真正合成出来的细胞，而"看起来仍然收敛"，是最难发现的那类错误。
    ''' </remarks>
    Private Sub CheckRelaxationFixedPoint(experiment As CellularAIPerturbation, model As VirtualCellModel)
        Call Console.WriteLine("   [audit] traj: relaxation fixed point")

        Dim coupling As ResponseCoupling = experiment.Coupling
        Dim zStar(model.GeneCount - 1) As Double

        zStar(0) = 8.0
        zStar(1) = -4.0

        If model.GeneCount > 2 Then
            zStar(2) = 1.5
        End If

        Call DebugAudit.Mark("traj.coupling_panels", coupling.PanelCount)
        Call DebugAudit.Mark("traj.coupling_empty", coupling.IsEmpty)

        Dim relax As RelaxationResult = RelaxationLayer.Solve(coupling, zStar, Nothing, 1.0, 500, 1.0E-9)
        Dim terminal As Double() = relax.Terminal
        Dim worst As Double = 0.0

        For g As Integer = 0 To zStar.Length - 1
            worst = std.Max(worst, std.Abs(terminal(g) - zStar(g)))
        Next

        Call DebugAudit.Mark("traj.fixed_point_error", worst)
        Call DebugAudit.Test(worst < 1.0E-4,
                             $"the relaxation converges onto the synthesized terminal state (max error {worst:E3})")
        DebugAudit.Test(relax.Converged, $"the relaxation reports convergence (at step {relax.ConvergedAt})")

        ' 饱和激活的往返
        Dim v As Double = RelaxationLayer.InverseSaturate(zStar(0))
        Dim back As Double = RelaxationLayer.Saturate(v)

        DebugAudit.Test(std.Abs(back - zStar(0)) < 1.0E-9,
                        $"f and f-inverse are mutually consistent ({back} vs {zStar(0)})")
    End Sub

    ''' <summary>ω 越界 / 负步数必须被拒绝。</summary>
    Private Sub CheckInterfaceValidation()
        Call Console.WriteLine("   [audit] traj: parameter validation")

        Dim z(3) As Double

        DebugAudit.Test(Throws(Of ArgumentOutOfRangeException)(
                            Sub() RelaxationLayer.Solve(Nothing, z, Nothing, 0.0, 10, 0.0)),
                        "omega = 0 is rejected")
        DebugAudit.Test(Throws(Of ArgumentOutOfRangeException)(
                            Sub() RelaxationLayer.Solve(Nothing, z, Nothing, 1.5, 10, 0.0)),
                        "omega > 1 is rejected")
        DebugAudit.Test(Throws(Of ArgumentOutOfRangeException)(
                            Sub() RelaxationLayer.Solve(Nothing, z, Nothing, 0.5, -1, 0.0)),
                        "a negative step budget is rejected")
    End Sub

    ''' <summary>端到端轨迹：形状、基线、末态一致性与收敛性。</summary>
    Private Function CheckTrajectory(experiment As CellularAIPerturbation, gene As String,
                                     model As VirtualCellModel) As PerturbationTrajectory
        Call Console.WriteLine("   [audit] traj: end to end")

        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        Dim trajectory As PerturbationTrajectory = experiment.RunTrajectory(
            {gene}, InterventionMode.Overexpression, Cells, 1.0, Steps, Omega, Eps, 30)

        clock.Stop()
        Call DebugAudit.Mark("traj.elapsed_ms", clock.ElapsedMilliseconds)
        Call DebugAudit.Mark("traj.steps", trajectory.Steps)
        Call DebugAudit.Mark("traj.converged_at", trajectory.ConvergedAt)
        Call DebugAudit.Mark("traj.focus", If(trajectory.FocusGenes, New Integer() {}).Length)
        Call Console.WriteLine($"   [audit] {trajectory}")

        DebugAudit.Test(trajectory.Steps = Steps, $"the step budget is honored ({trajectory.Steps} vs {Steps})")
        DebugAudit.Test(trajectory.MeanZ.GetLength(1) = model.GeneCount, "the trajectory covers the model gene axis")
        DebugAudit.Test(trajectory.Times.Length = Steps + 1, "one pseudo time stamp per frame")
        DebugAudit.Test(std.Abs(trajectory.Times(0)) < 1.0E-12 AndAlso std.Abs(trajectory.Times(Steps) - 1.0) < 1.0E-12,
                        "the pseudo time axis spans 0 .. 1")

        ' ---- 基线 ----
        Dim baselineWorst As Double = 0.0

        For g As Integer = 0 To model.GeneCount - 1
            baselineWorst = std.Max(baselineWorst, std.Abs(trajectory.MeanZ(0, g)))
        Next

        DebugAudit.Mark("traj.baseline_worst", baselineWorst)
        DebugAudit.Test(baselineWorst < 1.0E-12, "frame 0 is the untouched baseline (all log2 z are zero)")

        ' ---- 无 NaN ----
        Dim nan As Integer = 0

        For t As Integer = 0 To Steps
            For g As Integer = 0 To model.GeneCount - 1
                If Double.IsNaN(trajectory.MeanZ(t, g)) OrElse Double.IsInfinity(trajectory.MeanZ(t, g)) Then
                    nan += 1
                End If
            Next
        Next

        DebugAudit.Test(nan = 0, $"the mean trajectories stay finite ({nan} bad cell(s))")

        ' ---- 残差单调下降 ----
        Dim regressions As Integer = 0

        For t As Integer = 2 To Steps
            If trajectory.Residual(t) > trajectory.Residual(t - 1) + 1.0E-9 Then
                regressions += 1
            End If
        Next

        Call DebugAudit.Mark("traj.residual_terminal", trajectory.Residual(Steps))
        DebugAudit.Test(regressions = 0, $"the residual decreases monotonically ({regressions} regression(s))")
        DebugAudit.Test(trajectory.Residual(Steps) < trajectory.Residual(1),
                        "the terminal step is far closer to the fixed point than the first step")

        ' ---- 末态一致 ----
        DebugAudit.Test(ReferenceEquals(trajectory.Trajectory, trajectory.Result.DynamicTrajectory),
                        "DynamicTrajectory is the same matrix as the trajectory samples")
        DebugAudit.Test(trajectory.Trajectory.GetLength(1) = model.GeneCount,
                        "DynamicTrajectory is indexed by [step, gene]")
        DebugAudit.Test(trajectory.Terminal IsNot Nothing AndAlso trajectory.Terminal.Counts IsNot Nothing,
                        "the terminal block carries the synthesized single cell matrix")

        Dim at As Integer = Array.IndexOf(model.Genes, gene)
        Dim samples As Double() = trajectory.Trajectory(Steps, at)
        Dim baselineSamples As Double() = trajectory.Trajectory(0, at)

        DebugAudit.Test(samples IsNot Nothing AndAlso samples.Length = Cells,
                        $"each frame carries one sample per cell ({If(samples, New Double() {}).Length} vs {Cells})")

        Dim mutant As Double = trajectory.Terminal.Result.MutantMeans(at)
        Dim terminalMean As Double = Mean(samples)
        Dim delta As Double = std.Abs(terminalMean - mutant) / std.Max(std.Abs(mutant), 1.0)

        Call DebugAudit.Mark("traj.terminal_mean", terminalMean)
        Call DebugAudit.Mark("traj.mutant_mean", mutant)
        Call DebugAudit.Mark("traj.terminal_delta", delta)
        Call DebugAudit.Mark("traj.baseline_mean", Mean(baselineSamples))

        ' 末帧与合成细胞的偏差受"收敛容差"约束：提前停止时残差 ≤ eps，
        ' 而残差 ≈ ω·|x(t) − z*|，所以 |x − z*| ≤ eps/ω（log2 单位），
        ' 换算成 CPM 的相对偏差就是 2^(eps/ω) − 1。断言直接对着这个理论上界，而不是一个凭空的常数。
        Dim bound As Double = std.Pow(2.0, Eps / Omega) - 1.0

        Call DebugAudit.Mark("traj.terminal_bound", bound)

        DebugAudit.Test(delta <= bound,
                        $"the terminal frame matches the synthesized cells within the convergence bound ({delta:E3} <= {bound:E3})")
        DebugAudit.Test(trajectory.Converged,
                        $"the relaxation reports convergence inside the budget (at frame {trajectory.ConvergedAt})")
        DebugAudit.Test(Mean(baselineSamples) < terminalMean,
                        "the baseline frame sits below the perturbed terminal frame")

        ' 过表达必须让靶基因沿伪时间单调上行。
        ' 这条断言是给"耦合增益未限幅"那个 bug 立的：签名面板很集中时，未限幅的 W·z*
        ' 会把偏置推成巨大的负偏移，轨迹先冲到很深的负值再爬回来——
        ' 不动点仍然正确，但整条曲线是假的。
        Dim baselineMeanCpm As Double = trajectory.MeanCpm(0, at)
        Dim terminalMeanCpm As Double = trajectory.MeanCpm(Steps, at)
        Dim gain As Double = trajectory.CouplingGain

        Call DebugAudit.Mark("traj.coupling_gain", gain)
        Call DebugAudit.Mark("traj.target_cpm_baseline", baselineMeanCpm)
        Call DebugAudit.Mark("traj.target_cpm_terminal", terminalMeanCpm)

        DebugAudit.Test(gain > 0.0 AndAlso gain <= 1.0,
                        $"the coupling gain is bounded in (0, 1] ({gain:0.####})")
        DebugAudit.Test(baselineMeanCpm < terminalMeanCpm,
                        $"an overexpressed target rises along the pseudo time axis ({baselineMeanCpm:F1} -> {terminalMeanCpm:F1} cpm)")

        Dim negative As Integer = 0

        For Each value As Double In samples
            If value < 0.0 Then
                negative += 1
            End If
        Next

        DebugAudit.Test(negative = 0, $"counts never go negative ({negative} bad value(s))")

        ' ---- 焦点基因 ----
        DebugAudit.Test(Array.IndexOf(trajectory.FocusGenes, at) >= 0, "the target gene is always a focus gene")
        DebugAudit.Test(trajectory.FocusGenes.Length <= 31, "the focus set is bounded by the requested top")
        DebugAudit.Test(trajectory.HasSamples(gene), "the target gene carries sample vectors")
        DebugAudit.Test(trajectory.TrackOf(gene) IsNot Nothing, "TrackOf returns the target log2 curve")
        DebugAudit.Test(trajectory.SamplesOf(gene)(Steps) IsNot Nothing, "SamplesOf returns the terminal samples")

        ' 单次扰动的结果应当与轨迹末态一致（同一个内核）
        Dim direct As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, 1.0)

        DebugAudit.Test(direct.Result.MutantMeans(at) = trajectory.Terminal.Result.MutantMeans(at),
                        "the trajectory terminal reuses the very same synthesis core")

        Return trajectory
    End Function

    ''' <summary>模型没有应答分层视图时（<c>W = 0</c>）仍然能出轨迹。</summary>
    Private Sub CheckDegrade(experiment As CellularAIPerturbation, gene As String)
        Call Console.WriteLine("   [audit] traj: degraded path (no response panel)")

        Dim bare As VirtualCellModel = PerturbAudit.SyntheticModel(400, 80)
        bare.Bundle.Catalog.Rows = New SummaryRow() {}

        Dim plain As New CellularAIPerturbation(bare, Seed) With {
            .DefaultCells = 60
        }

        Call DebugAudit.Mark("traj.degrade_panels", plain.Coupling.PanelCount)
        DebugAudit.Test(plain.Coupling.IsEmpty, "a model without response panels yields an empty coupling operator")

        Dim trajectory As PerturbationTrajectory = plain.RunTrajectory(
            {bare.Genes(0)}, InterventionMode.Overexpression, 60, 1.0, 10, 0.5, 1.0E-4, 10)

        Dim at As Integer = 0
        Dim policy As Double = trajectory.MeanZ(10, at)

        Call DebugAudit.Mark("traj.degrade_terminal_z", policy)
        DebugAudit.Test(policy > 0.0, $"the degraded relaxation still climbs toward the terminal target ({policy:F3})")
        DebugAudit.Test(trajectory.Residual(10) < trajectory.Residual(1), "the degraded relaxation still contracts")
    End Sub

    ''' <summary>导出层：三个产物都要落盘。</summary>
    Private Sub CheckExporter(trajectory As PerturbationTrajectory, folder As String)
        Call Console.WriteLine("   [audit] traj: exporter")

        If Directory.Exists(folder) Then
            Call Directory.Delete(folder, recursive:=True)
        End If

        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()

        Call TrajectoryExporter.Write(trajectory, folder, "csv", samples:=False)

        clock.Stop()
        Call DebugAudit.Mark("traj.export_ms", clock.ElapsedMilliseconds)

        Dim mean As String = Path.Combine(folder, TrajectoryExporter.MeanFile)
        Dim terminal As String = Path.Combine(folder, TrajectoryExporter.TerminalFolder)

        DebugAudit.Test(File.Exists(mean), $"the mean table is written ({mean})")
        DebugAudit.Test(Directory.Exists(terminal), $"the terminal matrix is written ({terminal})")
        DebugAudit.Test(Not File.Exists(Path.Combine(folder, TrajectoryExporter.SamplesFile)),
                        "the sample table is skipped when samples = FALSE")

        If File.Exists(mean) Then
            Dim lines As String() = File.ReadAllLines(mean)

            Call DebugAudit.Mark("traj.mean_rows", lines.Length)
            DebugAudit.Test(lines.Length = (trajectory.Steps + 1) * trajectory.FocusGenes.Length + 1,
                            "the mean table has one row per frame and focus gene")
            DebugAudit.Test(lines(0).StartsWith("step,pseudo_time,gene", StringComparison.Ordinal),
                            "the mean table header is stable")
        End If
    End Sub

    Private Function Mean(values As Double()) As Double
        If values Is Nothing OrElse values.Length = 0 Then
            Return 0.0
        End If

        Dim sum As Double = 0.0

        For Each value As Double In values
            sum += value
        Next

        Return sum / values.Length
    End Function

    Private Function Throws(Of T As Exception)(action As Action) As Boolean
        Try
            Call action()
        Catch ex As T
            Return True
        Catch ex As Exception
            Return False
        End Try

        Return False
    End Function

End Module
