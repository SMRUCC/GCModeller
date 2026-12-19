Imports System.Runtime.CompilerServices
Imports System.Text.RegularExpressions
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Assembly.KEGG.DBGET.BriteHEntry
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.GCModeller.Assembly.GCMarkupLanguage.v2
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.WebJSON
Imports SMRUCC.genomics.MetabolicModel
Imports Reaction = SMRUCC.genomics.GCModeller.ModellingEngine.Model.WebJSON.Reaction
Imports CellReaction = SMRUCC.genomics.GCModeller.Assembly.GCMarkupLanguage.v2.Reaction

''' <summary>
''' Use the virtual cell model file as the data analysis repository
''' </summary>
''' <remarks>
''' 以虚拟细胞模型为知识库数据源：
''' 
''' 1. 反应索引：metabolismStructure.reactions -> <see cref="Reaction"/>；
''' 2. 化合物索引：metabolismStructure.compounds -> <see cref="Molecule"/>；
''' 3. 通路索引：protein.koTerm -> KEGG ko00001 通路 -> protein -> enzyme -> catalysis -> reaction。
''' </remarks>
Public Class ModelReader : Implements IDataRegistry

    ''' <summary>
    ''' KEGG Orthology 层次表只在第一次访问的时候解析一次
    ''' </summary>
    Private Shared ReadOnly KeggKOTable As New Lazy(Of Dictionary(Of String, BriteHText))(
        Function() htext.ko00001().GetEntryDictionary)

    Dim opt As New QueryOptions
    Dim pathways As MetabolicPathway()
    Dim enzymatic As Dictionary(Of String, Reaction)
    Dim reactionTable As Dictionary(Of String, Reaction)
    Dim cellReactions As Dictionary(Of String, CellReaction)
    Dim ecIndex As Dictionary(Of String, String())
    Dim compoundTable As Dictionary(Of String, Molecule)
    Dim reactionLinks As Dictionary(Of String, Reaction())

    Sub New(vcell As VirtualCell)
        If vcell Is Nothing Then
            Throw New ArgumentNullException(NameOf(vcell))
        End If
        If vcell.genome Is Nothing OrElse vcell.metabolismStructure Is Nothing Then
            Throw New ArgumentException("the virtual cell model does not contains a valid genome or metabolism structure!", NameOf(vcell))
        End If

        Me.reactionTable = IndexReactions(vcell)
        Me.enzymatic = IndexECReaction(vcell)
        Me.compoundTable = IndexCompounds(vcell)
        Me.reactionLinks = IndexReactionLinks(vcell)
        Me.pathways = CreatePathways(vcell)
    End Sub

    ''' <summary>
    ''' 将模型中的全部代谢反应转换为 WebJSON 反应模型，并按照反应编号建立索引
    ''' </summary>
    Private Function IndexReactions(vcell As VirtualCell) As Dictionary(Of String, Reaction)
        Dim table As New Dictionary(Of String, Reaction)(StringComparer.OrdinalIgnoreCase)
        Dim cells As New Dictionary(Of String, CellReaction)(StringComparer.OrdinalIgnoreCase)

        For Each rxn As CellReaction In vcell.metabolismStructure.reactions.AsEnumerable
            If rxn.ID.StringEmpty(, True) Then
                Continue For
            End If

            cells(rxn.ID) = rxn
            table(rxn.ID) = CreateWebReaction(rxn)
        Next

        Me.cellReactions = cells
        Return table
    End Function

    ''' <summary>
    ''' 建立酶促反应索引以及 EC 编号到反应编号的反向索引
    ''' </summary>
    Private Function IndexECReaction(vcell As VirtualCell) As Dictionary(Of String, Reaction)
        Dim index As New Dictionary(Of String, Reaction)(StringComparer.OrdinalIgnoreCase)
        Dim eco As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)

        For Each rxn As CellReaction In vcell.metabolismStructure.reactions.AsEnumerable
            If Not rxn.is_enzymatic OrElse rxn.ID.StringEmpty(, True) Then
                Continue For
            End If

            Dim web As Reaction = Lookup(reactionTable, rxn.ID)

            If web Is Nothing Then
                Continue For
            End If

            index(rxn.ID) = web

            For Each number As String In Enumerate(web.ec_numbers)
                If number.StringEmpty(, True) Then
                    Continue For
                End If

                If Not eco.ContainsKey(number) Then
                    eco(number) = New List(Of String)
                End If

                Call eco(number).Add(rxn.ID)
            Next
        Next

        Me.ecIndex = eco.ToDictionary(Function(x) x.Key,
                                      Function(x) x.Value.Distinct.ToArray)
        Return index
    End Function

    Private Shared Function CreateWebReaction(rxn As CellReaction) As Reaction
        Dim equation As String = If(rxn.substrate Is Nothing OrElse rxn.product Is Nothing,
                                   rxn.ID,
                                   rxn.equation)

        Return New Reaction With {
            .guid = rxn.ID,
            .name = rxn.name,
            .reaction = equation,
            .db_xrefs = Enumerate(rxn.pathways).ToArray,
            .left = Enumerate(rxn.substrate) _
                .Select(Function(c) New Substrate With {
                    .molecule_id = c.cid,
                    .factor = c.factor,
                    .location = ParseLocation(c.compartment)
                }).ToArray,
            .right = Enumerate(rxn.product) _
                .Select(Function(c) New Substrate With {
                    .molecule_id = c.cid,
                    .factor = c.factor,
                    .location = ParseLocation(c.compartment)
                }).ToArray,
            .law = Enumerate(rxn.ec_number) _
                .Select(Function(number) New LawData With {.ec_number = number}) _
                .ToArray,
            .gibbs = rxn.gibbs,
            .reversible = rxn.CheckReversible()
        }
    End Function

    Private Shared Function ParseLocation(compartment As String) As UInteger
        Dim value As UInteger

        If UInteger.TryParse(compartment, value) Then
            Return value
        Else
            Return 0
        End If
    End Function

    ''' <summary>
    ''' 按照化合物编号以及外部引用编号（例如 KEGG C 编号）建立化合物索引
    ''' </summary>
    Private Shared Function IndexCompounds(vcell As VirtualCell) As Dictionary(Of String, Molecule)
        Dim table As New Dictionary(Of String, Molecule)(StringComparer.OrdinalIgnoreCase)

        For Each cmp As Compound In Enumerate(vcell.metabolismStructure.compounds)
            If cmp.ID.StringEmpty(, True) Then
                Continue For
            End If

            Dim mol As New Molecule With {
                .id = cmp.ID,
                .name = cmp.name,
                .symbol = cmp.ID,
                .formula = cmp.formula,
                .smiles = cmp.smiles,
                .db_xrefs = Enumerate(cmp.db_xrefs) _
                    .Select(Function(x) New DBXref With {
                        .dbname = x.Split(":"c)(0),
                        .xref_id = x.Split(":"c).Last
                    }).ToArray
            }

            table(mol.id) = mol

            For Each refId As String In Enumerate(cmp.referenceIds)
                If Not refId.StringEmpty(, True) Then
                    table(refId) = mol
                End If
            Next
        Next

        Return table
    End Function

    ''' <summary>
    ''' 建立代谢物到其关联的代谢反应的反向索引
    ''' </summary>
    Private Function IndexReactionLinks(vcell As VirtualCell) As Dictionary(Of String, Reaction())
        Dim links As New Dictionary(Of String, List(Of Reaction))(StringComparer.OrdinalIgnoreCase)

        For Each rxn As CellReaction In vcell.metabolismStructure.reactions.AsEnumerable
            Dim web As Reaction = Lookup(reactionTable, rxn.ID)

            If web Is Nothing Then
                Continue For
            End If

            Dim compounds As IEnumerable(Of String) =
                Enumerate(rxn.substrate).Select(Function(c) c.compound) _
                    .JoinIterates(Enumerate(rxn.product).Select(Function(c) c.compound))

            For Each id As String In compounds.Distinct
                If id.StringEmpty(, True) Then
                    Continue For
                End If

                If Not links.ContainsKey(id) Then
                    links(id) = New List(Of Reaction)
                End If

                Call links(id).Add(web)
            Next
        Next

        Return links.ToDictionary(Function(x) x.Key, Function(x) x.Value.Distinct.ToArray)
    End Function

    ''' <summary>
    ''' 基于 KO 编号注释生成 KEGG 通路数据：
    ''' protein(koTerm) -> KEGG ko00001 通路 -> protein -> enzyme -> catalysis -> reaction
    ''' </summary>
    Private Function CreatePathways(vcell As VirtualCell) As MetabolicPathway()
        Dim koTable As Dictionary(Of String, BriteHText) = KeggKOTable.Value
        Dim enzymesByProtein As Dictionary(Of String, Enzyme()) =
            Enumerate(vcell.metabolismStructure.enzymes) _
                .Where(Function(e) Not e.proteinID.StringEmpty(, True)) _
                .GroupBy(Function(e) e.proteinID, StringComparer.OrdinalIgnoreCase) _
                .ToDictionary(Function(g) g.Key, Function(g) g.ToArray)
        Dim compounds As Dictionary(Of String, Compound) =
            Enumerate(vcell.metabolismStructure.compounds) _
                .Where(Function(c) Not c.ID.StringEmpty(, True)) _
                .GroupBy(Function(c) c.ID, StringComparer.OrdinalIgnoreCase) _
                .ToDictionary(Function(g) g.Key, Function(g) g.First)
        Dim groups As New Dictionary(Of String, PathwayData)(StringComparer.OrdinalIgnoreCase)

        For Each prot As protein In Enumerate(vcell.genome.proteins)
            If prot.koTerm.StringEmpty(, True) OrElse prot.protein_id.StringEmpty(, True) Then
                Continue For
            End If

            Dim leaf As BriteHText = Nothing

            If Not koTable.TryGetValue(prot.koTerm, leaf) Then
                Continue For
            End If

            Dim pathwayNode As BriteHText = FindPathwayNode(leaf)

            If pathwayNode Is Nothing Then
                Continue For
            End If

            Dim pathwayId As String = "ko" & pathwayNode.entryID

            If Not groups.ContainsKey(pathwayId) Then
                groups(pathwayId) = New PathwayData With {
                    .ID = pathwayId,
                    .name = PathwayName(pathwayNode),
                    .description = PathwayCategory(pathwayNode)
                }
            End If

            Dim group As PathwayData = groups(pathwayId)

            Call group.genes.Add(prot.protein_id)

            For Each enzyme As Enzyme In Enumerate(Lookup(enzymesByProtein, prot.protein_id))
                For Each item As Catalysis In Enumerate(enzyme.catalysis)
                    If item.reaction.StringEmpty(, True) Then
                        Continue For
                    End If

                    Dim rxn As CellReaction = Lookup(cellReactions, item.reaction)

                    If rxn Is Nothing Then
                        Continue For
                    End If

                    Call group.reactions.Add(rxn.ID)

                    For Each id As String In
                        Enumerate(rxn.substrate).Select(Function(c) c.compound) _
                            .JoinIterates(Enumerate(rxn.product).Select(Function(c) c.compound))

                        If Not id.StringEmpty(, True) Then
                            Call group.metabolites.Add(id)
                        End If
                    Next
                Next
            Next
        Next

        Dim result As New List(Of MetabolicPathway)

        For Each group As PathwayData In groups.Values
            If group.reactions.Count = 0 Then
                Continue For
            End If

            Dim network As New List(Of MetabolicReaction)

            For Each id As String In group.reactions
                Dim rxn As CellReaction = Lookup(cellReactions, id)

                If Not rxn Is Nothing Then
                    Call network.Add(rxn.BuildModel())
                End If
            Next

            Dim metabolites As New List(Of MetabolicCompound)

            For Each id As String In group.metabolites
                Dim cmp As Compound = Lookup(compounds, id)

                If Not cmp Is Nothing Then
                    Call metabolites.Add(cmp.BuildModel())
                End If
            Next

            Call result.Add(New MetabolicPathway With {
                .ID = group.ID,
                .name = group.name,
                .description = group.description,
                .genes = group.genes.ToArray,
                .metabolites = metabolites.ToArray,
                .metabolicNetwork = network.ToArray
            })
        Next

        Return result _
            .OrderBy(Function(p) p.ID) _
            .ToArray
    End Function

    ''' <summary>
    ''' 从 KO 叶子节点向上查找最近的 C 层通路节点（5 位数字的 map 编号）
    ''' </summary>
    Private Shared Function FindPathwayNode(leaf As BriteHText) As BriteHText
        Dim node As BriteHText = leaf.parent

        Do While Not node Is Nothing
            If node.level = 2 AndAlso Not String.IsNullOrEmpty(node.entryID) AndAlso
               Regex.IsMatch(node.entryID, "^\d{5}$") Then

                Return node
            End If

            node = node.parent
        Loop

        Return Nothing
    End Function

    Private Shared Function PathwayName(node As BriteHText) As String
        Return Regex.Replace(If(node.description, ""), "\[PATH:[^\]]+\]", "").Trim
    End Function

    Private Shared Function PathwayCategory(node As BriteHText) As String
        Dim categories As New List(Of String)
        Dim parent As BriteHText = node.parent

        Do While Not parent Is Nothing
            If Not String.IsNullOrEmpty(parent.entryID) AndAlso
               Regex.IsMatch(parent.entryID, "^\d{5}$") Then

                Dim text As String = Regex.Replace(If(parent.description, parent.classLabel),
                                                  "\[[^\]]+\]", "").Trim

                If Not text.StringEmpty(, True) Then
                    Call categories.Insert(0, text)
                End If
            End If

            parent = parent.parent
        Loop

        Return categories.Distinct.JoinBy("; ")
    End Function

    Public Function SetOptions(opt As QueryOptions) As IDataRegistry Implements IDataRegistry.SetOptions
        Me.opt = opt
        Return Me
    End Function

    Public Function GetMoleculeDataByID(id As String) As Molecule Implements IDataRegistry.GetMoleculeDataByID
        Return Lookup(compoundTable, id)
    End Function

    ''' <summary>
    ''' 按照 EC 编号查询相关的代谢反应。
    ''' </summary>
    ''' <param name="simple">为真时只进行 EC 编号的精确匹配，忽略模糊匹配选项</param>
    Public Function GetAssociatedReactions(enzyme As IEnzymeObject, Optional simple As Boolean = False) As Dictionary(Of String, Reaction) Implements IDataRegistry.GetAssociatedReactions
        Dim result As New Dictionary(Of String, Reaction)(StringComparer.OrdinalIgnoreCase)

        If enzyme Is Nothing OrElse enzyme.ECNumber.StringEmpty(, True) Then
            Return result
        End If

        Dim ec As String = enzyme.ECNumber.Trim

        For Each candidate As String In ecIndex.Keys
            If Not ECMatch(ec, candidate, simple) Then
                Continue For
            End If

            For Each id As String In ecIndex(candidate)
                Dim web As Reaction = Lookup(enzymatic, id)

                If Not web Is Nothing Then
                    result(id) = web
                End If
            Next
        Next

        Return result
    End Function

    ''' <summary>
    ''' EC 编号匹配：支持 "-" 通配符以及按照 QueryOptions 配置的层级模糊匹配
    ''' </summary>
    Private Function ECMatch(query As String, candidate As String, simple As Boolean) As Boolean
        If String.Equals(query, candidate, StringComparison.OrdinalIgnoreCase) Then
            Return True
        End If

        If simple OrElse Not opt.EnzymeFuzzyMatch Then
            Return False
        End If

        Dim q As String() = query.Split("."c).Select(Function(s) s.Trim).ToArray
        Dim c As String() = candidate.Split("."c).Select(Function(s) s.Trim).ToArray
        ' EnzymeMaxFuzzyLevel = 4 表示前三级必须完全相同，仅第四级可以模糊匹配
        Dim exact As Integer = Math.Max(1, opt.EnzymeMaxFuzzyLevel - 1)

        If q.Length < exact OrElse c.Length < exact Then
            Return False
        End If

        For i As Integer = 0 To Math.Min(q.Length, c.Length) - 1
            If q(i) = "-" OrElse c(i) = "-" Then
                Continue For
            End If

            If Not String.Equals(q(i), c(i), StringComparison.OrdinalIgnoreCase) Then
                Return False
            End If
        Next

        Return True
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Public Function ExpandNetworkByCompound(registry_id As String) As Dictionary(Of String, Reaction) Implements IDataRegistry.ExpandNetworkByCompound
        Dim result As New Dictionary(Of String, Reaction)(StringComparer.OrdinalIgnoreCase)

        For Each rxn As Reaction In Enumerate(Lookup(reactionLinks, registry_id))
            result(rxn.guid) = rxn
        Next

        Return result
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Public Function GetPathways() As IEnumerable(Of MetabolicPathway) Implements IDataRegistry.GetPathways
        Return pathways.AsEnumerable
    End Function

    ''' <summary>
    ''' 字典查询，回避 TryGetValue 扩展方法在键不存在时输出的大量审计错误
    ''' </summary>
    Private Shared Function Lookup(Of T)(table As Dictionary(Of String, T), key As String) As T
        Dim value As T = Nothing

        If Not String.IsNullOrEmpty(key) AndAlso table.TryGetValue(key, value) Then
            Return value
        Else
            Return Nothing
        End If
    End Function

    ''' <summary>
    ''' 枚举集合，回避 SafeQuery 在集合为空时输出的大量审计警告
    ''' </summary>
    Private Shared Iterator Function Enumerate(Of T)(source As IEnumerable(Of T)) As IEnumerable(Of T)
        If source Is Nothing Then
            Exit Function
        End If

        For Each item As T In source
            Yield item
        Next
    End Function

    Private Class PathwayData

        Public Property ID As String
        Public Property name As String
        Public Property description As String
        Public ReadOnly Property genes As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Public ReadOnly Property reactions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Public ReadOnly Property metabolites As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

    End Class
End Class
