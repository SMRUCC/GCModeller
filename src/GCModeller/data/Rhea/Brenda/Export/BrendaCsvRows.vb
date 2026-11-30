Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Brenda

    ''' <summary>
    ''' 富信息 kcat 测量表的一行：保留 BRENDA 的原始文本、归一化数值与来源标注。
    ''' </summary>
    ''' <remarks>
    ''' 数值列在缺失时写 <c>NaN</c>（仍然是合法的双精度字面量），
    ''' 对应的 <c>*_raw</c> 列保留 BRENDA 原始串，保证不丢信息。
    ''' </remarks>
    Public Class BrendaKcatMeasurementRow

        ''' <summary>行标识：<c>EC|登录号|底物|序号</c>。</summary>
        <Column("id")>
        Public Property ID As String

        ''' <summary>EC 号。</summary>
        <Column("ec_number")>
        Public Property EcNumber As String

        ''' <summary>BRENDA 内部的蛋白质编号（<c>#N#</c> 中的 N）。</summary>
        <Column("protein_index")>
        Public Property ProteinIndex As String

        ''' <summary>UniProt 登录号；没有时为空白。</summary>
        <Column("uniprot")>
        Public Property Uniprot As String

        ''' <summary>物种名。</summary>
        <Column("organism")>
        Public Property Organism As String

        ''' <summary>该测量对应的底物名称。</summary>
        <Column("substrate")>
        Public Property Substrate As String

        ''' <summary>产物名称列表（分号分隔）。</summary>
        <Column("products")>
        Public Property Products As String

        ''' <summary>匹配到的反应方程。</summary>
        <Column("reaction")>
        Public Property Reaction As String

        ''' <summary>反应方向：0 可逆、1 不可逆、-1 未标注。</summary>
        <Column("direction")>
        Public Property Direction As Integer

        ''' <summary>归一化之后的 kcat，单位 s^-1。</summary>
        <Column("kcat")>
        Public Property Kcat As Double

        ''' <summary>kcat 归一化之后的单位说明。</summary>
        <Column("kcat_unit")>
        Public Property KcatUnit As String

        ''' <summary>kcat 的 BRENDA 原始串。</summary>
        <Column("kcat_raw")>
        Public Property KcatRaw As String

        ''' <summary>归一化之后的 Km，单位 mM。</summary>
        <Column("km")>
        Public Property Km As Double

        ''' <summary>Km 归一化之后的单位说明。</summary>
        <Column("km_unit")>
        Public Property KmUnit As String

        ''' <summary>Km 的 BRENDA 原始串。</summary>
        <Column("km_raw")>
        Public Property KmRaw As String

        ''' <summary>Vmax 代理值（由比活折算），单位 s^-1；缺失时为 NaN。</summary>
        <Column("vmax")>
        Public Property Vmax As Double

        ''' <summary>Vmax 的来源标注，例如 <c>specific-activity</c> 或 blank。</summary>
        <Column("vmax_source")>
        Public Property VmaxSource As String

        ''' <summary>比活原始值，单位 umol/min/mg。</summary>
        <Column("specific_activity")>
        Public Property SpecificActivity As Double

        ''' <summary>分子量，单位 Da。</summary>
        <Column("molecular_weight")>
        Public Property MolecularWeight As Double

        ''' <summary>关联的文献编号（分号分隔）。</summary>
        <Column("reference_ids")>
        Public Property ReferenceIds As String

        ''' <summary>BRENDA 条件注释。</summary>
        <Column("comment")>
        Public Property Comment As String

        ''' <summary>解析该行时产生的告警。</summary>
        <Column("warning")>
        Public Property Warning As String

    End Class

    ''' <summary>
    ''' 与 Kcat 预测模型 <c>KcatSample</c> 列名完全一致的训练数据行。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 列名与顺序严格对应 <c>KcatSample</c> 上的 <c>ColumnAttribute</c>：
    ''' <c>id, protein_id, sequence, smiles, product_smiles, direction, ec_number, kcat, vmax, km</c>。
    ''' 因此导出的 CSV 可以被 <c>KcatDatasetIO.LoadSamples</c> 直接读取。
    ''' </para>
    ''' <para>
    ''' <c>sequence</c>、<c>smiles</c>、<c>product_smiles</c> 三列刻意留空：
    ''' 序列需要用 UniProt fasta 补齐（<c>KcatDatasetIO.AttachSequences</c>），
    ''' SMILES 需要用外部化合物映射补齐。缺失的数值写 <c>NaN</c>，
    ''' 下游 <c>KcatSample.Validate(requireLabel:=True)</c> 会把它判为无效样本。
    ''' </para>
    ''' </remarks>
    Public Class BrendaKcatSampleRow

        ''' <summary>样本标识：<c>EC|登录号|底物</c>。</summary>
        <Column("id")>
        Public Property ID As String

        ''' <summary>UniProt 登录号。</summary>
        <Column("protein_id")>
        Public Property ProteinId As String

        ''' <summary>酶序列；留空，待 fasta 补齐。</summary>
        <Column("sequence")>
        Public Property Sequence As String

        ''' <summary>底物 SMILES；留空，待映射补齐。</summary>
        <Column("smiles")>
        Public Property Smiles As String

        ''' <summary>产物 SMILES；留空，待映射补齐。</summary>
        <Column("product_smiles")>
        Public Property ProductSmiles As String

        ''' <summary>反应方向：0 可逆、1 不可逆、-1 未标注。</summary>
        <Column("direction")>
        Public Property Direction As Integer

        ''' <summary>EC 号。</summary>
        <Column("ec_number")>
        Public Property EcNumber As String

        ''' <summary>kcat，单位 s^-1。</summary>
        <Column("kcat")>
        Public Property Kcat As Double

        ''' <summary>Vmax 代理值，单位 s^-1。</summary>
        <Column("vmax")>
        Public Property Vmax As Double

        ''' <summary>Km，单位 mM。</summary>
        <Column("km")>
        Public Property Km As Double

    End Class

End Namespace
