#Region "Microsoft.VisualBasic::416ba17e7c9eb8cf76a5457612ef9fe0, data\GO_gene-ontology\GO_Annotation\Annotations.vb"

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

'   Total Lines: 59
'    Code Lines: 49 (83.05%)
' Comment Lines: 0 (0.00%)
'    - Xml Docs: 0.00%
' 
'   Blank Lines: 10 (16.95%)
'     File Size: 2.27 KB


' Module Annotations
' 
'     Function: createGoTerms, (+2 Overloads) PfamAssign
' 
' /********************************************************************************/

#End Region

Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Language
Imports Microsoft.VisualBasic.Text.Xml.Models
Imports SMRUCC.genomics.Data.GeneOntology.Annotation.xref2go
Imports SMRUCC.genomics.Data.Xfam.Pfam.Pipeline.LocalBlast
Imports SMRUCC.genomics.ProteinModel

Public Module Annotations

    <Extension>
    Public Function PfamAssign(pfamhits As IEnumerable(Of PfamHit), pfam2GO As Dictionary(Of String, toGO())) As AnnotationClusters
        Dim mapstoGO As New Dictionary(Of String, (desc$, go As List(Of toGO)))
        Dim go As toGO()

        For Each hit As PfamHit In pfamhits
            If Not mapstoGO.ContainsKey(hit.QueryName) Then
                mapstoGO(hit.QueryName) = (hit.description, New List(Of toGO))

                Call $"{hit.QueryName}: {hit.description}".debug
            End If

            go = pfam2GO.TryGetValue(hit.pfamID)

            If Not go Is Nothing Then
                Call mapstoGO(hit.QueryName).go.AddRange(go)
            End If
        Next

        Dim annotations As ProteinAnnotation() = mapstoGO _
            .Select(Function(prot)
                        Return New ProteinAnnotation With {
                            .proteinID = prot.Key,
                            .description = prot.Value.desc,
                            .GO_terms = prot.Value.go.createGoTerms
                        }
                    End Function) _
            .ToArray

        Return New AnnotationClusters With {
            .proteins = annotations
        }
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    <Extension>
    Private Function createGoTerms(toGo As IEnumerable(Of toGO)) As NamedValue()
        Return toGo.GroupBy(Function(t) t.map2GO_id) _
            .Select(Function(g) g.First) _
            .Select(Function(g)
                        Return New NamedValue(g.map2GO_id, g.map2GO_term)
                    End Function) _
            .ToArray
    End Function

    ''' <summary>
    ''' Assign GO terms to proteins based on the pfam protein domain annotation result
    ''' and the pfam to GO mapping data.
    ''' </summary>
    ''' <param name="annotations">
    ''' The protein domain annotation data which is loaded from the pfam string csv table.
    ''' </param>
    ''' <param name="pfam2GO">
    ''' The pfam id to GO terms mapping dictionary, its key is the pfam id like ``PF00001``.
    ''' </param>
    ''' <returns></returns>
    <Extension>
    Public Function PfamAssign(annotations As IEnumerable(Of PfamString), pfam2GO As Dictionary(Of String, toGO())) As AnnotationClusters
        Dim proteins As New List(Of ProteinAnnotation)

        For Each protein As PfamString In annotations
            If protein Is Nothing Then
                Continue For
            End If

            Dim terms As New List(Of toGO)

            If Not protein.PfamString Is Nothing Then
                For Each domain As String In protein.PfamString
                    Dim pfamID As String = getPfamId(domain)

                    If String.IsNullOrEmpty(pfamID) Then
                        Continue For
                    End If

                    Dim mapped As toGO() = pfam2GO.TryGetValue(pfamID)

                    If Not mapped Is Nothing Then
                        Call terms.AddRange(mapped)
                    End If
                Next
            End If

            Call proteins.Add(New ProteinAnnotation With {
                .proteinID = protein.ProteinId,
                .description = protein.Description,
                .GO_terms = terms.createGoTerms
            })
        Next

        Return New AnnotationClusters With {
            .proteins = proteins.ToArray
        }
    End Function

    ''' <summary>
    ''' Get the pfam entry id from a pfam domain string like ``PF01725:Ham1p_like(7|197)``.
    ''' </summary>
    ''' <param name="domain"></param>
    ''' <returns></returns>
    Private Function getPfamId(domain As String) As String
        If String.IsNullOrEmpty(domain) Then
            Return Nothing
        End If

        Dim name As String = domain.Trim()

        ' skip the Chou-Fasman secondary structure data
        If name.StartsWith("[") Then
            Return Nothing
        End If

        Return name.Split(":"c)(0).Trim()
    End Function
End Module
