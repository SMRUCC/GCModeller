#Region "Microsoft.VisualBasic::2e5f08b496f87d453df4269d83fdab78, engine\BootstrapLoader\BootLoader\BioMoleculeDegradation.vb"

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

    '   Total Lines: 273
    '    Code Lines: 211 (77.29%)
    ' Comment Lines: 20 (7.33%)
    '    - Xml Docs: 15.00%
    ' 
    '   Blank Lines: 42 (15.38%)
    '     File Size: 12.56 KB


    '     Class BioMoleculeDegradation
    ' 
    '         Properties: proteinMatures
    ' 
    '         Constructor: (+1 Overloads) Sub New
    '         Function: CheckProteinComplexId, CreateFlux, GetMassSet, proteinDegradation, RNADegradation
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Language
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular.Process
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular.Vector

Namespace ModelLoader

    ''' <summary>
    ''' 构建出生物大分子的降解过程
    ''' </summary>
    Public Class BioMoleculeDegradation : Inherits FluxLoader

        Public Property proteinMatures As Channel()

        ReadOnly pull As New List(Of String)

        Public Sub New(loader As Loader)
            MyBase.New(loader)

            Call loader.fluxIndex.Add(NameOf(proteinDegradation), New List(Of String))
            Call loader.fluxIndex.Add(NameOf(RNADegradation), New List(Of String))
            Call loader.fluxIndex.Add("polypeptideDegradation", New List(Of String))
        End Sub

        Protected Overrides Function CreateFlux() As IEnumerable(Of Channel)
            Return proteinDegradation(cell).AsList + RNADegradation(cell)
        End Function

        Private Function CheckProteinComplexId(c As Variable, proteins As Index(Of String)) As Boolean
            Dim source = MassTable.getSource(c.mass.ID)
            Dim check = source.source_id Like proteins

            Return check
        End Function

        ''' <summary>
        ''' 按照 <c>translation -> polypeptide -> geneID</c> 的顺序查找蛋白质的氨基酸组成。
        ''' 
        ''' 蛋白质矩阵的主键是 <see cref="ProteinComposition.proteinID"/>，而基因模型
        ''' 之中的 <c>translation</c>/<c>polypeptide</c> 字段并不保证与之一致，
        ''' 所以需要依次尝试。
        ''' </summary>
        ''' <param name="gene"></param>
        ''' <returns>找不到的时候返回<c>Nothing</c></returns>
        Private Shared Function GetComposition(gene As CentralDogma,
                                               proteinMatrix As Dictionary(Of String, ProteinComposition)) As ProteinComposition
            For Each key As String In {gene.translation, gene.polypeptide, gene.geneID}
                If Not key.StringEmpty(, True) Then
                    Dim composition As ProteinComposition = proteinMatrix.TryGetValue(key)

                    If composition IsNot Nothing Then
                        Return composition
                    End If
                End If
            Next

            Return Nothing
        End Function

        Private Iterator Function proteinDegradation(cell As CellularModule) As IEnumerable(Of Channel)
            Dim cellular_id As String = cell.CellularEnvironmentName
            ' protein complex -> polypeptide + compounds
            ' polypeptide -> aminoacid
            Dim proteinComplexId$
            Dim peptideId$()
            Dim compoundIds As String()
            Dim geneIDindex = cell.Genotype.centralDogmas _
                .Where(Function(cd)
                           Return Not cd.polypeptide.StringEmpty
                       End Function) _
                .GroupBy(Function(a) a.polypeptide) _
                .ToDictionary(Function(cd) cd.Key,
                              Function(cd)
                                  ' 20241115 some gene may translate identical sequence
                                  ' protein
                                  ' 有一部分基因的translation字段是空的，此时退回到多肽链编号，
                                  ' 否则这个复合物会因为找不到氨基酸组成而没有降解过程
                                  Return cd _
                                      .Select(Function(g) If(g.translation, g.polypeptide)) _
                                      .Where(Function(id) Not id.StringEmpty(, True)) _
                                      .Distinct _
                                      .ToArray
                              End Function)
            Dim proteinMatrix = cell.Genotype.ProteinMatrix _
                .GroupBy(Function(a) a.proteinID) _
                .ToDictionary(Function(r) r.Key,
                              Function(r)
                                  Return r.First
                              End Function)
            Dim composition As ProteinComposition
            Dim aaResidue As List(Of Variable)
            Dim compoundLigends As Variable()
            Dim geneIDSet As String()
            Dim flux As Channel
            Dim proteinComplex As Variable
            Dim proteinCplx = cell.Phenotype.proteins _
                .GroupBy(Function(p) DataHelper.GetProteinMatureId(p, cellular_id)) _
                .ToDictionary(Function(p) p.Key,
                              Function(p)
                                  Return p.ToArray
                              End Function)
            Dim proteinIDs = cell.Phenotype.proteins.Select(Function(p) p.ProteinID).Indexing
            Dim missingVec As New List(Of String)

            ' protein degradation to amino acids and lignds
            For Each complex As Channel In proteinMatures
                proteinComplex = complex.right.First(Function(c) CheckProteinComplexId(c, proteinIDs))
                proteinComplexId = MassTable.getSource(proteinComplex.mass.ID).source_id
                peptideId = proteinCplx(complex.ID).Select(Function(c) c.polypeptides).IteratesALL.ToArray
                compoundIds = proteinCplx(complex.ID).Select(Function(c) c.compounds).IteratesALL.ToArray
                compoundIds = peptideId.Where(Function(id) Not geneIDindex.ContainsKey(id)).JoinIterates(compoundIds).ToArray
                geneIDSet = peptideId _
                    .Where(Function(id)
                               ' one complex could be the component of another complex
                               ' so the component complex has no reference gene id
                               ' skip this component
                               Return geneIDindex.ContainsKey(id)
                           End Function) _
                    .Select(Function(id) geneIDindex(id)) _
                    .IteratesALL _
                    .ToArray

                Dim AAlist As New Dictionary(Of String, Integer)
                Dim visited As New HashSet(Of String)

                For Each geneId As String In geneIDSet
                    composition = proteinMatrix.TryGetValue(geneId)

                    If composition Is Nothing Then
                        Continue For
                    End If
                    ' 同一个氨基酸组成向量可能被多个基因编号引用，避免重复累加
                    If Not visited.Add(composition.proteinID) Then
                        Continue For
                    End If

                    For Each aa As NamedValue(Of Double) In composition
                        If aa.Value <= 0 Then
                            Continue For
                        End If

                        Dim aaName = loader.define.AminoAcid(aa.Name)

                        If Not AAlist.ContainsKey(aaName) Then
                            AAlist.Add(aaName, 0)
                        End If

                        AAlist(aaName) += aa.Value
                    Next
                Next

                aaResidue = AAlist _
                    .Select(Function(aa)
                                Return MassTable.variable(aa.Key, cellular_id, aa.Value)
                            End Function) _
                    .AsList
                compoundLigends = compoundIds _
                    .GroupBy(Function(c) c) _
                    .Select(Function(c) MassTable.variable(c.Key, cellular_id, c.Count)) _
                    .ToArray

                If aaResidue.IsNullOrEmpty Then
                    Call missingVec.Add(complex.ID)
                    Continue For
                End If

                ' 肽键的水解需要消耗等量的水分子
                Dim products As New List(Of Variable)
                Dim totalResidue As Double = AAlist.Values.Sum

                Call products.AddRange(aaResidue)
                Call products.AddRange(compoundLigends)

                If Not loader.define.Water.StringEmpty(, True) Then
                    Call products.Add(MassTable.variable(loader.define.Water, cellular_id, totalResidue))
                End If

                flux = New Channel(MassTable.variables({proteinComplexId}, 1, cell.CellularEnvironmentName), products) With {
                    .ID = $"{proteinComplexId}@{cell.CellularEnvironmentName}[Protein-Complex-Degradation]",
                    .forward = Controls.StaticControl(10),
                    .reverse = Controls.StaticControl(0),
                    .bounds = New Boundary With {
                        .forward = 1000,
                        .reverse = 0
                    },
                    .name = $"Protein degradation of {proteinComplexId} in cell {cellular_id}"
                }

                If flux.isBroken Then
                    Throw New InvalidDataException(String.Format(flux.Message, flux.ID))
                End If

                Call loader.fluxIndex(NameOf(Me.proteinDegradation)).Add(flux.ID)

                Yield flux
            Next

            If missingVec.Any Then
                Dim msg As String = $"missing protein composition for {missingVec.Count} complex: {missingVec.JoinBy(", ")}!"

                Call msg.warning
                Call msg.debug
            End If

            ' polypeptide degradation to amino acids
            For Each gene As CentralDogma In cell.Genotype.centralDogmas
                If gene.RNA.Value <> RNATypes.mRNA Then
                    Continue For
                End If
                If gene.polypeptide.StringEmpty(, True) Then
                    Continue For
                End If
                composition = GetComposition(gene, proteinMatrix)

                If composition Is Nothing Then
                    ' is component rna
                    Continue For
                End If
                If Not MassTable.Exists(gene.polypeptide, cell.CellularEnvironmentName) Then
                    Call MassTable.addNew(gene.polypeptide, MassRoles.polypeptide, cell.CellularEnvironmentName)
                End If

                If composition.IsBlank Then
                    Call $"missing protein composition vector for {gene.ToString}".warning
                    Continue For
                End If

                Dim residues As NamedValue(Of Double)() = composition.Where(Function(i) i.Value > 0).ToArray

                aaResidue = residues _
                        .Select(Function(aa)
                                    Dim aaName = loader.define.AminoAcid(aa.Name)
                                    Return MassTable.variable(aaName, cellular_id, aa.Value)
                                End Function) _
                        .AsList

                Dim products As New List(Of Variable)

                Call products.AddRange(aaResidue)

                ' 肽键的水解需要消耗等量的水分子
                If Not loader.define.Water.StringEmpty(, True) Then
                    Call products.Add(MassTable.variable(loader.define.Water, cellular_id, Aggregate aa In residues Into Sum(aa.Value)))
                End If

                flux = New Channel(MassTable.variables({gene.polypeptide}, 1, cell.CellularEnvironmentName), products) With {
                     .ID = $"{gene.polypeptide}@{cell.CellularEnvironmentName}[Polypeptide-Degradation]",
                     .forward = Controls.StaticControl(10),
                     .reverse = Controls.StaticControl(0),
                     .bounds = New Boundary With {
                         .forward = 1000,
                         .reverse = 0
                     },
                     .name = $"Polypeptide degradation of {gene.polypeptide} in cell {cellular_id}"
                }

                If flux.isBroken Then
                    Throw New InvalidDataException(String.Format(flux.Message, flux.ID))
                End If

                Call loader.fluxIndex("polypeptideDegradation").Add(flux.ID)

                Yield flux
            Next
        End Function

        Private Iterator Function RNADegradation(cell As CellularModule) As IEnumerable(Of Channel)
            Dim centralDogmas As CentralDogmaFluxLoader = loader.GetCentralDogmaFluxLoader
            Dim composition As RNAComposition
            Dim rnaMatrix = cell.Genotype.RNAMatrix _
                .GroupBy(Function(a) a.geneID) _
                .ToDictionary(Function(r) r.Key,
                              Function(r)
                                  Return r.First
                              End Function)
            Dim ntBase As Variable()
            Dim flux As Channel
            Dim cellular_id As String = cell.CellularEnvironmentName

            ' 20250711
            ' the code is the gene id list
            ' not rna id list
            ' will associate to the wrong object to degradation

            ' centralDogmas.componentRNA.AsList + centralDogmas.mRNA

            ' rna -> nt base
            For Each gene As CentralDogma In cell.Genotype.centralDogmas
                If Not rnaMatrix.ContainsKey(gene.geneID) Then
                    Continue For
                End If

                composition = rnaMatrix(gene.geneID)
                ntBase = composition _
                    .Where(Function(i) i.Value > 0) _
                    .Select(Function(base)
                                Dim baseName = loader.define.NucleicAcid(base.Name)
                                Return MassTable.variable(baseName, cellular_id, base.Value)
                            End Function) _
                    .ToArray

                Dim products As New List(Of Variable)

                Call products.AddRange(ntBase)

                ' 磷酸二酯键的水解需要消耗水分子，长度为n的RNA需要n-1个水分子
                If Not loader.define.Water.StringEmpty(, True) Then
                    Dim n As Double = composition.Where(Function(i) i.Value > 0).Sum(Function(i) i.Value)

                    Call products.Add(MassTable.variable(loader.define.Water, cellular_id, Math.Max(n - 1, 0)))
                End If

                ' 降解过程是不可逆的
                flux = New Channel(MassTable.variables({gene.RNAName}, 1, cell.CellularEnvironmentName), products) With {
                    .ID = $"{gene.RNAName}@{cell.CellularEnvironmentName}[RNA-Degradation]",
                    .forward = Controls.StaticControl(loader.dynamics.RNADegradationBaseline),
                    .reverse = Controls.StaticControl(0),
                    .bounds = New Boundary With {
                        .forward = loader.dynamics.RNADegradationCapacity,
                        .reverse = 0
                    },
                    .name = $"RNA degradation of {gene.RNAName} in cell {cellular_id}"
                }

                If flux.isBroken Then
                    Throw New InvalidDataException(String.Format(flux.Message, flux.ID))
                End If

                Call loader.fluxIndex(NameOf(Me.RNADegradation)).Add(flux.ID)

                Yield flux
            Next
        End Function

        Protected Overrides Function GetMassSet() As IEnumerable(Of String)
            Return pull
        End Function
    End Class
End Namespace
