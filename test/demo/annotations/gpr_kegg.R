require(GCModeller);

imports "GenBank" from "seqtoolkit";
imports "GPR" from "annotationKit";

let pathway_maps = GCModeller::load_kegg_maps();
let reactions = GCModeller::kegg_reactions();
let compounds = GCModeller::kegg_compounds(TRUE, FALSE);

pathway_maps <- GPR::kegg_pathways(pathway_maps, reactions);

str(pathway_maps[1]);