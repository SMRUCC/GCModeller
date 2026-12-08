require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

let files = list.files("K:\cultral_medium\20261206\07_phenotypes\per_MAG", pattern = "*.json");

print(basename(files));

files = as.list(files, names = basename(files));

let strains_phenotype = lapply(tqdm(files), path => load_report(path));

# a key-value pair tuple of the reportjson clr object array
str(strains_phenotype);