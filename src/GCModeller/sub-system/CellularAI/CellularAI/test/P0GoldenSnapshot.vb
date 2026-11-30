Imports System
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Placement
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports std = System.Math

''' <summary>
''' P0 金标准快照：在<b>性能优化之前</b>把 <see cref="CellSynthesizer.Synthesize"/> 的计数矩阵
''' 写成文本快照，供 <see cref="P2EquivalenceAudit"/> 在重构后逐元素比对。
''' </summary>
''' <remarks>
''' <para>
''' 快照只记录"非零元素"（行=细胞，列=基因），格式为 <c>cell \t gene \t value</c>，
''' 首行是 <c># genes \t cells \t nnz</c>。这也是 <c>CompressedBuilder.FromDense</c> 的输出顺序，
''' 因此"文件逐行相同"等价于"CSR 逐元素相同"。
''' </para>
''' <para>
''' 用法：<c>dotnet run -- p0</c>（只需要在优化之前生成一次）。
''' </para>
''' </remarks>
Public Module P0GoldenSnapshot

    ''' <summary>快照文件放置目录（仓库内的 <c>test\golden</c>，不随 <c>bin</c> 清理丢失）。</summary>
    Public ReadOnly Property GoldenFolder As String
        Get
            ' bin\Debug\net10.0 → test\
            Dim src As String = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..\..\.."))

            Return Path.Combine(src, "golden")
        End Get
    End Property

    ''' <summary>主快照文件。</summary>
    Public ReadOnly Property GoldenFile As String
        Get
            Return Path.Combine(GoldenFolder, "synthesis_snapshot.tsv")
        End Get
    End Property

    ''' <summary>第二份快照（不同 seed），用于区分"同 seed 复现"与"不同 seed 差异"。</summary>
    Public ReadOnly Property GoldenFileAlt As String
        Get
            Return Path.Combine(GoldenFolder, "synthesis_snapshot_seed777.tsv")
        End Get
    End Property

    ''' <summary>快照使用的细胞数。</summary>
    Public Const GoldenCells As Integer = 64

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "cellularai-p0-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 4096
        Call DebugAudit.Mark("cellularai-p0 golden snapshot started")

        Try
            Call Directory.CreateDirectory(GoldenFolder)

            Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
            Dim task As SyntheticTask = SyntheticFixture.Create(nCells:=GoldenCells)
            Dim model As CellularAiModel = CellularAiModel.Default()
            Dim engine As SynthesisEngine = SynthesisEngine.Create(task.Controls(0), model)
            Dim job As SynthesisJob = GoldenJob(task, engine, GoldenCells, seed:=20261126)
            Dim alt As SynthesisJob = GoldenJob(task, engine, GoldenCells, seed:=777)

            Dim block As CsrMatrix = CellSynthesizer.Synthesize(engine, job, model)
            Dim blockAlt As CsrMatrix = CellSynthesizer.Synthesize(engine, alt, model)

            clock.Stop()

            Call Write(GoldenFile, block)
            Call Write(GoldenFileAlt, blockAlt)

            Call DebugAudit.Mark("p0.elapsed_ms", clock.ElapsedMilliseconds)
            Call DebugAudit.Mark("p0.genes", task.GeneCount)
            Call DebugAudit.Mark("p0.cells", GoldenCells)
            Call DebugAudit.Mark("p0.nnz", block.NonZeros)
            Call DebugAudit.Mark("p0.snapshot", GoldenFile)

            DebugAudit.Test(block.RowDimension = GoldenCells, "the golden block has the expected row count")
            DebugAudit.Test(block.ColumnDimension = task.GeneCount, "the golden block covers every gene")
            DebugAudit.Test(File.Exists(GoldenFile), "the golden snapshot is written to disk")
            DebugAudit.Test(block.NonZeros > 0, "the golden block is not empty")
        Catch ex As Exception
            Call DebugAudit.Mark("p0.crash", ex.ToString())
            Call DebugAudit.Test(False, $"the golden snapshot should not throw: {ex.Message}")
        End Try

        Call DebugAudit.SaveReport(reportPath)
        Call Console.WriteLine($"   [audit] report -> {reportPath}")
        Call Console.WriteLine($"   [audit] snapshot -> {GoldenFile}")
        Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")

        Return DebugAudit.FailureCount
    End Function

    ''' <summary>把 CSR 写成 <c>cell / gene / value</c> 三元组文本（行内列升序）。</summary>
    Public Sub Write(path As String, block As CsrMatrix)
        Using stream As New StreamWriter(path, False, Encoding.UTF8)
            Call stream.WriteLine($"# genes={block.ColumnDimension} cells={block.RowDimension} nnz={block.NonZeros}")

            For c As Integer = 0 To block.RowDimension - 1
                For k As Integer = block.Indptr(c) To block.Indptr(c + 1) - 1
                    Call stream.WriteLine(String.Join(vbTab,
                        c.ToString(Globalization.CultureInfo.InvariantCulture),
                        block.Indices(k).ToString(Globalization.CultureInfo.InvariantCulture),
                        block.Values(k).ToString("R", Globalization.CultureInfo.InvariantCulture)))
                Next
            Next
        End Using
    End Sub

    ''' <summary>与 M5 审计同构的守恒作业（总量 = 细胞数 × 深度）。</summary>
    Public Function GoldenJob(task As SyntheticTask, engine As SynthesisEngine,
                              nCells As Integer, seed As Long) As SynthesisJob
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
            .Name = $"golden_{seed}",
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
