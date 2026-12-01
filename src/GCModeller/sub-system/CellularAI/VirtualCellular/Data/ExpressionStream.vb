Imports System.IO
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.HTS.DataFrame
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner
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
    ''' 因此按期别过滤时把"不保留的 barcode"整体作为 <c>excludes</c> 传进去，
    ''' 行内的 <c>experiments</c> 会自动只包含保留列。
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
        Public Property Metadata As CellMetadata

        ''' <summary>实际使用的期别过滤（未过滤时为空数组）。</summary>
        Public Property StageFilter As String()

        ''' <summary>没有元数据记录的细胞。</summary>
        Public Property MissingMetadata As String()

        ''' <summary>
        ''' 流式加载表达矩阵并装配成"细胞 × 基因"。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metaPath">细胞元数据 CSV</param>
        ''' <param name="stageFilter">只保留这些期别的细胞；<c>Nothing</c>/空表示全量</param>
        ''' <param name="verbose">是否打印 nnz / 稀疏率 / 耗时</param>
        Public Shared Function Load(exprPath As String, metaPath As String,
                                    Optional stageFilter As String() = Nothing,
                                    Optional verbose As Boolean = True,
                                    Optional limitPerStage As Integer = 0) As ExpressionStream

            Return Load(exprPath, CellMetadata.Load(metaPath), stageFilter:=stageFilter, verbose:=verbose, limitPerStage:=limitPerStage)
        End Function

        ''' <summary>
        ''' 流式加载表达矩阵并装配成"细胞 × 基因"。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metadata">细胞元数据</param>
        ''' <param name="stageFilter">只保留这些期别的细胞；<c>Nothing</c>/空表示全量</param>
        ''' <param name="verbose">是否打印 nnz / 稀疏率 / 耗时</param>
        Public Shared Function Load(exprPath As String, metadata As CellMetadata,
                                    Optional stageFilter As String() = Nothing,
                                    Optional verbose As Boolean = True,
                                    Optional limitPerStage As Integer = 0) As ExpressionStream

            If Not File.Exists(exprPath) Then
                Throw New FileNotFoundException($"expression matrix not found: {exprPath}", exprPath)
            End If

            Dim header As String() = ReadHeader(exprPath)
            Dim allCells As String() = header.Skip(1).ToArray

            Dim keptCells As String() = allCells

            If stageFilter IsNot Nothing AndAlso stageFilter.Length > 0 Then
                keptCells = FilterCells(allCells, metadata, stageFilter)
            End If
            If limitPerStage > 0 Then
                keptCells = SamplePerStage(keptCells, metadata, limitPerStage)
            End If

            Dim excludes As Index(Of String) = Nothing

            If keptCells.Length <> allCells.Length Then
                Dim keep As New HashSet(Of String)(keptCells, StringComparer.Ordinal)
                Dim dropped As String() = allCells.Where(Function(id) Not keep.Contains(id)).ToArray

                excludes = New Index(Of String)(dropped)
            End If

            If keptCells.Length = 0 Then
                Throw New InvalidOperationException(
                    $"no cell survives the stage filter ({String.Join(", ", If(stageFilter, New String() {}))})")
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
                .StageFilter = If(stageFilter, New String() {}),
                .MissingMetadata = metadata.MissingBarcodes(keptCells)
            }
        End Function

        ''' <summary>
        ''' <b>单趟扫描</b>同时抽出多个上下文的细胞子集（健康 / 二期 / 三期 / 四期……），
        ''' 每个子集是一个独立可用的 <see cref="PerturbContext"/>。
        ''' </summary>
        ''' <param name="exprPath">表达矩阵 CSV（行=基因，列=细胞）</param>
        ''' <param name="metaPath">细胞元数据 CSV</param>
        ''' <param name="groups">
        ''' 选择器数组，语法 <c>字段:值</c>：
        ''' <c>type:normal</c>（忽略大小写全等）、<c>stage:II</c> /
        ''' <c>stage:IV</c>（<b>前缀匹配</b>，因此 <c>IV</c> 会同时命中 <c>IVB</c> 与 <c>IVC</c>）。
        ''' </param>
        ''' <param name="limitPerGroup">
        ''' 每组最多保留的细胞数；<c>0</c> 表示不限制（默认，用该组全部细胞）。
        ''' 限制时按表内顺序等距抽样，避免随机抽样引入块效应。
        ''' </param>
        ''' <param name="verbose">是否打印 nnz / 耗时诊断</param>
        ''' <remarks>
        ''' <para>
        ''' <b>为什么必须单趟</b>：4.6 GB 的表达矩阵解析一遍约 14 分钟，
        ''' "每个上下文各扫一遍"会线性放大成小时级。这里把 4 组的细胞取并集，
        ''' 一次 <see cref="Document.StreamRows"/> 建成并集矩阵，再按行切分成 4 份（<c>O(nnz)</c>）。
        ''' </para>
        ''' <para>
        ''' <b>行序语义</b>：<c>AsCsrMatrix(rows, sample_ids)</c> 的行序 = "keptCells"
        ''' 顺序（即表头顺序），因此切分时只需"细胞 barcode → 并集行号"的映射。
        ''' </para>
        ''' <para>
        ''' 返回的上下文按 <paramref name="groups"/> 的顺序排列；某个选择器命中 0 个细胞时直接抛错，
        ''' 避免"少跑了一个上下文却以为成功"。
        ''' </para>
        ''' </remarks>
        Public Shared Function LoadContexts(exprPath As String, metaPath As String, groups As String(),
                                            Optional limitPerGroup As Integer = 0,
                                            Optional verbose As Boolean = True) As PerturbContext()
            If Not File.Exists(exprPath) Then
                Throw New FileNotFoundException($"expression matrix not found: {exprPath}", exprPath)
            End If
            If groups Is Nothing OrElse groups.Length = 0 Then
                Throw New ArgumentException("at least one context group is required", NameOf(groups))
            End If

            Dim metadata As CellMetadata = CellMetadata.Load(metaPath)
            Dim header As String() = ReadHeader(exprPath)
            Dim allCells As String() = header.Skip(1).ToArray
            Dim selectors As (Field As String, Value As String, Name As String)() = groups.Select(AddressOf ParseSelector).ToArray
            Dim members As New List(Of List(Of String))

            For i As Integer = 0 To selectors.Length - 1
                Call members.Add(New List(Of String))
            Next

            ' ---- 分组（保持表头顺序）----
            For Each barcode As String In allCells
                Dim info As SampleInfo = metadata.Find(barcode)

                If info Is Nothing Then
                    Continue For
                End If

                For i As Integer = 0 To selectors.Length - 1
                    If Matches(info, selectors(i).Field, selectors(i).Value) Then
                        Call members(i).Add(barcode)
                    End If
                Next
            Next

            For i As Integer = 0 To selectors.Length - 1
                If members(i).Count = 0 Then
                    Throw New InvalidOperationException(
                        $"the context selector '{groups(i)}' matches no cell; check the metadata columns")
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
                                      selectors As (Field As String, Value As String, Name As String)(),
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

        ''' <summary>解析 <c>字段:值</c> 选择器。</summary>
        Private Shared Function ParseSelector(text As String) As (Field As String, Value As String, Name As String)
            If String.IsNullOrWhiteSpace(text) Then
                Throw New ArgumentException("the context selector is empty", NameOf(text))
            End If

            Dim at As Integer = text.IndexOf(":"c)

            If at <= 0 OrElse at >= text.Length - 1 Then
                Throw New ArgumentException($"the context selector '{text}' must be in the form 'field:value'", NameOf(text))
            End If

            Dim field As String = text.Substring(0, at).Trim()
            Dim value As String = text.Substring(at + 1).Trim()
            Dim name As String = If(String.Equals(field, "type", StringComparison.OrdinalIgnoreCase),
                                    value,
                                    $"{field}_{value}")

            Return (field, value, name)
        End Function

        ''' <summary>判断一条元数据记录是否命中选择器。</summary>
        Private Shared Function Matches(info As SampleInfo, field As String, value As String) As Boolean
            Dim actual As String = CellMetadata.ValueOf(info, field)

            If String.Equals(field, "stage", StringComparison.OrdinalIgnoreCase) Then
                Return MatchStage(actual, value)
            End If

            Return String.Equals(If(actual, "").Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase)
        End Function

        ''' <summary>
        ''' 期别匹配：全等，或"期别 + 单个亚期字母"（如 <c>IV</c> → <c>IVB</c>/<c>IVC</c>）。
        ''' </summary>
        ''' <remarks>
        ''' 不能简单用 <c>StartsWith</c>：那样 <c>II</c> 会把 <c>III</c> 一起命中
        ''' （III 以 II 开头），把"二期"错算成"二期 + 三期"。
        ''' 这里要求余下部分恰好是<b>一个非罗马数字字母</b>（A/B/C…），
        ''' 于是 <c>II→III</c> 不命中，而 <c>IV→IVB</c> 命中。
        ''' </remarks>
        Private Shared Function MatchStage(actual As String, value As String) As Boolean
            If CellMetadata.IsMissingStage(value) Then
                Return CellMetadata.IsMissingStage(actual)
            End If
            If actual Is Nothing Then
                Return False
            End If

            Dim label As String = actual.Trim()
            Dim want As String = value.Trim()

            If String.Equals(label, want, StringComparison.OrdinalIgnoreCase) Then
                Return True
            End If
            If Not label.StartsWith(want, StringComparison.OrdinalIgnoreCase) Then
                Return False
            End If
            If label.Length <> want.Length + 1 Then
                Return False
            End If

            Dim suffix As Char = Char.ToUpperInvariant(label(label.Length - 1))

            ' 罗马数字（I/V/X）说明这是另一个期别，不是亚期
            Return Char.IsLetter(suffix) AndAlso suffix <> "I"c AndAlso suffix <> "V"c AndAlso suffix <> "X"c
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

#End Region

#Region "kernels"

        ''' <summary>读取表头（首个非空行）并切分细胞轴。</summary>
        Private Shared Function ReadHeader(path As String) As String()
            Using reader As New StreamReader(path)
                Dim line As String = reader.ReadLine()

                If line Is Nothing Then
                    Throw New InvalidDataException($"the expression matrix is empty: {path}")
                End If

                Return line.Split(","c).
                    Select(Function(s) s.Trim().Trim(""""c)).
                    ToArray
            End Using
        End Function

        ''' <summary>按期别过滤细胞（保持表内顺序）。</summary>
        Private Shared Function FilterCells(cells As String(), metadata As CellMetadata,
                                            stages As String()) As String()
            Dim wanted As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim result As New List(Of String)

            For Each stage As String In stages
                Call wanted.Add(If(stage, "").Trim())
            Next

            For Each barcode As String In cells
                Dim stage As String = If(metadata.StageOf(barcode), "").Trim()

                If wanted.Contains(stage) Then
                    Call result.Add(barcode)
                End If
            Next

            Return result.ToArray
        End Function

        ''' <summary>
        ''' 按期别等距抽样（保留表内顺序与时间序，避免随机抽样引入的块效应）。
        ''' </summary>
        Private Shared Function SamplePerStage(cells As String(), metadata As CellMetadata,
                                                limit As Integer) As String()
            Dim groups As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)

            For Each barcode As String In cells
                Dim stage As String = If(metadata.StageOf(barcode), "").Trim()

                If Not groups.ContainsKey(stage) Then
                    groups(stage) = New List(Of String)
                End If

                Call groups(stage).Add(barcode)
            Next

            Dim result As New List(Of String)

            For Each stage As String In cells.
                Select(Function(id) If(metadata.StageOf(id), "").Trim()).
                Distinct()

                Dim members As List(Of String) = groups(stage)

                If members.Count <= limit Then
                    Call result.AddRange(members)
                    Continue For
                End If

                Dim stride As Double = members.Count / CDbl(limit)

                For i As Integer = 0 To limit - 1
                    Call result.Add(members(CInt(std.Floor(i * stride))))
                Next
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
