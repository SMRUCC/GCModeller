# ============================================================
# kcat 预测模型 —— 完整数据集训练与验证
#
# 与 kcat_dataset_test.R 的区别：sample_size = 0，即不做分层抽样，
# 使用 BRENDA + ChEBI + UniProt 过滤后得到的全部可用样本训练。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\kcat_full_dataset_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：dotnet build "G:\GCModeller\src\workbench\R#\molecular_kit\molecular_kit.vbproj" `
#           -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "enzyme" from "molecular_kit";
imports "DebugAudit" from "devkit";

let brenda_file = "F:/brenda/brenda_2026_1.json";
let chebi_file = "F:/brenda/chebi.obo";
let outdir = "G:/GCModeller/test/kcat_full_report";

# ChEBI 名称索引与 UniProt 序列缓存复用上一次运行的结果，避免重复解析 260MB obo 与重复下载
let chebi_cache = "G:/GCModeller/test/kcat_report/chebi-smiles.tsv";
let uniprot_dir = "G:/GCModeller/test/kcat_report/uniprot-cache";
let model_dir = "G:/GCModeller/test/kcat_full_report/model";
let report_file = "G:/GCModeller/test/kcat_full_report/kcat_full_dataset_test_report.txt";

DebugAudit::reset();

print("[STEP] 1/5 chebi compound index");

let chebi_index = enzyme::kcat_chebi_index(chebi_file, cache = chebi_cache);

print(chebi_index);

# ------------------------------------------------------------
# 2. 全量数据集构建
# ------------------------------------------------------------
print("[STEP] 2/5 build the FULL kcat dataset");

let dataset = enzyme::kcat_dataset_build(
    brenda = brenda_file,
    chebi = chebi_file,
    chebi_cache = chebi_cache,
    uniprot_cache = uniprot_dir,
    sample_size = 0,
    train_ratio = 0.75,
    brenda_take = 0,
    concurrency = 12,
    timeout_ms = 30000,
    grid = 20,
    epochs = 15,
    index = chebi_index
);

print(enzyme::kcat_dataset_statistics(dataset));

let train_frame = enzyme::kcat_dataset_frame(dataset, part = "train");
let test_frame = enzyme::kcat_dataset_frame(dataset, part = "test");

print(nrow(train_frame));
print(nrow(test_frame));

let ok1 = DebugAudit::test(nrow(train_frame) >= 1000, "full dataset training set has at least 1000 samples");
if (ok1 != TRUE) {
    stop("[FAIL] step 2: full training set is too small");
}

let ok2 = DebugAudit::test(nrow(test_frame) > 100, "full dataset test set is not empty");
if (ok2 != TRUE) {
    stop("[FAIL] step 2: full test set is too small");
}

let dataset_path = enzyme::kcat_dataset_export(dataset, outdir);

print(dataset_path);

let csv_table = read.csv(dataset_path);

print(ncol(csv_table));

let ok3 = DebugAudit::test(ncol(csv_table) == 10, "dataset csv has exactly the 10 KcatSample columns");
if (ok3 != TRUE) {
    stop("[FAIL] step 2: dataset csv column count mismatch");
}

DebugAudit::capture_as("full_train_rows", nrow(train_frame));
DebugAudit::capture_as("full_test_rows", nrow(test_frame));

# ------------------------------------------------------------
# 3. 全量训练
# ------------------------------------------------------------
print("[STEP] 3/5 train on the full dataset");

let result = enzyme::kcat_train(
    dataset,
    grid = 20,
    epochs = 15,
    min_class_samples = 1,
    epoch_sample_size = 1200,
    max_kernel_samples = 1200
);

print(enzyme::kcat_metrics(result, part = "train"));
print(enzyme::kcat_metrics(result, part = "test"));
print(enzyme::kcat_training_summary(result));

let test_metrics = enzyme::kcat_metrics(result, part = "test");

let ok4 = DebugAudit::test(nrow(test_metrics) >= 5, "test metrics cover regression, direction and EC targets");
if (ok4 != TRUE) {
    stop("[FAIL] step 3: test metrics table is incomplete");
}

DebugAudit::capture_as("full_test_metrics", test_metrics);

# ------------------------------------------------------------
# 4. 模型持久化往返
# ------------------------------------------------------------
print("[STEP] 4/5 model persistence round trip");

let model = enzyme::kcat_model(result);
let saved = enzyme::kcat_save_model(model, model_dir);

print(saved);

let drift = enzyme::kcat_roundtrip_drift(result, model_dir);

print(drift);

let ok5 = DebugAudit::test(drift < 1e-6, "model round trip reproduces identical predictions");
if (ok5 != TRUE) {
    stop("[FAIL] step 4: model round trip drift is too large");
}

# ------------------------------------------------------------
# 5. 报告
# ------------------------------------------------------------
print("[STEP] 5/5 reports");

print(DebugAudit::dump());

DebugAudit::save_report("G:/GCModeller/test/kcat_full_report/debug_audit_report.json");

let failures = DebugAudit::failure_count();

writeLines(
    c(
        "[PASS] full dataset kcat training finished",
        "[INFO] see G:/GCModeller/test/kcat_full_report for dataset, model and audit report"
    ),
    con = report_file
);

if (failures != 0) {
    stop("[FAIL] audit failures detected");
}

print("[PASS] all checks passed");
