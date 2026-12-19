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
    Public Function createOptions(Optional DirectMatchScore As Double = 0.9,
                                  Optional MaxOperonDistance As Integer = 500,
                                  Optional MaxWindowSpan As Integer = 10,
                                  Optional MaxPhysicalDistance As Integer = 15000,
                                  Optional SameStrandWeight As Double = 1.0,
                                  Optional DiffStrandWeight As Double = 0.3,
                                  Optional SameOperonBonus As Double = 0.3,
                                  Optional BaseContextScore As Double = 0.5,
                                  Optional ComplexMaxDistance As Integer = 1000,
                                  Optional MinComplexGenes As Integer = 2,
                                  Optional BaseComplexScore As Double = 0.4,
                                  Optional FusionBaseScore As Double = 0.3,
                                  Optional FusionContinuityGain As Double = 0.5,
                                  Optional FusionMinECNumbers As Integer = 2,
                                  Optional PathwayCompletenessThreshold As Double = 0.7,
                                  Optional PathwayCompletenessWeight As Double = 0.45,
                                  Optional MaxGapInPathway As Integer = 3,
                                  Optional ReactionContinuityWeight As Double = 0.35,
                                  Optional CoexpressionThreshold As Double = 0.7,
                                  Optional BaseCoexpressionScore As Double = 0.4,
                                  Optional MaxCoexpressionPartners As Integer = 10,
                                  Optional BaseSyntenyScore As Double = 0.6,
                                  Optional SyntenyClusterSize As Integer = 5,
                                  Optional SyntenySimilarityThreshold As Double = 0.7,
                                  Optional ConfidenceThreshold As Double = 0.3,
                                  Optional ScoreCap As Double = 1.0,
                                  Optional CorroborationGain As Double = 0.1,
                                  Optional UnmappedScore As Double = 0.2) As GPRParameters

        Return New GPRParameters With {
            .DirectMatchScore = DirectMatchScore,
            .MaxOperonDistance = MaxOperonDistance,
            .MaxWindowSpan = MaxWindowSpan,
            .MaxPhysicalDistance = MaxPhysicalDistance,
            .SameStrandWeight = SameStrandWeight,
            .DiffStrandWeight = DiffStrandWeight,
            .SameOperonBonus = SameOperonBonus,
            .BaseContextScore = BaseContextScore,
            .ComplexMaxDistance = ComplexMaxDistance,
            .MinComplexGenes = MinComplexGenes,
            .BaseComplexScore = BaseComplexScore,
            .FusionBaseScore = FusionBaseScore,
            .FusionContinuityGain = FusionContinuityGain,
            .FusionMinECNumbers = FusionMinECNumbers,
            .PathwayCompletenessThreshold = PathwayCompletenessThreshold,
            .PathwayCompletenessWeight = PathwayCompletenessWeight,
            .MaxGapInPathway = MaxGapInPathway,
            .ReactionContinuityWeight = ReactionContinuityWeight,
            .CoexpressionThreshold = CoexpressionThreshold,
            .BaseCoexpressionScore = BaseCoexpressionScore,
            .MaxCoexpressionPartners = MaxCoexpressionPartners,
            .BaseSyntenyScore = BaseSyntenyScore,
            .SyntenyClusterSize = SyntenyClusterSize,
            .SyntenySimilarityThreshold = SyntenySimilarityThreshold,
            .ConfidenceThreshold = ConfidenceThreshold,
            .ScoreCap = ScoreCap,
            .CorroborationGain = CorroborationGain,
            .UnmappedScore = UnmappedScore
        }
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
