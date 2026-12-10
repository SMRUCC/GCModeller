# ============================================================
# CataPro R# API test
#
# 目的：验证 molecular_kit 的 catapro 模块：
#   catapro_t5_load / catapro_t5_info / catapro_features /
#   catapro_feature_info / catapro_predict（官方 10 折）/
#   catapro_train（kcat/Km/activity）/
#   catapro_model_load / catapro_predict_trained
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\catapro_api_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\workbench\R#\molecular_kit\molecular_kit.vbproj" -c Rsharp_app_release -p:Platform=x64
#   dotnet build "G:\GCModeller\src\R-sharp\R_system.NET5.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "catapro" from "molecular_kit";
imports "DebugAudit" from "devkit";

let report = "G:/GCModeller/test/catapro_api_report.txt";
let work = "G:/GCModeller/test/catapro_api_work";
let lines = c("[CataPro API test]");

print("[STEP] 1/6 load T5 encoders");
let t5 = catapro::catapro_t5_load(
    "K:/prot_t5_xl_half_uniref50-enc",
    "K:/molt5-base-smiles2caption");

let t5info = catapro::catapro_t5_info(t5);
print(t5info);

if (nrow(t5info) != 2) {
    stop("[FAIL] t5 info should contain two encoder rows");
}
lines = c(lines, "[PASS] step 1: T5 encoders loaded");

print("[STEP] 2/6 compute 1959-d features");
let sequences = c("MTESPTTHHGAAPPDSVATPV", "MSSCQWSSFTRVSLSPF");
let smiles = c("CCO", "CCN");
let ids = c("seq1", "seq2");

let features = catapro::catapro_features(t5, sequences, smiles, ids = ids);
let info = catapro::catapro_feature_info(features);

print(info);
if (info$dimension != 1959) {
    stop("[FAIL] feature dimension should be 1959");
}
if (info$rows != 2) {
    stop("[FAIL] feature rows should be 2");
}
lines = c(lines, "[PASS] step 2: features 2 x 1959");

print("[STEP] 3/6 official model inference");
let models = "C:/Users/Administrator/Downloads/CataPro-master/models";
let official = catapro::catapro_official_load(models);
let officialPrediction = catapro::catapro_predict_official(official, features);

print(officialPrediction);
if (nrow(officialPrediction) != 2) {
    stop("[FAIL] official prediction should contain two rows");
}
lines = c(lines, "[PASS] step 3: official 10-fold inference");

print("[STEP] 4/6 train kcat/Km/activity heads");
let trained = catapro::catapro_train(
    features,
    kcat = c(-1.0, -0.5),
    km = c(0.2, 0.1),
    activity = c(-1.2, -0.6),
    output = work,
    epochs = 1,
    learningRate = 0.01,
    batchSize = 1,
    seed = 42);

lines = c(lines, "[PASS] step 4: trained three heads");

print("[STEP] 5/6 reload heads from disk");
let loaded = catapro::catapro_model_load(work);
let trainedPrediction = catapro::catapro_predict_trained(loaded, features);

print(trainedPrediction);
if (nrow(trainedPrediction) != 2) {
    stop("[FAIL] trained prediction should contain two rows");
}
lines = c(lines, "[PASS] step 5: model reload + inference");

print("[STEP] 6/6 direct sequence inference with trained heads");
let direct = catapro::catapro_predict_trained(
    loaded,
    catapro::catapro_features(t5, c("MTESPTTHHGAAPPDSVATPV"), c("CCO"), ids = c("tmp")));

print(direct);
if (nrow(direct) != 1) {
    stop("[FAIL] direct prediction should contain one row");
}
lines = c(lines, "[PASS] step 6: direct sequence prediction");

print("[STEP] 7/7 one-call official prediction");
let oneCall = catapro::catapro_predict(
    t5,
    c("MTESPTTHHGAAPPDSVATPV"),
    c("CCO"),
    models,
    ids = c("direct"));

print(oneCall);
if (nrow(oneCall) != 1) {
    stop("[FAIL] one-call prediction should contain one row");
}
lines = c(lines, "[PASS] step 7: one-call prediction");

DebugAudit::save_report("G:/GCModeller/test/catapro_api_report.json");

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] unexpected DebugAudit failures");
}

lines = c(lines, "[PASS] all checks passed");
writeLines(lines, con = report);
print("[PASS] all checks passed");
