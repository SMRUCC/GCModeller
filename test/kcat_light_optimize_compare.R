# ============================================================
# LightKcat vs CataPro 蛋白序列优化算法对比测试
#
# 模板：N:\GMNDesigner\data\CataPro-master\catapro_optimize.R
#
# 目的：
#   1) 使用相同的野生型序列、底物 SMILES、优化算法与预算分别运行：
#      - backend = "catapro"（ProtT5/MolT5 + 官方 CataPro 模型）
#      - backend = "light"  （LightKcat 轻量模型，不加载 T5）
#   2) 输出两套 Pareto front、best、history 和 status 表；
#   3) 用相同候选序列对比两个评分后端的预测一致性（RMSE/MAE/Pearson/Spearman）；
#   4) 对比优化运行耗时和评估次数。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\kcat_light_optimize_compare.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   - 已训练并保存轻量模型：test/kcat_light_model
#   - 官方 CataPro 模型与 T5 文件位于 N:\GMNDesigner\data\CataPro-master\opt
#   - 已编译 CataPro、ProteinOptimizer、molecular_kit
#
# 注意：
#   CataPro 单条序列评分远慢于 LightKcat；脚本默认使用小预算
#   （population=4, generations=2, max_evaluations=8），完整评测时调整下方配置。
# ============================================================

imports ["protein_optimizer", "CataPro", "kcat_light"] from "molecular_kit";
imports "DebugAudit" from "devkit";

# ---------------- 路径配置 ----------------
let prot_t5 = "N:/GMNDesigner/data/CataPro-master/opt/t5/prot_t5_xl_half_uniref50-enc";
let molt5 = "N:/GMNDesigner/data/CataPro-master/opt/t5/molt5-base-smiles2caption";
let cata_models = "N:/GMNDesigner/data/CataPro-master/opt/catapro/models";
let light_model_dir = "G:/GCModeller/test/kcat_light_model";
let output_dir = "G:/GCModeller/test/kcat_light_optimize_compare";

# ---------------- 优化配置 ----------------
let wild_type = "MTESPTTHHGAAPPDSVATPV";
let substrate_smiles = "CCO";
let algorithm = "nsga2";
let population = 4;
let generations = 2;
let max_evaluations = 8;
let max_mutations = 2;
let seed = 42;

DebugAudit::reset();

if (!file.exists(output_dir)) {
    dir.create(output_dir, recursive = TRUE, showWarnings = FALSE);
}

print("[STEP] 1/6 prepare text encoders and model handles");
let t5 = CataPro::t5_load(prot_t5, molt5);
let official = CataPro::catapro_official_load(cata_models);
let light_model = kcat_light::kcat_light_load(light_model_dir);

# 预热一次轻量模型，避免首次加载 XGBoost/JIT 的固定开销计入优化耗时
let light_warmup = kcat_light::kcat_light_predict_table(
    light_model, c(wild_type), c(substrate_smiles), ids = c("warmup"));

print("[STEP] 2/6 create catapro optimizer session with configurable backend");
let cata_session = protein_optimizer::new(
    t5,
    cata_models,
    wild_type,
    substrate_smiles,
    name = "cata_optimized",
    population = population,
    generations = generations,
    max_evaluations = max_evaluations,
    max_mutations = max_mutations,
    seed = seed,
    algorithm = algorithm,
    backend = "catapro");

let cata_status_init = protein_optimizer::status(cata_session);
let ok_cata_backend = cata_status_init$backend[1] == "catapro";
DebugAudit::check(ok_cata_backend, "catapro session should report its configured backend");
if (!ok_cata_backend) { stop("[FAIL] catapro backend metadata mismatch"); }

print(cata_status_init);

print("[STEP] 3/6 run optimization sequentially with both backends");
# 先完成 CataPro 运行，再创建 LightKcat 会话，避免 LightKcat 会话计时器包含等待 CataPro 的空转时间
let cata_front = protein_optimizer::run(cata_session, generations, max_evaluations);
let cata_best = protein_optimizer::best(cata_session);
let cata_history = protein_optimizer::history(cata_session);
let cata_status = protein_optimizer::status(cata_session);

let light_session = protein_optimizer::new(
    models = light_model_dir,
    sequence = wild_type,
    smiles = substrate_smiles,
    name = "light_optimized",
    population = population,
    generations = generations,
    max_evaluations = max_evaluations,
    max_mutations = max_mutations,
    seed = seed,
    algorithm = algorithm,
    backend = "light");

let light_status_init = protein_optimizer::status(light_session);
let ok_light_backend = light_status_init$backend[1] == "light";
DebugAudit::check(ok_light_backend, "light session should report its configured backend");
if (!ok_light_backend) { stop("[FAIL] light backend metadata mismatch"); }

print(light_status_init);

let light_front = protein_optimizer::run(light_session, generations, max_evaluations);
let light_best = protein_optimizer::best(light_session);
let light_history = protein_optimizer::history(light_session);
let light_status = protein_optimizer::status(light_session);

let ok_front = nrow(cata_front) >= 1 && nrow(light_front) >= 1;
DebugAudit::check(ok_front, "both backends should produce a non-empty Pareto front");
if (!ok_front) { stop("[FAIL] Pareto front is empty"); }

let ok_best = nrow(cata_best) == 1 && nrow(light_best) == 1;
DebugAudit::check(ok_best, "both backends should produce one best variant");
if (!ok_best) { stop("[FAIL] best variant should contain one row"); }

let ok_history = nrow(cata_history) >= 1 && nrow(light_history) >= 1;
DebugAudit::check(ok_history, "both backends should record optimization history");
if (!ok_history) { stop("[FAIL] optimization history is empty"); }

print(cata_front);
print(light_front);

print("[STEP] 4/6 write per-backend optimization outputs");
write.csv(cata_front, file.path(output_dir, "catapro_front.csv"), row.names = FALSE);
write.csv(cata_best, file.path(output_dir, "catapro_best.csv"), row.names = FALSE);
write.csv(cata_history, file.path(output_dir, "catapro_history.csv"), row.names = FALSE);
write.csv(cata_status, file.path(output_dir, "catapro_status.csv"), row.names = FALSE);

write.csv(light_front, file.path(output_dir, "light_front.csv"), row.names = FALSE);
write.csv(light_best, file.path(output_dir, "light_best.csv"), row.names = FALSE);
write.csv(light_history, file.path(output_dir, "light_history.csv"), row.names = FALSE);
write.csv(light_status, file.path(output_dir, "light_status.csv"), row.names = FALSE);

print("[STEP] 5/6 compare prediction agreement on shared candidate sequences");
let candidates = unique(c(cata_front$sequence, cata_best$sequence,
                          light_front$sequence, light_best$sequence));
let candidate_count = length(candidates);
let candidate_ids = paste0("candidate_", 1:candidate_count);
let candidate_smiles = rep(substrate_smiles, candidate_count);

let light_pred = kcat_light::kcat_light_predict_table(
    light_model, candidates, candidate_smiles, ids = candidate_ids);
let cata_features = CataPro::catapro_features(
    t5, candidates, candidate_smiles, ids = candidate_ids);
let cata_pred = CataPro::catapro_predict_official(official, cata_features);

let ok_candidate_rows = nrow(light_pred) == candidate_count && nrow(cata_pred) == candidate_count;
DebugAudit::check(ok_candidate_rows, "both backends should predict every shared candidate sequence");
if (!ok_candidate_rows) { stop("[FAIL] candidate prediction row count mismatch"); }

let candidate_scores = data.frame(
    id = candidate_ids,
    sequence = candidates,
    kcat_light = light_pred$kcat,
    kcat_catapro = cata_pred$kcat,
    km_light = light_pred$Km,
    km_catapro = cata_pred$Km,
    activity_light = light_pred$kcat_over_Km,
    activity_catapro = cata_pred$kcat_over_Km);
write.csv(candidate_scores, file.path(output_dir, "candidate_predictions.csv"), row.names = FALSE);

let kcat_agree = kcat_light::kcat_light_metrics(cata_pred$kcat, light_pred$kcat);
let km_agree = kcat_light::kcat_light_metrics(cata_pred$Km, light_pred$Km);
let activity_agree = kcat_light::kcat_light_metrics(cata_pred$kcat_over_Km, light_pred$kcat_over_Km);

let agreement = data.frame(
    target = c("kcat", "Km", "activity"),
    n = c(candidate_count, candidate_count, candidate_count),
    rmse = c(kcat_agree$rmse[1], km_agree$rmse[1], activity_agree$rmse[1]),
    mae = c(kcat_agree$mae[1], km_agree$mae[1], activity_agree$mae[1]),
    pearson = c(kcat_agree$pearson[1], km_agree$pearson[1], activity_agree$pearson[1]),
    spearman = c(kcat_agree$spearman[1], km_agree$spearman[1], activity_agree$spearman[1]));
write.csv(agreement, file.path(output_dir, "candidate_agreement.csv"), row.names = FALSE);

print(candidate_scores);
print(agreement);

let ok_predictions = sum(is.na(candidate_scores$kcat_light)) == 0 &&
                     sum(is.na(candidate_scores$kcat_catapro)) == 0 &&
                     sum(is.na(candidate_scores$km_light)) == 0 &&
                     sum(is.na(candidate_scores$km_catapro)) == 0 &&
                     sum(is.na(candidate_scores$activity_light)) == 0 &&
                     sum(is.na(candidate_scores$activity_catapro)) == 0;
DebugAudit::check(ok_predictions, "shared candidate predictions should be finite");
if (!ok_predictions) { stop("[FAIL] candidate predictions contain NA"); }

print("[STEP] 6/6 write runtime / optimization comparison summary");
let cata_elapsed = cata_history$elapsed[nrow(cata_history)];
let light_elapsed = light_history$elapsed[nrow(light_history)];

let summary = data.frame(
    backend = c("catapro", "light"),
    population = c(population, population),
    generations = c(generations, generations),
    max_evaluations = c(max_evaluations, max_evaluations),
    unique_evaluations = c(cata_status$unique_evaluations[1], light_status$unique_evaluations[1]),
    total_evaluations = c(cata_status$total_evaluations[1], light_status$total_evaluations[1]),
    front_size = c(nrow(cata_front), nrow(light_front)),
    best_log_kcat = c(cata_best$log_kcat[1], light_best$log_kcat[1]),
    best_log_km = c(cata_best$log_km[1], light_best$log_km[1]),
    best_log_activity = c(cata_best$log_activity[1], light_best$log_activity[1]),
    elapsed_sec = c(cata_elapsed, light_elapsed),
    speedup = c(1.0, cata_elapsed / light_elapsed));
write.csv(summary, file.path(output_dir, "optimization_summary.csv"), row.names = FALSE);

print(summary);
DebugAudit::mark("catapro.elapsed_sec", cata_elapsed);
DebugAudit::mark("light.elapsed_sec", light_elapsed);
DebugAudit::mark("candidate.count", candidate_count);
DebugAudit::save_report(file.path(output_dir, "optimize_compare_report.json"));

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] LightKcat vs CataPro optimizer comparison has audit failures");
}

print(paste0("[PASS] outputs: ", output_dir));
print("[PASS] LightKcat vs CataPro optimizer comparison finished");
