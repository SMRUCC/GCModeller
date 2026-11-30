Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Placement
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports std = System.Math

''' <summary>
''' P2 等价性审计：把优化后的 <see cref="CellSynthesizer.Synthesize"/> 结果与
''' <see cref="P0GoldenSnapshot"/> 记录的金标准快照逐元素比对。
''' </summary>
''' <remarks>
''' <para>
''' 判定口径（与需求一致）：<b>允许浮点末位差异</b>，但
''' </para>
''' <list type="bullet">
''' <item><description>每基因的总量必须守恒（差 &lt; 0.5，整数计数 ⇒ 实际必须完全相等）；</description></item>
''' <item><description>非零元素数量与"细胞 × 基因"的位置集合差异比例不超过 0.1%；</description></item>
''' <item><description>逐元素差值的绝对值最大不超过 1（允许边界舍入抖动）。</description></item>
''' </list>
''' <para>
''' 快照缺失时（优化之前没跑过 p0）直接判失败并提示先跑 <c>dotnet run -- p0</c>。
''' </para>
''' </remarks>
Public Module P2EquivalenceAudit

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "cellularai-p2-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 8192
        Call DebugAudit.Mark("cellularai-p2 equivalence audit started")

        Try
            If Not File.Exists(P0GoldenSnapshot.GoldenFile) Then
                DebugAudit.Test(False,
                    $"the golden snapshot is missing: {P0GoldenSnapshot.GoldenFile}; run 'dotnet run -- p0' first")
            Else
                Call Compare("golden", P0GoldenSnapshot.GoldenFile, seed:=20261126)
            End If

            If File.Exists(P0GoldenSnapshot.GoldenFileAlt) Then
                Call Compare("golden_seed777", P0GoldenSnapshot.GoldenFileAlt, seed:=777)
            End If
        Catch ex As Exception
            Call DebugAudit.Mark("p2.crash", ex.ToString())
            Call DebugAudit.Test(False, $"the equivalence audit should not throw: {ex.Message}")
        End Try

        Call DebugAudit.SaveReport(reportPath)
        Call Console.WriteLine($"   [audit] report -> {reportPath}")
        Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")

        Return DebugAudit.FailureCount
    End Function

    Private Sub Compare(label As String, snapshot As String, seed As Long)
        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        Dim task As SyntheticTask = SyntheticFixture.Create(nCells:=P0GoldenSnapshot.GoldenCells)
        Dim model As CellularAiModel = CellularAiModel.Default()
        Dim engine As SynthesisEngine = SynthesisEngine.Create(task.Controls(0), model)
        Dim job As SynthesisJob = P0GoldenSnapshot.GoldenJob(task, engine, P0GoldenSnapshot.GoldenCells, seed)
        Dim block As CsrMatrix = CellSynthesizer.Synthesize(engine, job, model)

        clock.Stop()

        Dim expected As New Dictionary(Of Long, Double)
        Dim header As String = Nothing

        Using reader As New StreamReader(snapshot)
            header = reader.ReadLine()

            While Not reader.EndOfStream
                Dim line As String = reader.ReadLine()

                If String.IsNullOrWhiteSpace(line) Then
                    Continue While
                End If

                Dim parts As String() = line.Split(vbTab)

                If parts.Length < 3 Then
                    Continue While
                End If

                Dim cell As Integer = Integer.Parse(parts(0))
                Dim gene As Integer = Integer.Parse(parts(1))
                Dim value As Double = Double.Parse(parts(2), Globalization.CultureInfo.InvariantCulture)

                expected(CLng(cell) * block.ColumnDimension + gene) = value
            End While
        End Using

        ' ---- 逐元素比较 ----
        Dim total As Long = CLng(block.RowDimension) * block.ColumnDimension
        Dim missing As Long = 0
        Dim mismatch As Long = 0
        Dim maxDelta As Double = 0.0
        Dim current As New HashSet(Of Long)

        For c As Integer = 0 To block.RowDimension - 1
            For k As Integer = block.Indptr(c) To block.Indptr(c + 1) - 1
                Dim key As Long = CLng(c) * block.ColumnDimension + block.Indices(k)

                Call current.Add(key)

                Dim want As Double

                If expected.TryGetValue(key, want) Then
                    Dim delta As Double = std.Abs(want - block.Values(k))

                    If delta > 0.0 Then
                        mismatch += 1
                        maxDelta = std.Max(maxDelta, delta)
                    End If
                Else
                    missing += 1
                    maxDelta = std.Max(maxDelta, block.Values(k))
                End If
            Next
        Next

        Dim extra As Long = 0

        For Each key As Long In expected.Keys
            If Not current.Contains(key) Then
                extra += 1
            End If
        Next

        ' ---- 逐基因总量 ----
        Dim sums(block.ColumnDimension - 1) As Double
        Dim controlSums(block.ColumnDimension - 1) As Double

        For c As Integer = 0 To block.RowDimension - 1
            For k As Integer = block.Indptr(c) To block.Indptr(c + 1) - 1
                sums(block.Indices(k)) += block.Values(k)
            Next
        Next

        For Each entry As KeyValuePair(Of Long, Double) In expected
            controlSums(CLng(entry.Key Mod block.ColumnDimension)) += entry.Value
        Next

        Dim worst As Double = 0.0

        For g As Integer = 0 To block.ColumnDimension - 1
            worst = std.Max(worst, std.Abs(sums(g) - controlSums(g)))
        Next

        Dim drift As Double = If(total > 0, (missing + extra) / CDbl(total), 0.0)

        Call DebugAudit.Mark($"p2.{label}.elapsed_ms", clock.ElapsedMilliseconds)
        Call DebugAudit.Mark($"p2.{label}.nnz", block.NonZeros)
        Call DebugAudit.Mark($"p2.{label}.mismatch", mismatch)
        Call DebugAudit.Mark($"p2.{label}.missing", missing)
        Call DebugAudit.Mark($"p2.{label}.extra", extra)
        Call DebugAudit.Mark($"p2.{label}.max_delta", maxDelta)
        Call DebugAudit.Mark($"p2.{label}.gene_total_gap", worst)
        Call DebugAudit.Mark($"p2.{label}.header", header)

        DebugAudit.Test(worst < 0.5, $"[{label}] every gene keeps its designed total (worst gap {worst:F6})")
        DebugAudit.Test(drift <= 0.001, $"[{label}] the non-zero pattern drifts by at most 0.1% (got {drift:P4})")
        DebugAudit.Test(maxDelta <= 1.0, $"[{label}] element-wise counts stay within one unit (max {maxDelta:F3})")
    End Sub

End Module
