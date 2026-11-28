Imports System.Linq
Imports System.Text

Namespace Kcat

    ''' <summary>
    ''' 单个回归目标的评估指标。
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
            Return $"{Target,-6} n={Count,4} R2={R2,7:F4} RMSE={RMSE,10:G5} MAE={MAE,10:G5}"
        End Function

    End Class

    ''' <summary>
    ''' 面向 kcat 三目标回归的评估工具。
    ''' </summary>
    Public Module KcatEvaluation

        ''' <summary>
        ''' 逐个目标计算 R²、RMSE 与 MAE。
        ''' </summary>
        ''' <param name="predicted">形状为 [样本数, 3] 的预测矩阵（原始量纲）。</param>
        ''' <param name="actual">形状为 [样本数, 3] 的观测矩阵（原始量纲）。</param>
        ''' <returns>按 <c>kcat, Vmax, Km</c> 顺序排列的三个指标。</returns>
        Public Function Evaluate(predicted As Double()(), actual As Double()()) As KcatMetric()
            If predicted Is Nothing OrElse predicted.Length = 0 Then
                Throw New ArgumentException("预测矩阵不能为空", NameOf(predicted))
            End If
            If predicted.Length <> actual.Length Then
                Throw New ArgumentException("预测与观测的样本数量不一致")
            End If

            Dim result As KcatMetric() = New KcatMetric(KcatTargetIndex.Count - 1) {}

            For j As Integer = 0 To KcatTargetIndex.Count - 1
                result(j) = EvaluateSingle(predicted, actual, j)
            Next

            Return result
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

        ''' <summary>把三个目标的指标渲染为文本表格。</summary>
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

        ''' <summary>计算所有目标 R² 的平均值，作为整体拟合优度。</summary>
        ''' <param name="metrics">指标数组。</param>
        ''' <returns>平均 R²。</returns>
        Public Function MeanR2(metrics As KcatMetric()) As Double
            If metrics Is Nothing OrElse metrics.Length = 0 Then Return 0

            Return metrics.Average(Function(m) m.R2)
        End Function

    End Module

End Namespace
