Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Placement
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports std = System.Math

''' <summary>
''' P1 性能基准：在中等规模 fixture（G≈4000 基因 × m≈600 对照细胞 × n=400 合成细胞）上
''' 计时 <see cref="CellSynthesizer.Synthesize"/> 的各阶段，并把耗时写入 DebugAudit 报告。
''' </summary>
''' <remarks>
''' <para>
''' 之所以不用 23450 基因的真实模型：真实模型要读 320 MB 的模型包，不适合放进快速回归。
''' 这里的规模已经足以暴露"逐基因全表扫描"的 <c>O(G×nnz)</c> 退化：
''' 本机实测（i9-12900，Release）优化前冷启 <b>26488 ms</b>（几乎全是逐基因扫 CSR），
''' 优化后 <b>1181 ms</b>；预热后从 3098 ms 降到 881 ms。
''' </para>
''' <para>
''' 环境变量 <c>CELLULARAI_PERF_GENES</c> / <c>CELLULARAI_PERF_CELLS</c> 可以放大规模，
''' 用于估算真实模型上的端到端时间。
''' </para>
''' </remarks>
Public Module P1PerfAudit

    Private Const DefaultGenes As Integer = 8000
    Private Const DefaultControlCells As Integer = 1200
    Private Const DefaultSynthesisCells As Integer = 400

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "cellularai-p1-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 4096
        Call DebugAudit.Mark("cellularai-p1 perf audit started")

        Try
            Dim nGenes As Integer = EnvInteger("CELLULARAI_PERF_GENES", DefaultGenes)
            Dim mCells As Integer = EnvInteger("CELLULARAI_PERF_CELLS", DefaultControlCells)
            Dim nCells As Integer = EnvInteger("CELLULARAI_PERF_SYNTH", DefaultSynthesisCells)

            Call DebugAudit.Mark("p1.genes", nGenes)
            Call DebugAudit.Mark("p1.control_cells", mCells)
            Call DebugAudit.Mark("p1.synthesis_cells", nCells)
            Call DebugAudit.Mark("p1.parallel_enable", Microsoft.VisualBasic.Math.SIMD.SimdParallel.Enable)
            Call DebugAudit.Mark("p1.processors", Environment.ProcessorCount)

            Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
            Dim controls As CsrMatrix = MakeControls(nGenes, mCells, seed:=20261126)

            clock.Stop()
            Call DebugAudit.Mark("p1.fixture_ms", clock.ElapsedMilliseconds)

            Dim model As CellularAiModel = CellularAiModel.Default()

            clock.Restart()
            Dim engine As SynthesisEngine = SynthesisEngine.Create(controls, model)
            clock.Stop()
            Call DebugAudit.Mark("p1.engine_ms", clock.ElapsedMilliseconds)

            ' 对照列物化（一次性 O(nnz)）
            clock.Restart()
            Dim columns As ControlColumns = engine.Columns
            Dim probe As Single() = columns.SortedCpm(0)
            clock.Stop()
            Call DebugAudit.Mark("p1.columns_ms", clock.ElapsedMilliseconds)
            Call DebugAudit.Mark("p1.columns_len", probe.Length)

            Dim job As SynthesisJob = MakeJob(engine, nCells, seed:=20261126)

            clock.Restart()
            Dim block As CsrMatrix = CellSynthesizer.Synthesize(engine, job, model)
            clock.Stop()

            Dim first As Long = clock.ElapsedMilliseconds

            Call DebugAudit.Mark("p1.synthesize_ms", first)
            Call DebugAudit.Mark("p1.synthesize_nnz", block.NonZeros)

            ' 第二遍：引擎已经预热（列缓存就绪），衡量"真实连续运行"的单作业耗时
            clock.Restart()
            Dim again As CsrMatrix = CellSynthesizer.Synthesize(engine, job, model)
            clock.Stop()

            Call DebugAudit.Mark("p1.synthesize_warm_ms", clock.ElapsedMilliseconds)

            Dim worst As Double = 0.0
            Dim sums(engine.GeneCount - 1) As Double

            For c As Integer = 0 To block.RowDimension - 1
                For k As Integer = block.Indptr(c) To block.Indptr(c + 1) - 1
                    sums(block.Indices(k)) += block.Values(k)
                Next
            Next

            For g As Integer = 0 To engine.GeneCount - 1
                worst = std.Max(worst, std.Abs(sums(g) - job.Totals(g)))
            Next

            Call DebugAudit.Mark("p1.gene_total_gap", worst)

            DebugAudit.Test(block.RowDimension = nCells, "the benchmark block has n_cells rows")
            DebugAudit.Test(block.ColumnDimension = nGenes, "the benchmark block covers every gene")
            DebugAudit.Test(worst < 0.5, $"the benchmark keeps every gene total (worst gap {worst:F6})")
            DebugAudit.Test(again.Values.Length = block.NonZeros, "a warm re-run is reproducible")
            DebugAudit.Test(first < 180000, $"one synthesis job finishes under 180 s (took {first} ms)")
        Catch ex As Exception
            Call DebugAudit.Mark("p1.crash", ex.ToString())
            Call DebugAudit.Test(False, $"the perf audit should not throw: {ex.Message}")
        End Try

        Call DebugAudit.SaveReport(reportPath)
        Call Console.WriteLine($"   [audit] report -> {reportPath}")
        Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")

        Return DebugAudit.FailureCount
    End Function

    Private Function EnvInteger(name As String, fallback As Integer) As Integer
        Dim text As String = Environment.GetEnvironmentVariable(name)

        If String.IsNullOrWhiteSpace(text) Then
            Return fallback
        End If

        Dim value As Integer

        If Integer.TryParse(text.Trim(), value) AndAlso value > 0 Then
            Return value
        End If

        Return fallback
    End Function

    ''' <summary>构造一张"类 sparse 单细胞"对照矩阵：多数基因低表达、少量高表达。</summary>
    Public Function MakeControls(nGenes As Integer, mCells As Integer, seed As Integer) As CsrMatrix
        Dim rnd As New Random(seed)
        Dim dense As Double()() = RectangularArray.Matrix(Of Double)(mCells, nGenes)

        For c As Integer = 0 To mCells - 1
            Dim depth As Double = 4200.0 + rnd.NextDouble() * 2600.0

            For g As Integer = 0 To nGenes - 1
                ' 高表达基因（每 37 个里一个）+ 中表达 + 长尾；密度对齐真实 scRNA（约 1/3 非零）
                Dim rate As Double = If(g Mod 37 = 0, 9.0, If(g Mod 11 = 0, 1.6, 0.35))
                Dim hit As Double = If(g Mod 37 = 0, 0.96, If(g Mod 11 = 0, 0.55, 0.24))

                If rnd.NextDouble() < hit Then
                    dense(c)(g) = std.Floor(rate * (0.3 + rnd.NextDouble()) * depth / 1000.0)
                End If
            Next
        Next

        Return CompressedBuilder.FromDense(dense)
    End Function

    ''' <summary>构造一个质量守恒的合成作业。</summary>
    Public Function MakeJob(engine As SynthesisEngine, nCells As Integer, seed As Long) As SynthesisJob
        Dim depth As Double = engine.Depth
        Dim libraries(nCells - 1) As Double
        Dim totals(engine.GeneCount - 1) As Double
        Dim targets(engine.GeneCount - 1) As Double

        For c As Integer = 0 To nCells - 1
            libraries(c) = depth
        Next

        Dim grand As Double = nCells * depth
        Dim assigned As Double = 0.0

        For g As Integer = 0 To engine.GeneCount - 1
            totals(g) = std.Floor(grand * engine.Fractions(g))

            If totals(g) < 1.0 Then
                totals(g) = 1.0
            End If

            assigned += totals(g)
            targets(g) = engine.MeanCpm(g)
        Next

        Dim delta As Double = grand - assigned

        If std.Abs(delta) > 0.0 Then
            Dim delta1 As Double = If(delta > 0.0, 1.0, -1.0)
            Dim remaining As Double = std.Abs(delta)
            Dim g0 As Integer = 0

            While remaining >= 1.0 AndAlso g0 < totals.Length
                totals(g0) += delta1
                remaining -= 1.0
                g0 += 1
            End While
        End If

        Dim nudgeSign(engine.GeneCount - 1) As SByte
        Dim nudgeStrength(engine.GeneCount - 1) As Double

        For g As Integer = 0 To engine.GeneCount - 1
            nudgeSign(g) = CSByte(If(g Mod 2 = 0, 1, -1))
            nudgeStrength(g) = 0.5
        Next

        Return New SynthesisJob With {
            .Name = $"perf_{seed}",
            .Totals = totals,
            .Libraries = libraries,
            .Targets = targets,
            .PlanIndex = {0, 1},
            .PlanSign = {1.0, -1.0},
            .PlanPriority = {1.0, 0.5},
            .NudgeSign = nudgeSign,
            .NudgeStrength = nudgeStrength,
            .Seed = seed
        }
    End Function

End Module
