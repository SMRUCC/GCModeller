Imports System.Linq

Namespace Brenda

    ''' <summary>
    ''' 一个 EC 条目的统一领域模型：BRENDA 的 JSON 与 TXT 两种格式都会汇聚到本类型。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 该类型只承载已经解析好的数据，不做任何 IO 与文本解析，便于在读取层与导出层之间复用。
    ''' </para>
    ''' <para>
    ''' 「对整个 EC 条目通用」的记录（例如没有指明蛋白质的分子量）使用空的蛋白质编号数组表示，
    ''' 查询时会匹配任意蛋白质。
    ''' </para>
    ''' </remarks>
    Public Class BrendaEnzymeRecord

        ''' <summary>EC 号，例如 <c>1.1.1.1</c>；<c>spontaneous</c> 表示非酶促反应。</summary>
        Public Property Id As String

        ''' <summary>推荐名称。</summary>
        Public Property RecommendedName As String

        ''' <summary>系统命名。</summary>
        Public Property SystematicName As String

        ''' <summary>官方催化反应方程。</summary>
        Public Property Reactions As String() = New String() {}

        ''' <summary>蛋白质条目。</summary>
        Public Property Proteins As BrendaProtein() = New BrendaProtein() {}

        ''' <summary>全部可量化测量（kcat、Km、比活、kcat/Km、分子量）。</summary>
        Public Property Measurements As BrendaMeasurement() = New BrendaMeasurement() {}

        ''' <summary>底物/产物反应条目，携带可逆性标记。</summary>
        Public Property SubstrateProducts As BrendaReactionEntry() = New BrendaReactionEntry() {}

        ''' <summary>文献条目。</summary>
        Public Property References As BrendaReference() = New BrendaReference() {}

        ''' <summary>解析该条目时产生的告警。</summary>
        Public Property Warnings As String() = New String() {}

        ''' <summary>该条目的数据来源，<c>json</c> 或 <c>txt</c>。</summary>
        Public Property Source As String

        ''' <summary>
        ''' 按编号查找蛋白质条目。
        ''' </summary>
        ''' <param name="id">BRENDA 内部编号。</param>
        ''' <returns>匹配的蛋白质条目；未找到时返回 <c>Nothing</c>。</returns>
        Public Function GetProtein(id As String) As BrendaProtein
            If Proteins Is Nothing OrElse String.IsNullOrEmpty(id) Then Return Nothing

            Return Proteins.FirstOrDefault(Function(p) p IsNot Nothing AndAlso
                                                   String.Equals(p.Id, id, StringComparison.Ordinal))
        End Function

        ''' <summary>
        ''' 取指定蛋白质的 UniProt 登录号。
        ''' </summary>
        ''' <param name="proteinId">BRENDA 内部编号。</param>
        ''' <returns>登录号；没有登录号或未找到时返回空字符串。</returns>
        Public Function AccessionOf(proteinId As String) As String
            Dim protein As BrendaProtein = GetProtein(proteinId)

            Return If(protein Is Nothing, "", protein.Accession)
        End Function

        ''' <summary>
        ''' 按（EC，蛋白质）聚合反应方向。
        ''' </summary>
        ''' <param name="proteinId">BRENDA 内部编号；为空时聚合整条 EC 记录。</param>
        ''' <returns>1 不可逆、0 可逆、-1 未标注。</returns>
        ''' <remarks>
        ''' 同一 EC 下不同文献可能给出相互矛盾的标记，冲突时优先「不可逆」（<c>{ir}</c>），
        ''' 这样保守地避免把不可逆反应标成可逆。
        ''' </remarks>
        Public Function DirectionOf(Optional proteinId As String = Nothing) As Integer
            If SubstrateProducts Is Nothing Then Return -1

            Dim irreversible As Boolean = False
            Dim reversible As Boolean = False

            For Each entry As BrendaReactionEntry In SubstrateProducts
                If entry Is Nothing OrElse entry.Reversibility < 0 Then Continue For
                If Not appliesTo(entry.ProteinIds, proteinId) Then Continue For

                If entry.Reversibility = 1 Then
                    irreversible = True
                Else
                    reversible = True
                End If
            Next

            If irreversible Then Return 1
            If reversible Then Return 0

            Return -1
        End Function

        ''' <summary>
        ''' 取指定蛋白质的分子量（Da）。多条数值取中位数。
        ''' </summary>
        ''' <param name="proteinId">BRENDA 内部编号；为空时对该 EC 全部蛋白质求中位数。</param>
        ''' <returns>分子量；缺失时返回 <see cref="Double.NaN"/>。</returns>
        Public Function MolecularWeightOf(Optional proteinId As String = Nothing) As Double
            Return medianOf(BrendaMeasurementKind.MolecularWeight, proteinId)
        End Function

        ''' <summary>
        ''' 取指定蛋白质的比活（umol/min/mg）。多条数值取中位数。
        ''' </summary>
        ''' <param name="proteinId">BRENDA 内部编号。</param>
        ''' <returns>比活；缺失时返回 <see cref="Double.NaN"/>。</returns>
        Public Function SpecificActivityOf(Optional proteinId As String = Nothing) As Double
            Return medianOf(BrendaMeasurementKind.SpecificActivity, proteinId)
        End Function

        ''' <summary>返回指定类型的可用测量。</summary>
        ''' <param name="kind">测量类型。</param>
        ''' <returns>数值有效的测量序列。</returns>
        Public Iterator Function MeasurementsOf(kind As BrendaMeasurementKind) As IEnumerable(Of BrendaMeasurement)
            If Measurements Is Nothing Then Return

            For Each item As BrendaMeasurement In Measurements
                If item IsNot Nothing AndAlso item.Kind = kind AndAlso item.IsValid Then
                    Yield item
                End If
            Next
        End Function

        ''' <summary>在官方反应方程中查找包含指定底物的那条反应。</summary>
        ''' <param name="substrate">底物名称。</param>
        ''' <returns>匹配的反应条目；未匹配时返回 <c>Nothing</c>。</returns>
        Public Function FindReactionBySubstrate(substrate As String) As BrendaReactionEntry
            If String.IsNullOrWhiteSpace(substrate) OrElse SubstrateProducts Is Nothing Then Return Nothing

            For Each entry As BrendaReactionEntry In SubstrateProducts
                If entry Is Nothing OrElse entry.Substrates Is Nothing Then Continue For

                If entry.Substrates.Any(Function(name) String.Equals(name, substrate, StringComparison.OrdinalIgnoreCase)) Then
                    Return entry
                End If
            Next

            Return Nothing
        End Function

        Private Function medianOf(kind As BrendaMeasurementKind, proteinId As String) As Double
            Dim values As List(Of Double) = MeasurementsOf(kind) _
                .Where(Function(m) appliesTo(m.ProteinIds, proteinId)) _
                .Select(Function(m) m.Value) _
                .ToList()

            If values.Count = 0 Then Return Double.NaN

            Call values.Sort()

            If values.Count Mod 2 = 1 Then
                Return values(values.Count \ 2)
            End If

            Return (values(values.Count \ 2 - 1) + values(values.Count \ 2)) / 2
        End Function

        ''' <summary>
        ''' 判断一组蛋白质编号是否适用于目标蛋白质；空列表表示通用。
        ''' </summary>
        Private Shared Function appliesTo(ids As String(), proteinId As String) As Boolean
            If ids Is Nothing OrElse ids.Length = 0 Then Return True
            If String.IsNullOrEmpty(proteinId) Then Return True

            Return ids.Any(Function(id) String.Equals(id, proteinId, StringComparison.Ordinal))
        End Function

        ''' <summary>返回条目的可读摘要。</summary>
        ''' <returns>包含 EC 号与蛋白质、测量数量的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"[{Id}] {RecommendedName} proteins={If(Proteins, New BrendaProtein() {}).Length} " &
                   $"measurements={If(Measurements, New BrendaMeasurement() {}).Length}"
        End Function

    End Class

End Namespace
