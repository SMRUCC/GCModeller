# ============================================================
# kcat 训练数据集流水线 R# 脚本测试
#
# 被测 API：molecular_kit 包 enzyme 命名空间
#   kcat_chebi_index / kcat_chebi_smiles
#   kcat_brenda_measurements
#   kcat_dataset_build / kcat_dataset_frame / kcat_dataset_statistics / kcat_dataset_export
#   kcat_train / kcat_metrics / kcat_training_summary
#   kcat_model / kcat_save_model / kcat_load_model / kcat_roundtrip_drift / kcat_predict
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\kcat_dataset_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：dotnet build "G:\GCModeller\src\workbench\R#\molecular_kit\molecular_kit.vbproj" `
#           -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "enzyme" from "molecular_kit";
imports "DebugAudit" from "devkit";

let brenda_file = "F:/brenda/brenda_2026_1.json";
let chebi_file = "F:/brenda/chebi.obo";
let outdir = "G:/GCModeller/test/kcat_report";
let chebi_cache = "G:/GCModeller/test/kcat_report/chebi-smiles.tsv";
let uniprot_dir = "G:/GCModeller/test/kcat_report/uniprot-cache";
let model_dir = "G:/GCModeller/test/kcat_report/model";
let report_file = "G:/GCModeller/test/kcat_report/kcat_dataset_test_report.txt";

DebugAudit::reset();

# ------------------------------------------------------------
# 1. ChEBI 名称到 SMILES 索引
# ------------------------------------------------------------
print("[STEP] 1/5 chebi compound index");

let chebi_index = enzyme::kcat_chebi_index(chebi_file, cache = chebi_cache);

print(chebi_index);

let probes = enzyme::kcat_chebi_smiles(chebi_index, c("ethanol", "pyruvate", "NAD+", "acetaldehyde", "oxygen"));

print(probes);

let ok1 = DebugAudit::test(length(probes) == 5, "chebi smiles lookup returns one value per name");
if (ok1 != TRUE) {
    stop("[FAIL] step 1: chebi smiles lookup length mismatch");
}

let index_text = DebugAudit::value_text(chebi_index);

let ok2 = DebugAudit::test(index_text != "", "chebi index object is created");
if (ok2 != TRUE) {
    stop("[FAIL] step 1: chebi index is empty");
}

# ------------------------------------------------------------
# 2. BRENDA 测量表
# ------------------------------------------------------------
print("[STEP] 2/5 brenda measurements");

let measurements = enzyme::kcat_brenda_measurements(brenda_file, take = 60);

print(nrow(measurements));

let ok3 = DebugAudit::test(nrow(measurements) > 0, "brenda measurement table has rows");
if (ok3 != TRUE) {
    stop("[FAIL] step 2: brenda measurement table is empty");
}

# ------------------------------------------------------------
# 3. 数据集构建与导出
# ------------------------------------------------------------
print("[STEP] 3/5 build kcat dataset");

let dataset = enzyme::kcat_dataset_build(
    brenda = brenda_file,
    chebi = chebi_file,
    chebi_cache = chebi_cache,
    uniprot_cache = uniprot_dir,
    sample_size = 300,
    train_ratio = 0.75,
    brenda_take = 0,
    concurrency = 8,
    timeout_ms = 20000,
    grid = 20,
    epochs = 15,
    index = chebi_index
);

print(enzyme::kcat_dataset_statistics(dataset));

let train_frame = enzyme::kcat_dataset_frame(dataset, part = "train");
let test_frame = enzyme::kcat_dataset_frame(dataset, part = "test");

print(nrow(train_frame));
print(nrow(test_frame));

let ok4 = DebugAudit::test(nrow(train_frame) >= 32, "training set has at least 32 samples");
if (ok4 != TRUE) {
    stop("[FAIL] step 3: training set is too small");
}

let ok5 = DebugAudit::test(nrow(test_frame) > 0, "test set is not empty");
if (ok5 != TRUE) {
    stop("[FAIL] step 3: test set is empty");
}

let dataset_path = enzyme::kcat_dataset_export(dataset, outdir);

print(dataset_path);

DebugAudit::capture_as("dataset_rows", nrow(enzyme::kcat_dataset_frame(dataset)));

let csv_table = read.csv(dataset_path);

print(ncol(csv_table));

let ok10 = DebugAudit::test(ncol(csv_table) == 10, "dataset csv has exactly the 10 KcatSample columns");
if (ok10 != TRUE) {
    stop("[FAIL] step 3: dataset csv column count mismatch");
}

# ------------------------------------------------------------
# 4. 训练与验证
# ------------------------------------------------------------
print("[STEP] 4/5 train the kcat model");

let result = enzyme::kcat_train(dataset, grid = 20, epochs = 15, min_class_samples = 1);

print(enzyme::kcat_metrics(result, part = "train"));
print(enzyme::kcat_metrics(result, part = "test"));
print(enzyme::kcat_training_summary(result));

let test_metrics = enzyme::kcat_metrics(result, part = "test");

let ok6 = DebugAudit::test(nrow(test_metrics) >= 5, "test metrics cover regression, direction and EC targets");
if (ok6 != TRUE) {
    stop("[FAIL] step 4: test metrics table is incomplete");
}

DebugAudit::capture_as("test_metrics", test_metrics);

# ------------------------------------------------------------
# 5. 模型持久化往返与预测
# ------------------------------------------------------------
print("[STEP] 5/5 model persistence and prediction");

let model = enzyme::kcat_model(result);
let saved = enzyme::kcat_save_model(model, model_dir);

print(saved);

let drift = enzyme::kcat_roundtrip_drift(result, model_dir);

print(drift);

let ok7 = DebugAudit::test(drift < 1e-6, "model round trip reproduces identical predictions");
if (ok7 != TRUE) {
    stop("[FAIL] step 5: model round trip drift is too large");
}

let reloaded = enzyme::kcat_load_model(model_dir);

let prediction = enzyme::kcat_predict(
    reloaded,
    "MKTAYIAKQRQISFVKSHFSRQDILDLWIYHTQGYFP",
    "CCO",
    "CC=O"
);

print(prediction);

let ok8 = DebugAudit::test(nrow(prediction) == 1, "prediction returns a single row");
if (ok8 != TRUE) {
    stop("[FAIL] step 5: prediction row count is not 1");
}

let ok9 = DebugAudit::test(all(prediction$kcat > 0), "predicted kcat is positive");
if (ok9 != TRUE) {
    stop("[FAIL] step 5: predicted kcat is not positive");
}

# ------------------------------------------------------------
# 6. 报告
# ------------------------------------------------------------
print(DebugAudit::dump());

DebugAudit::save_report("G:/GCModeller/test/kcat_report/debug_audit_report.json");

let failures = DebugAudit::failure_count();

writeLines(
    c(
        "[PASS] kcat dataset pipeline test finished",
        "[INFO] see G:/GCModeller/test/kcat_report for dataset, model and audit report"
    ),
    con = report_file
);

if (failures != 0) {
    stop("[FAIL] audit failures detected");
}

print("[PASS] all checks passed");
