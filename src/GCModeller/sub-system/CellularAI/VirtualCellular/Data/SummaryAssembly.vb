Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner.Contrast

Namespace Data

    ''' <summary>
    ''' 摘要装配参数：<b>全部由调用方声明</b>，没有任何"场景默认值"。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 三个必填项描述的是"训练记录如何构成"这一契约：
    ''' </para>
    ''' <list type="number">
    ''' <item><description><see cref="GroupField"/>：拿哪一列把细胞归到一条训练记录（写入 <c>SummaryRow.CellLine</c>）；</description></item>
    ''' <item><description><see cref="Reference"/>：参考对照组的显式选择器；</description></item>
    ''' <item><description><see cref="Contrasts"/>：要计算哪些两两对比（可空，为空则不产出 <c>contrast</c> 视图）。</description></item>
    ''' </list>
    ''' <para>
    ''' <see cref="ResponseTargets"/> 可空：给了就额外产出"高表达 / 低表达"分层的 <c>response</c> 视图，
    ''' 用于承载"某个基因被上调后的下游响应"；不给就没有这一类伪扰动。
    ''' </para>
    ''' </remarks>
    Public Class AssemblyOptions

        ''' <summary>把细胞归入训练记录的列名（必填，例如 <c>donor</c> / <c>sample</c> / <c>subject</c>）。</summary>
        Public Property GroupField As String

        ''' <summary>参考对照组的选择器（必填）。</summary>
        Public Property Reference As Selection

        ''' <summary>要计算的对比（可空；为空时不产出 contrast 视图）。</summary>
        Public Property Contrasts As ContrastSpec() = {}

        ''' <summary>做表达分层签名的目标基因（可空；为空时不产出 response 视图）。</summary>
        Public Property ResponseTargets As String() = {}

        ''' <summary>分层比例：取上/下各 25% 作为 high / low。</summary>
        Public Property StratifyQuantile As Double = 0.25

        ''' <summary>
        ''' 每组最少细胞数，低于该值不做对比。
        ''' </summary>
        ''' <remarks>
        ''' 取 10 而不是 30：签名分层只取上/下四分位，30 的门限会让"每组几十个细胞"的小数据集
        ''' 完全产不出签名面板；10 在统计上仍然够用（秩和的最小样本量），大样本不受影响。
        ''' </remarks>
        Public Property MinCells As Integer = 10

        ''' <summary>对比视图名（默认 <c>contrast</c>）。</summary>
        Public Property ViewContrast As String = SummaryAssembly.DefaultViewContrast

        ''' <summary>分组视图名（默认 <c>group</c>）。</summary>
        Public Property ViewGroup As String = SummaryAssembly.DefaultViewGroup

        ''' <summary>应答分层视图名（默认 <c>response</c>）。</summary>
        Public Property ViewResponse As String = SummaryAssembly.DefaultViewResponse

        ''' <summary>
        ''' 校验必填项；缺项时抛出带可操作提示的异常。
        ''' </summary>
        Public Sub Validate()
            If String.IsNullOrWhiteSpace(GroupField) Then
                Throw New ArgumentException(
                    "the group field is required: it tells the assembler which metadata column identifies one training record",
                    NameOf(GroupField))
            End If
            If Reference Is Nothing Then
                Throw New ArgumentException(
                    "the reference selection is required: the algorithm never guesses which group is the control",
                    NameOf(Reference))
            End If

            Call Reference.EnsurePrepared()

            For Each spec As ContrastSpec In If(Contrasts, New ContrastSpec() {})
                If spec Is Nothing OrElse spec.[Case] Is Nothing Then
                    Throw New ArgumentException("a contrast is incomplete: both sides must be declared", NameOf(Contrasts))
                End If
            Next

            If String.IsNullOrWhiteSpace(ViewContrast) OrElse String.IsNullOrWhiteSpace(ViewGroup) OrElse
                String.IsNullOrWhiteSpace(ViewResponse) Then

                Throw New ArgumentException("the view names must not be empty", NameOf(ViewContrast))
            End If

            For Each target As String In If(ResponseTargets, New String() {})
                If String.IsNullOrWhiteSpace(target) Then
                    Throw New ArgumentException("the response targets must not contain an empty gene name", NameOf(ResponseTargets))
                End If
            Next
        End Sub

    End Class

    ''' <summary>
    ''' 把对照矩阵 + 元数据装配成 CellularAI 的 <see cref="SummaryBundle"/>（三个 view）。
    ''' </summary>
    ''' <remarks>
    ''' <para>三个 view 的语义与具体生物学语境无关：</para>
    ''' <list type="bullet">
    ''' <item><description><c>contrast</c>：调用方声明的对比作为伪扰动（全局计算，挂到每条记录下）；</description></item>
    ''' <item><description><c>group</c>：每条记录 vs 参考组，逐记录独立计算；</description></item>
    ''' <item><description><c>response</c>：按目标基因表达量分层得到的"高表达签名"（逐记录），
    ''' 承载"该基因被上调后其它基因怎么变"的效应。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>字段名、分组维度、对照选择器全部来自 <see cref="AssemblyOptions"/></b>；
    ''' 本模块内不存在任何具体列名或具体基因名。
    ''' </para>
    ''' </remarks>
    Public Module SummaryAssembly

        ''' <summary>默认对比视图名。</summary>
        Public Const DefaultViewContrast As String = "contrast"

        ''' <summary>默认分组视图名。</summary>
        Public Const DefaultViewGroup As String = "group"

        ''' <summary>默认应答分层视图名。</summary>
        Public Const DefaultViewResponse As String = "response"

        ''' <summary>分层面板名的后缀（<c>GENE_high</c>）。</summary>
        ''' <remarks>
        ''' 这是"高表达分层"的算法定义（不是场景语义）：<c>{gene}_high</c> 表示
        ''' "该基因处于上分位的细胞 vs 下分位的细胞"这一对比，因此集中成常量统一拼装。
        ''' </remarks>
        Public Const ResponseSuffix As String = "_high"

        ''' <summary>目标基因对应的分层面板名（<c>{gene}_high</c>）。</summary>
        ''' <param name="gene">目标基因名</param>
        Public Function ResponsePanelName(gene As String) As String
            Return $"{gene}{ResponseSuffix}"
        End Function

        ''' <summary>把分层面板名还原成基因名（不是分层面板则返回 <c>Nothing</c>）。</summary>
        ''' <param name="panel">面板名（伪扰动名）</param>
        Public Function ResponseTargetOf(panel As String) As String
            If String.IsNullOrEmpty(panel) OrElse Not panel.EndsWith(ResponseSuffix, StringComparison.OrdinalIgnoreCase) Then
                Return Nothing
            End If

            Return panel.Substring(0, panel.Length - ResponseSuffix.Length)
        End Function

        ''' <summary>装配三个 view。</summary>
        ''' <param name="stream">已加载的表达数据（含对照矩阵与元数据）</param>
        ''' <param name="options">装配参数（必填项见 <see cref="AssemblyOptions.Validate"/>）</param>
        Public Function Build(stream As ExpressionStream, Optional options As AssemblyOptions = Nothing) As SummaryBundle
            If stream Is Nothing Then
                Throw New ArgumentNullException(NameOf(stream))
            End If

            Dim settings As AssemblyOptions = If(options, New AssemblyOptions())

            Call settings.Validate()

            Dim genes As String() = stream.Genes
            Dim cells As String() = stream.Cells
            Dim controls As CsrMatrix = stream.Controls
            Dim metadata As CellMetadata = stream.Metadata
            Dim major As GeneMajor = GeneMajor.FromCsr(controls, genes)
            Dim libraries As Double() = controls.RowSums()
            Dim columnSums As Double() = controls.ColumnSums()

            Dim index As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To cells.Length - 1
                index(cells(i)) = i
            Next

            Dim reference As Integer() = Resolve(metadata.BarcodesWhere(settings.Reference), index)
            Dim groups As String() = GroupNames(metadata, cells, settings.GroupField)
            Dim membersOfGroup As Dictionary(Of String, Integer()) =
                GroupCells(metadata, cells, index, settings.GroupField)

            Dim rows As New List(Of SummaryRow)

            ' ---- view: contrast ----
            Dim contrasts As New List(Of Contrast)

            For Each spec As ContrastSpec In If(settings.Contrasts, New ContrastSpec() {})
                Dim caseCells As Integer() = Resolve(metadata.BarcodesWhere(spec.[Case]), index)
                Dim controlCells As Integer() = Resolve(metadata.BarcodesWhere(spec.Resolve(settings.Reference)), index)

                If caseCells.Length < settings.MinCells OrElse controlCells.Length < settings.MinCells Then
                    Continue For
                End If

                Call contrasts.Add(DifferentialPanel.Contrast(
                    spec.Name, major, libraries, caseCells, controlCells))
            Next

            If contrasts.Count > 0 Then
                For Each group As String In groups
                    Call rows.Add(MakeRow(group, settings.ViewContrast, contrasts, columnSums, membersOfGroup(group), genes))
                Next
            End If

            ' ---- view: group ----
            Dim groupRows As Integer = 0

            For Each group As String In groups
                Dim members As Integer() = membersOfGroup(group)

                If members.Length < settings.MinCells OrElse reference.Length < settings.MinCells Then
                    Continue For
                End If

                Dim contrast As Contrast = DifferentialPanel.Contrast(group, major, libraries, members, reference)

                Call rows.Add(MakeRow(group, settings.ViewGroup, New List(Of Contrast) From {contrast},
                                      columnSums, members, genes))

                groupRows += 1
            Next

            ' ---- view: response ----
            Dim responseRows As Integer = 0
            Dim geneIndex As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To genes.Length - 1
                geneIndex(genes(i)) = i
            Next

            For Each group As String In groups
                Dim members As Integer() = membersOfGroup(group)

                If members.Length < settings.MinCells Then
                    Continue For
                End If

                Dim contrastsOfGroup As New List(Of Contrast)

                For Each target As String In If(settings.ResponseTargets, New String() {})
                    Dim at As Integer = -1

                    If Not geneIndex.TryGetValue(target, at) Then
                        Continue For
                    End If

                    Dim values As Double() = DifferentialPanel.GeneExpression(major, at, libraries)
                    Dim split = DifferentialPanel.Stratify(values, members, settings.StratifyQuantile)

                    If split.High.Length < settings.MinCells Then
                        Continue For
                    End If

                    Call contrastsOfGroup.Add(DifferentialPanel.Contrast(
                        ResponsePanelName(target), major, libraries, split.High, split.Low))
                Next

                Dim joint As Contrast = JointSignature(settings.ResponseTargets, geneIndex, major,
                                                       libraries, members, genes, settings)

                If joint IsNot Nothing Then
                    Call contrastsOfGroup.Add(joint)
                End If

                If contrastsOfGroup.Count > 0 Then
                    Call rows.Add(MakeRow(group, settings.ViewResponse, contrastsOfGroup, columnSums, members, genes))
                    responseRows += 1
                End If
            Next

            If rows.Count = 0 Then
                Dim declared As Integer = If(settings.Contrasts Is Nothing, 0, settings.Contrasts.Length)

                Throw New InvalidOperationException(
                    $"no summary row could be assembled: reference matched {reference.Length} cell(s) of {cells.Length}, " &
                    $"group field '{settings.GroupField}' yielded {groups.Length} group(s), " &
                    $"contrasts kept {contrasts.Count} of {declared}, " &
                    $"min_cells = {settings.MinCells}")
            End If

            Dim primary As String = If(contrasts.Count > 0, settings.ViewContrast,
                                       If(groupRows > 0, settings.ViewGroup, settings.ViewResponse))

            Return New SummaryBundle With {
                .Catalog = New SummaryCatalog With {
                    .PrimaryView = primary,
                    .Rows = rows.ToArray
                }
            }
        End Function

        ''' <summary>
        ''' 目录中实际存在的视图名（按 <c>contrast → group → response → 其它</c> 的顺序）。
        ''' </summary>
        ''' <remarks>
        ''' 池化的 <c>Pooling.Views</c> 必须与装配出来的视图一致，否则
        ''' <c>SummaryBundle.TrainingRows</c> 会一行都取不到（池化静默为空）。
        ''' 默认顺序把"能承载共性效应"的视图排在前面。
        ''' </remarks>
        Public Function TrainingViews(bundle As SummaryBundle) As String()
            Dim rows As SummaryRow() = If(bundle?.Catalog?.Rows, New SummaryRow() {})
            Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
            Dim order As New List(Of String)
            Dim preferred As String() = {DefaultViewContrast, DefaultViewGroup, DefaultViewResponse}

            For Each view As String In preferred
                For Each row As SummaryRow In rows
                    If String.Equals(row.View, view, StringComparison.Ordinal) AndAlso seen.Add(view) Then
                        Call order.Add(view)
                        Exit For
                    End If
                Next
            Next

            For Each row As SummaryRow In rows
                If Not String.IsNullOrEmpty(row.View) AndAlso seen.Add(row.View) Then
                    Call order.Add(row.View)
                End If
            Next

            Return order.ToArray
        End Function

#Region "helpers"

        ''' <summary>保留细胞中出现过的分组名（去重、字典序，空值丢弃）。</summary>
        Private Function GroupNames(metadata As CellMetadata, cells As String(), field As String) As String()
            Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
            Dim names As New List(Of String)

            For Each barcode As String In cells
                Dim value As String = If(metadata.Field(barcode, field), "").Trim()

                If value.Length = 0 Then
                    Continue For
                End If
                If seen.Add(value) Then
                    Call names.Add(value)
                End If
            Next

            names.Sort(StringComparer.Ordinal)

            Return names.ToArray
        End Function

        ''' <summary>分组名 → 该组在细胞轴上的行下标（保持细胞轴顺序）。</summary>
        Private Function GroupCells(metadata As CellMetadata, cells As String(),
                                    index As Dictionary(Of String, Integer), field As String) As Dictionary(Of String, Integer())
            Dim members As New Dictionary(Of String, List(Of Integer))(StringComparer.Ordinal)

            For i As Integer = 0 To cells.Length - 1
                Dim value As String = If(metadata.Field(cells(i), field), "").Trim()

                If value.Length = 0 Then
                    Continue For
                End If

                Dim list As List(Of Integer) = Nothing

                If Not members.TryGetValue(value, list) Then
                    list = New List(Of Integer)
                    members(value) = list
                End If

                Call list.Add(index(cells(i)))
            Next

            Dim result As New Dictionary(Of String, Integer())(StringComparer.Ordinal)

            For Each pair As KeyValuePair(Of String, List(Of Integer)) In members
                result(pair.Key) = pair.Value.ToArray
            Next

            Return result
        End Function

        Private Function Resolve(barcodes As String(), index As Dictionary(Of String, Integer)) As Integer()
            Dim result As New List(Of Integer)

            For Each barcode As String In barcodes
                Dim i As Integer = -1

                If index.TryGetValue(barcode, i) Then
                    Call result.Add(i)
                End If
            Next

            Return result.ToArray
        End Function

        ''' <summary>多目标"同高 vs 同低"：在所有目标基因上都处于上/下分位的细胞。</summary>
        Private Function JointSignature(targets As String(), geneIndex As Dictionary(Of String, Integer),
                                        major As GeneMajor, libraries As Double(), members As Integer(),
                                        genes As String(), settings As AssemblyOptions) As Contrast
            Dim wanted As String() = If(targets, New String() {})

            If wanted.Length < 2 Then
                Return Nothing
            End If

            Dim high As Dictionary(Of Integer, Integer) = Nothing
            Dim low As Dictionary(Of Integer, Integer) = Nothing

            For Each target As String In wanted
                Dim at As Integer = -1

                If Not geneIndex.TryGetValue(target, at) Then
                    Return Nothing
                End If

                Dim values As Double() = DifferentialPanel.GeneExpression(major, at, libraries)
                Dim split = DifferentialPanel.Stratify(values, members, settings.StratifyQuantile)

                If high Is Nothing Then
                    high = split.High.ToDictionary(Function(i) i, Function(i) i)
                    low = split.Low.ToDictionary(Function(i) i, Function(i) i)
                Else
                    Dim nextHigh As New Dictionary(Of Integer, Integer)
                    Dim nextLow As New Dictionary(Of Integer, Integer)

                    For Each i As Integer In split.High
                        If high.ContainsKey(i) Then
                            nextHigh(i) = i
                        End If
                    Next
                    For Each i As Integer In split.Low
                        If low.ContainsKey(i) Then
                            nextLow(i) = i
                        End If
                    Next

                    high = nextHigh
                    low = nextLow
                End If
            Next

            If high.Count < settings.MinCells OrElse low.Count < settings.MinCells Then
                Return Nothing
            End If

            Return DifferentialPanel.Contrast(
                String.Join("+", wanted.Select(Function(t) ResponsePanelName(t))),
                major, libraries, high.Keys.ToArray, low.Keys.ToArray)
        End Function

        ''' <summary>由一组对比构造一条训练记录（面板按 基因 × 扰动 展开）。</summary>
        ''' <param name="group">训练记录名（来自分组列）</param>
        ''' <param name="view">视图名</param>
        ''' <param name="contrasts">该视图下的伪扰动</param>
        ''' <param name="columnSums">逐基因对照计数和</param>
        ''' <param name="members">该记录包含的细胞行下标</param>
        ''' <param name="genes">基因轴</param>
        Private Function MakeRow(group As String, view As String, contrasts As List(Of Contrast),
                                 columnSums As Double(), members As Integer(),
                                 genes As String()) As SummaryRow
            Dim nGenes As Integer = genes.Length
            Dim nPerts As Integer = contrasts.Count
            Dim effect(nGenes - 1)() As Double
            Dim probability(nGenes - 1)() As Double
            Dim pertNames(nPerts - 1) As String

            For g As Integer = 0 To nGenes - 1
                effect(g) = New Double(nPerts - 1) {}
                probability(g) = New Double(nPerts - 1) {}
            Next

            For p As Integer = 0 To nPerts - 1
                Dim contrast As Contrast = contrasts(p)

                pertNames(p) = contrast.Name

                For g As Integer = 0 To nGenes - 1
                    effect(g)(p) = If(Double.IsNaN(contrast.Effect(g)), 0.0, contrast.Effect(g))
                    probability(g)(p) = If(Double.IsNaN(contrast.Probability(g)), 0.5, contrast.Probability(g))
                Next
            Next

            Return New SummaryRow With {
                .CellLine = group,
                .View = view,
                .EffectGenes = genes,
                .EffectPerts = pertNames,
                .Effect = effect,
                .Probability = probability,
                .Control = New ControlProfile With {
                    .Genes = genes,
                    .Counts = DirectCast(columnSums.Clone(), Double())
                },
                .Offset = MakeOffset(group, view, genes, effect, nPerts)
            }
        End Function

        ''' <summary>由面板算逐基因的中心化表（池化时用来做偏移）。</summary>
        Private Function MakeOffset(group As String, view As String, genes As String(),
                                    effect As Double()(), nPerts As Integer) As OffsetTable
            Dim center(genes.Length - 1) As Double
            Dim count(genes.Length - 1) As Double
            Dim variance(genes.Length - 1) As Double

            For g As Integer = 0 To genes.Length - 1
                Dim sum As Double = 0.0
                Dim measured As Integer = 0

                For p As Integer = 0 To nPerts - 1
                    Dim v As Double = effect(g)(p)

                    If Double.IsFinite(v) Then
                        sum += v
                        measured += 1
                    End If
                Next

                Dim mean As Double = If(measured > 0, sum / measured, 0.0)
                Dim acc As Double = 0.0

                For p As Integer = 0 To nPerts - 1
                    If Double.IsFinite(effect(g)(p)) Then
                        acc += (effect(g)(p) - mean) ^ 2
                    End If
                Next

                center(g) = mean
                count(g) = measured
                variance(g) = If(measured > 1, acc / (measured - 1), 0.0)
            Next

            Return New OffsetTable With {
                .CellLine = group,
                .View = view,
                .Genes = genes,
                .EffectCenter = center,
                .EffectCount = count,
                .SignedScoreCenter = New Double(genes.Length - 1) {},
                .ResponseVariance = variance
            }
        End Function

#End Region

    End Module
End Namespace
