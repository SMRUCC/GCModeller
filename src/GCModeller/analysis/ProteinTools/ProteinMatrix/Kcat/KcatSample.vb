Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Kcat

    ''' <summary>
    ''' 一条酶催化样本：蛋白质序列、代谢物 SMILES 与三个动力学参数标签。
    ''' </summary>
    ''' <remarks>
    ''' 该类型同时作为 CSV/TSV 表格的行模型使用，列名与 <see cref="ColumnAttribute.Name"/> 保持一致，
    ''' 以便直接通过 <c>LoadCsv(Of KcatSample)(explicit:=True)</c> 读取真实酶催化数据表。
    ''' </remarks>
    Public Class KcatSample

        ''' <summary>样本的唯一标识。</summary>
        <Column("id")>
        Public Property ID As String

        ''' <summary>蛋白质序列的标识，同时用于从 fasta 文件中反查序列。</summary>
        <Column("protein_id")>
        Public Property ProteinId As String

        ''' <summary>蛋白质的氨基酸序列。</summary>
        <Column("sequence")>
        Public Property Sequence As String

        ''' <summary>代谢物底物的 SMILES 结构式。</summary>
        <Column("smiles")>
        Public Property Smiles As String

        ''' <summary>催化常数 kcat（单位 s^-1）。</summary>
        <Column("kcat")>
        Public Property Kcat As Double

        ''' <summary>最大反应速率 Vmax。</summary>
        <Column("vmax")>
        Public Property Vmax As Double

        ''' <summary>米氏常数 Km。</summary>
        <Column("km")>
        Public Property Km As Double

        ''' <summary>返回按 <c>kcat, Vmax, Km</c> 顺序排列的目标向量。</summary>
        ''' <returns>长度为 3 的目标向量。</returns>
        Public Function TargetVector() As Double()
            Return New Double() {Kcat, Vmax, Km}
        End Function

        ''' <summary>
        ''' 校验样本是否具备参与训练或预测的最小信息量。
        ''' </summary>
        ''' <param name="requireLabel">是否同时要求三个标签均为有限正数。</param>
        ''' <param name="error">校验失败时的原因说明。</param>
        ''' <returns>样本是否可用。</returns>
        Public Function Validate(Optional requireLabel As Boolean = True, Optional ByRef [error] As String = Nothing) As Boolean
            If String.IsNullOrWhiteSpace(Sequence) Then
                [error] = "蛋白质序列为空"
                Return False
            End If
            If String.IsNullOrWhiteSpace(Smiles) Then
                [error] = "代谢物 SMILES 为空"
                Return False
            End If
            If requireLabel AndAlso (Not isFinite(Kcat) OrElse Not isFinite(Vmax) OrElse Not isFinite(Km)) Then
                [error] = "标签包含 NaN 或无穷大"
                Return False
            End If
            Return True
        End Function

        ''' <summary>返回样本的可读摘要。</summary>
        ''' <returns>包含标识与目标值的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{ID} kcat={Kcat} Vmax={Vmax} Km={Km}"
        End Function

        Private Shared Function isFinite(v As Double) As Boolean
            Return Not Double.IsNaN(v) AndAlso Not Double.IsInfinity(v)
        End Function

    End Class

    ''' <summary>
    ''' 模型对一条「蛋白质序列 + 代谢物 SMILES」输入的预测结果，数值已还原到原始物理量纲。
    ''' </summary>
    Public Class KcatPrediction

        ''' <summary>输入蛋白质的标识（如果提供）。</summary>
        Public Property ProteinId As String

        ''' <summary>输入代谢物的 SMILES。</summary>
        Public Property Smiles As String

        ''' <summary>预测的催化常数 kcat。</summary>
        Public Property Kcat As Double

        ''' <summary>预测的最大反应速率 Vmax。</summary>
        Public Property Vmax As Double

        ''' <summary>预测的米氏常数 Km。</summary>
        Public Property Km As Double

        ''' <summary>返回按 <c>kcat, Vmax, Km</c> 顺序排列的预测向量。</summary>
        ''' <returns>长度为 3 的预测向量。</returns>
        Public Function TargetVector() As Double()
            Return New Double() {Kcat, Vmax, Km}
        End Function

        ''' <summary>返回预测结果的可读摘要。</summary>
        ''' <returns>包含标识与预测值的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{ProteinId} kcat={Kcat:G6} Vmax={Vmax:G6} Km={Km:G6}"
        End Function

    End Class

End Namespace
