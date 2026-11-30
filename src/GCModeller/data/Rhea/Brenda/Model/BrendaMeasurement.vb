Namespace Brenda

    ''' <summary>
    ''' BRENDA 中可量化的测量类型。
    ''' </summary>
    Public Enum BrendaMeasurementKind

        ''' <summary>turnover number，即 kcat，单位 s^-1。</summary>
        TurnoverNumber

        ''' <summary>米氏常数 Km，单位 mM。</summary>
        Km

        ''' <summary>比活，单位 umol/min/mg。</summary>
        SpecificActivity

        ''' <summary>kcat/Km 比值。</summary>
        KcatKm

        ''' <summary>分子量，单位 Da；用于把比活折算成 kcat 量纲。</summary>
        MolecularWeight

    End Enum

    ''' <summary>
    ''' 一条测量记录：BRENDA 的原始文本经语法层解析与单位归一化之后的结果。
    ''' </summary>
    ''' <remarks>
    ''' <see cref="Value"/> 为 <see cref="Double.NaN"/> 时表示无法解析或该字段是 BRENDA 的
    ''' 「无数据」哨兵（<c>-999.0</c>），此时 <see cref="RawValue"/> 仍然保留原始文本，
    ''' <see cref="Warning"/> 说明原因，调用方不会丢失信息。
    ''' </remarks>
    Public Class BrendaMeasurement

        ''' <summary>测量类型。</summary>
        Public Property Kind As BrendaMeasurementKind

        ''' <summary>归一化之后的数值；<see cref="Double.NaN"/> 表示缺失。</summary>
        Public Property Value As Double = Double.NaN

        ''' <summary>归一化之后的单位，例如 <c>s^-1</c>、<c>mM</c>、<c>umol/min/mg</c>、<c>Da</c>。</summary>
        Public Property Unit As String

        ''' <summary>BRENDA 中的原始值文本。</summary>
        Public Property RawValue As String

        ''' <summary>
        ''' 该测量对应的底物名称；比活与分子量等不区分底物的字段为 <c>Nothing</c>。
        ''' </summary>
        Public Property Substrate As String

        ''' <summary>关联的 BRENDA 蛋白质编号（<c>#N#</c> 中的 N）。</summary>
        Public Property ProteinIds As String() = New String() {}

        ''' <summary>关联的文献编号。</summary>
        Public Property References As String() = New String() {}

        ''' <summary>BRENDA 中的条件注释，可能包含 pH、温度、突变体等信息。</summary>
        Public Property Comment As String

        ''' <summary>解析过程中的告警；解析成功时为空字符串。</summary>
        Public Property Warning As String = ""

        ''' <summary>数值是否可用（有限且为正数）。</summary>
        Public ReadOnly Property IsValid As Boolean
            Get
                Return Not Double.IsNaN(Value) AndAlso Not Double.IsInfinity(Value) AndAlso Value > 0
            End Get
        End Property

        ''' <summary>
        ''' 判断该测量是否适用于指定的蛋白质编号。
        ''' </summary>
        ''' <param name="proteinId">BRENDA 蛋白质编号。</param>
        ''' <returns>
        ''' 蛋白质列表为空表示该测量对整个 EC 条目通用，此时返回 <c>True</c>。
        ''' </returns>
        Public Function AppliesTo(proteinId As String) As Boolean
            If ProteinIds Is Nothing OrElse ProteinIds.Length = 0 Then Return True
            If String.IsNullOrEmpty(proteinId) Then Return False

            Return ProteinIds.Any(Function(id) String.Equals(id, proteinId, StringComparison.Ordinal))
        End Function

        ''' <summary>返回测量的可读摘要。</summary>
        ''' <returns>包含类型、数值、单位与底物的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Kind} {Value:G6} {Unit} {{{Substrate}}}"
        End Function

    End Class

    ''' <summary>
    ''' BRENDA 的蛋白质条目：BRENDA 内部编号、物种与 UniProt 登录号。
    ''' </summary>
    Public Class BrendaProtein

        ''' <summary>BRENDA 内部编号（对应 <c>#N#</c> 中的 N）。</summary>
        Public Property Id As String

        ''' <summary>物种名。</summary>
        Public Property Organism As String

        ''' <summary>登录号来源，例如 <c>uniprot</c>。</summary>
        Public Property Source As String

        ''' <summary>登录号列表。</summary>
        Public Property Accessions As String() = New String() {}

        ''' <summary>关联的文献编号。</summary>
        Public Property References As String() = New String() {}

        ''' <summary>注释。</summary>
        Public Property Comment As String

        ''' <summary>首个 UniProt 登录号；没有登录号时为空字符串。</summary>
        Public ReadOnly Property Accession As String
            Get
                If Accessions Is Nothing OrElse Accessions.Length = 0 Then Return ""

                Return If(Accessions(0), "")
            End Get
        End Property

        ''' <summary>返回蛋白质条目的可读摘要。</summary>
        ''' <returns>包含编号、物种与登录号的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"#{Id}# {Organism} {Accession}"
        End Function

    End Class

    ''' <summary>
    ''' BRENDA 的文献条目。
    ''' </summary>
    Public Class BrendaReference

        ''' <summary>文献编号。</summary>
        Public Property Id As String

        ''' <summary>标题。</summary>
        Public Property Title As String

        ''' <summary>作者列表。</summary>
        Public Property Authors As String() = New String() {}

        ''' <summary>期刊名。</summary>
        Public Property Journal As String

        ''' <summary>发表年份。</summary>
        Public Property Year As String

        ''' <summary>卷号。</summary>
        Public Property Vol As String

        ''' <summary>页码。</summary>
        Public Property Pages As String

        ''' <summary>PubMed 编号。</summary>
        Public Property Pmid As String

        ''' <summary>返回文献的可读摘要。</summary>
        Public Overrides Function ToString() As String
            Return If(Title, "")
        End Function

    End Class

    ''' <summary>
    ''' 底物/产物反应条目：记录反应两侧的化合物名称与可逆性。
    ''' </summary>
    Public Class BrendaReactionEntry

        ''' <summary>原始反应文本。</summary>
        Public Property Equation As String

        ''' <summary>反应左侧（底物）名称列表；<c>?</c> 已被剔除。</summary>
        Public Property Substrates As String() = New String() {}

        ''' <summary>反应右侧（产物）名称列表；<c>?</c> 已被剔除。</summary>
        Public Property Products As String() = New String() {}

        ''' <summary>可逆性：0 可逆、1 不可逆、-1 未标注。</summary>
        Public Property Reversibility As Integer = -1

        ''' <summary>关联的蛋白质编号；为空表示对整个 EC 条目通用。</summary>
        Public Property ProteinIds As String() = New String() {}

        ''' <summary>关联的文献编号。</summary>
        Public Property References As String() = New String() {}

        ''' <summary>注释。</summary>
        Public Property Comment As String

        ''' <summary>该条目在 BRENDA 中的来源字段，例如 <c>substrates_products</c>。</summary>
        Public Property Source As String

        ''' <summary>反应是否包含未知化合物（<c>?</c>）。</summary>
        Public Property HasUnknownCompound As Boolean

        ''' <summary>返回反应条目的可读摘要。</summary>
        Public Overrides Function ToString() As String
            Return $"{String.Join(" + ", Substrates)} = {String.Join(" + ", Products)}"
        End Function

    End Class

End Namespace
