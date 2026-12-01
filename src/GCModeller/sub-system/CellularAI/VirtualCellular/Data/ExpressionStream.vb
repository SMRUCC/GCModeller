Imports System.IO
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.HTS.DataFrame
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner.Contrast
Imports std = System.Math

Namespace Data

    ''' <summary>
    ''' 流式装配：把一个"基因 × 细胞"的 CSV 变成 CellularAI 需要的"细胞 × 基因"对照矩阵。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 流程只有一次磁盘扫描：先读表头拿到细胞轴，再让 <see cref="Document.StreamRows"/>
    ''' 逐行吐出基因，直接交给 <c>AsCsrMatrix</c> 转置成"细胞 × 基因"的 CSR。
    ''' </para>
    ''' <para>
    ''' <b>基因轴怎么来</b>：转换函数只返回矩阵、不返回行名，因此在枚举外层套一个
    ''' "记录 + 透传"的迭代器（<see cref="Trace"/>）在同一个枚举过程中收集 <c>geneID</c>，
    ''' 既不二次遍历，也不把行缓存下来。
    ''' </para>
    ''' <para>
    ''' <b>列过滤</b>：<see cref="Document.StreamRows"/> 只支持"排除列"，
    ''' 因此过滤细胞时把"不保留的 barcode"整体作为 <c>excludes</c> 传进去，
    ''' 行内的 <c>experiments</c> 会自动只包含保留列。
    ''' </para>
    ''' <para>
    ''' <b>筛选由调用方声明</b>：本类型不认识任何元数据列名，
    ''' 只接收 <see cref="Selection"/>；按哪一列限流抽样也由 <c>groupBy</c> 给出。
    ''' </para>
    ''' </remarks>
    Public Class ExpressionStream

        ''' <summary>基因轴（顺序 = CSV 行序）。</summary>
        Public Property Genes As String()

        ''' <summary>细胞轴（顺序 = 保留列顺序）。</summary>
        Public Property Cells As String()

        ''' <summary>对照矩阵：细胞 × 基因。</summary>
        Public Property Controls As CsrMatrix

        ''' <summary>细胞元数据。</summary>
        Public Property Metadata As SampleMetadata

        ''' <summary>实际生效的细胞筛选（未筛选时为空数组）。</summary>
        Public Property Filter As Selection()

        ''' <summary>实际生效的抽样维度列（未抽样时为空串）。</summary>
        Public Property GroupBy As String

        ''' <summary>没有元数据记录的细胞。</summary>
        Public Property MissingMetadata As String()

        ''' <summary>
        ''' 流式加载表达矩阵并装配成"细胞 × 基因"。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metaPath">细胞元数据 CSV</param>
        ''' <param name="filter">只保留同时命中的细胞；<c>Nothing</c>/空表示全量</param>
        ''' <param name="verbose">是否打印 nnz / 稀疏率 / 耗时</param>
        ''' <param name="groupBy">限流抽样的维度列（<c>Nothing</c> 表示不分组，全局抽样）</param>
        ''' <param name="limitPerGroup">每组的细胞上限；<c>0</c> 表示不限制</param>
        Public Shared Function Load(exprPath As String, metaPath As String,
                                    Optional filter As Selection() = Nothing,
                                    Optional verbose As Boolean = True,
                                    Optional groupBy As String = Nothing,
                                    Optional limitPerGroup As Integer = 0) As ExpressionStream

            Return Load(exprPath, CellMetadata.Load(metaPath),
                        filter:=filter, verbose:=verbose, groupBy:=groupBy, limitPerGroup:=limitPerGroup)
        End Function

        ''' <summary>
        ''' 流式加载表达矩阵并装配成"细胞 × 基因"。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metadata">细胞元数据</param>
        ''' <param name="filter">只保留同时命中的细胞；<c>Nothing</c>/空表示全量</param>
        ''' <param name="verbose">是否打印 nnz / 稀疏率 / 耗时</param>
        ''' <param name="groupBy">限流抽样的维度列（<c>Nothing</c> 表示不分组，全局抽样）</param>
        ''' <param name="limitPerGroup">每组的细胞上限；<c>0</c> 表示不限制</param>
        Public Shared Function Load(exprPath As String, metadata As SampleMetadata,
                                    Optional filter As Selection() = Nothing,
                                    Optional verbose As Boolean = True,
                                    Optional groupBy As String = Nothing,
                                    Optional limitPerGroup As Integer = 0) As ExpressionStream

            If Not File.Exists(exprPath) Then
                Throw New FileNotFoundException($"expression matrix not found: {exprPath}", exprPath)
            End If
            If metadata Is Nothing Then
                Throw New ArgumentNullException(NameOf(metadata))
            End If

            Dim allCells As String() = exprPath.ReadFirstLine.ParseHeaders
            Dim keptCells As String() = allCells
            Dim filters As Selection() = If(filter, New Selection() {})

            If filters.Length > 0 Then
                keptCells = metadata.Filter(keptCells, filters)
            End If
            If limitPerGroup > 0 Then
                keptCells = SamplePerGroup(keptCells, metadata, groupBy, limitPerGroup)
            End If

            Dim excludes As Index(Of String) = Nothing

            If keptCells.Length <> allCells.Length Then
                Dim keep As New HashSet(Of String)(keptCells, StringComparer.Ordinal)
                Dim dropped As String() = allCells.Where(Function(id) Not keep.Contains(id)).ToArray

                excludes = New Index(Of String)(dropped)
            End If

            If keptCells.Length = 0 Then
                Throw New InvalidOperationException(
                    $"no cell survives the filter ({Describe(filters)}); metadata columns: {String.Join(", ", metadata.Columns)}")
            End If

            Dim genes As New List(Of String)
            Dim source As IEnumerable(Of DataFrameRow) = Document.StreamRows(exprPath, excludes)

            ' 单遍：记录基因名 + 原样透传给转换函数
            Dim controls As CsrMatrix = MatrixBuilder.AsCsrMatrix(Trace(source, genes), keptCells, verbose)

            Return New ExpressionStream With {
                .Genes = genes.ToArray,
                .Cells = keptCells,
                .Controls = controls,
                .Metadata = metadata,
                .Filter = filters,
                .GroupBy = If(groupBy, ""),
                .MissingMetadata = metadata.MissingBarcodes(keptCells)
            }
        End Function

        ''' <summary>
        ''' <b>单趟扫描</b>同时抽出多个上下文的细胞子集，每个子集是一个独立可用的
        ''' <see cref="PerturbContext"/>。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metaPath">细胞元数据 CSV</param>
        ''' <param name="selectors">
        ''' 上下文选择器（每个选择器对应一个上下文，名称取 <see cref="Selection.Name"/>）。
        ''' 语法见 <see cref="Selection"/>：<c>type==normal</c> / <c>stage~IV*</c> /
        ''' <c>stage in (II,III)</c> / <c>batch!=&lt;missing&gt;</c>。
        ''' </param>
        ''' <param name="limitPerGroup">
        ''' 每个上下文最多保留的细胞数；<c>0</c> 表示不限制（默认，用该组全部细胞）。
        ''' 限制时按表内顺序等距抽样，避免随机抽样引入的块效应。
        ''' </param>
        ''' <param name="verbose">是否打印 nnz / 耗时诊断</param>
        ''' <remarks>
        ''' <para>
        ''' <b>为什么必须单趟</b>：大矩阵（数 GB）解析一遍是分钟级到十几分钟，
        ''' "每个上下文各扫一遍"会线性放大成小时级。这里把各组的细胞取并集，
        ''' 一次 <see cref="Document.StreamRows"/> 建成并集矩阵，再按行切分（<c>O(nnz)</c>）。
        ''' </para>
        ''' <para>
        ''' <b>行序语义</b>：<c>AsCsrMatrix(rows, sample_ids)</c> 的行序 = "keptCells"
        ''' 顺序（即表头顺序），因此切分时只需"细胞 barcode → 并集行号"的映射。
        ''' </para>
        ''' <para>
        ''' 返回的上下文按 <paramref name="selectors"/> 的顺序排列；某个选择器命中 0 个细胞时直接抛错，
        ''' 避免"少跑了一个上下文却以为成功"。
        ''' </para>
        ''' </remarks>
        Public Shared Function LoadContexts(exprPath As String, metaPath As String, selectors As Selection(),
                                            Optional limitPerGroup As Integer = 0,
                                            Optional verbose As Boolean = True) As PerturbContext()

            Return LoadContexts(exprPath, CellMetadata.Load(metaPath), selectors, limitPerGroup:=limitPerGroup, verbose:=verbose)
        End Function

        ''' <summary>
        ''' <b>单趟扫描</b>同时抽出多个上下文的细胞子集，每个子集是一个独立可用的
        ''' <see cref="PerturbContext"/>。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metadata">细胞元数据</param>
        ''' <param name="selectors">
        ''' 上下文选择器（每个选择器对应一个上下文，名称取 <see cref="Selection.Name"/>）。
        ''' 语法见 <see cref="Selection"/>：<c>type==normal</c> / <c>stage~IV*</c> /
        ''' <c>stage in (II,III)</c> / <c>batch!=&lt;missing&gt;</c>。
        ''' </param>
        ''' <param name="limitPerGroup">
        ''' 每个上下文最多保留的细胞数；<c>0</c> 表示不限制（默认，用该组全部细胞）。
        ''' 限制时按表内顺序等距抽样，避免随机抽样引入的块效应。
        ''' </param>
        ''' <param name="verbose">是否打印 nnz / 耗时诊断</param>
        ''' <remarks>
        ''' <para>
        ''' <b>为什么必须单趟</b>：大矩阵（数 GB）解析一遍是分钟级到十几分钟，
        ''' "每个上下文各扫一遍"会线性放大成小时级。这里把各组的细胞取并集，
        ''' 一次 <see cref="Document.StreamRows"/> 建成并集矩阵，再按行切分（<c>O(nnz)</c>）。
        ''' </para>
        ''' <para>
        ''' <b>行序语义</b>：<c>AsCsrMatrix(rows, sample_ids)</c> 的行序 = "keptCells"
        ''' 顺序（即表头顺序），因此切分时只需"细胞 barcode → 并集行号"的映射。
        ''' </para>
        ''' <para>
        ''' 返回的上下文按 <paramref name="selectors"/> 的顺序排列；某个选择器命中 0 个细胞时直接抛错，
        ''' 避免"少跑了一个上下文却以为成功"。
        ''' </para>
        ''' </remarks>
        Public Shared Function LoadContexts(exprPath As String, metadata As CellMetadata, selectors As Selection(),
                                            Optional limitPerGroup As Integer = 0,
                                            Optional verbose As Boolean = True) As PerturbContext()
            If Not File.Exists(exprPath) Then
                Throw New FileNotFoundException($"expression matrix not found: {exprPath}", exprPath)
            End If
            If selectors Is Nothing OrElse selectors.Length = 0 Then
                Throw New ArgumentException("at least one context selector is required", NameOf(selectors))
            End If

            Dim allCells As String() = exprPath.ReadFirstLine.ParseHeaders
            Dim members As New List(Of List(Of String))

            For i As Integer = 0 To selectors.Length - 1
                If selectors(i) Is Nothing Then
                    Throw New ArgumentException($"the context selector #{i} is empty", NameOf(selectors))
                End If

                Call selectors(i).EnsurePrepared()
                Call members.Add(New List(Of String))
            Next

            ' ---- 分组（保持表头顺序）----
            For Each barcode As String In allCells
                Dim info As SampleInfo = metadata.Find(barcode)

                If info Is Nothing Then
                    Continue For
                End If

                For i As Integer = 0 To selectors.Length - 1
                    If selectors(i).Matches(SampleMetadata.ValueOf(info, selectors(i).Field)) Then
                        Call members(i).Add(barcode)
                    End If
                Next
            Next

            For i As Integer = 0 To selectors.Length - 1
                If members(i).Count = 0 Then
                    Throw New InvalidOperationException(
                        $"the context selector '{selectors(i).Text}' matches no cell; metadata columns: {String.Join(", ", metadata.Columns)}")
                End If
                If limitPerGroup > 0 AndAlso members(i).Count > limitPerGroup Then
                    members(i) = Stride(members(i), limitPerGroup)
                End If
            Next

            ' ---- 并集（保持表头顺序）----
            Dim keep As New HashSet(Of String)(StringComparer.Ordinal)

            For i As Integer = 0 To selectors.Length - 1
                For Each barcode As String In members(i)
                    Call keep.Add(barcode)
                Next
            Next

            Dim keptCells As String() = allCells.Where(Function(id) keep.Contains(id)).ToArray

            If keptCells.Length = 0 Then
                Throw New InvalidOperationException("no cell survives the context selectors")
            End If

            Dim excludes As Index(Of String) = Nothing

            If keptCells.Length <> allCells.Length Then
                excludes = New Index(Of String)(allCells.Where(Function(id) Not keep.Contains(id)).ToArray)
            End If

            Dim genesSink As New List(Of String)
            Dim union As CsrMatrix = MatrixBuilder.AsCsrMatrix(
                Trace(Document.StreamRows(exprPath, excludes), genesSink), keptCells, verbose)

            Return Split(union, genesSink.ToArray, keptCells, selectors, members)
        End Function

#Region "context helpers"

        ''' <summary>把并集矩阵按组成员切成若干上下文。</summary>
        Private Shared Function Split(union As CsrMatrix, genes As String(), keptCells As String(),
                                      selectors As Selection(),
                                      members As List(Of List(Of String))) As PerturbContext()
            Dim rowOf As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To keptCells.Length - 1
                rowOf(keptCells(i)) = i
            Next

            Dim result(selectors.Length - 1) As PerturbContext

            For i As Integer = 0 To selectors.Length - 1
                Dim rows(members(i).Count - 1) As Integer

                For k As Integer = 0 To rows.Length - 1
                    rows(k) = rowOf(members(i)(k))
                Next

                result(i) = New PerturbContext With {
                    .Name = selectors(i).Name,
                    .Genes = DirectCast(genes.Clone(), String()),
                    .Cells = members(i).ToArray,
                    .Counts = SliceRows(union, rows)
                }
            Next

            Return result
        End Function

        ''' <summary>按行下标切片（CSR 行切片，<c>O(nnz)</c>）。</summary>
        Private Shared Function SliceRows(source As CsrMatrix, rows As Integer()) As CsrMatrix
            Dim indptr As Integer() = source.Indptr
            Dim total As Long = 0

            For Each r As Integer In rows
                total += indptr(r + 1) - indptr(r)
            Next

            Dim newPtr(rows.Length) As Integer
            Dim newIndices(CInt(total) - 1) As Integer
            Dim newValues(CInt(total) - 1) As Double
            Dim at As Integer = 0

            For i As Integer = 0 To rows.Length - 1
                Dim r As Integer = rows(i)
                Dim start As Integer = indptr(r)
                Dim len As Integer = indptr(r + 1) - start

                If len > 0 Then
                    Call Array.Copy(source.Indices, start, newIndices, at, len)
                    Call Array.Copy(source.Values, start, newValues, at, len)
                    at += len
                End If

                newPtr(i + 1) = at
            Next

            Return New CsrMatrix(rows.Length, source.ColumnDimension, newPtr, newIndices, newValues)
        End Function

        ''' <summary>等距抽样（保持顺序）。</summary>
        Private Shared Function Stride(members As List(Of String), limit As Integer) As List(Of String)
            Dim result As New List(Of String)(limit)
            Dim ratio As Double = members.Count / CDbl(limit)

            For i As Integer = 0 To limit - 1
                Call result.Add(members(CInt(std.Floor(i * ratio))))
            Next

            Return result
        End Function

        ''' <summary>把选择器列表拼成可读文本（错误信息与诊断用）。</summary>
        Public Shared Function Describe(selectors As Selection()) As String
            Dim texts As New List(Of String)

            For Each item As Selection In If(selectors, New Selection() {})
                If item IsNot Nothing Then
                    Call texts.Add(item.Text)
                End If
            Next

            If texts.Count = 0 Then
                Return "<all>"
            End If

            Return String.Join(" && ", texts)
        End Function

#End Region

#Region "kernels"

        ''' <summary>
        ''' 按维度列限流抽样（保留表内顺序与时间序，避免随机抽样引入的块效应）。
        ''' </summary>
        ''' <param name="cells">候选细胞</param>
        ''' <param name="metadata">元数据</param>
        ''' <param name="groupBy">抽样维度列；空串表示不分组（整体抽样）</param>
        ''' <param name="limit">每组上限</param>
        Private Shared Function SamplePerGroup(cells As String(), metadata As SampleMetadata,
                                               groupBy As String, limit As Integer) As String()
            If limit <= 0 Then
                Return cells
            End If
            If String.IsNullOrWhiteSpace(groupBy) Then
                If cells.Length <= limit Then
                    Return cells
                End If

                Return Stride(New List(Of String)(cells), limit).ToArray
            End If

            Dim groups As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)
            Dim sequence As New List(Of String)

            For Each barcode As String In cells
                Dim key As String = If(metadata.Field(barcode, groupBy), "").Trim()
                Dim members As List(Of String) = Nothing

                If Not groups.TryGetValue(key, members) Then
                    members = New List(Of String)
                    groups(key) = members
                    Call sequence.Add(key)
                End If

                Call members.Add(barcode)
            Next

            Dim result As New List(Of String)

            For Each key As String In sequence
                Dim members As List(Of String) = groups(key)

                If members.Count <= limit Then
                    Call result.AddRange(members)
                Else
                    Call result.AddRange(Stride(members, limit))
                End If
            Next

            ' 恢复全局顺序
            Dim order As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To cells.Length - 1
                order(cells(i)) = i
            Next

            Return result.OrderBy(Function(id) order(id)).ToArray
        End Function

        ''' <summary>透传迭代器：在枚举过程中记录基因名，不缓存行数据。</summary>
        Private Shared Iterator Function Trace(source As IEnumerable(Of DataFrameRow),
                                               sink As List(Of String)) As IEnumerable(Of DataFrameRow)
            For Each row As DataFrameRow In source
                Call sink.Add(If(row.geneID, "gene_" & sink.Count))

                Yield row
            Next
        End Function

#End Region

    End Class
End Namespace
