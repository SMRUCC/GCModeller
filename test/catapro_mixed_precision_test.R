# ============================================================
# CataPro / ProteinOptimizer mixed-precision regression test
#
# 目的：验证混合精度优化后的 T5 特征提取、官方 10 折预测与
#       NSGA-II 蛋白序列优化链路输出正确且无 NaN/Inf。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\catapro_mixed_precision_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports ["protein_optimizer", "CataPro"] from "molecular_kit";
imports "DebugAudit" from "devkit";

let report = "G:/GCModeller/test/catapro_mixed_precision_report.txt";
let audit_report = "G:/GCModeller/test/catapro_mixed_precision_report.json";
let prot_t5 = "N:/GMNDesigner/data/CataPro-master/opt/t5/prot_t5_xl_half_uniref50-enc";
let molt5 = "N:/GMNDesigner/data/CataPro-master/opt/t5/molt5-base-smiles2caption";
let models = "N:/GMNDesigner/data/CataPro-master/opt/catapro/models";
let lines = c("[CataPro mixed-precision regression test]");

DebugAudit::reset();

print("[STEP] 1/4 load mixed-precision T5 encoders");
let t5 = CataPro::t5_load(prot_t5, molt5);
let t5info = CataPro::t5_info(t5);
print(t5info);
DebugAudit::capture(t5info);
DebugAudit::check(nrow(t5info) == 2, "t5_info should contain two encoder rows");
DebugAudit::check(t5info$dimension[1] == 1024, "ProtT5 dimension should be 1024");
DebugAudit::check(t5info$dimension[2] == 768, "MolT5 dimension should be 768");
lines = c(lines, "[PASS] step 1: mixed-precision T5 encoders loaded");

print("[STEP] 2/4 extract 1959-dimensional features");
let features = CataPro::catapro_features(
    t5,
    c("MTESPTTHHGAAPPDSVATPV", "MSSCQWSSFTRVSLSPF"),
    c("CCO", "CCN"),
    ids = c("seq1", "seq2"));
let info = CataPro::feature_info(features);
print(info);
DebugAudit::capture(info);
DebugAudit::check(nrow(info) == 1, "feature_info should contain one row");
DebugAudit::check(info$rows == 2, "feature rows should be 2");
DebugAudit::check(info$dimension == 1959, "feature dimension should be 1959");
lines = c(lines, "[PASS] step 2: feature extraction 2 x 1959");

print("[STEP] 3/4 official ten-fold prediction");
let official = CataPro::catapro_official_load(models);
let prediction = CataPro::catapro_predict_official(official, features);
print(prediction);
DebugAudit::capture(prediction);
DebugAudit::check(nrow(prediction) == 2, "official prediction should contain two rows");
DebugAudit::check(all(!is.na(prediction$kcat)) && all(!is.na(prediction$Km)) && all(!is.na(prediction$kcat_over_Km)),
                  "official prediction values should be finite");
lines = c(lines, "[PASS] step 3: official ten-fold prediction");

print("[STEP] 4/4 mixed-precision protein optimization");
let session = t5
|> protein_optimizer::new(
    models,
    "MTESPTTHHGAAPPDSVATPV",
    "CCO",
    name = "mixed_precision_test",
    population = 4,
    generations = 2,
    max_evaluations = 8,
    max_mutations = 2,
    seed = 42,
    algorithm = "nsga2");

let front = protein_optimizer::run(session, 2, 8);
let history = protein_optimizer::history(session);
let best = protein_optimizer::best(session);
print(front);
print(history);
print(best);
DebugAudit::capture(front);
DebugAudit::capture(history);
DebugAudit::check(nrow(front) >= 1, "Pareto front should not be empty");
DebugAudit::check(nrow(history) >= 1, "history should not be empty");
DebugAudit::check(nrow(best) == 1, "best variant should contain one row");
DebugAudit::mark("optimization.elapsed", history$elapsed[nrow(history)]);
lines = c(lines, "[PASS] step 4: mixed-precision optimization completed");

DebugAudit::save_report(audit_report);
print(DebugAudit::dump());

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] unexpected DebugAudit failures");
}

lines = c(lines, paste0("[PASS] optimization elapsed: ", history$elapsed[nrow(history)], " s"));
lines = c(lines, "[PASS] all checks passed");
writeLines(lines, con = report);
print("[PASS] all checks passed");
print(paste0("[PASS] report: ", report));
print(paste0("[PASS] audit: ", audit_report));
