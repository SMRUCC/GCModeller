Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Placement
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Randomizer
Imports std = System.Math

Namespace Synthesis

    ''' <summary>
    ''' 一个扰动的细胞合成：把整数总量 + 文库大小 + 方向约束变成
    ''' <c>n_cells × G</c> 的非负整数计数矩阵。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 流程与上游 <c>synthesize</c> 一致：
    ''' </para>
    ''' <list type="number">
    ''' <item><description><b>文库大小排列</b>：把目标库大小随机置换（同一组大小、不同细胞），
    ''' 避免"最大的细胞总是拿最高的分位"这种系统性偏斜；</description></item>
    ''' <item><description><b>不可调用基因</b>（<c>mean_cpm ≤ eligible_cpm</c> 但总量 &gt; 0）：
    ''' 按库大小概率<b>突发散布</b>——把总量拆成若干块、每块落在一个随机细胞上，
    ''' 形成"少数细胞、大幅上调"的形态，而不是均匀撒开；</description></item>
    ''' <item><description><b>可调用基因</b>：先用 copula 把"基因名次"与"文库大小名次"耦合，
    ''' 再逐基因做平移二分（见 <see cref="BlockPlacement"/>）；</description></item>
    ''' <item><description><b>降级重解</b>：被判为"反向离群"的基因用<b>实际库大小</b>再解一次
    ''' （rank-neutral），因为这些基因的计数变了，其它基因的分母也变了。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>存储布局</b>：中间计数是<b>基因主序</b>（<c>counts(gene)(cell)</c>），这样并行求解时
    ''' 每个线程只写自己基因的那一行、彼此不共享缓存行；最后用"计数 → 前缀和 → 填充"
    ''' 两遍扫描直接组装 CSR，不再需要第二份 <c>细胞 × 基因</c> 的稠密副本。
    ''' </para>
    ''' <para>
    ''' <b>随机性来源</b>：全部来自 <see cref="SynthesisJob.Seed"/> 派生的
    ''' <see cref="Pcg64"/>；文库排列与突发散布用<b>克隆出来的子流</b>，
    ''' 保证"同种子同结果"且与并行度无关。噪声仍按"先基因后细胞"的顺序抽取。
    ''' </para>
    ''' </remarks>
    Public Module CellSynthesizer

        ''' <summary>
        ''' 一次"逐基因放置求解"允许物化的对照谱字节预算。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 求解时会把每个基因的对照 CPM 升序谱（<c>Single</c>，长度 = 对照细胞数）
        ''' 连续拼成一块交给内核。模型自带对照（数百细胞）时整批只有几 MB；
        ''' 但注入外部上下文后对照细胞可达数万，整批会到 GB 级。
        ''' </para>
        ''' <para>
        ''' 分块只改变"内部分组"，不改变任何基因的输入与随机数消费顺序，因此数值恒定。
        ''' </para>
        ''' </remarks>
        Public Const SpectraBudgetBytes As Long = 384L * 1024 * 1024

        ''' <summary>按字节预算算出单块的基因数。</summary>
        Private Function ChunkGenes(controlCells As Integer) As Integer
            If controlCells <= 0 Then
                Return Integer.MaxValue
            End If

            Dim perGene As Long = CLng(controlCells) * 4L
            Dim genes As Long = SpectraBudgetBytes \ perGene

            Return CInt(std.Max(1L, std.Min(CLng(Integer.MaxValue), genes)))
        End Function

        ''' <summary>合成一个扰动。</summary>
        ''' <param name="threads">批内并行度；<c>0</c> 表示用满所有核心，<c>1</c> 表示串行</param>
        Public Function Synthesize(engine As SynthesisEngine, job As SynthesisJob,
                                   model As CellularAiModel,
                                   Optional threads As Integer = 0) As CsrMatrix
            If engine Is Nothing Then
                Throw New ArgumentNullException(NameOf(engine))
            End If
            If job Is Nothing Then
                Throw New ArgumentNullException(NameOf(job))
            End If

            Call job.Validate()

            Dim options As SynthesisOptions = model.Synthesis
            Dim generator As New Pcg64(job.Seed)
            Dim n As Integer = job.CellCount
            Dim nGenes As Integer = engine.GeneCount

            ' ---- 1) 逐基因的目标 z ----
            Dim zTargets As Double() = engine.ZTargets(job.PlanIndex, job.PlanSign, job.PlanPriority,
                                                       job.NudgeSign, job.NudgeStrength, options)

            ' ---- 2) 文库大小置换（用克隆子流，不推进主流）----
            Dim libraries As Double() = DirectCast(job.Libraries.Clone(), Double())
            Dim child As Pcg64 = generator.Clone()

            Call child.Shuffle(libraries)

            Dim libraryTotal As Double = 0.0
            Dim geneTotal As Double = 0.0

            For i As Integer = 0 To n - 1
                libraryTotal += libraries(i)
            Next

            For g As Integer = 0 To nGenes - 1
                geneTotal += job.Totals(g)
            Next

            If std.Abs(libraryTotal - geneTotal) > 1.0 Then
                Throw New ArgumentException(
                    $"job '{job.Name}': the libraries sum {libraryTotal:F3} but the gene totals sum {geneTotal:F3}",
                    NameOf(job))
            End If

            ' ---- 3) 计数矩阵（基因主序）----
            Dim counts As Double()() = RectangularArray.Matrix(Of Double)(nGenes, n)

            ' ---- 4) 不可调用基因：突发散布 ----
            Dim scatter As Pcg64 = child.Clone()

            For g As Integer = 0 To nGenes - 1
                If engine.Eligible(g) OrElse job.Totals(g) <= 0.0 Then
                    Continue For
                End If

                Call ScatterBursts(counts, g, job.Totals(g), libraries, options.NeBurst, scatter)
            Next

            ' ---- 5) 可调用基因：copula + 逐基因放置求解 ----
            Dim genes As New List(Of Integer)

            For g As Integer = 0 To nGenes - 1
                If engine.Eligible(g) Then
                    Call genes.Add(g)
                End If
            Next

            Dim index As Integer() = genes.ToArray
            Dim J As Integer = index.Length

            If J > 0 Then
                Dim noise(J - 1)() As Double
                Dim totals(J - 1) As Double
                Dim targets(J - 1) As Double
                Dim controlCpm(J - 1) As Double
                Dim tolerance(J - 1) As Double
                Dim zt(J - 1) As Double

                For idx As Integer = 0 To J - 1
                    Dim gene As Integer = index(idx)

                    noise(idx) = New Double(n - 1) {}
                    totals(idx) = job.Totals(gene)
                    targets(idx) = job.Targets(gene)
                    controlCpm(idx) = engine.MeanCpm(gene)
                    zt(idx) = zTargets(gene)
                    tolerance(idx) = If(std.Abs(zt(idx)) >= options.PlannedZ, options.ZtolPlan, options.Ztol)
                Next

                ' 噪声按"逐基因"抽取，顺序固定（先基因后细胞）
                For k As Integer = 0 To J - 1
                    Dim row As Double() = noise(k)

                    For c As Integer = 0 To n - 1
                        row(c) = generator.StandardNormal()
                    Next
                Next

                ' ---- 5a) 分块求解 ----
                ' 对照细胞可能很多（外部上下文注入时可达数万），把"全部可调用基因的对照谱"
                ' 一次性物化会到 GB 级。按字节预算切成若干块：基因之间完全独立，
                ' 噪声也已按基因主序预生成，因此分块不改变任何数值。
                Dim limits(J - 1) As Double
                Dim settled(J - 1) As Double
                Dim kernel As ShiftKernel = ShiftKernel.FromModel(model)
                Dim chunk As Integer = ChunkGenes(engine.Columns.CellCount)
                Dim offset As Integer = 0

                While offset < J
                    Dim len As Integer = std.Min(chunk, J - offset)
                    Dim genesChunk(len - 1) As Integer
                    Dim totalsChunk(len - 1) As Double
                    Dim targetsChunk(len - 1) As Double
                    Dim cpmChunk(len - 1) As Double
                    Dim toleranceChunk(len - 1) As Double
                    Dim ztChunk(len - 1) As Double
                    Dim noiseChunk(len - 1)() As Double

                    For k As Integer = 0 To len - 1
                        genesChunk(k) = index(offset + k)
                        totalsChunk(k) = totals(offset + k)
                        targetsChunk(k) = targets(offset + k)
                        cpmChunk(k) = controlCpm(offset + k)
                        toleranceChunk(k) = tolerance(offset + k)
                        ztChunk(k) = zt(offset + k)
                        noiseChunk(k) = noise(offset + k)
                    Next

                    Dim solved As BlockPlaceResult = BlockPlacement.Solve(New BlockPlaceRequest With {
                        .Genes = genesChunk,
                        .Totals = totalsChunk,
                        .ZTargets = ztChunk,
                        .Noise = noiseChunk,
                        .Libraries = libraries,
                        .Targets = targetsChunk,
                        .ControlCpm = cpmChunk,
                        .ZTolerance = toleranceChunk,
                        .Columns = engine.Columns,
                        .Kernel = kernel,
                        .PlannedZ = options.PlannedZ,
                        .OvershootZ = options.OvershootZ,
                        .RepairR = options.RepairR,
                        .RMax = options.Rmax,
                        .Bisections = options.NBis,
                        .Ltol = options.Ltol,
                        .MaxDegreeOfParallelism = threads
                    })

                    For k As Integer = 0 To len - 1
                        Dim gene As Integer = genesChunk(k)
                        Dim row As Double() = counts(gene)
                        Dim values As Integer() = solved.Counts(k)

                        For c As Integer = 0 To n - 1
                            row(c) = std.Max(CDbl(values(c)), 0.0)
                        Next

                        limits(offset + k) = solved.ZLimits(k)
                        settled(offset + k) = solved.ZTargets(k)
                    Next

                    offset += len
                End While

                ' ---- 6) 降级基因用实际库大小重解 ----
                Call ResolveDemoted(engine, job, model,
                                    New BlockPlaceResult With {
                                        .ZLimits = limits,
                                        .ZTargets = settled
                                    },
                                    zTargets, index, noise, libraries, counts)
            End If

            ' ---- 7) 输出 CSR（基因主序 → 行主序，两遍扫描）----
            Return Assemble(counts, n, nGenes)
        End Function

        ''' <summary>批量合成（按扰动并行；每个作业只写自己的槽位）。</summary>
        Public Function SynthesizeAll(engine As SynthesisEngine, jobs As SynthesisJob(),
                                      model As CellularAiModel,
                                      Optional degreeOfParallelism As Integer = 0) As CsrMatrix()
            If jobs Is Nothing Then
                Throw New ArgumentNullException(NameOf(jobs))
            End If

            Dim blocks(jobs.Length - 1) As CsrMatrix

            If jobs.Length = 0 Then
                Return blocks
            End If

            Dim work As Long = CLng(jobs.Length) * jobs(0).CellCount * std.Max(engine.GeneCount, 1)

            If degreeOfParallelism = 1 OrElse jobs.Length < 2 OrElse work < 2000000L Then
                For i As Integer = 0 To jobs.Length - 1
                    ' 串行分支沿用"完全单线程"的语义，避免把内核并行度藏在里面
                    blocks(i) = Synthesize(engine, jobs(i), model, threads:=1)
                Next
            Else
                Dim options As New System.Threading.Tasks.ParallelOptions()

                options.MaxDegreeOfParallelism = If(degreeOfParallelism > 0, degreeOfParallelism, -1)

                ' 并行已经发生在作业之间，作业内部保持串行（避免嵌套并行）
                Call System.Threading.Tasks.Parallel.For(0, jobs.Length, options,
                    Sub(i As Integer)
                        blocks(i) = Synthesize(engine, jobs(i), model, threads:=1)
                    End Sub)
            End If

            Return blocks
        End Function

#Region "assembly"

        ''' <summary>
        ''' 基因主序计数 → CSR：第一遍计数每行的非零数、第二遍按"基因升序、细胞升序"填充。
        ''' </summary>
        ''' <remarks>
        ''' 输出与 <c>CompressedBuilder.FromDense</c> 逐位一致（跳过精确 0、行内列下标升序），
        ''' 但不需要先把计数转成 <c>细胞 × 基因</c> 的稠密锯齿矩阵。
        ''' </remarks>
        Private Function Assemble(counts As Double()(), n As Integer, nGenes As Integer) As CsrMatrix
            Dim rowNnz(n - 1) As Integer

            For g As Integer = 0 To nGenes - 1
                Dim row As Double() = counts(g)

                For c As Integer = 0 To n - 1
                    If CountOf(row(c)) > 0.0 Then
                        rowNnz(c) += 1
                    End If
                Next
            Next

            Dim indptr(n) As Integer
            Dim nnz As Integer = 0

            For c As Integer = 0 To n - 1
                indptr(c) = nnz
                nnz += rowNnz(c)
            Next

            indptr(n) = nnz

            Dim indices(nnz - 1) As Integer
            Dim values(nnz - 1) As Double
            Dim cursor(n - 1) As Integer

            For g As Integer = 0 To nGenes - 1
                Dim row As Double() = counts(g)

                For c As Integer = 0 To n - 1
                    Dim value As Double = CountOf(row(c))

                    If value > 0.0 Then
                        Dim at As Integer = indptr(c) + cursor(c)

                        indices(at) = g
                        values(at) = value
                        cursor(c) = cursor(c) + 1
                    End If
                Next
            Next

            Return New CsrMatrix(n, nGenes, indptr, indices, values)
        End Function

        ''' <summary>最终计数：非负整数（<c>Max(Floor(x), 0)</c>）。</summary>
        Private Function CountOf(value As Double) As Double
            Dim count As Double = std.Floor(value)

            Return If(count > 0.0, count, 0.0)
        End Function

#End Region

#Region "helpers"

        ''' <summary>
        ''' 突发散布：把 <paramref name="total"/> 拆成 <c>ne_burst</c> 大小的块，
        ''' 每块落在按库大小概率随机抽到的细胞上。
        ''' </summary>
        Private Sub ScatterBursts(counts As Double()(), gene As Integer, total As Double,
                                  libraries As Double(), neBurst As Integer, generator As Pcg64)
            Dim n As Integer = libraries.Length
            Dim chunk As Integer = std.Max(neBurst, 1)
            Dim bursts As Integer = CInt(std.Ceiling(total / chunk))

            If bursts <= 0 Then
                Return
            End If

            Dim baseSize As Double = std.Floor(total / bursts)
            Dim remainder As Double = total - baseSize * bursts

            ' 累积分布（按库大小）
            Dim cumulative(n - 1) As Double
            Dim sum As Double = 0.0

            For i As Integer = 0 To n - 1
                sum += std.Max(libraries(i), 0.0)
                cumulative(i) = sum
            Next

            If sum <= 0.0 Then
                Return
            End If

            Dim row As Double() = counts(gene)

            For b As Integer = 0 To bursts - 1
                Dim size As Double = baseSize + If(b < remainder, 1.0, 0.0)

                If size <= 0.0 Then
                    Continue For
                End If

                Dim target As Double = generator.NextDouble() * sum
                Dim cell As Integer = LowerBound(cumulative, target)

                row(cell) += size
            Next
        End Sub

        Private Function LowerBound(values As Double(), target As Double) As Integer
            Dim lo As Integer = 0
            Dim hi As Integer = values.Length - 1

            While lo < hi
                Dim mid As Integer = (lo + hi) \ 2

                If values(mid) < target Then
                    lo = mid + 1
                Else
                    hi = mid
                End If
            End While

            Return lo
        End Function

        ''' <summary>
        ''' 降级基因（<c>zlim = -1</c> 且目标 z 被清零）用实际库大小重解一次。
        ''' </summary>
        Private Sub ResolveDemoted(engine As SynthesisEngine, job As SynthesisJob, model As CellularAiModel,
                                   result As BlockPlaceResult, zTargets As Double(), index As Integer(),
                                   noise As Double()(), libraries As Double(), counts As Double()())
            Dim n As Integer = libraries.Length
            Dim nGenes As Integer = engine.GeneCount
            Dim actual(n - 1) As Double

            For c As Integer = 0 To n - 1
                actual(c) = 0.0
            Next

            For g As Integer = 0 To nGenes - 1
                Dim row As Double() = counts(g)

                For c As Integer = 0 To n - 1
                    actual(c) += row(c)
                Next
            Next

            For c As Integer = 0 To n - 1
                actual(c) = std.Max(actual(c), 1.0)
            Next

            Dim ranks As Double() = Planning.CallSizing.RankOf(actual)
            Dim zl(n - 1) As Double

            For i As Integer = 0 To n - 1
                zl(i) = Microsoft.VisualBasic.Math.Statistics.NormalDistribution.InvCDF((ranks(i) + 0.5) / n)
            Next

            Dim kernel As ShiftKernel = ShiftKernel.FromModel(model)
            Dim ws As New Workspace
            Dim columns As ControlColumns = engine.Columns
            Dim solved(n - 1) As Double

            For j As Integer = 0 To index.Length - 1
                Dim gene As Integer = index(j)

                If result.ZLimits(j) <> -1.0 Then
                    Continue For
                End If
                If result.ZTargets(j) <> 0.0 OrElse zTargets(gene) = 0.0 Then
                    Continue For
                End If

                Dim spectrum As Single() = columns.SortedCpm(gene)
                Dim tie As Double = ControlColumns.TieSum(spectrum)

                Call ws.Ensure(n, spectrum.Length)
                Call QuantileBuilder.QuantilesInto(ws, noise(j), zl, 0.0, ws.Quantiles, ws.Ordering)

                Call BlockSolver.SolveShiftInto(ws, ws.Quantiles, ws.Ordering, spectrum, tie,
                                                actual, job.Totals(gene), 0.0, kernel, solved)

                Dim row As Double() = counts(gene)

                For c As Integer = 0 To n - 1
                    row(c) = std.Max(solved(c), 0.0)
                Next
            Next
        End Sub

#End Region

    End Module
End Namespace
