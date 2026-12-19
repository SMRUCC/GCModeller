require(GCModeller);

imports "GenBank" from "seqtoolkit";
imports "GPR" from "annotationKit";

let pathway_maps = GCModeller::load_kegg_maps();
let reactions = GCModeller::kegg_reactions();
let compounds = GCModeller::kegg_compounds(TRUE, FALSE);

pathway_maps <- GPR::kegg_pathways(pathway_maps, reactions);

let genome = read_genetable("N:\GMNDesigner\Acetoin\models_test-20261219_predict\release\AP007281\gene_table.csv");
let default = GPR::options();
let gpr = GPR::new(default, genome, pathway_maps);
let result = gpr |> make_link();

writeLines(jsonlite::toJSON(result), con = "Z:/gpr-result.json");
write.csv(GPR::as_tabular(result), file = "Z:/gpr-result.csv");