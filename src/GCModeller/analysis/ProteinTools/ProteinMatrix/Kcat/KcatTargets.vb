Imports System.Globalization
Imports System.Linq

Namespace Kcat

    ''' <summary>
    ''' 11 列混合目标的编解码器：连续动力学目标走 <see cref="KcatTargetTransform"/> 的
    ''' log10 加 z-score 变换，反应方向与 EC 一级分类 one-hot 走独立的分段编码。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 目标空间的列序由 <see cref="KcatTargetIndex"/> 定义：
    ''' <c>kcat, Vmax, Km</c>（0~2）、<c>direction</c>（3）、<c>EC1 ~ EC7</c>（4~10）。
    ''' </para>
    ''' <para>
    ''' 连续量的量级跨度很大，必须先取对数再标准化；方向与 one-hot 本身是 0/1，若直接混入
    ''' 同一个平方误差，梯度会被连续列淹没。因此在编码时对离片段乘以 <see cref="AuxScale"/>
    ''' 提升其在 CNN 辅助回归头中损失权重。该放大只作用于辅助头，融合层直接使用原始的
    ''' 方向标签与 one-hot 目标，不做缩放。
    ''' </para>
    ''' </remarks>
    Public Class KcatTargetEncoder

        ''' <summary>连续目标的 log10 与 z-score 变换参数。</summary>
        Public Property Continuous As KcatTargetTransform = KcatTargetTransform.CreateDefault()

        ''' <summary>离散目标在 CNN 辅助回归头中的放大系数。</summary>
        Public Property AuxScale As Double = 2.0

        ''' <summary>拟合阶段产生的数据质量告警（方向缺失、EC 号无法解析等）。</summary>
        Public Property Warnings As String() = New String() {}

        ''' <summary>连续目标的变换参数是否已经拟合。</summary>
        Public ReadOnly Property IsFitted As Boolean
            Get
                Return Continuous IsNot Nothing AndAlso
                       Continuous.Std IsNot Nothing AndAlso
                       Continuous.Std.Length = KcatTargetIndex.ContinuousCount
            End Get
        End Property

        ''' <summary>
        ''' 在原始量纲的标签矩阵上拟合连续目标的均值与标准差，并统计数据质量告警。
        ''' </summary>
        ''' <param name="labels">形状为 [样本数, 11] 的原始标签矩阵。</param>
        ''' <returns>当前实例，便于链式调用。</returns>
        Public Function Fit(labels As Double()()) As KcatTargetEncoder
            If labels Is Nothing OrElse labels.Length = 0 Then
                Throw New ArgumentException("标签矩阵不能为空", NameOf(labels))
            End If

            For Each row As Double() In labels
                If row Is Nothing OrElse row.Length <> KcatTargetIndex.Count Then
                    Throw New ArgumentException(
                        $"标签向量必须为 {KcatTargetIndex.Count} 维，实际 {If(row Is Nothing, 0, row.Length)}")
                End If
            Next

            If Continuous Is Nothing Then
                Continuous = KcatTargetTransform.CreateDefault()
            End If

            ' 变换器只读取前三列，传入完整的 11 列矩阵是安全的
            Call Continuous.Fit(labels)

            Dim missingDirection As Integer = labels.Count(Function(r) r(KcatTargetIndex.Direction) < 0)
            Dim missingEc As Integer = labels.Count(Function(r) EcLevelOfOneHotOf(r) = 0)
            Dim warnings As New List(Of String)

            If missingDirection > 0 Then
                Call warnings.Add($"{missingDirection} sample(s) have no reaction direction label")
            End If
            If missingEc > 0 Then
                Call warnings.Add($"{missingEc} sample(s) have no usable EC level-1 label")
            End If

            Me.Warnings = warnings.ToArray()

            Return Me
        End Function

        ''' <summary>
        ''' 把单条原始目标向量编码为 CNN 辅助回归头的训练目标。
        ''' </summary>
        ''' <param name="raw">长度为 11 的原始目标向量。</param>
        ''' <returns>长度为 11 的编码后目标向量。</returns>
        Public Function Encode(raw As Double()) As Double()
            If raw Is Nothing OrElse raw.Length <> KcatTargetIndex.Count Then
                Throw New ArgumentException(
                    $"目标向量必须为 {KcatTargetIndex.Count} 维，实际 {If(raw Is Nothing, 0, raw.Length)}")
            End If

            Dim z As Double() = New Double(KcatTargetIndex.Count - 1) {}
            Dim continuousZ As Double() = Continuous.Transform(raw)

            Call Array.Copy(continuousZ, z, KcatTargetIndex.ContinuousCount)

            ' 方向缺失（-1）在辅助头里按 0 处理，不引入额外的未知类别
            z(KcatTargetIndex.Direction) = If(raw(KcatTargetIndex.Direction) >= 0.5, 1.0, 0.0) * AuxScale

            For k As Integer = 0 To KcatTargetIndex.EcCount - 1
                z(KcatTargetIndex.EcBase + k) = raw(KcatTargetIndex.EcBase + k) * AuxScale
            Next

            Return z
        End Function

        ''' <summary>把标签矩阵整体编码为 CNN 辅助回归头的训练目标。</summary>
        ''' <param name="raw">形状为 [样本数, 11] 的原始标签矩阵。</param>
        ''' <returns>形状相同的编码后矩阵。</returns>
        Public Function EncodeBatch(raw As Double()()) As Double()()
            Dim result As Double()() = New Double(raw.Length - 1)() {}

            For i As Integer = 0 To raw.Length - 1
                result(i) = Encode(raw(i))
            Next

            Return result
        End Function

        ''' <summary>
        ''' 把融合层输出的连续目标还原为原始物理量纲。
        ''' </summary>
        ''' <param name="z">长度为 3 的训练空间预测向量。</param>
        ''' <returns>按 <c>kcat, Vmax, Km</c> 顺序排列的原始量纲数值。</returns>
        Public Function DecodeContinuous(z As Double()) As Double()
            Return Continuous.Inverse(z)
        End Function

        ''' <summary>把原始目标向量中的 EC one-hot 段取出来。</summary>
        ''' <param name="raw">长度为 11 的原始目标向量。</param>
        ''' <returns>长度为 7 的 one-hot 向量。</returns>
        Public Shared Function EcVectorOf(raw As Double()) As Double()
            Dim oneHot As Double() = New Double(KcatTargetIndex.EcCount - 1) {}

            For k As Integer = 0 To KcatTargetIndex.EcCount - 1
                oneHot(k) = raw(KcatTargetIndex.EcBase + k)
            Next

            Return oneHot
        End Function

        ''' <summary>返回原始目标向量里的反应方向（0 可逆、1 不可逆，-1 表示缺失）。</summary>
        Public Shared Function DirectionOf(raw As Double()) As Integer
            Return CInt(Math.Round(raw(KcatTargetIndex.Direction)))
        End Function

        ''' <summary>把原始目标向量里的 one-hot 段反解为 EC 一级分类号。</summary>
        ''' <param name="raw">长度为 11 的原始目标向量。</param>
        ''' <returns>1 ~ 7 表示 EC 一级分类，0 表示没有可用标签。</returns>
        Public Shared Function EcLevelOfOneHotOf(raw As Double()) As Integer
            Return EcLevelOfOneHot(EcVectorOf(raw))
        End Function

        ''' <summary>把 one-hot 向量反解为 EC 一级分类号。</summary>
        ''' <param name="oneHot">长度为 7 的 one-hot 向量。</param>
        ''' <returns>1 ~ 7 表示 EC 一级分类，0 表示全零或无法判断。</returns>
        Public Shared Function EcLevelOfOneHot(oneHot As Double()) As Integer
            If oneHot Is Nothing OrElse oneHot.Length = 0 Then Return 0

            Dim best As Integer = -1
            Dim bestValue As Double = 0.25

            For k As Integer = 0 To oneHot.Length - 1
                If oneHot(k) > bestValue Then
                    bestValue = oneHot(k)
                    best = k
                End If
            Next

            If best < 0 Then Return 0

            Return best + 1
        End Function

        ''' <summary>把 EC 一级分类号编码为 7 维 one-hot。</summary>
        ''' <param name="level">1 ~ 7 的 EC 一级分类号；其它取值返回全零向量。</param>
        ''' <returns>长度为 7 的 one-hot 向量。</returns>
        Public Shared Function EcOneHot(level As Integer) As Double()
            Dim oneHot As Double() = New Double(KcatTargetIndex.EcCount - 1) {}

            If level >= 1 AndAlso level <= KcatTargetIndex.EcCount Then
                oneHot(level - 1) = 1.0
            End If

            Return oneHot
        End Function

        ''' <summary>
        ''' 解析 EC 号的一级分类号，例如 <c>1.1.1.1</c> 返回 1、<c>3.4.21.4</c> 返回 3。
        ''' </summary>
        ''' <param name="ecNumber">EC 号文本，允许带 <c>EC:</c> 前缀。</param>
        ''' <returns>1 ~ 7 表示有效的一级分类，0 表示无法解析或超出范围。</returns>
        Public Shared Function EcLevel1Of(ecNumber As String) As Integer
            If String.IsNullOrWhiteSpace(ecNumber) Then Return 0

            Dim text As String = ecNumber.Trim()

            If text.StartsWith("EC", StringComparison.OrdinalIgnoreCase) Then
                text = text.Substring(2).TrimStart(":"c, " "c, ControlChars.Tab)
            End If

            Dim head As String = text.Split("."c, "-"c, " "c)(0).Trim()

            If head.Length = 0 Then Return 0

            Dim level As Integer

            If Not Integer.TryParse(head, NumberStyles.Integer, CultureInfo.InvariantCulture, level) Then
                Return 0
            End If

            If level < 1 OrElse level > KcatTargetIndex.EcCount Then Return 0

            Return level
        End Function

    End Class

End Namespace
