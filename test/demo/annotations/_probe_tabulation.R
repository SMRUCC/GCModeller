# 临时探针：确认 traits 过滤 + TraitPrediction[] 的表格化路径
require(GCModeller);
imports "metaTraits" from "annotationKit";

let repo = "G:/cell-render/data/phypat+PGL";
let mags_dir = "K:/cultral_medium/20261206/03_pfam/per_MAG";
let traits3 = c("gram positive", "cell shape", "presence of motility");

print("[probe] 1/6 load models (lazy)");
let svm = load.trait_models(repo, lazy = TRUE, verbose = FALSE);
print("[probe] models loaded");

print("[probe] 2/6 make_predicts with traits filter");
let preds = make_predicts(svm, mags_dir, traits = traits3);
print(length(names(preds)));
print(names(preds)[1]);

print("[probe] 3/6 one genome");
let one = preds[["MAG_001"]];
print(length(one));
print(one);

print("[probe] 4/6 as.data.frame");
let df = as.data.frame(one);
print(nrow(df));
print(colnames(df));
print(rownames(df));
print(df[["predict"]]);

print("[probe] 5/6 rbind");
let df2 = as.data.frame(preds[["MAG_002"]]);
let both = rbind(df, df2);
print(nrow(both));

print("[probe] 6/6 toJSON");
let j = jsonlite::toJSON(one);
print(nchar(j));

print("[PASS] probe finished");
