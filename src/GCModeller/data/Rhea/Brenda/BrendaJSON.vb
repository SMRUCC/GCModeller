Imports System.Globalization
Imports System.Text.Json

Namespace Brenda

    ''' <summary>
    ''' BRENDA JSON 下载文件的根对象。
    ''' </summary>
    Public Class BrendaJSON

        ''' <summary>BRENDA 发布版本号，例如 <c>2026.1</c>。</summary>
        Public Property release As String

        ''' <summary>下载文件所遵循的 schema 版本，例如 <c>2.0.0</c>。</summary>
        Public Property version As String

        ''' <summary>
        ''' 全部酶条目，键为 EC 号（或 <c>spontaneous</c>）。
        ''' </summary>
        ''' <remarks>
        ''' 全量文件约 677MB，逐条反序列化时本字典只包含单条条目对应的映射。
        ''' </remarks>
        Public Property data As Dictionary(Of String, BrendaEnzymeData)

    End Class

    ''' <summary>
    ''' 单个 EC 条目在 BRENDA JSON 中的原始结构。
    ''' </summary>
    ''' <remarks>
    ''' 字段名称与 BRENDA 的 JSON schema 保持一致（全部为小写下划线风格），
    ''' 仅作为反序列化载体；业务逻辑请使用 <see cref="BrendaEnzymeRecord"/>。
    ''' </remarks>
    Public Class BrendaEnzymeData

        ''' <summary>EC 号，例如 <c>1.1.1.1</c>。</summary>
        Public Property id As String

        ''' <summary>推荐的酶名称。</summary>
        Public Property recommended_name As String

        ''' <summary>系统命名。</summary>
        Public Property systematic_name As String

        ''' <summary>官方催化反应方程（可能多条）。</summary>
        Public Property reaction As ValueData()

        ''' <summary>同义名。</summary>
        Public Property synonyms As ValueData()

        ''' <summary>蛋白质条目，键为 BRENDA 内部的 <c>#N#</c> 编号。</summary>
        Public Property protein As Dictionary(Of String, ProteinData)

        ''' <summary>反应类型（自由文本，不是可逆性标记）。</summary>
        Public Property reaction_type As ValueData()

        ''' <summary>来源组织。</summary>
        Public Property source_tissue As ValueData()

        ''' <summary>细胞内定位。</summary>
        Public Property localization As ValueData()

        ''' <summary>天然底物与产物（<c>value</c> 内含 <c>{r}</c> / <c>{ir}</c> 可逆性标记）。</summary>
        Public Property natural_substrates_products As ValueData()

        ''' <summary>底物与产物（<c>value</c> 内含 <c>{r}</c> / <c>{ir}</c> 可逆性标记）。</summary>
        Public Property substrates_products As ValueData()

        ''' <summary>turnover number，即 kcat。</summary>
        Public Property turnover_number As ValueData()

        ''' <summary>米氏常数。</summary>
        Public Property km_value As ValueData()

        ''' <summary>kcat/Km 比值。</summary>
        Public Property kcat_km_value As ValueData()

        ''' <summary>最适 pH。</summary>
        Public Property ph_optimum As ValueData()

        ''' <summary>pH 范围。</summary>
        Public Property ph_range As ValueData()

        ''' <summary>比活。</summary>
        Public Property specific_activity As ValueData()

        ''' <summary>最适温度。</summary>
        Public Property temperature_optimum As ValueData()

        ''' <summary>温度范围。</summary>
        Public Property temperature_range As ValueData()

        ''' <summary>辅因子。</summary>
        Public Property cofactor As ValueData()

        ''' <summary>活化剂。</summary>
        Public Property activating_compound As ValueData()

        ''' <summary>抑制剂。</summary>
        Public Property inhibitor As ValueData()

        ''' <summary>金属与离子。</summary>
        Public Property metals_ions As ValueData()

        ''' <summary>分子量（单位 Da）。</summary>
        Public Property molecular_weight As ValueData()

        ''' <summary>翻译后修饰。</summary>
        Public Property posttranslational_modification As ValueData()

        ''' <summary>亚基组成。</summary>
        Public Property subunits As ValueData()

        ''' <summary>等电点。</summary>
        Public Property pi_value As ValueData()

        ''' <summary>应用说明。</summary>
        Public Property application As ValueData()

        ''' <summary>蛋白变体。</summary>
        Public Property protein_variants As ValueData()

        ''' <summary>克隆情况。</summary>
        Public Property cloned As ValueData()

        ''' <summary>结晶情况。</summary>
        Public Property crystallization As ValueData()

        ''' <summary>纯化方法。</summary>
        Public Property purification As ValueData()

        ''' <summary>复性情况。</summary>
        Public Property renatured As ValueData()

        ''' <summary>一般稳定性。</summary>
        Public Property general_stability As ValueData()

        ''' <summary>有机溶剂稳定性。</summary>
        Public Property organic_solvent_stability As ValueData()

        ''' <summary>氧化稳定性。</summary>
        Public Property oxidation_stability As ValueData()

        ''' <summary>pH 稳定性。</summary>
        Public Property ph_stability As ValueData()

        ''' <summary>储存稳定性。</summary>
        Public Property storage_stability As ValueData()

        ''' <summary>温度稳定性。</summary>
        Public Property temperature_stability As ValueData()

        ''' <summary>文献条目，键为文献编号。</summary>
        Public Property reference As Dictionary(Of String, ReferenceData)

        ''' <summary>Ki 值。</summary>
        Public Property ki_value As ValueData()

        ''' <summary>IC50 值。</summary>
        Public Property ic50_value As ValueData()

        ''' <summary>表达情况。</summary>
        Public Property expression As ValueData()

        ''' <summary>一般信息。</summary>
        Public Property general_information As ValueData()

        ''' <summary>条目的历史说明，例如「已转移到 EC x.x.x.x」。</summary>
        Public Property history As String

        ''' <summary>返回条目的可读摘要。</summary>
        Public Overrides Function ToString() As String
            Return $"[{id}] {recommended_name}"
        End Function

    End Class

    ''' <summary>
    ''' BRENDA 的文献条目。
    ''' </summary>
    Public Class ReferenceData

        ''' <summary>文献编号。</summary>
        Public Property id As String

        ''' <summary>标题。</summary>
        Public Property title As String

        ''' <summary>作者列表。</summary>
        Public Property authors As String()

        ''' <summary>期刊名。</summary>
        Public Property journal As String

        ''' <summary>
        ''' 发表年份。BRENDA JSON 里是裸数字，而 VB 无法为 <c>Utf8JsonReader</c> 编写自定义转换器，
        ''' 因此用 <see cref="Object"/> 承载（反序列化后是 <see cref="JsonElement"/>），
        ''' 由 <see cref="Year"/> 统一转成文本。
        ''' </summary>
        Public Property year As Object

        ''' <summary>页码。</summary>
        Public Property pages As String

        ''' <summary>卷号。</summary>
        Public Property vol As String

        ''' <summary>PubMed 编号；与 <see cref="year"/> 同理用 <see cref="Object"/> 承载。</summary>
        Public Property pmid As Object

        ''' <summary>发表年份的文本形式；缺失时返回空字符串。</summary>
        Public ReadOnly Property YearText As String
            Get
                Return textOf(year)
            End Get
        End Property

        ''' <summary>PubMed 编号的文本形式；缺失时返回空字符串。</summary>
        Public ReadOnly Property PmidText As String
            Get
                Return textOf(pmid)
            End Get
        End Property

        ''' <summary>把 <see cref="Object"/> 承载的 JSON 标量转成文本。</summary>
        Private Shared Function textOf(value As Object) As String
            If value Is Nothing Then Return ""

            If TypeOf value Is JsonElement Then
                Dim element As JsonElement = DirectCast(value, JsonElement)

                Select Case element.ValueKind
                    Case JsonValueKind.String
                        Return If(element.GetString(), "")
                    Case JsonValueKind.Null, JsonValueKind.Undefined
                        Return ""
                    Case Else
                        Return element.ToString()
                End Select
            End If

            Return Convert.ToString(value, CultureInfo.InvariantCulture)
        End Function

        ''' <summary>返回文献的可读摘要。</summary>
        Public Overrides Function ToString() As String
            Return title
        End Function

    End Class

    ''' <summary>
    ''' BRENDA 的蛋白质条目：生物来源与 UniProt 登录号。
    ''' </summary>
    Public Class ProteinData

        ''' <summary>BRENDA 内部编号（对应 <c>#N#</c> 中的 N）。</summary>
        Public Property id As String

        ''' <summary>物种名。</summary>
        Public Property organism As String

        ''' <summary>关联的文献编号。</summary>
        Public Property references As String()

        ''' <summary>注释。</summary>
        Public Property comment As String

        ''' <summary>登录号来源，例如 <c>uniprot</c>；没有登录号时为空。</summary>
        Public Property source As String

        ''' <summary>登录号列表。</summary>
        Public Property accessions As String()

    End Class

    ''' <summary>
    ''' BRENDA 中「值 + 蛋白 + 文献 + 注释」四元组的通用载体。
    ''' </summary>
    Public Class ValueData

        ''' <summary>原始值文本，例如 <c>0.833 {1-butanol}</c> 或 <c>A + B = C  {ir}</c>。</summary>
        Public Property value As String

        ''' <summary>关联的蛋白质编号。</summary>
        Public Property proteins As String()

        ''' <summary>关联的文献编号。</summary>
        Public Property references As String()

        ''' <summary>注释，可能携带反应条件与单位信息。</summary>
        Public Property comment As String

        ''' <summary>返回原始值文本。</summary>
        Public Overrides Function ToString() As String
            Return value
        End Function

    End Class

End Namespace
