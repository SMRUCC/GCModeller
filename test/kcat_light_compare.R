# ============================================================
# LightKcat vs CataPro comparison
#
# 目的：
#   在相同的 fold 0 测试样本上对比 LightKcat 与 CataPro 官方 fold 0 子模型：
#   - 三个目标：kcat、Km、activity（均为 log10）
#   - 指标：RMSE、MAE、R2、Pearson、Spearman
#   - 耗时：端到端特征+预测总耗时和单样本耗时
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\kcat_light_compare.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   已运行 kcat_light_train.R 生成 test/kcat_light_fold0；
#   已放置官方 CataPro 模型和 T5 模型。
#   默认取 fold 0 前 32 条做可重复的快速评测；将 max_samples 设为 0 可评测完整 fold 0（CataPro T5 特征提取耗时很长）。
# ============================================================

imports "kcat_light" from "molecular_kit";
imports ["CataPro"] from "molecular_kit";
imports "DebugAudit" from "devkit";

let data_dir = "G:/GCModeller/src/GCModeller/analysis/ProteinTools/datasets";
let light_model = "G:/GCModeller/test/kcat_light_fold0";
let catapro_models = "N:/GMNDesigner/data/CataPro-master/opt/catapro/models";
let prot_t5 = "N:/GMNDesigner/data/CataPro-master/opt/t5/prot_t5_xl_half_uniref50-enc";
let molt5 = "N:/GMNDesigner/data/CataPro-master/opt/t5/molt5-base-smiles2caption";
let out_dir = "G:/GCModeller/test/kcat_light_compare";
let report_json = "G:/GCModeller/test/kcat_light_compare_report.json";
let fold = 0;
let max_samples = 32;

DebugAudit::reset();
dir.create(out_dir, recursive = TRUE);

print("[STEP] load LightKcat model, CataPro official models and T5");
let model = kcat_light::kcat_light_load(light_model);
let official = CataPro::catapro_official_load(catapro_models);
let t5 = CataPro::t5_load(prot_t5, molt5);

let targets = c("kcat", "km", "activity");
let n_vec = c(0, 0, 0);
let light_rmse = c(0.0, 0.0, 0.0);
let light_mae = c(0.0, 0.0, 0.0);
let light_r2 = c(0.0, 0.0, 0.0);
let cata_rmse = c(0.0, 0.0, 0.0);
let cata_mae = c(0.0, 0.0, 0.0);
let cata_r2 = c(0.0, 0.0, 0.0);
let light_total_ms = c(0.0, 0.0, 0.0);
let light_per_ms = c(0.0, 0.0, 0.0);
let cata_total_ms = c(0.0, 0.0, 0.0);
let cata_feature_ms = c(0.0, 0.0, 0.0);
let cata_predict_ms = c(0.0, 0.0, 0.0);
let cata_per_ms = c(0.0, 0.0, 0.0);
let idx = 1;

for (let target in targets) {
    print(paste("[TARGET]", target));

    let dataset = kcat_light::kcat_light_dataset(data_dir, target, fold = fold, max_samples = max_samples);
    let observations = dataset$label;

    let light = kcat_light::kcat_light_predict_timed(
        model, dataset$sequence, dataset$smiles, ids = dataset$id);
    let cata = kcat_light::kcat_light_catapro_timed(
        t5, official, dataset$sequence, dataset$smiles, ids = dataset$id, fold = fold);

    let col_index = 3;
    if (target == "km") { col_index = 4; }
    if (target == "activity") { col_index = 5; }

    let light_pred = light[, col_index];
    let cata_pred = cata[, col_index];

    let ok_rows = nrow(light) == nrow(dataset) && nrow(cata) == nrow(dataset);
    DebugAudit::check(ok_rows, paste("prediction row count matches dataset:", target));
    if (!ok_rows) { stop("[FAIL] prediction row count mismatch"); }

    let ok_finite = sum(is.na(light_pred)) == 0;
    DebugAudit::check(ok_finite, paste("LightKcat predictions are finite:", target));
    if (!ok_finite) { stop("[FAIL] LightKcat prediction contains NA"); }

    let lm = kcat_light::kcat_light_metrics(observations, light_pred);
    let cm = kcat_light::kcat_light_metrics(observations, cata_pred);

    n_vec[idx] = nrow(dataset);
    light_rmse[idx] = lm$rmse[1];
    light_mae[idx] = lm$mae[1];
    light_r2[idx] = lm$r2[1];
    cata_rmse[idx] = cm$rmse[1];
    cata_mae[idx] = cm$mae[1];
    cata_r2[idx] = cm$r2[1];
    light_total_ms[idx] = light$elapsed_ms[1];
    light_per_ms[idx] = light$per_sample_ms[1];
    cata_total_ms[idx] = cata$elapsed_ms[1];
    cata_feature_ms[idx] = cata$feature_ms[1];
    cata_predict_ms[idx] = cata$predict_ms[1];
    cata_per_ms[idx] = cata$per_sample_ms[1];

    let detail = data.frame(
        id = dataset$id,
        observed = observations,
        light = light_pred,
        catapro = cata_pred);
    write.csv(detail, paste0(out_dir, "/", target, "_predictions.csv"), row_names = FALSE);

    DebugAudit::mark(paste0("compare.", target), nrow(dataset));
    print(paste("[RESULT]", target, "n=", n_vec[idx],
                "light_rmse=", light_rmse[idx], "cata_rmse=", cata_rmse[idx]));
    idx = idx + 1;
}

let summary = data.frame(
    target = targets,
    n = n_vec,
    light_rmse = light_rmse,
    cata_rmse = cata_rmse,
    light_mae = light_mae,
    cata_mae = cata_mae,
    light_r2 = light_r2,
    cata_r2 = cata_r2,
    light_total_ms = light_total_ms,
    light_per_sample_ms = light_per_ms,
    cata_total_ms = cata_total_ms,
    cata_feature_ms = cata_feature_ms,
    cata_predict_ms = cata_predict_ms,
    cata_per_sample_ms = cata_per_ms,
    speedup = cata_total_ms / light_total_ms);

write.csv(summary, paste0(out_dir, "/summary.csv"), row_names = FALSE);
print(summary);
DebugAudit::save_report(report_json);

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] LightKcat comparison has audit failures");
}

print("[PASS] LightKcat vs CataPro comparison finished");
