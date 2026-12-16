# ============================================================
# LightKcat API test
#
# 目的：验证 kcat_light 包的核心 API
#   kcat_light_train / kcat_light_load / kcat_light_info /
#   kcat_light_predict / kcat_light_predict_table /
#   kinetic_predict(backend = "light") / kcat_light_metrics
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\kcat_light_api_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller\analysis\ProteinTools\CataPro\CataPro.vbproj" -c Rsharp_app_release -p:Platform=x64
#   dotnet build "G:\GCModeller\src\workbench\R#\molecular_kit\molecular_kit.vbproj" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "kcat_light" from "molecular_kit";
imports "DebugAudit" from "devkit";

let data_dir = "G:/GCModeller/src/GCModeller/analysis/ProteinTools/datasets";
let work = "G:/GCModeller/test/kcat_light_api_model";
let report_txt = "G:/GCModeller/test/kcat_light_api_report.txt";
let report_json = "G:/GCModeller/test/kcat_light_api_report.json";

DebugAudit::reset();

print("[STEP] 1/5 train a tiny LightKcat model");
let trained = kcat_light::kcat_light_train(data_dir, work, fold = 0, rounds = 2, max_depth = 3, seed = 42);
let ok_rows = nrow(trained) == 3;
DebugAudit::check(ok_rows, "training report should contain three targets");
if (!ok_rows) { stop("[FAIL] training report should contain three targets"); }
print(trained);

print("[STEP] 2/5 load and inspect");
let model = kcat_light::kcat_light_load(work);
let info = kcat_light::kcat_light_info(model);
let ok_info = nrow(info) == 3;
DebugAudit::check(ok_info, "loaded model should contain three target heads");
if (!ok_info) { stop("[FAIL] loaded model should contain three target heads"); }

print("[STEP] 3/5 predict and check CataProPredictionSet output");
let seqs = c("MTESPTTHHGAAPPDSVATPV", "MSSCQWSSFTRVSLSPF");
let smiles = c("CCO", "CCN");
let ids = c("seq1", "seq2");
let pred = kcat_light::kcat_light_predict(model, seqs, smiles, ids = ids);
print(pred);

print("[STEP] 4/5 table API and metrics");
let tbl = kcat_light::kcat_light_predict_table(model, seqs, smiles, ids = ids);
let ok_cols = ncol(tbl) == 5 && names(tbl)[1] == "fasta_id" && names(tbl)[3] == "kcat";
DebugAudit::check(ok_cols, "prediction table should keep CataPro column names");
if (!ok_cols) { stop("[FAIL] prediction table should keep CataPro column names"); }
let ok_len = nrow(tbl) == 2;
DebugAudit::check(ok_len, "prediction table rows should align with inputs");
if (!ok_len) { stop("[FAIL] prediction table rows should align with inputs"); }
let ok_ids = tbl$fasta_id[1] == "seq1" && tbl$fasta_id[2] == "seq2";
DebugAudit::check(ok_ids, "prediction IDs should be preserved");
if (!ok_ids) { stop("[FAIL] prediction IDs should be preserved"); }

let again = kcat_light::kcat_light_predict_table(kcat_light::kcat_light_load(work), seqs, smiles, ids = ids);
let ok_repro = all(tbl$kcat == again$kcat) && all(tbl$Km == again$Km) && all(tbl$kcat_over_Km == again$kcat_over_Km);
DebugAudit::check(ok_repro, "save/load prediction should be deterministic");
if (!ok_repro) { stop("[FAIL] save/load prediction should be deterministic"); }

let metrics = kcat_light::kcat_light_metrics(c(0.1, 0.2, 0.3), c(0.11, 0.19, 0.33));
let ok_metrics = nrow(metrics) == 1 && metrics$n[1] == 3;
DebugAudit::check(ok_metrics, "metrics API should compute one summary row");
if (!ok_metrics) { stop("[FAIL] metrics API should compute one summary row"); }

print("[STEP] 5/5 unified backend dispatcher");
let dispatched = kcat_light::kinetic_predict(seqs, smiles, backend = "light", model = model, ids = ids);
let ok_dispatch = nrow(dispatched) == 2 && all(dispatched$kcat == tbl$kcat);
DebugAudit::check(ok_dispatch, "light backend should match direct prediction");
if (!ok_dispatch) { stop("[FAIL] light backend should match direct prediction"); }

let failures = DebugAudit::failure_count();
DebugAudit::save_report(report_json);
print(DebugAudit::dump());

if (failures != 0) {
    stop("[FAIL] LightKcat API test has audit failures");
}

print("[PASS] LightKcat API test");
