Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.GCModeller.CompilerServices.GPRLink
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Internal.[Object]
Imports SMRUCC.Rsharp.Runtime.Interop

<Package("GPR")>
Module GPR

    Sub Main()

    End Sub

    <ExportAPI("options")>
    Public Function createOptions() As GPRParameters
        Return New GPRParameters
    End Function

    <ExportAPI("new")>
    <RApiReturn(GetType(MetabolicAssociator))>
    Public Function createLinker(pars As GPRParameters,
                                 <RRawVectorArgument(GetType(GeneTable))> genome As Object,
                                 <RRawVectorArgument(GetType(Pathway))> pathways As Object,
                                 Optional env As Environment = Nothing) As Object

        Dim pullGenome As PipeIterator(Of GeneTable) = pipeline.Stream(Of GeneTable)(genome, env)
        Dim pullPathway As PipeIterator(Of Pathway) = pipeline.Stream(Of Pathway)(pathways, env)

        If pullGenome.isError Then
            Return pullGenome.getError
        ElseIf pullPathway.isError Then
            Return pullPathway.getError
        Else
            Return New MetabolicAssociator(pars, pullGenome, pullPathway)
        End If
    End Function

    <ExportAPI("make_link")>
    <RApiReturn(GetType(GeneAssociation))>
    Public Function makeLink(gpr As MetabolicAssociator) As Object
        Return gpr.AssociateGenesToReactions.ToArray
    End Function

End Module
