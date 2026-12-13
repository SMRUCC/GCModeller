#Region "Microsoft.VisualBasic::8441d41378f1809b4c2603c6e9128c69, engine\BootstrapLoader\BootLoader\CentralDogma\CentralDogmaFluxLoader.vb"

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

    '   Total Lines: 267
    '    Code Lines: 187 (70.04%)
    ' Comment Lines: 39 (14.61%)
    '    - Xml Docs: 51.28%
    ' 
    '   Blank Lines: 41 (15.36%)
    '     File Size: 12.21 KB


    '     Class CentralDogmaFluxLoader
    ' 
    '         Properties: cellModel, componentRNA, mRNA, polypeptides
    ' 
    '         Constructor: (+1 Overloads) Sub New
    '         Function: CreateFlux, GetMassSet, ribosomeAssembly, SetupTranscriptMass, tRNAProcess
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.Language
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Serialization.JSON
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular.Process

Namespace ModelLoader

    ''' <summary>
    ''' 先构建一般性的中心法则过程
    ''' 在这里面包含所有类型的RNA转录
    ''' 以及蛋白序列的翻译
    ''' </summary>
    Public Class CentralDogmaFluxLoader : Inherits FluxLoader

#Region "降解的对象列表"

        Public ReadOnly Property mRNA As String()
        ''' <summary>
        ''' tRNA+rRNA+mics RNA
        ''' </summary>
        ''' <returns></returns>
        Public ReadOnly Property componentRNA As String()
        Public ReadOnly Property polypeptides As String()
#End Region

        ReadOnly pull As New List(Of String)

        Public ReadOnly Property cellModel As CellularModule
            Get
                Return cell
            End Get
        End Property

        Public Sub New(loader As Loader)
            Call MyBase.New(loader)

            Call loader.fluxIndex.Add(NameOf(tRNAProcess), New List(Of String))
            Call loader.fluxIndex.Add(NameOf(ribosomeAssembly), New List(Of String))
            Call loader.fluxIndex.Add("translation", New List(Of String))
            Call loader.fluxIndex.Add("transcription", New List(Of String))
        End Sub

        Friend ReadOnly charged_tRNA As New Dictionary(Of String, String)
        Friend ReadOnly uncharged_tRNA As New Dictionary(Of String, String)
        Friend ReadOnly charged_names As New Dictionary(Of String, String)

        Shared ReadOnly aaIndex As Dictionary(Of String, String) = SequenceModel.Polypeptides.Abbreviate

        ''' <summary>
        ''' tRNA charge process
        ''' </summary>
        ''' <returns></returns>
        Private Iterator Function tRNAProcess(cd As CentralDogma) As IEnumerable(Of Channel)
            Dim chargeName As String = "*" & cd.RNAName
            Dim AAKey As String = cd.RNA.Description.Replace("tRNA", "").Trim("-"c)
            Dim AA As String
            Dim cellular_id As String = cell.CellularEnvironmentName

            If aaIndex.ContainsKey(AAKey) Then
                AA = aaIndex(AAKey)
                ' 20250731 patched for the biocyc met-tRNA object
            ElseIf AAKey = "initiation-trnamet" Then
                AAKey = "Met"
                AA = aaIndex(AAKey)
            ElseIf AAKey.TextEquals("other") Then
                ' unknown amino acid type
                ' not treated as tRNA
                Return
            Else
                Throw New MissingPrimaryKeyException($"missing the amino acid mapping of '{AAKey}'!")
            End If

            ' tRNA基因会存在多个拷贝
            ' 但是实际的反应只需要一个就好了，在这里跳过已经重复出现的tRNA拷贝
            If charged_tRNA.ContainsKey(AA) Then
                Return
            Else
                charged_tRNA.Add(AA, chargeName)
                uncharged_tRNA.Add(AA, cd.RNAName)
                MassTable.addNew(chargeName, MassRoles.tRNA, cellular_id)
            End If

            ' 氨酰-tRNA合成酶催化的负载反应是：
            ' tRNA + 氨基酸 + ATP = 氨酰-tRNA + AMP + PPi
            ' 释放的是AMP以及焦磷酸，而不是ADP，所以在这里不能使用ADP
            Dim amp As String = If(loader.define.AMP, loader.define.ADP)
            Dim left As Variable() = {
                MassTable.variable(cd.RNAName, cellular_id),
                MassTable.variable(loader.define.ATP, cellular_id),
                MassTable.variable(loader.define.AminoAcid(AA), cellular_id)
            }
            Dim right As Variable() = {
                MassTable.variable(chargeName, cellular_id),
                MassTable.variable(amp, cellular_id),
                MassTable.variable(loader.define.PPI, cellular_id)
            }
            Dim flux As New Channel(left, right) With {
               .ID = $"{cd.RNAName}@{cellular_id}[tRNA-Charge]",
               .bounds = New Boundary() With {
                   .forward = loader.dynamics.tRNAChargeCapacity
               },
               .reverse = Controls.StaticControl(0),
               .forward = Controls.StaticControl(loader.dynamics.tRNAChargeBaseline),
               .name = $"tRNA charge of {cd.RNAName} in cell {cellular_id}"
            }

            If flux.isBroken Then
                Throw New InvalidDataException(String.Format(flux.Message, flux.ID))
            End If

            loader.fluxIndex(NameOf(Me.tRNAProcess)).Add(flux.ID)

            Yield flux
        End Function

        ''' <summary>
        ''' is a reversiable process
        ''' </summary>
        ''' <returns></returns>
        ''' <remarks>
        ''' https://stack.xieguigang.me/2025/modelling-virtualcell-translation-event/
        ''' </remarks>
        Private Iterator Function ribosomeAssembly(rRNA_genes As Dictionary(Of String, List(Of String))) As IEnumerable(Of Channel)
            Dim rba As New RibosomeAssembly(loader, rRNA_genes)

            For Each flux As Channel In rba.CreateFlux(cell)
                Call loader.fluxIndex(NameOf(Me.ribosomeAssembly)).Add(flux.ID)
                Yield flux
            Next
        End Function

        Private Iterator Function SetupTranscriptMass(rRNA As Dictionary(Of String, List(Of String))) As IEnumerable(Of Channel)
            Dim cellular_id As String = cell.CellularEnvironmentName
            Dim mRNA As New List(Of String)
            Dim componentRNA As New List(Of String)
            Dim proteinList As New Dictionary(Of String, String)
            Dim proteinComplex As Dictionary(Of String, String) = loader.massLoader.proteinComplex
            Dim tRNA As New Dictionary(Of String, List(Of String))

            Call VBDebugger.WaitOutput()
            Call VBDebugger.EchoLine("initialize of the mass environment for central dogma")

            Dim RNAList As NamedValue(Of RNATypes)() = cell.Genotype.centralDogmas _
                .Select(Function(c) c.RNA) _
                .ToArray

            For Each cd As CentralDogma In TqdmWrapper.Wrap(cell.Genotype.centralDogmas, wrap_console:=App.EnableTqdm)
                If cd.isChargedtRNA Then
                    charged_names($"*tRNA{cd.RNA.Description.Replace("charged", "")}") = cd.RNAName
                End If
            Next

            Dim bar As Tqdm.ProgressBar = Nothing
            Dim duplicatedGenes As New List(Of String)

            ' 在这里分开两个循环来完成构建
            ' 第一步需要一次性的将所有的元素对象都加入到mass table之中
            ' 否则在构建的过程中会出现很多的key not found 的错误
            For Each cd As CentralDogma In TqdmWrapper.Wrap(cell.Genotype.centralDogmas, bar:=bar, wrap_console:=App.EnableTqdm)
                ' if the gene template mass value is set to ZERO
                ' that means no transcription activity that it will be
                ' A deletion mutation was created
                Call MassTable.addNew($"[{cd.geneID}]", MassRoles.gene, cellular_id)

                If Not cd.polypeptide Is Nothing Then
                    Call MassTable.addNew("*" & cd.polypeptide, MassRoles.polypeptide, cellular_id)
                    Call mRNA.Add(cd.geneID)

                    If proteinList.ContainsKey(cd.geneID) Then
                        Call duplicatedGenes.Add(cd.geneID)
                        ' the translated polypeptide is a protein
                    ElseIf proteinComplex.ContainsKey(cd.polypeptide) Then
                        Call proteinList.Add(cd.geneID, proteinComplex(cd.polypeptide))
                    Else
                        ' the translated polypeptide is one of the components of a protein complex
                        If loader.massLoader.peptideToProteinComplex.ContainsKey(cd.polypeptide) Then
                            ' has already been used as one of the components of a protein complex
                            ' skip this peptide
                            ' do nothing
                        Else
                            Throw New MissingPrimaryKeyException($"missing protein link for polypeptide: {cd.polypeptide}, source gene id: {cd.geneID}")
                        End If
                    End If

                    Call MassTable.addNew(cd.RNAName, MassRoles.mRNA, cellular_id)
                Else
                    Call componentRNA.Add(cd.geneID)

                    If Not cd.RNA.Description.StringEmpty Then
                        Select Case cd.RNA.Value
                            Case RNATypes.ribosomalRNA
                                If Not rRNA.ContainsKey(cd.RNA.Description) Then
                                    rRNA.Add(cd.RNA.Description, New List(Of String))
                                End If

                                rRNA(cd.RNA.Description).Add(cd.RNA.Name)
                                MassTable.addNew(cd.RNA.Name, MassRoles.rRNA, cellular_id)
                                MassTable.addNew(cd.RNAName, MassRoles.rRNA, cellular_id)
                            Case RNATypes.tRNA
                                If Not cd.isChargedtRNA Then
                                    If Not tRNA.ContainsKey(cd.RNA.Description) Then
                                        tRNA.Add(cd.RNA.Description, New List(Of String))
                                    End If

                                    tRNA(cd.RNA.Description).Add(cd.RNAName)
                                    MassTable.addNew(cd.RNAName, MassRoles.tRNA, cellular_id)

                                    For Each proc As Channel In tRNAProcess(cd)
                                        Yield proc
                                    Next
                                End If
                            Case Else
                                ' add RNA molecule to mass table
                                Call MassTable.addNew(cd.RNAName, MassRoles.RNA, cellular_id)
                        End Select
                    Else
                        ' add RNA molecule to mass table
                        Call MassTable.addNew(cd.RNAName, MassRoles.RNA, cellular_id)
                    End If
                End If
            Next

            If duplicatedGenes.Any Then
                Dim uniq = duplicatedGenes.Distinct.ToArray
                Dim warn = $"found {uniq.Length} duplicated gene models: {uniq.JoinBy(", ")}!"

                Call warn.warning
                Call warn.debug
            End If
        End Function

        Protected Overrides Iterator Function CreateFlux() As IEnumerable(Of Channel)
            Dim rRNA As New Dictionary(Of String, List(Of String))
            Dim transcription As New TranscriptionEvents(Me)

            For Each flux As Channel In SetupTranscriptMass(rRNA)
                Yield flux
            Next

            If rRNA.IsNullOrEmpty Then
                ' do nothing 
                Call "missing the rRNA components, the ribosome assembly process will be skipped!".warning
            Else
                ' 细菌核糖体由16S(30S)以及23S+5S(50S)所构成，但是不同来源的模型
                ' 可能会缺失其中的某一个rRNA，在这里只做告警而不中断整个模型的加载
                If rRNA.Count <> 3 Then
                    Call $"expecting 3 rRNA components (16S/23S/5S) but found {rRNA.Count}: {rRNA.Keys.ToArray.GetJson}".warning
                End If

                For Each flux As Channel In ribosomeAssembly(rRNA)
                    Yield flux
                Next
            End If

            Call VBDebugger.EchoLine("build biological process for central dogmas...")

            For Each [event] As Channel In transcription.GetEvents
                Yield [event]
            Next

            _mRNA = mRNA
            _componentRNA = componentRNA
            _polypeptides = transcription.polypeptides
        End Function

        Protected Overrides Function GetMassSet() As IEnumerable(Of String)
            Return pull
        End Function
    End Class
End Namespace
