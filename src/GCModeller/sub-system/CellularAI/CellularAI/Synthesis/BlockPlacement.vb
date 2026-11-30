Imports Microsoft.VisualBasic.Math.SIMD
Imports std = System.Math

Namespace Synthesis

    ''' <summary>一次"逐基因放置求解"的输入打包。</summary>
    Public Class BlockPlaceRequest

        ''' <summary>参与求解的基因下标（<c>eligible</c>）。</summary>
        Public Property Genes As Integer()

        ''' <summary>逐基因的目标总量（与 <see cref="Genes"/> 同长）。</summary>
        Public Property Totals As Double()

        ''' <summary>逐基因的目标 z（与 <see cref="Genes"/> 同长；可能被降级改写）。</summary>
        Public Property ZTargets As Double()

        ''' <summary>逐基因的独立噪声（基因数 × 细胞数）。</summary>
        Public Property Noise As Double()()

        ''' <summary>每个细胞的文库大小（长度 n）。</summary>
        Public Property Libraries As Double()

        ''' <summary>逐基因的目标平均 CPM（与 <see cref="Genes"/> 同长）。</summary>
        Public Property Targets As Double()

        ''' <summary>逐基因的对照平均 CPM（用于"反向离群"判定）。</summary>
        Public Property ControlCpm As Double()

        ''' <summary>逐基因的 z 容差。</summary>
        Public Property ZTolerance As Double()

        ''' <summary>对照矩阵的基因主序视图（替代"逐基因扫描整张 CSR"）。</summary>
        Public Property Columns As ControlColumns

        ''' <summary>平移二分参数。</summary>
        Public Property Kernel As ShiftKernel

        ''' <summary>计划显著的判定阈值（<c>planned_z</c>）。</summary>
        Public Property PlannedZ As Double = 5.0

        ''' <summary>过冲判定阈值（<c>overshoot_z</c>）。</summary>
        Public Property OvershootZ As Double = 1.0

        ''' <summary>过冲修复的候选相关系数（<c>repair_r</c>）。</summary>
        Public Property RepairR As Double() = {0.25, 0.5, 0.99}

        ''' <summary>相关系数搜索的上限。</summary>
        Public Property RMax As Double = 0.99

        ''' <summary>外层 r 二分的步数（<c>n_bis</c>）。</summary>
        Public Property Bisections As Integer = 5

        ''' <summary>平均 CPM 的相对容差（<c>ltol</c>）。</summary>
        Public Property Ltol As Double = 0.01

        ''' <summary>批内并行度：<c>0</c> = 用满所有核心，<c>1</c> = 串行。</summary>
        Public Property MaxDegreeOfParallelism As Integer = 0

    End Class

    ''' <summary>逐基因放置求解的结果。</summary>
    Public Class BlockPlaceResult

        ''' <summary>整数计数（基因数 × 细胞数），行序与 <see cref="BlockPlaceRequest.Genes"/> 一致。</summary>
        Public Property Counts As Integer()()

        ''' <summary>每个基因最终采用的相关系数。</summary>
        Public Property Correlations As Double()

        ''' <summary>每个基因的 z 容差（<c>-1</c> 表示被降级为 rank-neutral）。</summary>
        Public Property ZLimits As Double()

        ''' <summary>降级后的目标 z（与输入同长）。</summary>
        Public Property ZTargets As Double()

        ''' <summary>本次求解执行的批次数（诊断：GPU 是否真的用上了）。</summary>
        Public Property Batches As Integer

        ''' <summary>实际使用的后端名。</summary>
        Public Property Backend As String

    End Class

    ''' <summary>
    ''' 逐基因的"放置"求解：先把 z 打到目标，再把平均表达量拉到放置目标。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>三段式控制流</b>（与上游 <c>_solve_block_place</c> 同构）：
    ''' </para>
    ''' <list type="number">
    ''' <item><description><b>r = 0</b>：先解一次，得到 z 与平均 CPM。这是"只按显著性排序"的基线。</description></item>
    ''' <item><description><b>过冲修复</b>：若该基因<b>不该显著</b>（<c>|zt| &lt; planned_z</c>）但解出来的
    ''' |z| 超出目标 <c>overshoot_z</c> 以上，说明"显著性排名"把它推得太高；此时扫 7 个候选相关系数
    ''' （含正负与 0），挑"z 在带内且 |log2(mcpm/mt)| 最小"的那个。</description></item>
    ''' <item><description><b>r 搜索</b>：否则若平均 CPM 与目标偏离超过 <c>ltol</c>，在
    ''' <c>[0, ±rmax]</c> 上二分 <c>r</c>，同时把 z 锁在 r=0 的精度 + <c>ztol</c> 之内
    ''' ——即"调形状但不许把显著性搞坏"。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>降级规则</b>：非计划基因若解出来的平均表达落在"对照均值的另一侧"
    ''' （与微调方向相反），说明排序与方向冲突，把它降级为 rank-neutral（<c>zt = 0</c>、<c>zlim = -1</c>），
    ''' 由调用方用实际文库大小重解一次。静默保留会让整个扰动的方向谱出现反号基因。
    ''' </para>
    ''' <para>
    ''' <b>性能结构</b>：求解按"轮次"组织——同一轮里的基因共享一个 copula 相关系数，
    ''' 因此可以整批下发给 <see cref="SynthesisBackend.Current"/>（CPU 后端在批内按基因并行，
    ''' GPU 后端在设备上一次性算完）。r 二分天然是"对半分桶"的，所以轮次数是
    ''' <c>1 + 7 + 1 + n_bis</c> 量级，而不是基因数。每个基因经历的 <c>r</c> 序列与串行实现完全相同。
    ''' </para>
    ''' </remarks>
    Public Module BlockPlacement

        ''' <summary>逐基因求解。</summary>
        Public Function Solve(request As BlockPlaceRequest) As BlockPlaceResult
            If request Is Nothing Then
                Throw New ArgumentNullException(NameOf(request))
            End If

            Dim genes As Integer() = request.Genes
            Dim nGenes As Integer = genes.Length
            Dim n As Integer = request.Libraries.Length
            Dim solver As IShiftSolver = SynthesisBackend.Current

            Dim counts(nGenes - 1)() As Integer
            Dim correlations(nGenes - 1) As Double
            Dim limits(nGenes - 1) As Double
            Dim targets As Double() = DirectCast(request.ZTargets.Clone(), Double())

            If nGenes = 0 OrElse n = 0 Then
                Return New BlockPlaceResult With {
                    .Counts = counts,
                    .Correlations = correlations,
                    .ZLimits = limits,
                    .ZTargets = targets,
                    .Backend = solver.Name
                }
            End If

            Dim kernel As ShiftKernel = request.Kernel
            Dim tolerance As Double = kernel.Tolerance
            Dim columns As ControlColumns = request.Columns

            If columns Is Nothing Then
                Throw New ArgumentException("the request must carry the control columns", NameOf(request))
            End If

            ' ---- 0) 文库大小的正态得分 + 逐基因对照谱（一次性、按基因并行）----
            Dim zl As Double() = NormalScores(request.Libraries)
            Dim spectra(nGenes - 1)() As Single
            Dim tieSums(nGenes - 1) As Double

            SimdParallel.ForRange(nGenes,
                Sub(start, ends)
                    For j As Integer = start To ends - 1
                        Dim spectrum As Single() = columns.SortedCpm(genes(j))

                        spectra(j) = spectrum
                        tieSums(j) = ControlColumns.TieSum(spectrum)
                    Next
                End Sub, 64)

            Dim bestCounts(nGenes - 1)() As Double
            Dim bestCpm(nGenes - 1) As Double
            Dim baselineZ(nGenes - 1) As Double
            Dim cpmTarget(nGenes - 1) As Double
            Dim batches As Integer = 0

            For j As Integer = 0 To nGenes - 1
                cpmTarget(j) = request.Targets(j)
            Next

            ' ---- 1) r = 0：全量基线 ----
            Dim all As Integer() = Sequence(nGenes)
            Dim baseline As ShiftBatchResult = RunBatch(solver, request, all, 0.0, spectra, tieSums, zl)

            batches += 1

            For k As Integer = 0 To all.Length - 1
                Dim j As Integer = all(k)

                bestCounts(j) = baseline.Counts(k)
                bestCpm(j) = baseline.Cpm(k)
                baselineZ(j) = baseline.Z(k)
                limits(j) = std.Max(std.Abs(baseline.Z(k) - targets(j)), tolerance) + request.ZTolerance(j)
            Next

            ' ---- 2) 分类 ----
            Dim repaired As New List(Of Integer)
            Dim bisected As New List(Of Integer)
            Dim direction(nGenes - 1) As Double
            Dim deviation(nGenes - 1) As Double

            For j As Integer = 0 To nGenes - 1
                Dim shouldRepair As Boolean = std.Abs(targets(j)) < request.PlannedZ AndAlso
                                              (std.Abs(baselineZ(j)) - std.Abs(targets(j))) > request.OvershootZ

                If shouldRepair Then
                    Call repaired.Add(j)
                ElseIf cpmTarget(j) > 0.0 AndAlso bestCpm(j) > 0.0 Then
                    Dim dev As Double = std.Log(bestCpm(j) / cpmTarget(j), 2.0)

                    deviation(j) = dev

                    If std.Abs(dev) >= request.Ltol Then
                        Call bisected.Add(j)
                    End If
                End If
            Next

            ' ---- 3) 过冲修复：7 个候选 r，按候选值分批 ----
            If repaired.Count > 0 Then
                Call Repair(solver, request, repaired, spectra, tieSums, zl, targets, baselineZ, cpmTarget,
                            bestCounts, bestCpm, correlations, limits, tolerance, batches)
            End If

            ' ---- 4) r 二分：按"当前 mid"分桶，每桶一次批量下发 ----
            If bisected.Count > 0 Then
                Call BisectCorrelation(solver, request, bisected, spectra, tieSums, zl, targets, cpmTarget,
                                       deviation, direction, bestCounts, bestCpm, correlations, limits,
                                       tolerance, batches)
            End If

            ' ---- 5) 收尾：降级判定 + 整数化 ----
            For j As Integer = 0 To nGenes - 1
                If targets(j) <> 0.0 AndAlso std.Abs(targets(j)) < request.PlannedZ AndAlso
                    cpmTarget(j) > 0.0 AndAlso bestCpm(j) > 0.0 AndAlso
                    (bestCpm(j) - request.ControlCpm(j)) * targets(j) < 0.0 Then

                    targets(j) = 0.0
                    limits(j) = -1.0
                End If

                Dim row As Double() = bestCounts(j)

                If row Is Nothing Then
                    counts(j) = New Integer(n - 1) {}
                Else
                    Dim cell(n - 1) As Integer

                    For c As Integer = 0 To n - 1
                        cell(c) = CInt(row(c))
                    Next

                    counts(j) = cell
                End If
            Next

            Return New BlockPlaceResult With {
                .Counts = counts,
                .Correlations = correlations,
                .ZLimits = limits,
                .ZTargets = targets,
                .Batches = batches,
                .Backend = solver.Name
            }
        End Function

#Region "rounds"

        ''' <summary>过冲修复：候选 r 逐个成批求解，再按原规则挑最优。</summary>
        Private Sub Repair(solver As IShiftSolver, request As BlockPlaceRequest, repaired As List(Of Integer),
                           spectra As Single()(), tieSums As Double(), zl As Double(), targets As Double(),
                           baselineZ As Double(), cpmTarget As Double(), bestCounts As Double()(),
                           bestCpm As Double(), correlations As Double(), limits As Double(),
                           tolerance As Double, ByRef batches As Integer)
            Dim ra As Double = request.RepairR(0)
            Dim rb As Double = request.RepairR(1)
            Dim rc As Double = request.RMax
            Dim candidates As Double() = {ra, rb, rc, -ra, -rb, -rc, 0.0}
            Dim subset As Integer() = repaired.ToArray
            Dim nAttempts As Integer = candidates.Length

            ' 逐候选一次批量求解（候选顺序与串行实现一致）
            Dim attempts(nAttempts - 1) As ShiftBatchResult

            For ig As Integer = 0 To nAttempts - 1
                attempts(ig) = RunBatch(solver, request, subset, candidates(ig), spectra, tieSums, zl)
                batches += 1
            Next

            For k As Integer = 0 To subset.Length - 1
                Dim j As Integer = subset(k)
                Dim target As Double = targets(j)
                Dim toleranceJ As Double = request.ZTolerance(j)
                Dim bestError As Double = std.Abs(baselineZ(j) - target)
                Dim bestGap As Double = Double.MaxValue
                Dim inBand As Boolean = False
                Dim chosen As Integer = -1

                For ig As Integer = 0 To nAttempts - 1
                    Dim attemptCpm As Double = attempts(ig).Cpm(k)
                    Dim gap As Double = TargetGap(attemptCpm, cpmTarget(j))
                    Dim error_ As Double = std.Abs(attempts(ig).Z(k) - target)

                    If error_ <= tolerance + toleranceJ Then
                        If (Not inBand) OrElse gap < bestGap Then
                            inBand = True
                            bestGap = gap
                            bestError = error_
                            chosen = ig
                        End If
                    ElseIf (Not inBand) AndAlso error_ < bestError Then
                        bestError = error_
                        bestGap = gap
                        chosen = ig
                    End If
                Next

                If chosen >= 0 Then
                    bestCpm(j) = attempts(chosen).Cpm(k)
                    correlations(j) = candidates(chosen)
                    bestCounts(j) = attempts(chosen).Counts(k)
                End If

                limits(j) = std.Max(bestError, tolerance) + toleranceJ
            Next
        End Sub

        ''' <summary>r 二分：按"上界探测 + 每轮 mid"分桶批量下发。</summary>
        Private Sub BisectCorrelation(solver As IShiftSolver, request As BlockPlaceRequest,
                                      bisected As List(Of Integer), spectra As Single()(), tieSums As Double(),
                                      zl As Double(), targets As Double(), cpmTarget As Double(),
                                      deviation As Double(), direction As Double(), bestCounts As Double()(),
                                      bestCpm As Double(), correlations As Double(), limits As Double(),
                                      tolerance As Double, ByRef batches As Integer)
            Dim nGenes As Integer = targets.Length
            Dim low(nGenes - 1) As Double
            Dim high(nGenes - 1) As Double
            Dim done(nGenes - 1) As Boolean
            Dim bestDev(nGenes - 1) As Double
            Dim active As New List(Of Integer)

            For Each j As Integer In bisected
                Dim dir As Double = If(deviation(j) > 0.0, 1.0, -1.0)

                direction(j) = dir
                low(j) = 0.0
                high(j) = dir * request.RMax
                bestDev(j) = std.Abs(deviation(j))

                Call active.Add(j)
            Next

            ' 上界探测：high 只有 ±rmax 两个取值，最多两个批次
            Dim edgeGroups As Dictionary(Of Double, List(Of Integer)) = GroupBy(active, high)

            For Each group As KeyValuePair(Of Double, List(Of Integer)) In edgeGroups
                Dim subset As Integer() = group.Value.ToArray
                Dim result As ShiftBatchResult = RunBatch(solver, request, subset, group.Key, spectra, tieSums, zl)

                batches += 1

                For k As Integer = 0 To subset.Length - 1
                    Dim j As Integer = subset(k)
                    Dim attemptCpm As Double = result.Cpm(k)

                    If attemptCpm > 0.0 AndAlso std.Abs(result.Z(k) - targets(j)) <= limits(j) Then
                        Dim gapEdge As Double = std.Log(attemptCpm / cpmTarget(j), 2.0)

                        If std.Abs(gapEdge) < bestDev(j) Then
                            bestDev(j) = std.Abs(gapEdge)
                            bestCpm(j) = attemptCpm
                            correlations(j) = group.Key
                            bestCounts(j) = result.Counts(k)
                        End If
                        If gapEdge * direction(j) > 0.0 Then
                            done(j) = True
                        End If
                    End If
                Next
            Next

            For iteration As Integer = 1 To std.Max(request.Bisections, 1)
                Dim pending As New List(Of Integer)

                For Each j As Integer In active
                    If Not done(j) AndAlso bestDev(j) >= request.Ltol Then
                        Call pending.Add(j)
                    End If
                Next

                If pending.Count = 0 Then
                    Exit For
                End If

                Dim mids(nGenes - 1) As Double

                For Each j As Integer In pending
                    mids(j) = 0.5 * (low(j) + high(j))
                Next

                Dim groups As Dictionary(Of Double, List(Of Integer)) = GroupBy(pending, mids)

                For Each group As KeyValuePair(Of Double, List(Of Integer)) In groups
                    Dim subset As Integer() = group.Value.ToArray
                    Dim result As ShiftBatchResult = RunBatch(solver, request, subset, group.Key, spectra, tieSums, zl)

                    batches += 1

                    For k As Integer = 0 To subset.Length - 1
                        Dim j As Integer = subset(k)
                        Dim attemptCpm As Double = result.Cpm(k)
                        Dim okZ As Boolean = attemptCpm > 0.0 AndAlso
                                             std.Abs(result.Z(k) - targets(j)) <= limits(j)

                        If Not okZ Then
                            high(j) = group.Key

                            Continue For
                        End If

                        Dim gapMid As Double = std.Log(attemptCpm / cpmTarget(j), 2.0)

                        If std.Abs(gapMid) < bestDev(j) Then
                            bestDev(j) = std.Abs(gapMid)
                            bestCpm(j) = attemptCpm
                            correlations(j) = group.Key
                            bestCounts(j) = result.Counts(k)
                        End If

                        If gapMid * direction(j) > 0.0 Then
                            low(j) = group.Key
                        Else
                            high(j) = group.Key
                        End If
                    Next
                Next
            Next
        End Sub

#End Region

#Region "helpers"

        ''' <summary>按某个键把基因分组（键是复用同一算术表达式得到的 double，可直接做字典键）。</summary>
        Private Function GroupBy(genes As List(Of Integer), key As Double()) As Dictionary(Of Double, List(Of Integer))
            Dim groups As New Dictionary(Of Double, List(Of Integer))

            For Each j As Integer In genes
                Dim k As Double = key(j)
                Dim bucket As List(Of Integer) = Nothing

                If Not groups.TryGetValue(k, bucket) Then
                    bucket = New List(Of Integer)
                    groups(k) = bucket
                End If

                Call bucket.Add(j)
            Next

            Return groups
        End Function

        ''' <summary>一次批量求解，并把噪声按局部下标组织成请求。</summary>
        Private Function RunBatch(solver As IShiftSolver, request As BlockPlaceRequest, subset As Integer(),
                                  correlation As Double, spectra As Single()(),
                                  tieSums As Double(), zl As Double()) As ShiftBatchResult
            Dim batch As New ShiftBatchRequest With {
                .Indices = subset,
                .Correlation = correlation,
                .Totals = request.Totals,
                .Targets = request.ZTargets,
                .Noise = request.Noise,
                .CellCount = request.Libraries.Length,
                .LibraryRank = zl,
                .Libraries = request.Libraries,
                .Spectra = spectra,
                .TieSums = tieSums,
                .Kernel = request.Kernel,
                .MaxDegreeOfParallelism = request.MaxDegreeOfParallelism
            }

            Return solver.Solve(batch)
        End Function

        ''' <summary>文库大小 → 正态得分（名次 → Φ⁻¹((rank+0.5)/n)）。</summary>
        Public Function NormalScores(libraries As Double()) As Double()
            Dim n As Integer = libraries.Length
            Dim zl(n - 1) As Double
            Dim ranks As Double() = Planning.CallSizing.RankOf(libraries)

            For i As Integer = 0 To n - 1
                zl(i) = Microsoft.VisualBasic.Math.Statistics.NormalDistribution.InvCDF((ranks(i) + 0.5) / n)
            Next

            Return zl
        End Function

        Private Function Sequence(n As Integer) As Integer()
            Dim list(n - 1) As Integer

            For i As Integer = 0 To n - 1
                list(i) = i
            Next

            Return list
        End Function

        ''' <summary><c>|log2(mcpm / target)|</c>；任一非正时返回 0（与上游一致）。</summary>
        Private Function TargetGap(cpm As Double, target As Double) As Double
            If target > 0.0 AndAlso cpm > 0.0 Then
                Return std.Abs(std.Log(cpm / target, 2.0))
            End If

            Return 0.0
        End Function

#End Region

    End Module
End Namespace
