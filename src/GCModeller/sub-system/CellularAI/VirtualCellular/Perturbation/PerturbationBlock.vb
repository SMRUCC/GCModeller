Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.BioSystem.Intervention

Namespace Perturbation

    ''' <summary>
    ''' 一次虚拟扰动的<b>完整</b>产出：既包含汇总后的差异表达结果，
    ''' 也包含合成出来的单细胞计数矩阵。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 之前的 <c>Run</c> 只把矩阵拿去算均值就丢掉了；需要做单细胞层面的后续分析时，
    ''' 必须把矩阵本身带出来。这里把"矩阵 + 细胞轴 + 统计结果"打成一个对象，
    ''' 导出层（<c>export.cells</c> / <c>export.de</c> / <c>export.summary</c>）
    ''' 都以它为输入。
    ''' </para>
    ''' <para>
    ''' <b>矩阵方向</b>：<see cref="Counts"/> 是"细胞 × 基因"的 CSR，
    ''' 行数 = 合成细胞数，列数 = 模型基因轴（与 <see cref="Genes"/> 一一对应）。
    ''' 计数是非负整数（以 <see cref="Double"/> 存放，但取值都是整数）。
    ''' </para>
    ''' </remarks>
    Public Class PerturbationBlock

        ''' <summary>上下文名（健康人 / 二期 / 三期 / 四期，或 <c>model</c> 表示模型自带对照）。</summary>
        Public Property Context As String = "model"

        ''' <summary>扰动名（多基因用 <c>+</c> 连接）。</summary>
        Public Property Perturbation As String

        ''' <summary>
        ''' 本次扰动使用的干预模式（<c>knockout</c> / <c>knockdown</c> / <c>overexpression</c> / <c>custom</c>）。
        ''' </summary>
        ''' <remarks>
        ''' 之前模式只存在于 <see cref="Result"/> 的 <c>Spec.Mode</c> 里，而 <c>PerturbationBlock</c>
        ''' 本身是导出层的输入；单独留一份是为了让"同靶基因、不同模式 / 不同剂量"的多份结果
        ''' 在文件名与日志里有可区分的标签。
        ''' </remarks>
        Public Property Mode As String = "overexpression"

        ''' <summary>
        ''' 本次扰动使用的剂量（靶基因幅度与下游响应的乘性缩放系数）。
        ''' </summary>
        ''' <remarks>
        ''' <c>1.0</c> = 与引入剂量前的固定强度逐位等价；<c>0.0</c> = 不发生扰动；
        ''' 大于 <c>1.0</c> 表示超生理强度。
        ''' </remarks>
        Public Property Dose As Double = 1.0

        ''' <summary>基因轴（= 矩阵的列）。</summary>
        Public Property Genes As String()

        ''' <summary>细胞轴（= 矩阵的行）。</summary>
        Public Property Barcodes As String()

        ''' <summary>合成出来的单细胞计数矩阵（细胞 × 基因）。</summary>
        Public Property Counts As CsrMatrix

        ''' <summary>同一批细胞汇总得到的差异表达结果。</summary>
        Public Property Result As InterventionResult

        ''' <summary>合成细胞数（<c>= Counts.RowDimension</c>）。</summary>
        Public ReadOnly Property CellCount As Integer
            Get
                Return If(Counts Is Nothing, 0, Counts.RowDimension)
            End Get
        End Property

        ''' <summary>非零计数个数。</summary>
        Public ReadOnly Property NonZeros As Long
            Get
                Return If(Counts Is Nothing, 0L, Counts.NonZeros)
            End Get
        End Property

        ''' <summary>病人生成耗时（毫秒，仅统计计数合成阶段）。</summary>
        Public Property ElapsedMilliseconds As Long

        Public Overrides Function ToString() As String
            Return $"{Context}/{Perturbation} [{Mode} x{Dose:0.###}]: {CellCount} cell x {If(Genes, New String() {}).Length} gene, {NonZeros} non-zero(s)"
        End Function

    End Class
End Namespace
