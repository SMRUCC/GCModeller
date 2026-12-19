Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Assembly.KEGG.DBGET.bGetObject
Imports SMRUCC.genomics.Assembly.KEGG.WebServices.XML
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.GCModeller.CompilerServices
Imports SMRUCC.genomics.GCModeller.CompilerServices.GPRLink
Imports SMRUCC.genomics.MetabolicModel
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Internal.[Object]
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' R# API wrappers for the gene-protein-reaction (GPR) association workflow.
''' </summary>
''' <remarks>
''' This module exposes three operations: create a scoring parameter object with
''' <c>options</c>, construct a metabolic associator with <c>new</c>, and materialize
''' gene-to-reaction links with <c>make_link</c>.
''' </remarks>
<Package("GPR")>
Module GPR

    ''' <summary>
    ''' Reserved module entry point. No operation is performed by this procedure.
    ''' </summary>
    Sub Main()
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(GeneAssociation()), AddressOf score_table)
    End Sub

    <RGenericOverloads("as.data.frame")>
    Private Function score_table(result As GeneAssociation(), args As list, env As Environment) As dataframe
        Dim rows As New List(Of KeyValuePair(Of GeneAssociation, ScoredReaction))

        If result IsNot Nothing Then
            For Each gene As GeneAssociation In result
                If gene Is Nothing OrElse gene.Reactions Is Nothing Then Continue For

                For Each reaction As ScoredReaction In gene.Reactions.Values
                    If reaction Is Nothing Then Continue For
                    rows.Add(New KeyValuePair(Of GeneAssociation, ScoredReaction)(gene, reaction))
                Next
            Next
        End If

        Dim df As New dataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = rows _
                .Select(Function(row) $"{row.Key.GeneId}:{row.Value.Id}") _
                .ToArray
        }

        Call df.add("gene_id", From row In rows Select row.Key.GeneId)
        Call df.add("reaction_id", From row In rows Select row.Value.Id)
        Call df.add("score", From row In rows Select row.Value.Score)
        Call df.add("confidence", From row In rows Select row.Value.ConfidenceLevel)
        Call df.add("evidence", From row In rows Select row.Value.EvidenceSummary)
        Call df.add("unmapped", From row In rows Select row.Value.Unmapped)

        Return df
    End Function

    ''' <summary>
    ''' Creates a parameter object that carries all scoring weights, thresholds, and
    ''' limits used by the GPR association algorithm.
    ''' </summary>
    ''' <remarks>
    ''' Every argument is optional. Omitted arguments use the built-in defaults of
    ''' <c>GPRParameters</c>, so a no-argument call returns the standard default configuration.
    ''' </remarks>
    ''' <param name="DirectMatchScore">
    ''' Evidence weight assigned when a gene EC number directly matches a reaction EC number.
    ''' </param>
    ''' <param name="MaxOperonDistance">
    ''' Maximum allowed gene-index distance between two genes in the same operon.
    ''' </param>
    ''' <param name="MaxWindowSpan">
    ''' Number of genes inspected upstream and downstream in the physical-context sliding window.
    ''' </param>
    ''' <param name="MaxPhysicalDistance">
    ''' Maximum physical genomic distance within which genes may be treated as part of the same gene cluster.
    ''' </param>
    ''' <param name="SameStrandWeight">
    ''' Weight multiplier for contextual evidence from genes located on the same strand.
    ''' </param>
    ''' <param name="DiffStrandWeight">
    ''' Weight multiplier for contextual evidence from genes located on the opposite strand.
    ''' </param>
    ''' <param name="SameOperonBonus">
    ''' Relative bonus applied to context evidence when the supporting gene lies in the same operon.
    ''' </param>
    ''' <param name="BaseContextScore">
    ''' Base weight for evidence inferred from physical gene adjacency.
    ''' </param>
    ''' <param name="ComplexMaxDistance">
    ''' Maximum physical distance allowed between members of a putative enzyme complex.
    ''' </param>
    ''' <param name="MinComplexGenes">
    ''' Minimum number of genes required to form an enzyme complex.
    ''' </param>
    ''' <param name="BaseComplexScore">
    ''' Base weight for enzyme-complex evidence.
    ''' </param>
    ''' <param name="FusionBaseScore">
    ''' Base weight for fused-gene evidence.
    ''' </param>
    ''' <param name="FusionContinuityGain">
    ''' Amount added to fused-gene evidence as pathway continuity increases.
    ''' </param>
    ''' <param name="FusionMinECNumbers">
    ''' Minimum number of EC numbers required before fused-gene analysis is triggered.
    ''' </param>
    ''' <param name="PathwayCompletenessThreshold">
    ''' Minimum pathway coverage required before completeness evidence is produced.
    ''' </param>
    ''' <param name="PathwayCompletenessWeight">
    ''' Weight for pathway-completeness evidence.
    ''' </param>
    ''' <param name="MaxGapInPathway">
    ''' Maximum number of intervening reactions allowed when evaluating pathway continuity for fused genes.
    ''' </param>
    ''' <param name="ReactionContinuityWeight">
    ''' Weight for evidence based on reaction continuity.
    ''' </param>
    ''' <param name="CoexpressionThreshold">
    ''' Minimum correlation coefficient required to accept a coexpression relationship.
    ''' </param>
    ''' <param name="BaseCoexpressionScore">
    ''' Weight for coexpression evidence.
    ''' </param>
    ''' <param name="MaxCoexpressionPartners">
    ''' Maximum number of coexpressed partners considered per gene, preventing over-propagation of evidence.
    ''' </param>
    ''' <param name="BaseSyntenyScore">
    ''' Weight for conserved-synteny evidence.
    ''' </param>
    ''' <param name="SyntenyClusterSize">
    ''' Number of flanking genes included on each side when computing conserved-cluster similarity.
    ''' </param>
    ''' <param name="SyntenySimilarityThreshold">
    ''' Minimum similarity required to match a conserved gene cluster.
    ''' </param>
    ''' <param name="ConfidenceThreshold">
    ''' Minimum confidence for a predicted association to be retained in the output.
    ''' </param>
    ''' <param name="ScoreCap">
    ''' Upper bound applied to association scores.
    ''' </param>
    ''' <param name="CorroborationGain">
    ''' Bounded relative gain for each additional correlated piece of evidence of the same kind.
    ''' </param>
    ''' <param name="UnmappedScore">
    ''' Placeholder score used to flag EC numbers with no mapped reaction; it is not written to the association table.
    ''' </param>
    ''' <returns>A populated <c>GPRParameters</c> instance.</returns>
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

    ''' <summary>
    ''' Creates a metabolic associator from an annotated genome and a set of reference pathways.
    ''' </summary>
    ''' <param name="pars">
    ''' Scoring and filtering settings, typically obtained from <c>options</c>.
    ''' </param>
    ''' <param name="genome">
    ''' Raw vector of <c>GeneTable</c> annotations that is streamed into the associator.
    ''' </param>
    ''' <param name="pathways">
    ''' Raw vector of reference <c>Pathway</c> objects that is streamed into the associator.
    ''' </param>
    ''' <param name="env">
    ''' R# runtime environment used for input streaming and error reporting.
    ''' </param>
    ''' <returns>
    ''' A configured <c>MetabolicAssociator</c>, or the pipeline error object if either input stream cannot be read.
    ''' </returns>
    ''' <example>
    ''' require(GCModeller);
    ''' 
    ''' imports "GPR" from "annotationKit";
    ''' 
    ''' let default = GPR::options();
    ''' let gpr = GPR::new(default, genome, pathways);
    ''' let result = gpr |> make_link();
    ''' 
    ''' writeLines(jsonlite::toJSON(result), con = "gpr-result.json");
    ''' </example>
    <ExportAPI("new")>
    <RApiReturn(GetType(MetabolicAssociator))>
    Public Function createLinker(pars As GPRParameters,
                                 <RRawVectorArgument(GetType(GeneTable))> genome As Object,
                                 <RRawVectorArgument(GetType(GPRLink.Pathway))> pathways As Object,
                                 Optional env As Environment = Nothing) As Object

        Dim pullGenome As PipeIterator(Of GeneTable) = pipeline.Stream(Of GeneTable)(genome, env)
        Dim pullPathway As PipeIterator(Of GPRLink.Pathway) = pipeline.Stream(Of GPRLink.Pathway)(pathways, env)

        If pullGenome.isError Then
            Return pullGenome.getError
        ElseIf pullPathway.isError Then
            Return pullPathway.getError
        Else
            Return New MetabolicAssociator(pars, pullGenome, pullPathway)
        End If
    End Function

    ''' <summary>
    ''' Runs the GPR association pipeline and returns gene-to-reaction links.
    ''' </summary>
    ''' <param name="gpr">A configured metabolic associator.</param>
    ''' <returns>
    ''' An array of <c>GeneAssociation</c> objects containing the scored reactions for each gene.
    ''' The lazy result sequence is materialized into an array before it is returned to R#.
    ''' </returns>
    <ExportAPI("make_link")>
    <RApiReturn(GetType(GeneAssociation))>
    Public Function makeLink(gpr As MetabolicAssociator) As Object
        Return gpr.AssociateGenesToReactions.ToArray
    End Function

    <ExportAPI("as_tabular")>
    <RApiReturn(GetType(GPRScoreTable))>
    Public Function tabular(<RRawVectorArgument(GetType(GeneAssociation))> result As Object, Optional env As Environment = Nothing) As Object
        Dim pullResult As PipeIterator(Of GeneAssociation) = pipeline.Stream(Of GeneAssociation)(result, env)

        If pullResult.isError Then
            Return pullResult.getError
        Else
            Return GPRScoreTable.ExtractTable(pullResult).ToArray
        End If
    End Function

    <ExportAPI("kegg_pathways")>
    <RApiReturn(GetType(GPRLink.Pathway))>
    Public Function kegg_pathways(<RRawVectorArgument(GetType(Map))> maps As Object, <RRawVectorArgument(GetType(Reaction))> reactions As Object, Optional env As Environment = Nothing) As Object
        Dim pullMaps As PipeIterator(Of Map) = pipeline.Stream(Of Map)(maps, env)
        Dim pullFlux As PipeIterator(Of Reaction) = pipeline.Stream(Of Reaction)(reactions, env)

        If pullMaps.isError Then
            Return pullMaps.getError
        ElseIf pullFlux.isError Then
            Return pullFlux.getError
        Else
            Return GPRLink.Pathway _
                .FromKEGGPathways(pullMaps, pullFlux) _
                .Select(Function(p) New GPRLink.Pathway(p)) _
                .ToArray
        End If
    End Function

End Module
