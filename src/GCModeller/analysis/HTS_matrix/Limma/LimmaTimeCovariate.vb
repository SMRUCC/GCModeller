Imports System.Globalization
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports System.Text.RegularExpressions
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Math.Statistics.Linq
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner
Imports std = System.Math

''' <summary>
''' limma 的**时间协变量**计算模块。
''' </summary>
''' <remarks>
''' <para>
''' 在时间序列实验之中，不同时间点的样本往往同时受到<b>时间效应</b>(例如细胞生长、培养时间延长导致的
''' 基因表达漂移)与<b>生物学处理效应</b>(例如处理组 vs 对照组)的影响。若直接做两组比较，
''' 时间效应会被错误地归入生物学效应。本模块对应 R 端 limma 的如下分析：
''' </para>
''' <code>
''' design &lt;- model.matrix(~ group + time)
''' fit &lt;- limma::lmFit(logX, design)
''' fit &lt;- limma::eBayes(fit)
''' topTable(fit, coef = "grouptreat", number = Inf)
''' </code>
''' <para>
''' 即对每个基因拟合线性模型 <c>y = β₀ + β₁·group + β₂·time + ε</c>，
''' 其中 <c>time</c> 为连续协变量(取自每个样本 <see cref="SampleInfo.metadata"/> 中键名为
''' <c>time</c> 的数值)，返回的 <c>logFC</c> 为**消除时间因素之后**处理组相对于对照组的效应
''' (<c>β₁</c>)，残差自由度 <c>df = n − 3</c>，后续的经验贝叶斯方差收缩、t 检验、B 统计量与
''' BH 校正与 <see cref="Limma.LmFit"/> 完全一致。
''' </para>
''' <para>
''' 时间协变量在内部会做中心标准化(仿射变换不改变分组效应的 OLS 估计及其标准误)，
''' 以避免原始时间数值量纲较大时正规方程病态。
''' </para>
''' </remarks>
Public Module LimmaTimeCovariate

    ''' <summary>
    ''' 时间协变量 limma 分析：<c>lmFit</c> + <c>eBayes</c>（<c>~ group + time</c>）。
    ''' </summary>
    ''' <param name="x">表达矩阵（基因在行，样本在列）</param>
    ''' <param name="design">
    ''' 两组比较的设计：<see cref="DataAnalysis.experiment"/> 为处理组，
    ''' <see cref="DataAnalysis.control"/> 为对照组
    ''' </param>
    ''' <param name="samples">
    ''' 样本元数据集合，通过 <see cref="SampleInfo.ID"/> 与表达矩阵的列(样本)对齐；
    ''' 时间变量从 <see cref="SampleInfo.metadata"/> 的 <paramref name="timeKey"/> 键读取
    ''' </param>
    ''' <param name="timeKey">时间变量在 metadata 字典中的键名，默认 <c>time</c></param>
    ''' <returns>按校正后 p 值升序排列的 limma 结果表</returns>
    ''' <remarks>
    ''' 时间值支持纯数字(如 <c>0</c>、<c>1.5</c>)以及带单位的字符串(如 <c>0h</c>、<c>30min</c>、
    ''' <c>2day</c>)；带单位时统一换算为小时。时间必须在至少一个分组内部存在变化，
    ''' 否则时间列与截距/分组列共线，模型秩亏。
    ''' </remarks>
    <Extension>
    Public Function LmFitTimeCovariate(x As Matrix,
                                       design As DataAnalysis,
                                       samples As IEnumerable(Of SampleInfo),
                                       Optional timeKey As String = "time") As IEnumerable(Of LimmaTable)

        Return LmFitTimeCovariateInternal(x, design, samples, timeKey) _
            .OrderBy(Function(i) i.adj_P_Val)
    End Function

    ''' <summary>
    ''' 时间协变量 limma 分析的重载入口，与 <see cref="LmFitTimeCovariate"/> 等价。
    ''' </summary>
    <Extension>
    Public Function LmFit(x As Matrix,
                          design As DataAnalysis,
                          samples As IEnumerable(Of SampleInfo),
                          Optional timeKey As String = "time") As IEnumerable(Of LimmaTable)

        Return x.LmFitTimeCovariate(design, samples, timeKey)
    End Function

    ''' <summary>
    ''' 时间协变量 limma 分析的核心实现。
    ''' </summary>
    Private Function LmFitTimeCovariateInternal(x As Matrix,
                                                design As DataAnalysis,
                                                samples As IEnumerable(Of SampleInfo),
                                                timeKey As String) As LimmaTable()

        If x Is Nothing OrElse x.IsNullOrEmpty Then
            Throw New ArgumentNullException(NameOf(x), "expression matrix is empty")
        End If
        If design Is Nothing Then
            Throw New ArgumentNullException(NameOf(design))
        End If
        If design.size <> 2 Then
            Throw New ArgumentException($"time covariate limma requires exactly two sample groups, but got {design.size}")
        End If
        If String.IsNullOrWhiteSpace(timeKey) Then
            timeKey = "time"
        End If

        Dim metaById As Dictionary(Of String, SampleInfo) = buildSampleIndex(samples)
        Dim controlIds As String() = design.control.sample_id
        Dim treatIds As String() = design.experiment.sample_id
        Dim controlSet As New HashSet(Of String)(controlIds, StringComparer.Ordinal)
        Dim treatSet As New HashSet(Of String)(treatIds, StringComparer.Ordinal)

        ' 校验设计之中的样本都存在于表达矩阵之中
        Dim matrixSampleSet As New HashSet(Of String)(x.sampleID, StringComparer.Ordinal)
        Dim missingSamples As String() = controlIds _
            .Concat(treatIds) _
            .Where(Function(id) Not matrixSampleSet.Contains(id)) _
            .ToArray

        If missingSamples.Length > 0 Then
            Throw New MissingMemberException($"Missing sample id in expression matrix input: {missingSamples.JoinBy(", ")}")
        End If

        Dim n As Integer = x.sample_count

        If n <= 3 Then
            Throw New ArgumentException($"time covariate limma requires at least 4 samples (residual df = n - 3), but got {n}")
        End If

        ' 构建设计矩阵：X = [1, is_treat, time_z]
        Dim isTreat As Double() = New Double(n - 1) {}
        Dim time As Double() = New Double(n - 1) {}

        For j As Integer = 0 To n - 1
            Dim sampleID As String = x.sampleID(j)
            Dim info As SampleInfo = Nothing

            If Not metaById.TryGetValue(sampleID, info) Then
                Throw New MissingMemberException($"Missing sample metadata for sample '{sampleID}'")
            End If

            If treatSet.Contains(sampleID) Then
                isTreat(j) = 1.0
            ElseIf controlSet.Contains(sampleID) Then
                isTreat(j) = 0.0
            Else
                Throw New MissingMemberException($"Sample '{sampleID}' is not member of either control or experiment group")
            End If

            time(j) = parseTimeValue(getMetadataValue(info, timeKey), sampleID, timeKey)
        Next

        Dim meanTime As Double = time.Average
        Dim sumSqTime As Double = 0

        For j As Integer = 0 To n - 1
            sumSqTime += (time(j) - meanTime) ^ 2
        Next

        If sumSqTime <= 0 Then
            Throw New InvalidOperationException($"The time covariate '{timeKey}' is constant across all samples; it cannot be separated from the intercept")
        End If

        Dim sdTime As Double = std.Sqrt(sumSqTime)
        Dim timeZ As Double() = New Double(n - 1) {}

        For j As Integer = 0 To n - 1
            timeZ(j) = (time(j) - meanTime) / sdTime
        Next

        Dim p As Integer = 3
        Dim designMatrix As Double(,) = New Double(n - 1, p - 1) {}

        For j As Integer = 0 To n - 1
            designMatrix(j, 0) = 1.0
            designMatrix(j, 1) = isTreat(j)
            designMatrix(j, 2) = timeZ(j)
        Next

        Dim XtX As Double(,) = New Double(p - 1, p - 1) {}

        For a As Integer = 0 To p - 1
            For b As Integer = a To p - 1
                Dim sum As Double = 0

                For j As Integer = 0 To n - 1
                    sum += designMatrix(j, a) * designMatrix(j, b)
                Next

                XtX(a, b) = sum
                XtX(b, a) = sum
            Next
        Next

        Dim inv As Double(,) = invertMatrix(XtX)

        If inv Is Nothing Then
            Throw New InvalidOperationException(
                "The time covariate design matrix is rank deficient: the time covariate is collinear with the group indicator or intercept"
            )
        End If

        Dim dfResidual As Double = n - p
        ' 分组效应在参数向量之中的下标为 1，对应的未缩放标准误为 sqrt((X'X)⁻¹[1,1])
        Dim groupIndex As Integer = 1
        Dim seUnscaled As Double = std.Sqrt(inv(groupIndex, groupIndex))

        Dim logX As Matrix = x.log(2)
        Dim nGene As Integer = logX.size
        Dim logFC As Double() = New Double(nGene - 1) {}
        Dim aveExpr As Double() = New Double(nGene - 1) {}
        Dim geneVars As Double() = New Double(nGene - 1) {}

        For i As Integer = 0 To nGene - 1
            Dim row As Double() = logX.expression(i).experiments
            Dim xTy As Double() = New Double(p - 1) {}

            For k As Integer = 0 To p - 1
                Dim sum As Double = 0

                For j As Integer = 0 To n - 1
                    sum += designMatrix(j, k) * row(j)
                Next

                xTy(k) = sum
            Next

            Dim beta As Double() = New Double(p - 1) {}

            For k As Integer = 0 To p - 1
                Dim sum As Double = 0

                For q As Integer = 0 To p - 1
                    sum += inv(k, q) * xTy(q)
                Next

                beta(k) = sum
            Next

            Dim sse As Double = 0

            For j As Integer = 0 To n - 1
                Dim fitted As Double = beta(0) + beta(1) * isTreat(j) + beta(2) * timeZ(j)
                Dim residual As Double = row(j) - fitted

                sse += residual * residual
            Next

            logFC(i) = beta(groupIndex)
            aveExpr(i) = row.Average
            geneVars(i) = sse / dfResidual
        Next

        ' 经验贝叶斯方差收缩（limma: fitFDist -> squeezeVar）
        Dim prior = LimmaStatistics.SqueezeVar(geneVars, dfResidual)
        Dim dfPooled As Double = dfResidual * nGene
        Dim dfTotal As Double = std.Min(dfResidual + prior.dfPrior, dfPooled)
        Dim tstat As Double() = New Double(nGene - 1) {}
        Dim pvalue As Double() = New Double(nGene - 1) {}

        For i As Integer = 0 To nGene - 1
            Dim s2post As Double

            If Double.IsInfinity(prior.dfPrior) Then
                s2post = prior.s2Prior
            Else
                s2post = (dfResidual * geneVars(i) + prior.dfPrior * prior.s2Prior) / (dfResidual + prior.dfPrior)
            End If

            Dim se As Double = std.Sqrt(s2post) * seUnscaled

            If se > 0 Then
                tstat(i) = logFC(i) / se
            ElseIf logFC(i) > 0 Then
                tstat(i) = Double.PositiveInfinity
            ElseIf logFC(i) < 0 Then
                tstat(i) = Double.NegativeInfinity
            Else
                tstat(i) = 0
            End If

            pvalue(i) = LimmaStatistics.TwoSidedPvalue(tstat(i), dfTotal)
        Next

        Dim lods As Double() = LimmaStatistics.Lods(tstat, dfTotal, seUnscaled, prior.s2Prior, prior.dfPrior)
        Dim adjP As Double() = LimmaStatistics.BHAdjust(pvalue)
        Dim tables As LimmaTable() = New LimmaTable(nGene - 1) {}

        For i As Integer = 0 To nGene - 1
            tables(i) = New LimmaTable With {
                .logFC = logFC(i),
                .id = logX.expression(i).geneID,
                .P_Value = pvalue(i),
                .adj_P_Val = adjP(i),
                .t = tstat(i),
                .AveExpr = aveExpr(i),
                .B = lods(i)
            }

            With tables(i)
                .[class] = If(.P_Value < 0.05, If(.logFC > 0, "up", "down"), "not sig")
            End With
        Next

        Return tables
    End Function

    Private Function buildSampleIndex(samples As IEnumerable(Of SampleInfo)) As Dictionary(Of String, SampleInfo)
        Dim index As New Dictionary(Of String, SampleInfo)(StringComparer.Ordinal)

        If samples Is Nothing Then
            Return index
        End If

        For Each info As SampleInfo In samples
            If info Is Nothing Then
                Continue For
            End If

            If Not String.IsNullOrEmpty(info.ID) AndAlso Not index.ContainsKey(info.ID) Then
                index(info.ID) = info
            End If
            If Not String.IsNullOrEmpty(info.sample_name) AndAlso Not index.ContainsKey(info.sample_name) Then
                index(info.sample_name) = info
            End If
        Next

        Return index
    End Function

    Private Function getMetadataValue(info As SampleInfo, key As String) As String
        If info Is Nothing OrElse info.metadata Is Nothing Then
            Return Nothing
        End If

        Dim value As String = Nothing

        If info.metadata.TryGetValue(key, value) Then
            Return value
        End If

        For Each pair As KeyValuePair(Of String, String) In info.metadata
            If String.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase) Then
                Return pair.Value
            End If
        Next

        Return Nothing
    End Function

    ''' <summary>
    ''' 将 metadata 之中的时间文本解析为以小时为单位的数值。
    ''' </summary>
    Private Function parseTimeValue(text As String, sampleID As String, key As String) As Double
        If String.IsNullOrWhiteSpace(text) Then
            Throw New MissingMemberException($"Sample '{sampleID}' is missing the time covariate metadata '{key}'")
        End If

        Dim trimmed As String = text.Trim()
        Dim m As Match = Regex.Match(trimmed, "[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?")

        If Not m.Success Then
            Throw New FormatException($"Unable to parse the time covariate '{text}' of sample '{sampleID}' as a numeric time value")
        End If

        Dim value As Double = Double.Parse(m.Groups(0).Value, NumberStyles.Float, CultureInfo.InvariantCulture)
        Dim unitText As String = trimmed.Substring(m.Index + m.Length)
        Dim unitMatch As Match = Regex.Match(unitText, "^\s*([A-Za-z]+)")
        Dim unit As String = If(unitMatch.Success, unitMatch.Groups(1).Value.ToLowerInvariant(), "")

        Select Case unit
            Case "", "h", "hr", "hrs", "hour", "hours"
                Return value
            Case "m", "min", "mins", "minute", "minutes"
                Return value / 60.0
            Case "s", "sec", "secs", "second", "seconds"
                Return value / 3600.0
            Case "d", "day", "days"
                Return value * 24.0
            Case "w", "wk", "week", "weeks"
                Return value * 168.0
            Case Else
                Throw New FormatException($"Unsupported time unit '{unit}' in sample '{sampleID}' metadata '{key}': {text}")
        End Select
    End Function

    ''' <summary>
    ''' 高斯-约当消元求逆矩阵；奇异(秩亏)时返回 <c>Nothing</c>。
    ''' </summary>
    Private Function invertMatrix(a As Double(,)) As Double(,)
        Dim p As Integer = a.GetLength(0)
        Dim aug As Double(,) = New Double(p - 1, 2 * p - 1) {}
        Dim scale As Double = 0

        For i As Integer = 0 To p - 1
            For j As Integer = 0 To p - 1
                aug(i, j) = a(i, j)
                scale = std.Max(scale, std.Abs(a(i, j)))
            Next

            aug(i, p + i) = 1.0
        Next

        If scale <= 0 Then
            Return Nothing
        End If

        For col As Integer = 0 To p - 1
            Dim pivotRow As Integer = col
            Dim maxAbs As Double = std.Abs(aug(col, col))

            For r As Integer = col + 1 To p - 1
                Dim v As Double = std.Abs(aug(r, col))

                If v > maxAbs Then
                    maxAbs = v
                    pivotRow = r
                End If
            Next

            If maxAbs <= 1.0E-12 * scale Then
                Return Nothing
            End If

            If pivotRow <> col Then
                For j As Integer = 0 To 2 * p - 1
                    Dim tmp As Double = aug(col, j)

                    aug(col, j) = aug(pivotRow, j)
                    aug(pivotRow, j) = tmp
                Next
            End If

            Dim pivot As Double = aug(col, col)

            For j As Integer = 0 To 2 * p - 1
                aug(col, j) /= pivot
            Next

            For r As Integer = 0 To p - 1
                If r = col Then
                    Continue For
                End If

                Dim factor As Double = aug(r, col)

                If factor <> 0 Then
                    For j As Integer = 0 To 2 * p - 1
                        aug(r, j) -= factor * aug(col, j)
                    Next
                End If
            Next
        Next

        Dim inv As Double(,) = New Double(p - 1, p - 1) {}

        For i As Integer = 0 To p - 1
            For j As Integer = 0 To p - 1
                inv(i, j) = aug(i, p + j)
            Next
        Next

        Return inv
    End Function

End Module
