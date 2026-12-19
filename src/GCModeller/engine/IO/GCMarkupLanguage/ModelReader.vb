Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.GCModeller.Assembly.GCMarkupLanguage.v2
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.WebJSON
Imports SMRUCC.genomics.MetabolicModel
Imports Reaction = SMRUCC.genomics.GCModeller.ModellingEngine.Model.WebJSON.Reaction

''' <summary>
''' Use the virtual cell model file as the data analysis repository
''' </summary>
Public Class ModelReader : Implements IDataRegistry

    ''' <summary>
    ''' use default parameters
    ''' </summary>
    Dim opt As New QueryOptions
    Dim pathways As MetabolicPathway()
    Dim enzymatic As Dictionary(Of String, Reaction)

    Sub New(vcell As VirtualCell)
        enzymatic = IndexECReaction(vcell)
    End Sub

    Private Function IndexECReaction(vcell As VirtualCell) As Dictionary(Of String, Reaction)

    End Function

    Public Function SetOptions(opt As QueryOptions) As IDataRegistry Implements IDataRegistry.SetOptions
        Me.opt = opt
        Return Me
    End Function

    Public Function GetMoleculeDataByID(id As UInteger) As Molecule Implements IDataRegistry.GetMoleculeDataByID
        Throw New NotImplementedException()
    End Function

    Public Function GetAssociatedReactions(enzyme As IEnzymeObject, Optional simple As Boolean = False) As Dictionary(Of String, Reaction) Implements IDataRegistry.GetAssociatedReactions
        Throw New NotImplementedException()
    End Function

    Public Function ExpandNetworkByCompound(registry_id As String) As Dictionary(Of String, Reaction) Implements IDataRegistry.ExpandNetworkByCompound
        Throw New NotImplementedException()
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Public Function GetPathways() As IEnumerable(Of MetabolicPathway) Implements IDataRegistry.GetPathways
        Return pathways.AsEnumerable
    End Function
End Class
