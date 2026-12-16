# ============================================================
# LightKcat training script
#
# 目的：
#   1) 在 fold 0 留出集上训练用于对比评测的模型；
#   2) 使用全部数据训练用于部署的模型。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\kcat_light_train.R" --attach "G:\GCModeller" --debug=none
#
# 输出：
#   test/kcat_light_fold0/        fold 0 留出模型
#   test/kcat_light_model/        全量部署模型
#   test/kcat_light_train_report.csv
# ============================================================

imports "kcat_light" from "molecular_kit";
imports "DebugAudit" from "devkit";

let data_dir = "G:/GCModeller/src/GCModeller/analysis/ProteinTools/datasets";
let fold0_model = "G:/GCModeller/test/kcat_light_fold0";
let full_model = "G:/GCModeller/test/kcat_light_model";
let report_csv = "G:/GCModeller/test/kcat_light_train_report.csv";
let report_json = "G:/GCModeller/test/kcat_light_train_report.json";
let rounds = 80;
let max_depth = 4;

DebugAudit::reset();

print("[STEP] 1/2 train fold-0 hold-out model");
let fold0_report = kcat_light::kcat_light_train(
    data_dir, fold0_model, fold = 0, rounds = rounds, max_depth = max_depth,
    feature_profile = "rich", ensemble = 3, derive_activity = TRUE, seed = 42);
print(fold0_report);
write.csv(fold0_report, "G:/GCModeller/test/kcat_light_fold0_report.csv", row_names = FALSE);
let ok_fold0 = nrow(fold0_report) == 3;
DebugAudit::check(ok_fold0, "fold-0 training should produce three target rows");
if (!ok_fold0) { stop("[FAIL] fold-0 training did not produce three target rows"); }

print("[STEP] 2/2 train full-data deployment model");
let full_report = kcat_light::kcat_light_train(
    data_dir, full_model, fold = -1, rounds = rounds, max_depth = max_depth,
    feature_profile = "rich", ensemble = 3, derive_activity = TRUE, seed = 42);
print(full_report);
write.csv(full_report, "G:/GCModeller/test/kcat_light_full_report.csv", row_names = FALSE);
let ok_full = nrow(full_report) == 3;
DebugAudit::check(ok_full, "full-data training should produce three target rows");
if (!ok_full) { stop("[FAIL] full-data training did not produce three target rows"); }

let summary = data.frame(
    stage = c("fold0", "fold0", "fold0", "full", "full", "full"),
    target = c("kcat", "km", "activity", "kcat", "km", "activity"),
    n = c(fold0_report$test[1], fold0_report$test[2], fold0_report$test[3],
          full_report$train[1], full_report$train[2], full_report$train[3]),
    rmse = c(fold0_report$rmse[1], fold0_report$rmse[2], fold0_report$rmse[3],
             full_report$train_rmse[1], full_report$train_rmse[2], full_report$train_rmse[3]),
    r2 = c(fold0_report$r2[1], fold0_report$r2[2], fold0_report$r2[3],
           full_report$train_r2[1], full_report$train_r2[2], full_report$train_r2[3]));
write.csv(summary, report_csv, row_names = FALSE);
DebugAudit::save_report(report_json);

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] LightKcat training script has audit failures");
}

print("[PASS] LightKcat training finished");
