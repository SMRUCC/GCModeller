Imports System.Linq
Imports System.Text

Namespace Kcat

    ''' <summary>
    ''' 单个连续回归目标的评估指标。
    ''' </summary>
    Public Class KcatMetric

        ''' <summary>目标名称（kcat / Vmax / Km）。</summary>
        Public Property Target As String

        ''' <summary>参与评估的样本数量。</summary>
        Public Property Count As Integer

        ''' <summary>决定系数 R²。</summary>
        Public Property R2 As Double

        ''' <summary>均方根误差。</summary>
        Public Property RMSE As Double

        ''' <summary>平均绝对误差。</summary>
        Public Property MAE As Double

        ''' <summary>观测值的均值，用于判断基线水平。</summary>
        Public Property Mean As Double

        ''' <summary>返回指标的可读文本。</summary>
        ''' <returns>包含目标名与三项指标的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Target,-8} n={Count,4} R2={R2,7:F4} RMSE={RMSE,10:G5} MAE={MAE,10:G5}"
        End Function

    End Class

    ''' <summary>
    ''' 二分类目标的评估指标（反应方向）。
    ''' </summary>
    Public Class KcatClassificationMetric

        ''' <summary>目标名称。</summary>
        Public Property Target As String = "direction"

        ''' <summary>参与评估的样本数量。</summary>
        Public Property Count As Integer

        ''' <summary>准确率。</summary>
        Public Property Accuracy As Double

        ''' <summary>正类（不可逆反应）的 F1。</summary>
        Public Property PositiveF1 As Double

        ''' <summary>负类（可逆反应）的 F1。</summary>
        Public Property NegativeF1 As Double

        ''' <summary>观测为正类的样本数量。</summary>
        Public Property Positives As Integer

        ''' <summary>宏平均 F1。</summary>
        Public ReadOnly Property MacroF1 As Double
            Get
                Return (PositiveF1 + NegativeF1) / 2
            End Get
        End Property

        ''' <summary>返回指标的可读文本。</summary>
        ''' <returns>包含准确率与宏平均 F1 的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Target,-8} n={Count,4} acc={Accuracy,7:F4} macroF1={MacroF1,7:F4} positives={Positives}"
        End Function

    End Class

    ''' <summary>
    ''' EC 一级分类（7 分类）的评估指标。
    ''' </summary>
    Public Class KcatEcMetric

        ''' <summary>目标名称。</summary>
        Public Property Target As String = "EC1"

        ''' <summary>参与评估的样本数量（只统计具备有效 EC 标签的样本）。</summary>
        Public Property Count As Integer

        ''' <summary>Top-1 准确率。</summary>
        Public Property Top1 As Double

        ''' <summary>Top-3 准确率。</summary>
        Public Property Top3 As Double

        ''' <summary>预测 one-hot 与观测 one-hot 的平均汉明距离（越小越好）。</summary>
        Public Property Hamming As Double

        ''' <summary>参与评估的类别数量。</summary>
        Public Property Classes As Integer

        ''' <summary>返回指标的可读文本。</summary>
        ''' <returns>包含 Top-1 / Top-3 与汉明距离的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Target,-8} n={Count,4} top1={Top1,7:F4} top3={Top3,7:F4} hamming={Hamming,7:F4} classes={Classes}"
        End Function

    End Class

    ''' <summary>
    ''' 面向酶催化反应预测的评估工具：连续目标用 R²/RMSE/MAE，
    ''' 反应方向用准确率与宏平均 F1，EC 一级分类用 Top-k 准确率与汉明距离。
    ''' </summary>
    Public Module KcatEvaluation

        ''' <summary>
        ''' 逐个连续目标计算 R²、RMSE 与 MAE。
        ''' </summary>
        ''' <param name="predicted">形状为 [样本数, ≥3] 的预测矩阵（原始量纲）。</param>
        ''' <param name="actual">形状为 [样本数, ≥3] 的观测矩阵（原始量纲）。</param>
        ''' <returns>按 <c>kcat, Vmax, Km</c> 顺序排列的三个指标。</returns>
        Public Function Evaluate(predicted As Double()(), actual As Double()()) As KcatMetric()
            If predicted Is Nothing OrElse predicted.Length = 0 Then
                Throw New ArgumentException("预测矩阵不能为空", NameOf(predicted))
            End If
            If predicted.Length <> actual.Length Then
                Throw New ArgumentException("预测与观测的样本数量不一致")
            End If

            Dim result As KcatMetric() = New KcatMetric(KcatTargetIndex.ContinuousCount - 1) {}

            For j As Integer = 0 To KcatTargetIndex.ContinuousCount - 1
                result(j) = EvaluateSingle(predicted, actual, j)
            Next

            Return result
        End Function

        ''' <summary>在预测结果与 11 列标签矩阵上计算连续目标的指标。</summary>
        ''' <param name="predictions">预测结果集合。</param>
        ''' <param name="targets">形状为 [样本数, 11] 的观测标签矩阵。</param>
        ''' <returns>按 <c>kcat, Vmax, Km</c> 顺序排列的三个指标。</returns>
        Public Function Evaluate(predictions As KcatPrediction(), targets As Double()()) As KcatMetric()
            Dim predicted As Double()() = predictions.Select(Function(p) p.ContinuousVector()).ToArray()
            Dim actual As Double()() = targets.Select(Function(r) New Double() {
                r(KcatTargetIndex.KCAT), r(KcatTargetIndex.VMAX), r(KcatTargetIndex.KM)
            }).ToArray()

            Return Evaluate(predicted, actual)
        End Function

        ''' <summary>计算单个目标列上的评估指标。</summary>
        ''' <param name="predicted">预测矩阵。</param>
        ''' <param name="actual">观测矩阵。</param>
        ''' <param name="column">目标列下标。</param>
        ''' <returns>该目标的指标。</returns>
        Public Function EvaluateSingle(predicted As Double()(), actual As Double()(), column As Integer) As KcatMetric
            Dim n As Integer = predicted.Length
            Dim sum As Double = 0
            Dim absolute As Double = 0
            Dim squares As Double = 0

            For i As Integer = 0 To n - 1
                sum += actual(i)(column)
            Next

            Dim mean As Double = sum / n

            For i As Integer = 0 To n - 1
                Dim errorValue As Double = predicted(i)(column) - actual(i)(column)

                absolute += Math.Abs(errorValue)
                squares += errorValue * errorValue
            Next

            Dim ssTotal As Double = 0

            For i As Integer = 0 To n - 1
                ssTotal += (actual(i)(column) - mean) * (actual(i)(column) - mean)
            Next

            Return New KcatMetric With {
                .Target = KcatTargetIndex.Names(column),
                .Count = n,
                .R2 = If(ssTotal <= 0.000000001, 0.0, 1.0 - squares / ssTotal),
                .RMSE = Math.Sqrt(squares / n),
                .MAE = absolute / n,
                .Mean = mean
            }
        End Function

        ''' <summary>计算反应方向的分类指标；只统计具备方向标签的样本。</summary>
        ''' <param name="predictions">预测结果集合。</param>
        ''' <param name="targets">形状为 [样本数, 11] 的观测标签矩阵。</param>
        ''' <returns>方向分类指标；没有可用标签时返回 <c>Nothing</c>。</returns>
        Public Function EvaluateDirection(predictions As KcatPrediction(), targets As Double()()) As KcatClassificationMetric
            If predictions Is Nothing OrElse targets Is Nothing Then Return Nothing
            If predictions.Length <> targets.Length Then
                Throw New ArgumentException("预测与观测的样本数量不一致")
            End If

            Dim hit As Integer = 0
            Dim count As Integer = 0
            Dim positiveHit As Integer = 0
            Dim positiveTotal As Integer = 0
            Dim negativeHit As Integer = 0
            Dim negativeTotal As Integer = 0
            Dim predictedPositive As Integer = 0

            For i As Integer = 0 To targets.Length - 1
                Dim observed As Integer = KcatTargetEncoder.DirectionOf(targets(i))

                If observed < 0 Then Continue For

                Dim predicted As Integer = predictions(i).Direction

                count += 1

                If observed >= 1 Then
                    positiveTotal += 1
                Else
                    negativeTotal += 1
                End If

                If predicted >= 1 Then
                    predictedPositive += 1
                End If

                If predicted = observed Then
                    hit += 1

                    If observed >= 1 Then
                        positiveHit += 1
                    Else
                        negativeHit += 1
                    End If
                End If
            Next

            If count = 0 Then Return Nothing

            Return New KcatClassificationMetric With {
                .Target = "direction",
                .Count = count,
                .Accuracy = hit / CDbl(count),
                .PositiveF1 = f1(positiveHit, predictedPositive, positiveTotal),
                .NegativeF1 = f1(negativeHit, count - predictedPositive, negativeTotal),
                .Positives = positiveTotal
            }
        End Function

        ''' <summary>计算 EC 一级分类的 Top-1 / Top-3 准确率与 one-hot 汉明距离。</summary>
        ''' <param name="predictions">预测结果集合。</param>
        ''' <param name="targets">形状为 [样本数, 11] 的观测标签矩阵。</param>
        ''' <returns>EC 分类指标；没有可用标签时返回 <c>Nothing</c>。</returns>
        Public Function EvaluateEc(predictions As KcatPrediction(), targets As Double()()) As KcatEcMetric
            If predictions Is Nothing OrElse targets Is Nothing Then Return Nothing
            If predictions.Length <> targets.Length Then
                Throw New ArgumentException("预测与观测的样本数量不一致")
            End If

            Dim top1 As Integer = 0
            Dim top3 As Integer = 0
            Dim hamming As Double = 0
            Dim count As Integer = 0
            Dim classes As New HashSet(Of Integer)

            For i As Integer = 0 To targets.Length - 1
                Dim observed As Integer = KcatTargetEncoder.EcLevelOfOneHotOf(targets(i))

                If observed < 1 Then Continue For

                count += 1
                Call classes.Add(observed)

                Dim predicted As Integer = predictions(i).EcLevel1

                If predicted = observed Then top1 += 1

                If inTopK(predictions(i).EcProbability, observed, 3) Then top3 += 1

                hamming += hammingDistance(predictions(i).EcOneHot,
                                           KcatTargetEncoder.EcOneHot(observed))
            Next

            If count = 0 Then Return Nothing

            Return New KcatEcMetric With {
                .Target = "EC1",
                .Count = count,
                .Top1 = top1 / CDbl(count),
                .Top3 = top3 / CDbl(count),
                .Hamming = hamming / count,
                .Classes = classes.Count
            }
        End Function

        ''' <summary>把三个连续目标的指标渲染为文本表格。</summary>
        ''' <param name="metrics">指标数组。</param>
        ''' <returns>多行文本。</returns>
        Public Function FormatTable(metrics As KcatMetric()) As String
            Dim sb As New StringBuilder()

            Call sb.AppendLine($"{"target",-8}{"n",6}{"R2",10}{"RMSE",14}{"MAE",14}")

            For Each m As KcatMetric In metrics
                Call sb.AppendLine($"{m.Target,-8}{m.Count,6}{m.R2,10:F4}{m.RMSE,14:G6}{m.MAE,14:G6}")
            Next

            Return sb.ToString()
        End Function

        ''' <summary>计算连续目标 R² 的平均值，作为整体拟合优度。</summary>
        ''' <param name="metrics">指标数组。</param>
        ''' <returns>平均 R²。</returns>
        Public Function MeanR2(metrics As KcatMetric()) As Double
            If metrics Is Nothing OrElse metrics.Length = 0 Then Return 0

            Return metrics.Average(Function(m) m.R2)
        End Function

        Private Function f1(hit As Integer, predicted As Integer, actual As Integer) As Double
            If predicted <= 0 OrElse actual <= 0 Then Return 0.0

            Dim precision As Double = hit / CDbl(predicted)
            Dim recall As Double = hit / CDbl(actual)

            If precision + recall <= 0 Then Return 0.0

            Return 2 * precision * recall / (precision + recall)
        End Function

        Private Function inTopK(probability As Double(), level As Integer, k As Integer) As Boolean
            If probability Is Nothing OrElse level < 1 OrElse level > probability.Length Then Return False

            Dim order As Integer() = Enumerable.Range(0, probability.Length) _
                .OrderByDescending(Function(i) probability(i)) _
                .Take(k) _
                .ToArray()

            Return order.Any(Function(i) i = level - 1)
        End Function

        Private Function hammingDistance(a As Double(), b As Double()) As Double
            If a Is Nothing OrElse b Is Nothing Then Return 1.0

            Dim n As Integer = Math.Min(a.Length, b.Length)

            If n = 0 Then Return 1.0

            Dim diff As Integer = 0

            For i As Integer = 0 To n - 1
                If CInt(Math.Round(a(i))) <> CInt(Math.Round(b(i))) Then
                    diff += 1
                End If
            Next

            Return diff / CDbl(n)
        End Function

    End Module

End Namespace
