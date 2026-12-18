#Region "Microsoft.VisualBasic::412e369d2292e18f3ec1a52419f9f880, engine\IO\GCMarkupLanguage\v2\Xml\Metabolism\Enzyme.vb"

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



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 105
    '    Code Lines: 51 (48.57%)
    ' Comment Lines: 35 (33.33%)
    '    - Xml Docs: 97.14%
    ' 
    '   Blank Lines: 19 (18.10%)
    '     File Size: 3.15 KB


    '     Class Enzyme
    ' 
    '         Properties: catalysis, ECNumber, KO, proteinID
    ' 
    '         Function: ToString
    ' 
    '     Class Catalysis
    ' 
    '         Properties: characters, formula, parameter, reaction
    ' 
    '         Constructor: (+2 Overloads) Sub New
    '         Function: ToString
    ' 
    '     Class KineticsParameter
    ' 
    '         Properties: isModifier, name, target, value
    ' 
    '         Function: ToString
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports System.Xml.Serialization
Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.Repository
Imports Microsoft.VisualBasic.Math.Scripting.MathExpression

Namespace v2

    ''' <summary>
    ''' 酶分子对象
    ''' </summary>
    <XmlType("enzyme", [Namespace]:=VirtualCell.GCMarkupLanguage)>
    Public Class Enzyme : Implements INamedValue

        ''' <summary>
        ''' the protein id of this enzyme
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property proteinID As String Implements IKeyedEntity(Of String).Key
        <XmlAttribute> Public Property KO As String
        <XmlAttribute> Public Property ECNumber As String

        ''' <summary>
        ''' 酶分子所催化的反应列表
        ''' </summary>
        ''' <returns></returns>
        <XmlElement>
        Public Property catalysis As Catalysis()

        ''' <summary>
        ''' 复合物类型的酶所具有的亚基编号列表
        ''' </summary>
        ''' <returns></returns>
        <XmlElement("subunit")> Public Property subunits As String()

        ''' <summary>
        ''' 酶的辅因子编号列表
        ''' </summary>
        ''' <returns></returns>
        <XmlElement("cofactor")> Public Property cofactors As String()

        ''' <summary>
        ''' 酶的细胞定位
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property localization As String

        ''' <summary>
        ''' 酶的催化常数kcat
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property kcat As Double

        ''' <summary>
        ''' 酶的米氏常数Km
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property km As Double

        ''' <summary>
        ''' 酶的最大反应速率Vmax
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property vmax As Double

        ''' <summary>
        ''' 酶的催化效率kcat/Km
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property kcatKm As Double

        ''' <summary>
        ''' 酶的动力学反应方向
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property direction As ReactionDirection

        Public Overrides Function ToString() As String
            Return proteinID
        End Function

    End Class

    ''' <summary>
    ''' 酶分子对目标反应过程的催化动力学函数
    ''' </summary>
    <XmlType("catalysis", [Namespace]:=VirtualCell.GCMarkupLanguage)>
    Public Class Catalysis

        ''' <summary>
        ''' The reaction id
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property reaction As String
        <XmlAttribute> Public Property characters As String

        ''' <summary>
        ''' 通过sabio-rk数据库得到的动力学函数方程
        ''' </summary>
        ''' <returns></returns>
        Public Property formula As FunctionElement

        ''' <summary>
        ''' 动力学方程的参数列表
        ''' </summary>
        ''' <returns></returns>
        ''' 
        <XmlElement>
        Public Property parameter As KineticsParameter()

        ''' <summary>
        ''' kinetics parameter source, value could be: sabio-rk, kcatlight, catapro
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property source As String

        Sub New()
        End Sub

        Sub New(id As String)
            reaction = id
        End Sub

        Public Overrides Function ToString() As String
            If formula Is Nothing Then
                Return "null"
            Else
                Return formula.lambda
            End If
        End Function

    End Class

    Public Class KineticsParameter

        <XmlAttribute> Public Property name As String
        ''' <summary>
        ''' kegg compound id
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property target As String
        ''' <summary>
        ''' true means current parameter is enzyme concentration
        ''' </summary>
        ''' <returns></returns>
        <XmlAttribute> Public Property isModifier As Boolean

        <XmlText>
        Public Property value As Double

        Public Overrides Function ToString() As String
            If Not target.StringEmpty Then
                Return $"Dim {name} As {target} = {value}"
            Else
                Return $"Dim {name} = {value}"
            End If
        End Function

    End Class
End Namespace
