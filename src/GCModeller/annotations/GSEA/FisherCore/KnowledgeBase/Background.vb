#Region "Microsoft.VisualBasic::06af88c58c7ec0a58ad126a33c281c6d, annotations\GSEA\FisherCore\KnowledgeBase\Background.vb"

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

    '   Total Lines: 116
    '    Code Lines: 60 (51.72%)
    ' Comment Lines: 42 (36.21%)
    '    - Xml Docs: 97.62%
    ' 
    '   Blank Lines: 14 (12.07%)
    '     File Size: 3.79 KB


    ' Class Background
    ' 
    '     Properties: build, clusters, comments, id, name
    '                 size
    ' 
    '     Function: GetBackgroundGene, GetClusterByMemberGeneId, GetClusterTable, SubsetOf, ToString
    ' 
    ' /********************************************************************************/

#End Region

Imports System.Runtime.CompilerServices
Imports System.Xml.Serialization
Imports Microsoft.VisualBasic.ComponentModel
Imports Microsoft.VisualBasic.ComponentModel.Collection.Generic
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.Repository
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Assembly.KEGG.DBGET.BriteHEntry

''' <summary>
''' a collection of the functional related gene consist of this background model.
''' (假设基因组是有许多个功能聚类的集合构成的)
''' </summary>
''' <remarks>
''' the functional related geneset is modelling as the <see cref="clusters"/> at here.
''' </remarks>
<XmlRoot("background", [Namespace]:="http://gcmodeller.org/GSEA/background.xml")>
Public Class Background : Inherits XmlDataModel
    Implements INamedValue

    Public Property name As String Implements IKeyedEntity(Of String).Key
    ''' <summary>
    ''' A brief unique id code. Such as kegg organism code or ncbi taxonomy id.
    ''' </summary>
    ''' <returns></returns>
    Public Property id As String
    Public Property comments As String
    Public Property build As Date = Now
    ''' <summary>
    ''' The number of genes in this background genome.
    ''' </summary>
    ''' <returns></returns>
    Public Property size As Integer

    ''' <summary>
    ''' a collection of the functional related genesets.
    ''' </summary>
    ''' <returns></returns>
    <XmlElement>
    Public Property clusters As Cluster()

    ''' <summary>
    ''' get background cluster object via its id reference
    ''' </summary>
    ''' <param name="id"></param>
    ''' <returns></returns>
    Default Public ReadOnly Property Item(id As String) As Cluster
        Get
            Return clusters _
                .Where(Function(c) c.ID = id) _
                .FirstOrDefault
        End Get
    End Property

    Public Sub New()
    End Sub

    Sub New(clusters As IEnumerable(Of Cluster))
        Me.clusters = clusters.ToNullArray
        Me.size = Me.clusters.BackgroundSize
    End Sub

    ''' <summary>
    ''' take subset of the clusters
    ''' </summary>
    ''' <param name="predicate">
    ''' condition test for take clusters subset
    ''' </param>
    ''' <returns></returns>
    Public Function SubsetOf(predicate As Func(Of Cluster, Boolean)) As Background
        Return New Background With {
            .build = build,
            .clusters = clusters.Where(predicate).ToArray,
            .comments = comments,
            .name = name,
            .size = size
        }
    End Function

    ''' <summary>
    ''' 
    ''' </summary>
    ''' <param name="geneId"></param>
    ''' <returns>
    ''' returns nothing if target gene is not found
    ''' </returns>
    Public Function GetBackgroundGene(geneId As String) As BackgroundGene
        For Each cluster As Cluster In clusters
            Dim gene As BackgroundGene = cluster.GetMemberById(geneId)

            If Not gene Is Nothing Then
                Return gene
            End If
        Next

        Return Nothing
    End Function

    Public Function GetClusterByMemberGeneId(geneId As String) As Cluster
        If geneId.StringEmpty(, True) Then
            Return Nothing
        End If

        For Each cluster As Cluster In clusters
            Dim gene As BackgroundGene = cluster.GetMemberById(geneId)

            If Not gene Is Nothing Then
                Return cluster
            End If
        Next

        Return Nothing
    End Function

    ''' <summary>
    ''' Make a dictionary index of the <see cref="clusters"/>, via the <see cref="Cluster.ID"/> as key.
    ''' </summary>
    ''' <returns></returns>
    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Public Function GetClusterTable() As Dictionary(Of String, Cluster)
        Return clusters.ToDictionary(Function(c) c.ID)
    End Function

    Public Overrides Function ToString() As String
        Return name
    End Function

    ''' <summary>
    ''' gene/protein KO id background
    ''' </summary>
    ''' <returns>
    ''' A reference background of the kegg pathway by parse the internal resource file.
    ''' </returns>
    Public Shared Function CreateKOReference() As Background
        Dim ko00001 = htext.ko00001.Hierarchical.categoryItems
        Dim clusters As Cluster() = ko00001 _
            .Select(Function(category)
                        Return category.KO_category
                    End Function) _
            .IteratesALL _
            .ToArray

        Return New Background With {
            .clusters = clusters,
            .build = Now,
            .comments = "The KEGG orthology reference pathway model",
            .id = NameOf(ko00001),
            .name = "KEGG Orthology (KO)"
        }
    End Function
End Class
