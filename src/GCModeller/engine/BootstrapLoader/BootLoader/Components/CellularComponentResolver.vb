#Region "Microsoft.VisualBasic::c4d2a1e9b6f04b6a8d3f5b2e7c19a084, engine\BootstrapLoader\BootLoader\Components\CellularComponentResolver.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.

#End Region

Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core.Components
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular.Molecule

Namespace ModelLoader

    ''' <summary>
    ''' 动力学方程所需要的生命蛋白因子。
    ''' 
    ''' 这里的每一个常量都是 <see cref="GoComponentMap"/> 之中的组件编号。
    ''' </summary>
    Public Module FunctionalFactors

        ''' <summary>
        ''' DNA指导的RNA聚合酶：<c>GO:0003899</c>
        ''' </summary>
        Public Const RNAPolymerase As String = "GE-POL2-RPB1"

        ''' <summary>
        ''' 核糖体大亚基蛋白（细菌50S / 真核60S）：<c>GO:0022625</c>
        ''' </summary>
        Public Const RibosomalLarge As String = "TL-RIBOSOME-60S"

        ''' <summary>
        ''' 核糖体小亚基蛋白（细菌30S / 真核40S）：<c>GO:0022627</c>
        ''' </summary>
        Public Const RibosomalSmall As String = "TL-RIBOSOME-40S"

        ''' <summary>
        ''' 翻译延伸因子：<c>GO:0003746</c>
        ''' </summary>
        Public Const ElongationFactor As String = "TL-ELONG-EF1A"

        ''' <summary>
        ''' 肽链释放因子：<c>GO:0003747</c>
        ''' </summary>
        Public Const ReleaseFactor As String = "TL-RELEASE-RF1"

        ''' <summary>
        ''' 氨酰-tRNA合成酶（亮氨酸）：<c>GO:0004823</c>
        ''' </summary>
        Public Const LeucylTRNASynthetase As String = "TL-AARS-LEU"

        ''' <summary>
        ''' 氨酰-tRNA合成酶（甲硫氨酸）：<c>GO:0004825</c>
        ''' </summary>
        Public Const MethionylTRNASynthetase As String = "TL-AARS-MET"

        ''' <summary>
        ''' 蛋白酶体催化亚基：<c>GO:0004298</c>
        ''' </summary>
        Public Const Proteasome As String = "DG-PROTEASOME-PSMB5"

        ''' <summary>
        ''' 锚定GO词条：DNA指导的RNA聚合酶活性
        ''' </summary>
        Public Const GO_RNAPolymerase As String = "GO:0003899"
        ''' <summary>
        ''' 锚定GO词条：细胞质大核糖体亚基
        ''' </summary>
        Public Const GO_RibosomalLarge As String = "GO:0022625"
        ''' <summary>
        ''' 锚定GO词条：细胞质小核糖体亚基
        ''' </summary>
        Public Const GO_RibosomalSmall As String = "GO:0022627"
        ''' <summary>
        ''' 锚定GO词条：核糖体结构组分
        ''' </summary>
        Public Const GO_Ribosome As String = "GO:0003735"
        ''' <summary>
        ''' 锚定GO词条：翻译延伸因子活性
        ''' </summary>
        Public Const GO_ElongationFactor As String = "GO:0003746"
        ''' <summary>
        ''' 锚定GO词条：肽链释放因子活性
        ''' </summary>
        Public Const GO_ReleaseFactor As String = "GO:0003747"

    End Module

    ''' <summary>
    ''' 通过GO注释结果，将虚拟细胞模型之中的蛋白质对象关联到
    ''' 动力学方程所需要的生命蛋白因子之上。
    ''' 
    ''' 解析失败的功能因子会被记录在 <see cref="Unresolved"/> 列表之中，
    ''' 由调用方决定是回退到旧的全蛋白平均代理还是直接忽略。
    ''' </summary>
    Public Class CellularComponentResolver

        ''' <summary>
        ''' 细胞模型之中全部蛋白质对象的GO注释索引：<c>protein_id -> GO terms</c>
        ''' </summary>
        ReadOnly proteinGo As Dictionary(Of String, String())

        ReadOnly unresolvedList As New List(Of NamedValue(Of String))

        ''' <summary>
        ''' DNA指导的RNA聚合酶的蛋白编号
        ''' </summary>
        Public ReadOnly Property RNAPolymerase As String()
        ''' <summary>
        ''' 核糖体大亚基蛋白的蛋白编号
        ''' </summary>
        Public ReadOnly Property RibosomalLarge As String()
        ''' <summary>
        ''' 核糖体小亚基蛋白的蛋白编号
        ''' </summary>
        Public ReadOnly Property RibosomalSmall As String()
        ''' <summary>
        ''' 翻译延伸因子的蛋白编号
        ''' </summary>
        Public ReadOnly Property ElongationFactor As String()
        ''' <summary>
        ''' 肽链释放因子的蛋白编号
        ''' </summary>
        Public ReadOnly Property ReleaseFactor As String()

        ''' <summary>
        ''' 无法通过GO注释解析的功能因子列表
        ''' </summary>
        ''' <returns></returns>
        Public ReadOnly Property Unresolved As NamedValue(Of String)()
            Get
                Return unresolvedList.ToArray
            End Get
        End Property

        Public Sub New(cell As CellularModule)
            proteinGo = cell.Phenotype.proteins _
                .SafeQuery _
                .Where(Function(p) Not p.ProteinID.StringEmpty(, True)) _
                .GroupBy(Function(p) p.ProteinID) _
                .ToDictionary(Function(g) g.Key,
                              Function(g)
                                  Return g _
                                      .Select(Function(p) p.goTerms) _
                                      .IteratesALL _
                                      .Where(Function(term) Not term.StringEmpty(, True)) _
                                      .Select(Function(term) term.Trim) _
                                      .Distinct(StringComparer.OrdinalIgnoreCase) _
                                      .ToArray
                              End Function)
            _RNAPolymerase = resolveFunction(FunctionalFactors.RNAPolymerase, FunctionalFactors.GO_RNAPolymerase)
            _RibosomalLarge = resolveFunction(FunctionalFactors.RibosomalLarge, FunctionalFactors.GO_RibosomalLarge)
            _RibosomalSmall = resolveFunction(FunctionalFactors.RibosomalSmall, FunctionalFactors.GO_RibosomalSmall)
            _ElongationFactor = resolveFunction(FunctionalFactors.ElongationFactor, FunctionalFactors.GO_ElongationFactor)
            _ReleaseFactor = resolveFunction(FunctionalFactors.ReleaseFactor, FunctionalFactors.GO_ReleaseFactor)
        End Sub

        ''' <summary>
        ''' 解析指定的功能组件在当前细胞模型之中所对应的蛋白编号
        ''' </summary>
        ''' <param name="component_id">功能组件的编号</param>
        ''' <param name="anchors">锚定GO词条</param>
        ''' <returns>解析成功的时候返回蛋白编号列表，否则返回空数组</returns>
        Public Function Resolve(component_id As String, ParamArray anchors As String()) As String()
            Dim map As GoComponentMap = GoComponentMap.Default
            Dim component As GoComponent = map.GetComponent(component_id)

            If component Is Nothing Then
                Call $"[GO] functional component '{component_id}' is not defined in the component map.".warning
            Else
                For Each go As String In anchors
                    If Not component.HasGoTerm(go) Then
                        Call $"[GO] anchor '{go}' is not annotated in component '{component_id}', please check the component map.".warning
                    End If
                Next
            End If

            Dim hits As String() = proteinGo _
                .Where(Function(p) p.Value.Any(Function(term) anchors.Any(Function(go) term.TextEquals(go)))) _
                .Select(Function(p) p.Key) _
                .Distinct _
                .OrderBy(Function(id) id) _
                .ToArray

            Return hits
        End Function

        Private Function resolveFunction(component_id As String, ParamArray anchors As String()) As String()
            Dim proteins As String() = Resolve(component_id, anchors)

            If proteins.IsNullOrEmpty Then
                Call unresolvedList.Add(New NamedValue(Of String) With {
                    .Name = component_id,
                    .Value = anchors.JoinBy(", ")
                })
            End If

            Return proteins
        End Function
    End Class
End Namespace
