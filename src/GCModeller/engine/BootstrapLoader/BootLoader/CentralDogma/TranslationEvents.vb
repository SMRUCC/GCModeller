#Region "Microsoft.VisualBasic::bb497ff227865e9ac9a563e36ec95360, engine\BootstrapLoader\BootLoader\CentralDogma\TranslationEvents.vb"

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

    '   Total Lines: 232
    '    Code Lines: 188 (81.03%)
    ' Comment Lines: 10 (4.31%)
    '    - Xml Docs: 0.00%
    ' 
    '   Blank Lines: 34 (14.66%)
    '     File Size: 10.97 KB


    '     Class TranslationEvents
    ' 
    '         Properties: loader, MassTable
    ' 
    '         Constructor: (+1 Overloads) Sub New
    '         Function: GenericEnumerator, GetEvents, initial_assembling, MissingAAComposition, peptide_elongation
    '                   ProteinMatrixIndex, ribosomal_recycle, translationUncharged
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Data.Trinity
Imports Microsoft.VisualBasic.Language
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular.Process
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular.Vector

Namespace ModelLoader

    Public Class TranslationEvents : Implements Enumeration(Of String)

        ReadOnly cdLoader As CentralDogmaFluxLoader
        ReadOnly cell As CellularModule

        Dim proteinMatrix As Dictionary(Of String, ProteinComposition)
        Dim polypeptides As New List(Of String)
        Dim charged_tRNA As Dictionary(Of String, String)
        Dim uncharged_tRNA As Dictionary(Of String, String)

        Public ReadOnly Property MassTable As MassTable
            Get
                Return cdLoader.MassTable
            End Get
        End Property

        Private ReadOnly Property loader As Loader
            Get
                Return cdLoader.loader
            End Get
        End Property

        Sub New(cdLoader As CentralDogmaFluxLoader)
            Me.charged_tRNA = cdLoader.charged_tRNA
            Me.uncharged_tRNA = cdLoader.uncharged_tRNA
            Me.cdLoader = cdLoader
            Me.cell = cdLoader.cellModel
            Me.proteinMatrix = ProteinMatrixIndex(cell.Genotype.ProteinMatrix)
        End Sub

        Private Shared Function ProteinMatrixIndex(p As IEnumerable(Of ProteinComposition)) As Dictionary(Of String, ProteinComposition)
            Dim proteinGroups = p.GroupBy(Function(r) r.proteinID)
            Dim index As New Dictionary(Of String, ProteinComposition)
            Dim duplicateds As New List(Of String)

            For Each group As IGrouping(Of String, ProteinComposition) In proteinGroups
                If group.Count > 1 Then
                    Call duplicateds.Add(group.Key)
                End If

                Call index.Add(group.Key, group.First)
            Next

            If duplicateds.Any Then
                Dim uniq = duplicateds.Distinct.ToArray

                If redirectWarning() Then
                    Call $"found {uniq.Length} duplicated protein peptide chains object: {uniq.JoinBy(", ")}!".warning
                    Call $"found {uniq.Length} duplicated protein peptide chains object: {uniq.Concatenate(",", max_number:=13)}!".debug
                Else
                    Call $"found {uniq.Length} duplicated protein peptide chains object: {uniq.Concatenate(",", max_number:=13)}!".warning
                End If
            End If

            Return index
        End Function

        Public Iterator Function GetEvents(cd As CentralDogma, cellular_id As String) As IEnumerable(Of Channel)
            Dim r70s_mRNA As String = $"70s_mRNA({cd.geneID})"

            Call MassTable.addNew(r70s_mRNA, MassRoles.compound, cellular_id)

            ' 30s + mRNA + 50s + GTP = 70s_mRNA + GDP + Pi
            Dim phase1 = initial_assembling(cd, r70s_mRNA, cellular_id)
            ' 70s_mRNA + N * charged-aa-tRNA = 70s_mRNA + polypeptide + N * aa-tRNA + N * Pi
            Dim phase2 = peptide_elongation(cd, r70s_mRNA, cellular_id)
            ' 70s_mRNA = 30s + mRNA + 50s + Pi
            Dim phase3 = ribosomal_recycle(cd, r70s_mRNA, cellular_id)

            polypeptides += cd.polypeptide

            loader.fluxIndex("translation").Add(phase1.ID)
            loader.fluxIndex("translation").Add(phase2.ID)
            loader.fluxIndex("translation").Add(phase3.ID)

            Yield phase1
            Yield phase2
            Yield phase3
        End Function

        Private Function initial_assembling(cd As CentralDogma, r70s_mRNA$, cellular_id As String) As Channel
            ' 30s + mRNA + 50s + GTP = 70s_mRNA + GDP + Pi
            Dim rba30s As Variable = MassTable.variable(RibosomeAssembly.Ribosomal30s, cellular_id)
            Dim mRNA As Variable = MassTable.variable(cd.RNAName, cellular_id)
            Dim rba50s As Variable = MassTable.variable(RibosomeAssembly.Ribosomal50s, cellular_id)
            Dim GTP As Variable = MassTable.variable(loader.define.GTP, cellular_id)
            Dim GDP As Variable = MassTable.variable(loader.define.GDP, cellular_id)
            Dim Pi As Variable = MassTable.variable(loader.define.PI, cellular_id)
            Dim rba70s_mRNA As Variable = MassTable.variable(r70s_mRNA, cellular_id)

            Return New Channel({rba30s, mRNA, rba50s, GTP}, {rba70s_mRNA, GDP, Pi}) With {
                .ID = $"[initial_assembling] 30s + mRNA({cd.geneID}) + 50s + GTP = 70s_mRNA({cd.geneID}) + GDP + Pi",
                .forward = Controls.StaticControl(100),
                .reverse = Controls.StaticControl(0),
                .bounds = New Boundary With {
                    .forward = loader.dynamics.translationCapacity,
                    .reverse = 0
                },
                .name = $"Initial assembling of 70s ribosome complex on mRNA {cd.RNAName} in cell {cellular_id}"
            }
        End Function

        Private Function peptide_elongation(gene As CentralDogma, r70s_mRNA$, cellular_id As String) As Channel
            Dim composit As ProteinComposition = GetComposition(gene)
            Dim AAVector As NamedValue(Of Double)() = composit.Where(Function(i) i.Value > 0).ToArray
            ' 70s_mRNA + N * charged-aa-tRNA + N * GTP = 70s_mRNA + polypeptide + N * aa-tRNA + N * GDP + N * Pi
            Dim rba70s_mRNA As Variable = MassTable.variable(r70s_mRNA, cellular_id)
            Dim AAtRNA = AAVector _
                .Select(Function(aa)
                            Return MassTable.variable(charged_tRNA(aa.Name), cellular_id, aa.Value)
                        End Function) _
                .AsList
            Dim N As Double = Aggregate aa As NamedValue(Of Double)
                               In AAVector
                               Into Sum(aa.Value)
            ' 每一次肽键的延伸都会通过EF-Tu水解一个GTP，所以需要消耗GTP并且释放GDP
            Dim GTP As Variable = MassTable.variable(loader.define.GTP, cellular_id, N)
            Dim GDP As Variable = MassTable.variable(loader.define.GDP, cellular_id, N)
            Dim output As New List(Of Variable)

            Call output.AddRange(translationUncharged(gene, gene.polypeptide, composit))
            Call output.Add(GDP)

            ' mRNA模板加上氨基酸消耗，请注意，在这里并不是直接消耗的氨基酸，而是消耗的已经荷载的tRNA分子
            Return New Channel(AAtRNA + GTP, output) With {
                .ID = $"[peptide_elongation] 70s_mRNA({gene.geneID}) + N * charged-aa-tRNA + N * GTP = 70s_mRNA({gene.geneID}) + polypeptide({gene.geneID}) + N * aa-tRNA + N * GDP + N * Pi",
                .name = $"Peptide elongation of protein {gene.polypeptide} for gene {gene.geneID} in cell {cellular_id}",
                .forward = New AdditiveControls With {.activation = {rba70s_mRNA}, .baseline = 1},
                .reverse = Controls.StaticControl(0),
                .bounds = New Boundary With {
                    .forward = loader.dynamics.translationCapacity,
                    .reverse = 0
                }
            }
        End Function

        Private Function ribosomal_recycle(cd As CentralDogma, r70s_mRNA$, cellular_id As String) As Channel
            ' 70s_mRNA + GTP = 30s + mRNA + 50s + GDP + Pi
            Dim rba70s_mRNA As Variable = MassTable.variable(r70s_mRNA, cellular_id)
            Dim rba30s As Variable = MassTable.variable(RibosomeAssembly.Ribosomal30s, cellular_id)
            Dim mRNA As Variable = MassTable.variable(cd.RNAName, cellular_id)
            Dim rba50s As Variable = MassTable.variable(RibosomeAssembly.Ribosomal50s, cellular_id)
            Dim GTP As Variable = MassTable.variable(loader.define.GTP, cellular_id)
            Dim GDP As Variable = MassTable.variable(loader.define.GDP, cellular_id)
            Dim Pi As Variable = MassTable.variable(loader.define.PI, cellular_id)

            Return New Channel({rba70s_mRNA, GTP}, {rba30s, mRNA, rba50s, GDP, Pi}) With {
                .ID = $"[ribosomal_recycle] 70s_mRNA({cd.geneID}) + GTP = 30s + mRNA({cd.geneID}) + 50s + GDP + Pi",
                .name = $"Ribosomal recycle of 70s ribosome complex with mRNA of gene {cd.geneID} in cell {cellular_id}",
                .forward = Controls.StaticControl(100),
                .reverse = Controls.StaticControl(0),
                .bounds = New Boundary With {
                    .forward = 100,
                    .reverse = 0
                }
            }
        End Function

        ''' <summary>
        ''' 按照 <c>translation -> polypeptide -> geneID</c> 的顺序查找蛋白质的氨基酸组成。
        ''' 
        ''' 蛋白质矩阵的主键是 <see cref="ProteinComposition.proteinID"/>，而基因模型
        ''' 之中的 <c>translation</c>/<c>polypeptide</c> 字段并不保证与之一致，
        ''' 所以需要依次尝试，而不能只使用其中的某一个字段。
        ''' </summary>
        ''' <param name="gene"></param>
        ''' <returns></returns>
        Private Function GetComposition(gene As CentralDogma) As ProteinComposition
            Dim composition As ProteinComposition = Nothing

            For Each key As String In {gene.translation, gene.polypeptide, gene.geneID}
                If Not key.StringEmpty(, True) Then
                    composition = proteinMatrix.TryGetValue(key)
                End If
                If composition IsNot Nothing Then
                    Return composition
                End If
            Next

            Return MissingAAComposition(gene)
        End Function

        Private Function MissingAAComposition(gene As CentralDogma) As ProteinComposition
            Dim warn As String = $"missing protein translation composition for gene: {gene.geneID}"

            Call warn.warning
            Call warn.debug

            Return New ProteinComposition With {
                .A = 1,
                .C = 1,
                .D = 1,
                .E = 1,
                .F = 1,
                .G = 1,
                .H = 1,
                .I = 1,
                .K = 1,
                .L = 1,
                .M = 1,
                .N = 1,
                .O = 0,
                .P = 1,
                .proteinID = gene.translation,
                .Q = 1,
                .R = 1,
                .S = 1,
                .T = 1,
                .U = 0,
                .V = 1,
                .W = 1,
                .Y = 1
            }
        End Function

        Private Function translationUncharged(gene As CentralDogma, peptide$, composit As ProteinComposition) As Variable()
            Dim cellular_id As String = cell.CellularEnvironmentName
            Dim AAVector As NamedValue(Of Double)() = composit.Where(Function(i) i.Value > 0).ToArray
            Dim AAtRNA = AAVector _
                .Select(Function(aa)
                            Return MassTable.variable(uncharged_tRNA(aa.Name), cellular_id, aa.Value)
                        End Function) _
                .AsList
            Dim mRNA As String = gene.RNAName
            Dim N As Double = Aggregate aa As NamedValue(Of Double)
                               In AAVector
                               Into Sum(aa.Value)
            ' 20250831
            ' template of mRNA is not working in ODEs
            ' restore the mRNA in product list at here
            ' 卸载下来的氨酰-tRNA会以空载tRNA的形式回到细胞质之中，同时释放Pi
            Return AAtRNA + MassTable.variable("*" & peptide, cellular_id) + MassTable.variable(loader.define.PI, cellular_id, N)
        End Function

        Public Iterator Function GenericEnumerator() As IEnumerator(Of String) Implements Enumeration(Of String).GenericEnumerator
            For Each id As String In polypeptides
                Yield id
            Next
        End Function
    End Class
End Namespace
