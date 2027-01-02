# ============================================================
# EC number prediction pipeline - small dataset end-to-end test
#
# 目的：验证 enzyme 包中 ec_dataset_build / ec_train / ec_predict /
#       ec_evaluate / ec_save_model / ec_load_model / ec_roundtrip_drift
#       以及底层共享 trunk + 7 head CNN 的端到端训练、预测与持久化。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\src\workbench\R#\molecular_kit\test\ec_number_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：dotnet build "G:\GCModeller\src\R-sharp\R_system.NET5.slnx" -c Rsharp_app_release -p:Platform=x64
#       dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "enzyme" from "molecular_kit";
imports "DebugAudit" from "devkit";

let base = "G:/GCModeller/src/workbench/R#/molecular_kit/test/ec_number_small";
let positive = paste(base, "/positive.fasta", sep = "");
let negative = paste(base, "/negative.fasta", sep = "");
let modelDir = paste(base, "/model", sep = "");
let report = paste(base, "/ec_number_test.json", sep = "");
let lines = c("[EC number pipeline test]");

DebugAudit::reset();
print("[STEP] 1/6 build dataset");
let ds = ec_dataset_build(positive, negative_fasta = negative,
                          max_samples = 80, max_negatives = 20, window_max = 32);
DebugAudit::check(!is.null(ds), "dataset built");
lines = c(lines, "[PASS] step 1: ec_dataset_build");

print("[STEP] 2/6 train two-level model");
let training = ec_train(ds, epochs = 6, class_threshold = 0.10,
                        decode_threshold = 0.15, top_k = 2,
                        learning_rate = 0.01, solver = "adam");
let model = training$model;
let metrics = training$metrics;
print(metrics);
DebugAudit::check(length(metrics$metric) > 0, "metrics table is not empty");
DebugAudit::check(all(metrics$value >= 0), "metrics are non-negative");
lines = c(lines, "[PASS] step 2: ec_train + validation metrics");

print("[STEP] 3/6 predict fasta");
let pred = ec_predict(model, positive);
print(pred);
DebugAudit::check(length(pred$sequence_id) > 0, "prediction rows exist");
DebugAudit::check(all(pred$enzyme_class >= 0), "enzyme class labels are valid");
lines = c(lines, "[PASS] step 3: ec_predict");

print("[STEP] 4/6 save / load ONNX model and roundtrip drift");
let drift = ec_roundtrip_drift(model, positive, modelDir);
print(drift);
DebugAudit::are_equal(0, drift);
let onnxFile = paste(modelDir, "/cnn/cnn.onnx", sep = "");
DebugAudit::check(file.exists(onnxFile), "CNN saved as ONNX file");
let standaloneOnnx = paste(base, "/ec_cnn_export.onnx", sep = "");
ec_export_onnx(model, standaloneOnnx);
DebugAudit::check(file.exists(standaloneOnnx), "standalone ONNX export");
let reloaded = ec_load_model(modelDir);
let pred2 = ec_predict(reloaded, positive);
DebugAudit::check(all(pred$predicted_ec == pred2$predicted_ec), "reloaded predictions are identical");
lines = c(lines, "[PASS] step 4: ec_save_model / ec_load_model / ec_roundtrip_drift");

print("[STEP] 5/6 end-to-end evaluation and routing ablation");
let evalResult = ec_evaluate(model, positive, negative_fasta = negative, max_samples = 80);
print(evalResult$metrics);
print(evalResult$routing_confusion);
DebugAudit::check(length(evalResult$metrics$metric) > 0, "evaluation metrics exist");
lines = c(lines, "[PASS] step 5: ec_evaluate");

print("[STEP] 6/6 hard routing ablation");
let hardPred = ec_predict(model, positive, hard_routing = TRUE);
DebugAudit::check(length(hardPred$predicted_ec) == length(pred$predicted_ec), "hard routing handles all sequences");
lines = c(lines, "[PASS] step 6: hard routing ablation");

DebugAudit::save_report(report);
if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] EC number pipeline test has failures!");
}

lines = c(lines, "[PASS] all EC number pipeline tests passed");
writeLines(paste(lines, collapse = "\n"), con = paste(base, "/ec_number_test_report.txt", sep = ""));
print("[PASS] EC number pipeline test finished successfully");
