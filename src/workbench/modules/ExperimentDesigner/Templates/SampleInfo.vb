#Region "Microsoft.VisualBasic::15fecc06eb9b98a5468cba02e08f4515, modules\ExperimentDesigner\Templates\SampleInfo.vb"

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

    '   Total Lines: 84
    '    Code Lines: 52 (61.90%)
    ' Comment Lines: 21 (25.00%)
    '    - Xml Docs: 100.00%
    ' 
    '   Blank Lines: 11 (13.10%)
    '     File Size: 2.91 KB


    ' Class SampleInfo
    ' 
    '     Properties: batch, ID, injectionOrder, metadata
    ' 
    '     Constructor: (+3 Overloads) Sub New
    '     Function: FromTagGroup, ToString
    ' 
    ' /********************************************************************************/

#End Region

Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel

''' <summary>
''' 一般而言，对于实验数据的分析而言，在进行数据存储的时候使用的是<see cref="ID"/>属性，
''' 而在进行数据可视化或者数据报告输出的时候，则是使用的<see cref="sample_name"/>属性
''' 作为显示的label
''' </summary>
<Template(ExperimentDesigner)>
Public Class SampleInfo : Inherits SampleGroup
    Implements INamedValue
    Implements IDynamicMeta(Of String)

    ''' <summary>
    ''' 样品的标记符号，符合VisualBasic标识符语法的目标样品标识符
    ''' </summary>
    ''' <returns></returns>
    Public Property ID As String Implements INamedValue.Key

    ''' <summary>
    ''' sample injection order in current batch, example as 1,2,3,4,5
    ''' </summary>
    ''' <returns></returns>
    Public Property injectionOrder As Integer
    ''' <summary>
    ''' the experiment batch id, example as 1,2,3,4,5
    ''' </summary>
    ''' <returns></returns>
    Public Property batch As Integer

    ''' <summary>
    ''' additional sample metadata, for example as "treatment", "control", "time point 1h", "time point 2h" etc.
    ''' </summary>
    ''' <returns></returns>
    Public Property metadata As Dictionary(Of String, String) Implements IDynamicMeta(Of String).Properties

    Default Public ReadOnly Property Value(name As String) As String
        Get
            If metadata Is Nothing OrElse metadata.Count = 0 Then
                Return Nothing
            End If
            Return metadata.TryGetValue(name)
        End Get
    End Property

    Sub New()
    End Sub

    Sub New(id As String, group As String)
        Me.ID = id
        Me.sample_name = id
        Me.sample_info = group
    End Sub

    Sub New(copy As SampleInfo)
        Me.ID = copy.ID
        Me.injectionOrder = copy.injectionOrder
        Me.batch = copy.batch
        Me.color = copy.color
        Me.sample_info = copy.sample_info
        Me.sample_name = copy.sample_name
        Me.shape = copy.shape
    End Sub

    Public Overrides Function ToString() As String
        Return $"[{ID} - {sample_info}({color})] {sample_name}"
    End Function

    Public Function setMetadata(key As String, value As String) As SampleInfo
        If metadata.IsNullOrEmpty Then
            metadata = New Dictionary(Of String, String)
        End If

        metadata(key) = value

        Return Me
    End Function

    Public Shared Iterator Function FromTagGroup(tags As NamedCollection(Of String),
                                                 Optional color As String = "#FF0000",
                                                 Optional shape As String = "21") As IEnumerable(Of SampleInfo)
        For Each tag As String In tags
            Yield New SampleInfo With {
                .batch = 1,
                .ID = tag,
                .injectionOrder = 1,
                .sample_info = tags.name,
                .sample_name = tag,
                .color = color,
                .shape = shape
            }
        Next
    End Function

End Class
