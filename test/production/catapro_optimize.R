# ============================================================
# CataPro 生产脚本 2/2：蛋白序列优化（提升酶催化活性）
#
# 输入：
#   野生型蛋白序列 + 固定底物 SMILES
#   可选 UniProt XML 用于屏蔽活性位点/结合位点/二硫键等
#
# 输出：
#   /opt/catapro/output/optimization_front.csv
#   /opt/catapro/output/optimization_best.csv
#   /opt/catapro/output/optimization_history.csv
#   /opt/catapro/output/optimization_status.csv
#
# 算法：
#   moead, spea2, smsemoa, eda, parego, qehvi, active,
#   sa, tabu, beam, ssm；默认 nsga2
#
# 成本提示：
#   真实 CataPro 单条 400–500 aa 约 2 分钟；below 的 80 次预算
#   约需 2–3 小时。先用小 budget 验证链路。
#
# 运行（R# 运行时路径按实际安装位置调整）：
#   cd /opt/Rsharp/App/net10.0
#   ./R# /opt/scripts/catapro_optimize.R --attach /opt/GCModeller --debug=none
# ============================================================
require(GCModeller);

imports "protein_optimizer" from "molecular_kit";

# ---------------- 生产环境配置 ----------------
const prot_t5 = "/opt/t5/prot_t5_xl_half_uniref50-enc";
const molt5 = "/opt/t5/molt5-base-smiles2caption";
const models = "/opt/catapro/models";

# TODO 修改为实际野生型序列与底物 SMILES
let wild_type = "MTESPTTHHGAAPPDSVATPV";
let substrate_smiles = "CCO";
let output_dir = "/opt/catapro/output";

# 可选：UniProt XML 路径；留空表示不启用
let uniprot_xml = "";

# 算法与预算
let algorithm = "moead";
let population = 8;
let generations = 6;
let max_evaluations = 80;
let max_mutations = 2;
let seed = 42;

let front_csv = file.path(output_dir, "optimization_front.csv");
let best_csv = file.path(output_dir, "optimization_best.csv");
let history_csv = file.path(output_dir, "optimization_history.csv");
let status_csv = file.path(output_dir, "optimization_status.csv");

print("[STEP] 1/5 create optimizer session");
let session = protein_optimizer::new(
    prot_t5,
    molt5,
    models,
    wild_type,
    substrate_smiles,
    name = "production",
    population = population,
    generations = generations,
    max_evaluations = max_evaluations,
    max_mutations = max_mutations,
    seed = seed,
    uniprot_xml = uniprot_xml,
    algorithm = algorithm);

print(protein_optimizer::status(session));

print("[STEP] 2/5 run optimization");
let front = protein_optimizer::run(session, generations, max_evaluations);
print(front);

if (nrow(front) == 0) {
    stop("[FAIL] Pareto front is empty");
}

print("[STEP] 3/5 select best variant");
let best = protein_optimizer::best(session);
print(best);

if (nrow(best) != 1) {
    stop("[FAIL] best variant should contain one row");
}

print("[STEP] 4/5 collect history/status");
let history = protein_optimizer::history(session);
let status = protein_optimizer::status(session);

print(history);
print(status);

print("[STEP] 5/5 write outputs");
if (!file.exists(output_dir)) {
    dir.create(output_dir, recursive = TRUE, showWarnings = FALSE);
}

write.csv(front, file = front_csv, row.names = FALSE);
write.csv(best, file = best_csv, row.names = FALSE);
write.csv(history, file = history_csv, row.names = FALSE);
write.csv(status, file = status_csv, row.names = FALSE);

print(paste0("[PASS] front: ", front_csv));
print(paste0("[PASS] best: ", best_csv));
print(paste0("[PASS] history: ", history_csv));
print(paste0("[PASS] status: ", status_csv));
print("[NOTE] log_activity = log10(kcat/Km), higher is better.");
