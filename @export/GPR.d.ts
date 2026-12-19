// export R# package module type define for javascript/typescript language
//
//    imports "GPR" from "annotationKit";
//
// ref=annotationKit.GPR@annotationKit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * R# API wrappers for the gene-protein-reaction (GPR) association workflow.
 * 
 * > This module exposes three operations: create a scoring parameter object with
 * >  `options`, construct a metabolic associator with `new`, and materialize
 * >  gene-to-reaction links with `make_link`.
*/
declare namespace GPR {
   /**
     * @param env default value Is ``null``.
   */
   function as_tabular(result: any, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function kegg_pathways(maps: any, reactions: any, env?: object): object;
   /**
    * Runs the GPR association pipeline and returns gene-to-reaction links.
    * 
    * 
     * @param gpr A configured metabolic associator.
     * @return An array of `GeneAssociation` objects containing the scored reactions for each gene.
     *  The lazy result sequence is materialized into an array before it is returned to R#.
   */
   function make_link(gpr: object): object;
   /**
    * Creates a metabolic associator from an annotated genome and a set of reference pathways.
    * 
    * 
     * @param pars Scoring and filtering settings, typically obtained from `options`.
     * @param genome Raw vector of `GeneTable` annotations that is streamed into the associator.
     * @param pathways Raw vector of reference `Pathway` objects that is streamed into the associator.
     * @param env R# runtime environment used for input streaming and error reporting.
     * 
     * + default value Is ``null``.
     * @return A configured `MetabolicAssociator`, or the pipeline error object if either input stream cannot be read.
   */
   function new(pars: object, genome: any, pathways: any, env?: object): object;
   /**
    * Creates a parameter object that carries all scoring weights, thresholds, and
    *  limits used by the GPR association algorithm.
    * 
    * > Every argument is optional. Omitted arguments use the built-in defaults of
    * >  `GPRParameters`, so a no-argument call returns the standard default configuration.
    * 
     * @param DirectMatchScore Evidence weight assigned when a gene EC number directly matches a reaction EC number.
     * 
     * + default value Is ``0.9``.
     * @param MaxOperonDistance Maximum allowed gene-index distance between two genes in the same operon.
     * 
     * + default value Is ``500``.
     * @param MaxWindowSpan Number of genes inspected upstream and downstream in the physical-context sliding window.
     * 
     * + default value Is ``10``.
     * @param MaxPhysicalDistance Maximum physical genomic distance within which genes may be treated as part of the same gene cluster.
     * 
     * + default value Is ``15000``.
     * @param SameStrandWeight Weight multiplier for contextual evidence from genes located on the same strand.
     * 
     * + default value Is ``1``.
     * @param DiffStrandWeight Weight multiplier for contextual evidence from genes located on the opposite strand.
     * 
     * + default value Is ``0.3``.
     * @param SameOperonBonus Relative bonus applied to context evidence when the supporting gene lies in the same operon.
     * 
     * + default value Is ``0.3``.
     * @param BaseContextScore Base weight for evidence inferred from physical gene adjacency.
     * 
     * + default value Is ``0.5``.
     * @param ComplexMaxDistance Maximum physical distance allowed between members of a putative enzyme complex.
     * 
     * + default value Is ``1000``.
     * @param MinComplexGenes Minimum number of genes required to form an enzyme complex.
     * 
     * + default value Is ``2``.
     * @param BaseComplexScore Base weight for enzyme-complex evidence.
     * 
     * + default value Is ``0.4``.
     * @param FusionBaseScore Base weight for fused-gene evidence.
     * 
     * + default value Is ``0.3``.
     * @param FusionContinuityGain Amount added to fused-gene evidence as pathway continuity increases.
     * 
     * + default value Is ``0.5``.
     * @param FusionMinECNumbers Minimum number of EC numbers required before fused-gene analysis is triggered.
     * 
     * + default value Is ``2``.
     * @param PathwayCompletenessThreshold Minimum pathway coverage required before completeness evidence is produced.
     * 
     * + default value Is ``0.7``.
     * @param PathwayCompletenessWeight Weight for pathway-completeness evidence.
     * 
     * + default value Is ``0.45``.
     * @param MaxGapInPathway Maximum number of intervening reactions allowed when evaluating pathway continuity for fused genes.
     * 
     * + default value Is ``3``.
     * @param ReactionContinuityWeight Weight for evidence based on reaction continuity.
     * 
     * + default value Is ``0.35``.
     * @param CoexpressionThreshold Minimum correlation coefficient required to accept a coexpression relationship.
     * 
     * + default value Is ``0.7``.
     * @param BaseCoexpressionScore Weight for coexpression evidence.
     * 
     * + default value Is ``0.4``.
     * @param MaxCoexpressionPartners Maximum number of coexpressed partners considered per gene, preventing over-propagation of evidence.
     * 
     * + default value Is ``10``.
     * @param BaseSyntenyScore Weight for conserved-synteny evidence.
     * 
     * + default value Is ``0.6``.
     * @param SyntenyClusterSize Number of flanking genes included on each side when computing conserved-cluster similarity.
     * 
     * + default value Is ``5``.
     * @param SyntenySimilarityThreshold Minimum similarity required to match a conserved gene cluster.
     * 
     * + default value Is ``0.7``.
     * @param ConfidenceThreshold Minimum confidence for a predicted association to be retained in the output.
     * 
     * + default value Is ``0.3``.
     * @param ScoreCap Upper bound applied to association scores.
     * 
     * + default value Is ``1``.
     * @param CorroborationGain Bounded relative gain for each additional correlated piece of evidence of the same kind.
     * 
     * + default value Is ``0.1``.
     * @param UnmappedScore Placeholder score used to flag EC numbers with no mapped reaction; it is not written to the association table.
     * 
     * + default value Is ``0.2``.
     * @return A populated `GPRParameters` instance.
   */
   function options(DirectMatchScore?: number, MaxOperonDistance?: object, MaxWindowSpan?: object, MaxPhysicalDistance?: object, SameStrandWeight?: number, DiffStrandWeight?: number, SameOperonBonus?: number, BaseContextScore?: number, ComplexMaxDistance?: object, MinComplexGenes?: object, BaseComplexScore?: number, FusionBaseScore?: number, FusionContinuityGain?: number, FusionMinECNumbers?: object, PathwayCompletenessThreshold?: number, PathwayCompletenessWeight?: number, MaxGapInPathway?: object, ReactionContinuityWeight?: number, CoexpressionThreshold?: number, BaseCoexpressionScore?: number, MaxCoexpressionPartners?: object, BaseSyntenyScore?: number, SyntenyClusterSize?: object, SyntenySimilarityThreshold?: number, ConfidenceThreshold?: number, ScoreCap?: number, CorroborationGain?: number, UnmappedScore?: number): object;
}
