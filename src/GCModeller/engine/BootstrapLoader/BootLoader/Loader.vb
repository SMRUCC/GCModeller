#Region "Microsoft.VisualBasic::9255bfbe17cc3b5de2a2d32f5e5f1a78, engine\BootstrapLoader\BootLoader\Loader.vb"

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

'   Total Lines: 176
'    Code Lines: 120 (68.18%)
' Comment Lines: 25 (14.20%)
'    - Xml Docs: 80.00%
' 
'   Blank Lines: 31 (17.61%)
'     File Size: 7.36 KB


'     Class Loader
' 
'         Properties: isLoadded, massLoader, massTable, strict
' 
'         Constructor: (+1 Overloads) Sub New
'         Function: create, CreateEnvironment, GetCentralDogmaFluxLoader, GetFluxIndex, GetMetabolismNetworkLoader
'                   GetProteinMatureFluxLoader, GetTransmembraneLoader
' 
' 
' /********************************************************************************/

#End Region

Imports Microsoft.VisualBasic.Data.Trinity
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Definitions
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular

Namespace ModelLoader

    ''' <summary>
    ''' Module loader
    ''' </summary>
    Public Class Loader

        ''' <summary>
        ''' some necessary constant mapping of the id name
        ''' </summary>
        Friend ReadOnly define As Definition
        Friend ReadOnly dynamics As FluxBaseline

        Dim centralDogmaFluxLoader As CentralDogmaFluxLoader
        Dim proteinMatureFluxLoader As ProteinMatureFluxLoader
        Dim metabolismNetworkLoader As MetabolismNetworkLoader
        Dim transmembraneLoader As TransmembraneFluxLoader

        ReadOnly unitTest As Boolean = False

        ''' <summary>
        ''' This mass table object is generated automatically 
        ''' </summary>
        ''' <returns></returns>
        Public ReadOnly Property massTable As MassTable
        Public ReadOnly Property massLoader As MassLoader

        ''' <summary>
        ''' 通过GO注释解析得到的生命蛋白因子，例如RNA聚合酶以及核糖体蛋白
        ''' </summary>
        ''' <returns></returns>
        Public ReadOnly Property factors As CellularComponentResolver
            Get
                Return _factors
            End Get
        End Property

        Private _factors As CellularComponentResolver

        Protected Friend ReadOnly fluxIndex As New Dictionary(Of String, List(Of String))

        Public ReadOnly Property isLoadded As Boolean
            Get
                Return Not centralDogmaFluxLoader Is Nothing AndAlso
                       Not proteinMatureFluxLoader Is Nothing AndAlso
                       Not metabolismNetworkLoader Is Nothing
            End Get
        End Property

        Public Property strict As Boolean = False

        Sub New(define As Definition, dynamics As FluxBaseline,
                Optional unitTest As Boolean = False,
                Optional massTable As MassTable = Nothing)

            Me.unitTest = unitTest
            Me.define = define
            Me.dynamics = dynamics
            Me.massTable = massTable

            If Me.define Is Nothing Then
                Me.define = New Definition
            End If
        End Sub

        Public Function GetFluxIndex() As Dictionary(Of String, String())
            Return fluxIndex _
                .ToDictionary(Function(m) m.Key,
                              Function(t)
                                  Return t.Value.ToArray
                              End Function)
        End Function

        Public Function GetCentralDogmaFluxLoader() As CentralDogmaFluxLoader
            If centralDogmaFluxLoader Is Nothing Then
                centralDogmaFluxLoader = New CentralDogmaFluxLoader(Me)
            End If

            Return centralDogmaFluxLoader
        End Function

        Public Function GetProteinMatureFluxLoader() As ProteinMatureFluxLoader
            If proteinMatureFluxLoader Is Nothing Then
                proteinMatureFluxLoader = New ProteinMatureFluxLoader(Me)
            End If

            Return proteinMatureFluxLoader
        End Function

        Public Function GetMetabolismNetworkLoader() As MetabolismNetworkLoader
            If metabolismNetworkLoader Is Nothing Then
                metabolismNetworkLoader = New MetabolismNetworkLoader(Me)
            End If

            Return metabolismNetworkLoader
        End Function

        Public Function GetTransmembraneLoader() As TransmembraneFluxLoader
            If transmembraneLoader Is Nothing Then
                transmembraneLoader = New TransmembraneFluxLoader(Me)
            End If

            Return transmembraneLoader
        End Function

        ''' <summary>
        ''' Convert the virtual cell model as computational network model
        ''' </summary>
        ''' <param name="cell"></param>
        ''' <returns></returns>
        Public Function CreateEnvironment(cell As CellularModule) As (massTable As MassTable, processes As Channel())
            ' create the flux simulation environment
            If _massTable Is Nothing Then
                _massTable = New MassTable(cell.CellularEnvironmentName)
            End If

            ' create mass table index
            _massLoader = New MassLoader(Me)
            _massLoader.doMassLoadingOn(cell)

            ' 通过GO注释将细胞模型之中的蛋白质关联到动力学方程所需要的
            ' 生命蛋白因子之上(必须在mass loading之后完成，因为需要区室信息)
            _factors = New CellularComponentResolver(cell)

            If _factors.Unresolved.Any Then
                Dim msg As String = $"unable to resolve {_factors.Unresolved.Length} functional protein factor(s) by GO annotation: " &
                    _factors.Unresolved.Select(Function(f) $"{f.Name}={{{f.Value}}}").JoinBy("; ")

                Call msg.warning
                Call msg.debug
            End If

            If unitTest Then
                ' add required
                Dim massTable As MassTable = _massLoader.massTable

                For Each id As String In define.AsEnumerable
                    For Each compart_id As String In massTable.compartment_ids
                        If Not massTable.Exists(id, compart_id) Then
                            Call massTable.addNew(id, MassRoles.compound, compart_id)
                        End If
                    Next
                Next
            End If

            Return cell.DoCall(AddressOf create)
        End Function

        ''' <summary>
        ''' Create the flux network in the target cellular module
        ''' </summary>
        ''' <param name="cell"></param>
        ''' <returns></returns>
        Private Function create(cell As CellularModule) As (MassTable, Channel())
            Dim centralDogmas = cell.DoCall(AddressOf GetCentralDogmaFluxLoader().CreateFlux).AsList
            Dim proteinMatrues = cell.DoCall(AddressOf GetProteinMatureFluxLoader().CreateFlux).ToArray
            Dim metabolism = cell.DoCall(AddressOf GetMetabolismNetworkLoader().CreateFlux).ToArray
            Dim transmembrane = cell.DoCall(AddressOf GetTransmembraneLoader.CreateFlux).ToArray
            Dim degradationFluxLoader As New BioMoleculeDegradation(Me) With {
                .proteinMatures = proteinMatrues
            }
            Dim degradation = cell.DoCall(AddressOf degradationFluxLoader.CreateFlux).ToArray
            Dim processes As Channel() = centralDogmas + proteinMatrues + metabolism + degradation + transmembrane
            Dim broken As New List(Of String)

            For Each loader In New FluxLoader() {metabolismNetworkLoader, proteinMatureFluxLoader, centralDogmaFluxLoader, degradationFluxLoader, transmembraneLoader}
                For Each link_ref As String In loader.LinkingMassSet
                    ' check of the broken mass reference
                    If Not massTable.ExistsAllCompartment(link_ref) Then

                        If strict Then
                            Throw New InvalidProgramException($"found broken mass reference: {link_ref}")
                        Else
                            Call broken.Add(link_ref)
                            Call massTable.addNew(link_ref, MassRoles.compound, cell.CellularEnvironmentName)
                        End If
                    End If
                Next
            Next

            If broken.Any Then
                If redirectWarning() Then
                    Call $"found {broken.Count} broken mass reference: {broken.JoinBy(", ")}.".warning
                    Call $"found {broken.Count} broken mass reference: {broken.Concatenate(", ", max_number:=13)}.".debug
                Else
                    Call $"found {broken.Count} broken mass reference: {broken.Concatenate(", ", max_number:=13)}.".warning
                End If
            End If

            ' setup engine environment
            Return (massTable, processes)
        End Function
    End Class
End Namespace
