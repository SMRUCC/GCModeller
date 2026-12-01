Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports SMRUCC.genomics.Analysis.VirtualCellular.Cuda
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

''' <summary>
''' 虚拟扰动端到端审计：先验证"同后端同种子可复现"，再验证"CPU 与 GPU 两条路径的
''' 差异表达结论一致"，并记录各阶段耗时。
''' </summary>
''' <remarks>
''' <para>
''' 两种输入：
''' </para>
''' <list type="bullet">
''' <item><description>给定模型包路径时直接打开真实模型（会占用数 GB 内存，分钟级加载）；</description></item>
''' <item><description>不给路径时构造一个中等规模的内存模型（约 4000 基因 × 300 对照细胞），
''' 秒级完成，适合快速回归。</description></item>
''' </list>
''' </remarks>
Public Module PerturbAudit

    Private Const Cells As Integer = 200
    Private Const Seed As Integer = 20261126

    Public Function Run(Optional modelPath As String = Nothing) As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "virtualcellular-perturb-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 8192
        Call DebugAudit.Mark("virtualcellular perturb audit started")

        Try
            Dim model As VirtualCellModel

            If Not String.IsNullOrWhiteSpace(modelPath) AndAlso File.Exists(modelPath) Then
                Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()

                Call Console.WriteLine($"   [audit] loading model package: {modelPath}")

                Using stream As Stream = File.OpenRead(modelPath)
                    model = VirtualCellModel.Load(stream)
                End Using

                clock.Stop()
                Call DebugAudit.Mark("pert.model_load_ms", clock.ElapsedMilliseconds)
                Call DebugAudit.Mark("pert.model", modelPath)
            Else
                model = SyntheticModel(4000, 300)
                Call DebugAudit.Mark("pert.model", "<in-memory synthetic>")
            End If

            Call DebugAudit.Mark("pert.genes", model.GeneCount)
            Call DebugAudit.Mark("pert.controls", model.Controls.RowDimension)
            Call DebugAudit.Mark("pert.perturbations", model.Perturbations.Length)
            Call Console.WriteLine($"   [audit] model: {model}")

            Dim ok As Boolean = RunCpuChecks(model)

            Call RunGpuChecks(model)

            Return DebugAudit.FailureCount
        Catch ex As Exception
            Call DebugAudit.Mark("pert.crash", ex.ToString())
            DebugAudit.Test(False, $"the perturbation audit should not throw: {ex.Message}")

            Return DebugAudit.FailureCount
        Finally
            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")
        End Try
    End Function

#Region "cpu"

    Private Function RunCpuChecks(model As VirtualCellModel) As Boolean
        Dim target As String = FirstTarget(model)

        If target Is Nothing Then
            DebugAudit.Test(False, "the model must expose at least one gene to perturb")

            Return False
        End If

        Call Console.WriteLine($"   [audit] CPU: perturbing {target}")

        ' ---- 引擎缓存 ----
        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        Dim engine As SynthesisEngine = model.Engine

        clock.Stop()
        Call DebugAudit.Mark("pert.engine_ms", clock.ElapsedMilliseconds)

        clock.Restart()
        Dim columns As ControlColumns = engine.Columns
        Dim spectrum As Single() = columns.SortedCpm(0)

        clock.Stop()
        Call DebugAudit.Mark("pert.columns_ms", clock.ElapsedMilliseconds)
        Call DebugAudit.Mark("pert.columns_len", spectrum.Length)

        DebugAudit.Test(ReferenceEquals(engine, model.Engine), "the engine is cached on the model")
        DebugAudit.Test(ReferenceEquals(columns, engine.Columns), "the control columns are cached on the engine")

        ' ---- 第一次扰动 ----
        Dim first As (Result As InterventionResult, Elapsed As Long) = Perturb(model, target)

        Call DebugAudit.Mark("pert.cpu_first_ms", first.Elapsed)
        Call Console.WriteLine($"   [audit] CPU first run: {first.Elapsed} ms")

        ' ---- 第二次（引擎预热 + 引擎缓存复用）----
        Dim second As (Result As InterventionResult, Elapsed As Long) = Perturb(model, target)

        Call DebugAudit.Mark("pert.cpu_second_ms", second.Elapsed)
        Call Console.WriteLine($"   [audit] CPU second run: {second.Elapsed} ms")

        Dim identical As Boolean = SameArray(first.Result.MutantMeans, second.Result.MutantMeans) AndAlso
                                   SameArray(first.Result.ZScores, second.Result.ZScores)

        DebugAudit.Test(identical, "the same seed must reproduce the same perturbation on the CPU path")
        DebugAudit.Test(first.Result.GeneNames.Length = model.GeneCount, "the DE table covers every gene")

        Return True
    End Function

#End Region

#Region "gpu"

    Private Sub RunGpuChecks(model As VirtualCellModel)
        Call Console.WriteLine("   [audit] GPU: probing the cuda backend")

        ' minCells:=1 强制走设备，否则 200 个合成细胞会落在盈亏平衡点以下而整批交回 CPU
        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        Dim enabled As Boolean = CudaSynthesis.Enable(minCells:=1)

        clock.Stop()
        Call DebugAudit.Mark("pert.gpu_enable_ms", clock.ElapsedMilliseconds)
        Call DebugAudit.Mark("pert.gpu_enabled", enabled)
        Call DebugAudit.Mark("pert.gpu_status", CudaSynthesis.Describe())

        If Not enabled Then
            Call DebugAudit.Mark("pert.gpu_error", CudaSynthesis.ErrorMessage)

            For Each line As String In CudaSynthesis.Diagnostics
                Call DebugAudit.Mark("pert.gpu_diagnostic", line)
            Next

            DebugAudit.Test(True, "the cuda backend is unavailable on this host; the CPU path stays in charge")

            Return
        End If

        DebugAudit.Test(SynthesisBackend.Current.IsAccelerated, "the accelerated solver is registered as the current backend")

        Dim target As String = FirstTarget(model)

        ' CPU 结果作为参照
        Call CudaSynthesis.Disable()
        Dim reference As (Result As InterventionResult, Elapsed As Long) = Perturb(model, target)

        ' GPU 结果
        Dim resumed As Boolean = CudaSynthesis.Enable(minCells:=1)

        DebugAudit.Test(resumed, "the cuda backend can be re-enabled after a disable")

        Dim accelerated As (Result As InterventionResult, Elapsed As Long) = Perturb(model, target)

        Call DebugAudit.Mark("pert.cpu_reference_ms", reference.Elapsed)
        Call DebugAudit.Mark("pert.gpu_ms", accelerated.Elapsed)
        Call DebugAudit.Mark("pert.gpu_status", CudaSynthesis.Describe())
        Call Console.WriteLine($"   [audit] CPU {reference.Elapsed} ms vs GPU {accelerated.Elapsed} ms")

        ' ---- 结论一致性 ----
        Dim corr As Double = Correlation(reference.Result.ZScores, accelerated.Result.ZScores)
        Dim overlap As Double = SignificantOverlap(reference.Result, accelerated.Result)
        Dim worstFold As Double = MaxDelta(reference.Result.FoldChanges, accelerated.Result.FoldChanges)

        Call DebugAudit.Mark("pert.gpu.z_correlation", corr)
        Call DebugAudit.Mark("pert.gpu.significant_overlap", overlap)
        Call DebugAudit.Mark("pert.gpu.max_fold_delta", worstFold)

        DebugAudit.Test(corr >= 0.95, $"the GPU and CPU z scores agree (pearson {corr:F4})")
        DebugAudit.Test(overlap >= 0.8, $"the significant gene sets mostly agree (jaccard {overlap:F4})")

        Call CudaSynthesis.Disable()
    End Sub

#End Region

#Region "helpers"

    Private Function Perturb(model As VirtualCellModel, target As String) As (Result As InterventionResult, Elapsed As Long)
        Dim experiment As New CellularAIPerturbation(model, Seed) With {
            .DefaultCells = Cells
        }

        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
        Dim result As InterventionResult = experiment.OverexpressGene(target)

        clock.Stop()

        Dim synthesis As Double = 0.0

        If experiment.Diagnostics.TryGetValue("synthesis_ms", synthesis) Then
            Call DebugAudit.Mark($"pert.synthesis_ms[{experiment.LastBackend}]", CLng(synthesis))
        End If

        Return (result, clock.ElapsedMilliseconds)
    End Function

    Private Function FirstTarget(model As VirtualCellModel) As String
        Dim panels As String() = model.PerturbationsOf(model.ResponseView)

        For Each name As String In panels
            Dim gene As String = SummaryAssembly.ResponseTargetOf(name)

            If Not String.IsNullOrEmpty(gene) AndAlso model.Index.ContainsKey(gene) Then
                Return gene
            End If
        Next

        For i As Integer = 0 To model.GeneCount - 1
            If model.Genes(i) IsNot Nothing AndAlso model.Genes(i).Length > 0 Then
                Return model.Genes(i)
            End If
        Next

        Return Nothing
    End Function

    Private Function SameArray(a As Double(), b As Double()) As Boolean
        If a Is Nothing OrElse b Is Nothing OrElse a.Length <> b.Length Then
            Return False
        End If

        For i As Integer = 0 To a.Length - 1
            If a(i) <> b(i) Then
                Return False
            End If
        Next

        Return True
    End Function

    Private Function MaxDelta(a As Double(), b As Double()) As Double
        Dim worst As Double = 0.0

        If a Is Nothing OrElse b Is Nothing Then
            Return Double.NaN
        End If

        For i As Integer = 0 To std.Min(a.Length, b.Length) - 1
            worst = std.Max(worst, std.Abs(a(i) - b(i)))
        Next

        Return worst
    End Function

    Private Function Correlation(a As Double(), b As Double()) As Double
        If a Is Nothing OrElse b Is Nothing OrElse a.Length <> b.Length OrElse a.Length = 0 Then
            Return 0.0
        End If

        Dim meanA As Double = 0.0
        Dim meanB As Double = 0.0

        For i As Integer = 0 To a.Length - 1
            meanA += a(i)
            meanB += b(i)
        Next

        meanA /= a.Length
        meanB /= b.Length

        Dim cov As Double = 0.0
        Dim varA As Double = 0.0
        Dim varB As Double = 0.0

        For i As Integer = 0 To a.Length - 1
            Dim da As Double = a(i) - meanA
            Dim db As Double = b(i) - meanB

            cov += da * db
            varA += da * da
            varB += db * db
        Next

        If varA <= 0.0 OrElse varB <= 0.0 Then
            Return 0.0
        End If

        Return cov / std.Sqrt(varA * varB)
    End Function

    Private Function SignificantOverlap(a As InterventionResult, b As InterventionResult) As Double
        Dim left As New HashSet(Of Integer)
        Dim right As New HashSet(Of Integer)

        For i As Integer = 0 To a.IsSignificant.Length - 1
            If a.IsSignificant(i) Then
                Call left.Add(i)
            End If
        Next

        For i As Integer = 0 To b.IsSignificant.Length - 1
            If b.IsSignificant(i) Then
                Call right.Add(i)
            End If
        Next

        If left.Count = 0 AndAlso right.Count = 0 Then
            Return 1.0
        End If

        Dim both As Integer = 0

        For Each i As Integer In left
            If right.Contains(i) Then
                both += 1
            End If
        Next

        Return both / CDbl(left.Count + right.Count - both)
    End Function

    ''' <summary>
    ''' 构造一个内存模型：<paramref name="nGenes"/> 个基因 × <paramref name="mCells"/> 个对照细胞，
    ''' 并给前两个基因各挂一列 <c>&lt;gene&gt;_high</c> 的伪扰动（这样 <c>SignaturePanel</c> 有输入）。
    ''' </summary>
    Public Function SyntheticModel(nGenes As Integer, mCells As Integer) As VirtualCellModel
        Dim genes(nGenes - 1) As String
        Dim cells(mCells - 1) As String

        For i As Integer = 0 To nGenes - 1
            genes(i) = $"G{i + 1:D5}"
        Next

        For i As Integer = 0 To mCells - 1
            cells(i) = $"cell_{i + 1:D4}"
        Next

        Dim rnd As New Random(Seed)
        Dim dense As Double()() = RectangularArray.Matrix(Of Double)(mCells, nGenes)

        For c As Integer = 0 To mCells - 1
            Dim depth As Double = 4200.0 + rnd.NextDouble() * 2600.0

            For g As Integer = 0 To nGenes - 1
                Dim rate As Double = If(g Mod 37 = 0, 9.0, If(g Mod 11 = 0, 1.6, 0.35))
                Dim hit As Double = If(g Mod 37 = 0, 0.96, If(g Mod 11 = 0, 0.55, 0.24))

                If rnd.NextDouble() < hit Then
                    dense(c)(g) = std.Floor(rate * (0.3 + rnd.NextDouble()) * depth / 1000.0)
                End If
            Next
        Next

        Dim perturbs As String() = {genes(0) & "_high", genes(1) & "_high"}
        Dim effect As Double()() = RectangularArray.Matrix(Of Double)(nGenes, perturbs.Length)

        For g As Integer = 0 To nGenes - 1
            For p As Integer = 0 To perturbs.Length - 1
                effect(g)(p) = If(g = p, 1.0, If(g Mod 17 = 0, 0.2 * (rnd.NextDouble() - 0.5), 0.02 * (rnd.NextDouble() - 0.5)))
            Next
        Next

        Dim row As New SummaryRow With {
            .CellLine = "synthetic",
            .View = SummaryAssembly.DefaultViewResponse,
            .Role = "primary",
            .EffectGenes = DirectCast(genes.Clone(), String()),
            .EffectPerts = perturbs,
            .Effect = effect,
            .Probability = RectangularArray.Matrix(Of Double)(nGenes, perturbs.Length),
            .Offset = New OffsetTable With {
                .CellLine = "synthetic",
                .View = SummaryAssembly.DefaultViewResponse,
                .Genes = DirectCast(genes.Clone(), String()),
                .EffectCenter = New Double(nGenes - 1) {},
                .EffectCount = New Double(nGenes - 1) {},
                .SignedScoreCenter = New Double(nGenes - 1) {},
                .ResponseVariance = New Double(nGenes - 1) {}
            },
            .Control = New ControlProfile With {
                .Genes = DirectCast(genes.Clone(), String()),
                .Counts = New Double(nGenes - 1) {}
            }
        }

        Dim options As CellularAiModel = CellularAiModel.Default()

        options.Pooling.Views = {SummaryAssembly.DefaultViewResponse}

        Return New VirtualCellModel With {
            .Options = options,
            .Bundle = New SummaryBundle With {
                .Catalog = New SummaryCatalog With {
                    .PrimaryView = SummaryAssembly.DefaultViewResponse,
                    .Rows = {row}
                }
            },
            .Controls = CompressedBuilder.FromDense(dense),
            .Genes = genes,
            .Cells = cells,
            .Manifest = New ModelManifest With {
                .GeneCount = nGenes,
                .CellCount = mCells,
                .GroupField = "cluster",
                .Reference = "cluster==c1",
                .Views = {SummaryAssembly.DefaultViewResponse},
                .PrimaryView = SummaryAssembly.DefaultViewResponse,
                .ResponseView = SummaryAssembly.DefaultViewResponse,
                .Groups = {"synthetic"}
            }
        }
    End Function

#End Region

End Module
