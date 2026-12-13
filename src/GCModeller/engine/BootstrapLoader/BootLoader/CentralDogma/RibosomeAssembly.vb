#Region "Microsoft.VisualBasic::7b88797e299cda0587ca637e4ec13a5c, engine\BootstrapLoader\BootLoader\CentralDogma\RibosomeAssembly.vb"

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

    '   Total Lines: 81
    '    Code Lines: 58 (71.60%)
    ' Comment Lines: 9 (11.11%)
    '    - Xml Docs: 0.00%
    ' 
    '   Blank Lines: 14 (17.28%)
    '     File Size: 3.90 KB


    '     Class RibosomeAssembly
    ' 
    '         Constructor: (+1 Overloads) Sub New
    '         Function: GetComplexSet, GetMappedComplexID, Title
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Language
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core

Namespace ModelLoader

    Public Class RibosomeAssembly : Inherits ProteinComplexGenerator

        ReadOnly rRNA_genes As Dictionary(Of String, List(Of String))

        Public Const Ribosomal50s As String = "50sRibosomal"
        Public Const Ribosomal30s As String = "30sRibosomal"

        Public Sub New(loader As Loader, rRNA_genes As Dictionary(Of String, List(Of String)))
            MyBase.New(loader)
            Me.rRNA_genes = rRNA_genes
        End Sub

        Protected Overrides Iterator Function GetComplexSet() As IEnumerable(Of Model.Cellular.Molecule.Protein)
            Dim cellular_id As String = cell.CellularEnvironmentName
            ' 核糖体大亚基(50S/60S)以及小亚基(30S/40S)都是由一组专属的核糖体蛋白装配而成的，
            ' 不能用全部蛋白质的平均值来代理。优先使用GO注释解析出来的真实核糖体蛋白集合，
            ' 解析失败的时候才回退到旧的全蛋白平均代理。
            Dim large As String() = ribosomalProteins(loader.factors.RibosomalLarge, "large", cellular_id)
            Dim small As String() = ribosomalProteins(loader.factors.RibosomalSmall, "small", cellular_id)
            Dim L As New StatusMapFactor("L1-L36 Ribosomal Proteins", large, cellular_id, MassTable) With {
                .coefficient = 1 / If(large.Length = 0, 1, large.Length)
            }
            Dim S As New StatusMapFactor("S1-S21 Ribosomal Proteins", small, cellular_id, MassTable) With {
                .coefficient = 1 / If(small.Length = 0, 1, small.Length)
            }

            Call MassTable.AddOrUpdate(L, L.ID, cellular_id)
            Call MassTable.AddOrUpdate(S, S.ID, cellular_id)
            Call MassTable.addNew(Ribosomal50s, MassRoles.protein, cellular_id)
            Call MassTable.addNew(Ribosomal30s, MassRoles.protein, cellular_id)

            ' 50S = 23S rRNA + 5S rRNA + 大亚基核糖体蛋白
            ' 30S = 16S rRNA + 小亚基核糖体蛋白
            ' 30S + mRNA + 50S + GTP = 70S_mRNA + GDP + Pi
            ' 70S_mRNA + N * charged-aa-tRNA + N * GTP = 70S_mRNA + polypeptide + N * aa-tRNA + N * GDP + N * Pi
            ' 70S_mRNA + GTP = 30S + mRNA + 50S + GDP + Pi

            ' gene entity mapping to rRNA terms
            For Each type As KeyValuePair(Of String, List(Of String)) In rRNA_genes
                Dim rRNA_key As String = $"{type.Key}_rRNA"
                Dim rRNA As New StatusMapFactor(
                    id:=rRNA_key,
                    mass:=(From gene_id As String
                           In type.Value
                           Let mid As String = $"{gene_id}@{cellular_id}"
                           Select mid),
                    compart_id:=cellular_id,
                    env:=MassTable)

                ' add rRNA term mapping
                Call MassTable.AddOrUpdate(rRNA, rRNA.ID, cellular_id)
            Next

            Dim rrna30 As String() = ribosomalRNA(rRNA_genes, cellular_id, Function(key) key.ToLower.Contains("16"))
            Dim rrna50 As String() = ribosomalRNA(rRNA_genes, cellular_id, Function(key) Not key.ToLower.Contains("16"))

            If rrna30.IsNullOrEmpty Then
                ' 无法从描述之中识别出16S的时候，退回到第一个rRNA
                rrna30 = {$"{rRNA_genes.Keys.First}_rRNA@{cellular_id}"}
            End If
            If rrna50.IsNullOrEmpty Then
                ' 只有一个rRNA的模型：大小亚基共用同一个rRNA
                rrna50 = rrna30
            End If

            Yield New Model.Cellular.Molecule.Protein() With {
                .ProteinID = $"{Ribosomal50s}@{cellular_id}",
                .compounds = rrna50,
                .polypeptides = {$"L1-L36 Ribosomal Proteins@{cellular_id}"}
            }

            Yield New Model.Cellular.Molecule.Protein() With {
                .ProteinID = $"{Ribosomal30s}@{cellular_id}",
                .compounds = rrna30,
                .polypeptides = {$"S1-S21 Ribosomal Proteins@{cellular_id}"}
            }
        End Function

        ''' <summary>
        ''' 挑选核糖体亚基的蛋白质集合。GO注释解析失败的时候回退到全蛋白平均代理。
        ''' </summary>
        ''' <param name="resolved">GO注释解析得到的蛋白编号</param>
        ''' <param name="subunit">亚基名称，用于日志输出</param>
        ''' <param name="cellular_id"></param>
        ''' <returns></returns>
        Private Function ribosomalProteins(resolved As String(), subunit$, cellular_id As String) As String()
            If resolved.IsNullOrEmpty Then
                Dim proteins As String() = MassTable _
                    .GetRole(MassRoles.protein) _
                    .Where(Function(c) c.cellular_compartment = cellular_id) _
                    .Keys _
                    .ToArray

                Call $"[GO] {subunit} ribosomal subunit proteins cannot be resolved from the cell model, fallback to the whole proteome proxy.".warning

                Return proteins
            Else
                Return resolved.Select(Function(id) $"{id}@{cellular_id}").ToArray
            End If
        End Function

        ''' <summary>
        ''' 按照rRNA的大小描述匹配出具体的rRNA物质编号
        ''' </summary>
        Private Shared Function ribosomalRNA(rRNA_genes As Dictionary(Of String, List(Of String)),
                                             cellular_id As String,
                                             match As Func(Of String, Boolean)) As String()
            Return rRNA_genes _
                .Keys _
                .Where(match) _
                .Select(Function(key) $"{key}_rRNA@{cellular_id}") _
                .ToArray
        End Function

        Protected Overrides Function Title(complex As Model.Cellular.Molecule.Protein, cellular_id As String) As String
            Return $"Ribosome assembly of {complex.ProteinID} in cell {cellular_id}"
        End Function

        Protected Overrides Function GetMappedComplexID(protein As Model.Cellular.Molecule.Protein) As String
            Return protein.ProteinID
        End Function
    End Class
End Namespace
