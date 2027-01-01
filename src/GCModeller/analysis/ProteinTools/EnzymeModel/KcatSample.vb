Imports System.Linq
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Kcat

    ''' <summary>
    ''' 一条酶催化反应样本：酶序列、底物 SMILES、产物 SMILES，以及动力学参数、反应方向与 EC 号标签。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 该类型同时作为 CSV/TSV 表格的行模型使用，列名与 <see cref="ColumnAttribute.Name"/> 保持一致，
    ''' 以便直接通过 <c>LoadCsv(Of KcatSample)(explicit:=True)</c> 读取真实酶催化数据表。
    ''' </para>
    ''' <para>
    ''' 产物 SMILES 与方向、EC 号都是可选列：缺失的产物在编码阶段退化为全零图像，
    ''' 缺失的方向记为 <c>-1</c>、缺失或非法 EC 号解析为 0，两者都不会被纳入对应的分类器训练。
    ''' </para>
    ''' </remarks>
    Public Class KcatSample

        ''' <summary>样本的唯一标识。</summary>
        <Column("id")>
        Public Property ID As String

        ''' <summary>蛋白质序列的标识，同时用于从 fasta 文件中反查序列。</summary>
        <Column("protein_id")>
        Public Property ProteinId As String

        ''' <summary>酶的氨基酸序列。</summary>
        <Column("sequence")>
        Public Property Sequence As String

        ''' <summary>底物的 SMILES 结构式。</summary>
        <Column("smiles")>
        Public Property Smiles As String

        ''' <summary>产物的 SMILES 结构式；为空时对应分支输入全零图像。</summary>
        <Column("product_smiles")>
        Public Property ProductSmiles As String

        ''' <summary>反应方向：0 表示可逆反应、1 表示不可逆反应；-1 表示未标注。</summary>
        <Column("direction")>
        Public Property Direction As Integer = -1

        ''' <summary>EC 号，例如 <c>1.1.1.1</c>；只使用其一级分类。</summary>
        <Column("ec_number")>
        Public Property EcNumber As String

        ''' <summary>催化常数 kcat（单位 s^-1）。</summary>
        <Column("kcat")>
        Public Property Kcat As Double

        ''' <summary>最大反应速率 Vmax。</summary>
        <Column("vmax")>
        Public Property Vmax As Double

        ''' <summary>米氏常数 Km。</summary>
        <Column("km")>
        Public Property Km As Double

        ''' <summary>EC 号的一级分类号；0 表示没有可用标签。</summary>
        Public ReadOnly Property EcLevel1 As Integer
            Get
                Return KcatTargetEncoder.EcLevel1Of(EcNumber)
            End Get
        End Property

        ''' <summary>返回 EC 一级分类的 7 维 one-hot 编码。</summary>
        ''' <returns>长度为 7 的 one-hot 向量；没有标签时全为零。</returns>
        Public Function EcOneHotVector() As Double()
            Return KcatTargetEncoder.EcOneHot(EcLevel1)
        End Function

        ''' <summary>返回连续动力学目标 <c>kcat, Vmax, Km</c>。</summary>
        ''' <returns>长度为 3 的目标向量。</returns>
        Public Function ContinuousVector() As Double()
            Return New Double() {Kcat, Vmax, Km}
        End Function

        ''' <summary>
        ''' 返回长度为 11 的完整目标向量：<c>kcat, Vmax, Km, direction, EC1 ~ EC7</c>。
        ''' </summary>
        ''' <returns>与 <see cref="KcatTargetIndex"/> 列序一致的目标向量。</returns>
        Public Function TargetVector() As Double()
            Dim values As Double() = New Double(KcatTargetIndex.Count - 1) {}

            values(KcatTargetIndex.KCAT) = Kcat
            values(KcatTargetIndex.VMAX) = Vmax
            values(KcatTargetIndex.KM) = Km
            values(KcatTargetIndex.Direction) = If(Direction < 0, -1.0, If(Direction >= 1, 1.0, 0.0))

            Dim oneHot As Double() = EcOneHotVector()

            For k As Integer = 0 To oneHot.Length - 1
                values(KcatTargetIndex.EcBase + k) = oneHot(k)
            Next

            Return values
        End Function

        ''' <summary>
        ''' 校验样本是否具备参与训练或预测的最小信息量。
        ''' </summary>
        ''' <param name="requireLabel">
        ''' 是否同时要求三个连续标签均为有限数值（产物、方向与 EC 号不参与强制校验）。
        ''' </param>
        ''' <param name="error">校验失败时的原因说明。</param>
        ''' <returns>样本是否可用。</returns>
        Public Function Validate(Optional requireLabel As Boolean = True, Optional ByRef [error] As String = Nothing) As Boolean
            If String.IsNullOrWhiteSpace(Sequence) Then
                [error] = "蛋白质序列为空"
                Return False
            End If
            If String.IsNullOrWhiteSpace(Smiles) Then
                [error] = "底物 SMILES 为空"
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
            Return $"{ID} kcat={Kcat} Vmax={Vmax} Km={Km} direction={Direction} ec={EcNumber}"
        End Function

        Private Shared Function isFinite(v As Double) As Boolean
            Return Not Double.IsNaN(v) AndAlso Not Double.IsInfinity(v)
        End Function

    End Class

    ''' <summary>
    ''' 模型对一条「酶序列 + 底物 SMILES + 产物 SMILES」输入的预测结果，
    ''' 连续数值已还原到原始物理量纲，方向与 EC 一级分类以离散标签给出。
    ''' </summary>
    Public Class KcatPrediction

        ''' <summary>输入酶的标识（如果提供）。</summary>
        Public Property ProteinId As String

        ''' <summary>输入底物的 SMILES。</summary>
        Public Property Smiles As String

        ''' <summary>输入产物的 SMILES。</summary>
        Public Property ProductSmiles As String

        ''' <summary>预测的催化常数 kcat。</summary>
        Public Property Kcat As Double

        ''' <summary>预测的最大反应速率 Vmax。</summary>
        Public Property Vmax As Double

        ''' <summary>预测的米氏常数 Km。</summary>
        Public Property Km As Double

        ''' <summary>预测的反应方向：0 可逆、1 不可逆；-1 表示模型无法给出方向。</summary>
        Public Property Direction As Integer = -1

        ''' <summary>EC 一级分类的 7 维 one-hot 预测。</summary>
        Public Property EcOneHot As Double() = New Double() {0, 0, 0, 0, 0, 0, 0}

        ''' <summary>EC 一级分类的 7 维概率预测（下标 0 对应 EC 1），用于 top-k 评估。</summary>
        Public Property EcProbability As Double() = New Double() {0, 0, 0, 0, 0, 0, 0}

        ''' <summary>预测的 EC 一级分类号；0 表示模型无法给出分类。</summary>
        Public ReadOnly Property EcLevel1 As Integer
            Get
                Return KcatTargetEncoder.EcLevelOfOneHot(EcOneHot)
            End Get
        End Property

        ''' <summary>返回 EC 一级分类号的文本形式；无法预测时为空字符串。</summary>
        Public ReadOnly Property EcNumber As String
            Get
                Dim level As Integer = EcLevel1

                Return If(level > 0, CStr(level), "")
            End Get
        End Property

        ''' <summary>返回连续动力学目标的预测向量。</summary>
        ''' <returns>按 <c>kcat, Vmax, Km</c> 顺序排列的长度 3 向量。</returns>
        Public Function ContinuousVector() As Double()
            Return New Double() {Kcat, Vmax, Km}
        End Function

        ''' <summary>返回长度为 11 的完整预测向量。</summary>
        ''' <returns>与 <see cref="KcatTargetIndex"/> 列序一致的预测向量。</returns>
        Public Function TargetVector() As Double()
            Dim values As Double() = New Double(KcatTargetIndex.Count - 1) {}

            values(KcatTargetIndex.KCAT) = Kcat
            values(KcatTargetIndex.VMAX) = Vmax
            values(KcatTargetIndex.KM) = Km
            values(KcatTargetIndex.Direction) = Direction

            If EcOneHot IsNot Nothing Then
                For k As Integer = 0 To Math.Min(EcOneHot.Length, KcatTargetIndex.EcCount) - 1
                    values(KcatTargetIndex.EcBase + k) = EcOneHot(k)
                Next
            End If

            Return values
        End Function

        ''' <summary>返回预测结果的可读摘要。</summary>
        ''' <returns>包含标识与预测值的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{ProteinId} kcat={Kcat:G6} Vmax={Vmax:G6} Km={Km:G6} direction={Direction} ec={EcNumber}"
        End Function

    End Class

End Namespace
