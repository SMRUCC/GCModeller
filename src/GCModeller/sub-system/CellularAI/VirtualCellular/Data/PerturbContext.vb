Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner.Contrast

Namespace Data

    ''' <summary>
    ''' 虚拟扰动的<b>上下文</b>：一组真实单细胞（细胞 × 基因）作为"对照组"，
    ''' 取代模型里自带的那批对照细胞。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <b>语义</b>：合成是一个"以对照分布为模板"的重采样过程——
    ''' 逐基因的 CPM 谱、文库大小中位数、可调用基因判定全部来自对照矩阵。
    ''' 把上下文换成"另一组细胞的背景"，等于问"如果这批细胞被上调了某个基因，
    ''' 会长成什么样"，而模型学到的扰动响应（应答面板）保持不变。
    ''' </para>
    ''' <para>
    ''' <b>哪一组算上下文完全由调用方决定</b>：<see cref="ExpressionStream.LoadContexts"/>
    ''' 接收 <see cref="Selection"/> 数组，因此分期、给药、时间点、批次这些含义
    ''' 都留在脚本层，本类型只认"一批细胞"。
    ''' </para>
    ''' <para>
    ''' <b>基因轴对齐</b>：上下文来自原始表达矩阵时，基因轴与模型未必同序，
    ''' 因此提供 <see cref="AlignTo"/> 做一次重映射（缺失基因置零、多余基因丢弃），
    ''' 并把结果缓存下来（<see cref="Aligned"/>），避免每次扰动都重算。
    ''' </para>
    ''' </remarks>
    Public Class PerturbContext

        ''' <summary>上下文名（由选择器派生或显式指定，用作输出目录名与 barcode 前缀）。</summary>
        Public Property Name As String

        ''' <summary>基因轴（与 <see cref="Counts"/> 的列对应）。</summary>
        Public Property Genes As String()

        ''' <summary>细胞轴（与 <see cref="Counts"/> 的行对应）。</summary>
        Public Property Cells As String()

        ''' <summary>上下文计数矩阵（细胞 × 基因）。</summary>
        Public Property Counts As CsrMatrix

        Private m_aligned As CsrMatrix
        Private m_alignedFor As String()

        ''' <summary>对齐到指定基因轴之后的矩阵（惰性 + 缓存）。</summary>
        Public ReadOnly Property Aligned As CsrMatrix
            Get
                Return m_aligned
            End Get
        End Property

        ''' <summary>对齐后的细胞数。</summary>
        Public ReadOnly Property CellCount As Integer
            Get
                Return If(Counts Is Nothing, 0, Counts.RowDimension)
            End Get
        End Property

        ''' <summary>非零个数。</summary>
        Public ReadOnly Property NonZeros As Long
            Get
                Return If(Counts Is Nothing, 0L, Counts.NonZeros)
            End Get
        End Property

        ''' <summary>
        ''' 把上下文矩阵对齐到目标基因轴并缓存。
        ''' </summary>
        ''' <param name="targetGenes">目标基因轴（通常是模型基因轴）</param>
        ''' <remarks>
        ''' <para>
        ''' 轴完全一致时直接复用原矩阵（绝大多数情况：上下文与模型来自同一份表达矩阵）。
        ''' 否则按"目标轴名 → 下标"重映射：目标轴里没有的基因丢弃、上下文里没有的基因保持 0；
        ''' 每行的列下标保持升序，满足 CSR 的规范形式。
        ''' </para>
        ''' <para>
        ''' <b>参数特意不叫 <c>genes</c></b>：VB 不区分大小写，参数会遮蔽同名的 <see cref="Genes"/> 属性，
        ''' 写成 <c>If(Genes, ...)</c> 取到的其实是参数（=目标轴），对齐就永远"看起来已经对齐"。
        ''' </para>
        ''' </remarks>
        Public Function AlignTo(targetGenes As String()) As CsrMatrix
            If targetGenes Is Nothing Then
                Throw New ArgumentNullException(NameOf(targetGenes))
            End If
            If Counts Is Nothing Then
                Throw New InvalidOperationException($"the context '{Name}' has no counts matrix")
            End If

            If m_aligned IsNot Nothing AndAlso ReferenceEquals(m_alignedFor, targetGenes) Then
                Return m_aligned
            End If

            Dim source As String() = If(Me.Genes, New String() {})

            If source.Length = targetGenes.Length AndAlso SameAxis(source, targetGenes) Then
                m_aligned = Counts
                m_alignedFor = targetGenes

                Return m_aligned
            End If

            m_aligned = Remap(source, targetGenes)
            m_alignedFor = targetGenes

            Return m_aligned
        End Function

        ''' <summary>释放对齐缓存与原始矩阵引用（内存紧张时由脚本主动调用）。</summary>
        ''' <param name="dropSource">是否同时丢弃原始 <see cref="Counts"/></param>
        Public Sub Release(Optional dropSource As Boolean = True)
            m_aligned = Nothing
            m_alignedFor = Nothing

            If dropSource Then
                Counts = Nothing
            End If
        End Sub

        ''' <summary>一行摘要（供 R# 的 <c>context.info</c> 打印）。</summary>
        Public Function Info() As String
            Dim loaded As String = If(Counts Is Nothing, "unloaded", $"loaded({NonZeros} nnz)")

            Return $"{Name}: {CellCount} cell x {If(Genes, New String() {}).Length} gene, {loaded}"
        End Function

        Public Overrides Function ToString() As String
            Return Info()
        End Function

#Region "alignment"

        Private Shared Function SameAxis(a As String(), b As String()) As Boolean
            For i As Integer = 0 To a.Length - 1
                If Not String.Equals(a(i), b(i), StringComparison.Ordinal) Then
                    Return False
                End If
            Next

            Return True
        End Function

        ''' <summary>按基因名重映射列下标。</summary>
        Private Function Remap(source As String(), target As String()) As CsrMatrix
            Dim map As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To target.Length - 1
                If target(i) IsNot Nothing AndAlso Not map.ContainsKey(target(i)) Then
                    map(target(i)) = i
                End If
            Next

            Dim columns(source.Length - 1) As Integer

            For i As Integer = 0 To source.Length - 1
                Dim at As Integer = 0

                ' 注意：Dictionary.TryGetValue 在未命中时会把 out 参数置为默认值 0，
                ' 因此必须用返回值判断，不能靠"初始化成 -1"来表达缺失。
                If source(i) IsNot Nothing AndAlso map.TryGetValue(source(i), at) Then
                    columns(i) = at
                Else
                    columns(i) = -1
                End If
            Next

            Dim rows As Integer = Counts.RowDimension
            Dim indptr As Integer() = Counts.Indptr
            Dim indices As Integer() = Counts.Indices
            Dim values As Double() = Counts.Values

            Dim rowPtr(rows) As Integer
            Dim newIndices As New List(Of Integer)(indices.Length)
            Dim newValues As New List(Of Double)(indices.Length)

            For r As Integer = 0 To rows - 1
                Dim hits As New List(Of Integer)

                For k As Integer = indptr(r) To indptr(r + 1) - 1
                    Dim at As Integer = columns(indices(k))

                    If at >= 0 Then
                        Call hits.Add(k)
                    End If
                Next

                ' 目标列升序（CSR 规范形式）；同一列重复时累加
                hits.Sort(Function(x, y) columns(indices(x)).CompareTo(columns(indices(y))))

                Dim last As Integer = -1

                For Each k As Integer In hits
                    Dim at As Integer = columns(indices(k))

                    If at = last Then
                        newValues(newValues.Count - 1) += values(k)
                    Else
                        Call newIndices.Add(at)
                        Call newValues.Add(values(k))
                        last = at
                    End If
                Next

                rowPtr(r + 1) = newIndices.Count
            Next

            Return New CsrMatrix(rows, target.Length, rowPtr, newIndices.ToArray, newValues.ToArray)
        End Function

#End Region

    End Class
End Namespace
