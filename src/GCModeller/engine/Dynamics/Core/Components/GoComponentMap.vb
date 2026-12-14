#Region "Microsoft.VisualBasic::9f0f5f7d0e6b4f4c9f1a4a2f7d3b5c81, engine\Dynamics\Core\Components\GoComponentMap.vb"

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

Imports System.IO
Imports System.Resources
Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Data.Framework.IO.CSVFile
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Core.Components

    ''' <summary>
    ''' 虚拟细胞之中的一个功能组件定义。
    ''' 
    ''' 数据来源为 <c>Dynamics\Resources\virtual_cell_component_go_map.csv</c>，
    ''' 每一行描述了一个生命过程所必需的功能蛋白（或蛋白复合物），
    ''' 以及这个功能蛋白所对应的GO注释词条以及UniProt编号。
    ''' </summary>
    Public Class GoComponent

        ''' <summary>
        ''' 功能组件的编号，例如 <c>GE-POL2-RPB1</c>、<c>TL-RIBOSOME-60S</c>
        ''' </summary>
        ''' <returns></returns>
        Public Property component_id As String

        ''' <summary>
        ''' 这个功能组件所属的生物学过程分类
        ''' </summary>
        ''' <returns></returns>
        Public Property network_module As String

        ''' <summary>
        ''' 代表蛋白的基因名称缩写
        ''' </summary>
        ''' <returns></returns>
        Public Property gene_name As String

        ''' <summary>
        ''' 功能描述文本
        ''' </summary>
        ''' <returns></returns>
        Public Property description As String

        ''' <summary>
        ''' 这个功能组件所对应的GO注释词条列表
        ''' </summary>
        ''' <returns></returns>
        Public Property goTerms As String()

        ''' <summary>
        ''' 代表蛋白的UniProt编号列表
        ''' </summary>
        ''' <returns></returns>
        Public Property uniprot_ids As String()

        ''' <summary>
        ''' 判断当前的组件定义之中是否包含目标GO词条
        ''' </summary>
        ''' <param name="go"></param>
        ''' <returns></returns>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function HasGoTerm(go As String) As Boolean
            Return Not goTerms.IsNullOrEmpty AndAlso
                goTerms.Any(Function(term) term.TextEquals(go))
        End Function

        Public Overrides Function ToString() As String
            Return $"[{network_module}] {component_id} ({gene_name})"
        End Function
    End Class

    ''' <summary>
    ''' 功能组件的GO注释映射表。
    ''' 
    ''' 这个表用于把虚拟细胞模型之中的蛋白质对象，通过GO注释关联到
    ''' 计算模型所需要的生命蛋白因子之上：
    ''' 
    ''' + 通量引擎(BootstrapLoader)用它解析RNA聚合酶、核糖体蛋白等具名分子机器；
    ''' + 集总引擎(Cella)用它把蛋白按功能类别汇总为容量因子。
    ''' 
    ''' 两个引擎共享同一份CSV数据，避免出现两份互相漂移的功能组件定义。
    ''' </summary>
    Public NotInheritable Class GoComponentMap

        ''' <summary>
        ''' CSV资源文件的完整资源名称
        ''' </summary>
        Public Const ResourceName As String = "SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Resources.virtual_cell_component_go_map.csv"

        ''' <summary>
        ''' 组件编号 -> 组件定义
        ''' </summary>
        Public ReadOnly Property components As Dictionary(Of String, GoComponent)
        ''' <summary>
        ''' GO词条 -> 拥有这个注释的功能组件编号列表
        ''' </summary>
        Public ReadOnly Property goIndex As Dictionary(Of String, String())

        Private Shared _default As GoComponentMap
        Private Shared ReadOnly sync As New Object

        ''' <summary>
        ''' 内嵌的默认功能组件映射表
        ''' </summary>
        ''' <returns></returns>
        Public Shared ReadOnly Property [Default] As GoComponentMap
            Get
                If _default Is Nothing Then
                    SyncLock sync
                        If _default Is Nothing Then
                            _default = loadDefault()
                        End If
                    End SyncLock
                End If

                Return _default
            End Get
        End Property

        Private Sub New(components As IEnumerable(Of GoComponent))
            Me.components = components.ToDictionary(Function(c) c.component_id)
            Me.goIndex = components _
                .Select(Function(c)
                            Return c.goTerms.SafeQuery.Select(Function(go) (go:=go.Trim, component:=c.component_id))
                        End Function) _
                .IteratesALL _
                .Where(Function(t) Not t.go.StringEmpty(, True)) _
                .GroupBy(Function(t) t.go) _
                .ToDictionary(Function(g) g.Key,
                              Function(g)
                                  Return g.Select(Function(t) t.component).Distinct.ToArray
                              End Function)
        End Sub

        ''' <summary>
        ''' 获取目标组件定义，不存在的时候返回<c>Nothing</c>
        ''' </summary>
        ''' <param name="component_id"></param>
        ''' <returns></returns>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function GetComponent(component_id As String) As GoComponent
            Return components.TryGetValue(component_id)
        End Function

        ''' <summary>
        ''' 校验某一个锚定GO词条是否被目标组件定义所标注。
        ''' 
        ''' 这个检查用于保证引擎之中所使用的锚定词条不会和功能组件表脱节。
        ''' </summary>
        ''' <param name="component_id"></param>
        ''' <param name="go"></param>
        ''' <returns></returns>
        Public Function Validate(component_id As String, go As String) As Boolean
            Dim component As GoComponent = GetComponent(component_id)

            If component Is Nothing Then
                Return False
            Else
                Return component.HasGoTerm(go)
            End If
        End Function

        Private Shared Function loadDefault() As GoComponentMap
            Dim manifest As System.Reflection.Assembly = GetType(GoComponentMap).Assembly
            Dim stream As Stream = manifest.GetManifestResourceStream(ResourceName)

            If stream Is Nothing Then
                Dim resources As String() = manifest.GetManifestResourceNames

                Throw New MissingManifestResourceException(
                    $"missing the embedded resource `{ResourceName}`, available: {resources.JoinBy(", ")}")
            End If

            Using reader As New StreamReader(stream)
                Return Parse(reader)
            End Using
        End Function

        ''' <summary>
        ''' 解析功能组件表的CSV文本
        ''' </summary>
        ''' <param name="reader"></param>
        ''' <returns></returns>
        Public Shared Function Parse(reader As TextReader) As GoComponentMap
            Dim lines As New List(Of String)
            Dim line As String = reader.ReadLine()

            While line IsNot Nothing
                If Not line.StringEmpty(, True) Then
                    Call lines.Add(line)
                End If

                line = reader.ReadLine()
            End While

            If lines.Count < 2 Then
                Return New GoComponentMap(New GoComponent() {})
            End If

            Dim header As String() = Tokenizer.CharsParser(lines(0)).ToArray
            Dim index As Dictionary(Of String, Integer) = header _
                .Select(Function(name, i) (name:=name.Trim, index:=i)) _
                .ToDictionary(Function(t) t.name, Function(t) t.index)
            Dim components As New List(Of GoComponent)

            For Each row As String In lines.Skip(1)
                Dim values As String() = Tokenizer.CharsParser(row).ToArray

                Call components.Add(New GoComponent With {
                    .component_id = field(values, index, "component_id"),
                    .network_module = field(values, index, "network_module"),
                    .gene_name = field(values, index, "gene_name"),
                    .description = field(values, index, "protein_function_description"),
                    .goTerms = parseJsonArray(field(values, index, "go_list")),
                    .uniprot_ids = parseJsonArray(field(values, index, "uniprot_id_list"))
                })
            Next

            Return New GoComponentMap(
                components.Where(Function(c) Not c.component_id.StringEmpty(, True)))
        End Function

        Private Shared Function field(values As String(), index As Dictionary(Of String, Integer), name As String) As String
            Dim i As Integer

            If index.TryGetValue(name, i) AndAlso i < values.Length Then
                Return values(i)
            Else
                Return Nothing
            End If
        End Function

        ''' <summary>
        ''' CSV之中的GO编号列以及UniProt编号列都是JSON数组文本
        ''' </summary>
        ''' <param name="json"></param>
        ''' <returns></returns>
        Private Shared Function parseJsonArray(json As String) As String()
            If json.StringEmpty(, True) Then
                Return New String() {}
            End If

            Try
                Return json.LoadJSON(Of String())
            Catch ex As Exception
                ' 兼容非标准JSON文本：按分隔符号手工拆解
                Return json.Trim.TrimStart("["c).TrimEnd("]"c) _
                    .Split(","c) _
                    .Select(Function(s) s.Trim.Trim(""""c).Trim("'"c)) _
                    .Where(Function(s) Not s.StringEmpty(, True)) _
                    .ToArray
            End Try
        End Function
    End Class
End Namespace
