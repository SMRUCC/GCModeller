# ============================================================
# VirtualCellular 剂量分析 + 伪时间轨迹  R# API 测试
# ============================================================
#
# 【被测 API】（源码：src/workbench/R#/biosystem/virtualCellular.vb）
#
#   VirtualCellular::as_perturbation(model, cells, seed, threads, context, dose)
#   VirtualCellular::perturbation.cells(experiment, genes, cells, mode, dose)
#   VirtualCellular::perturbation.dose_response(experiment, genes, doses, cells, mode, top)
#   VirtualCellular::as_trajectory(experiment, genes, cells, mode, dose, steps, omega, tolerance, top)
#   VirtualCellular::perturbation.trajectory(experiment, genes, ..., top)
#   VirtualCellular::export.trajectory(trajectory, folder, format, samples)
#   VirtualCellular::perturbation.info(block | trajectory)
#
# 对照组（这些不是本次改动，但它们是装载模型的必经之路）：
#   as_cellmeta / load_expr / assembly_options / model.build / export.de
#
# 【为什么用 fixture 而不是 K:\hsa 的真实模型】
#   K:\hsa\20261201\result\full30409\model\cellularai-model.zip 有 1 GB，
#   光是 model.open 就要几分钟且吃几 GB 内存。本脚本要验证的是「API 语义」，
#   不是「某个模型的质量」，因此用 make_fixture.ps1 生成 300 基因 x 240 细胞
#   的确定性矩阵（4 个 cluster、24 个标记基因），秒级跑完、结果可复现。
#
# 【运行】
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\virtualcellular\virtualcellular_dose_trajectory_test.R" --attach "G:\GCModeller" --debug=none
#
#   前置：
#     .\make_fixture.ps1        （G:\GCModeller\test\virtualcellular 下）
#     dotnet build "G:\GCModeller\src\workbench\R#\biosystem\biosystem.vbproj" -c Rsharp_app_release -p:Platform=x64
#   本次改动只落在 GCModeller 包内（VirtualCellular + biosystem），
#   没有触及 src\runtime\sciBASIC# 与 src\R-sharp，所以不需要重建 R_system.NET5.slnx。
#
# 【产物】G:\GCModeller\test\virtualcellular\
#   de_legacy.csv / de_dose1.csv         旧三参 vs dose=1 的差异表达表（应完全一致）
#   dose_curve.csv                       剂量-响应长表（4 个剂量 x 1 个焦点基因）
#   dose_curve_ko.csv                    敲除模式的剂量-响应长表（验证 mode 参数）
#   trajectory_table.csv                 伪时间长表（41 帧 x 10 焦点基因）
#   output\trajectory\trajectory.mean.csv
#   output\trajectory\trajectory.samples.csv
#   output\trajectory\terminal\          末态单细胞矩阵
#   dose_trajectory_result.txt           [PASS]/[FAIL] 汇总
#   debug_audit_report.json              DebugAudit 结构化报告
#
# 【判读要点】
#   * dose = 0 表示"没有扰动"，dose = 1 表示与改动前逐位等价的固定强度。
#   * 轨迹的 t = 0 帧是干预前基线（log2_z 恒为 0），t = steps 帧等于真正合成出来的细胞。
#   * perturbation.info(traj) 里的 gain= 是耦合增益 α：α‖W‖ ≤ 0.25 才保证轨迹是压缩映射；
#     若 gain 很小（例如 0.07），说明该模型的签名面板"很集中"，未归一时会放大 3~4 倍。
#   * 焦点基因只有 `top` 个，其余基因在 DynamicTrajectory 里是 NULL，
#     所以长表的行数 = (steps + 1) x 焦点基因数，而不是 (steps + 1) x 全基因组。
#
# ============================================================

imports "VirtualCellular" from "biosystem";
imports "sampleInfo" from "phenotype_kit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();
DebugAudit::max_events(20000);
DebugAudit::mark("virtualcellular dose/trajectory api test", "start");

let EXPR = "G:/GCModeller/test/virtualcellular/fixture/expression.csv";
let META = "G:/GCModeller/test/virtualcellular/fixture/samples.csv";
let DE_LEGACY = "G:/GCModeller/test/virtualcellular/de_legacy.csv";
let DE_DOSE1 = "G:/GCModeller/test/virtualcellular/de_dose1.csv";
let CURVE_CSV = "G:/GCModeller/test/virtualcellular/dose_curve.csv";
let CURVE_KO = "G:/GCModeller/test/virtualcellular/dose_curve_ko.csv";
let TRAJ_CSV = "G:/GCModeller/test/virtualcellular/trajectory_table.csv";
let TRAJ_DIR = "G:/GCModeller/test/virtualcellular/output/trajectory";
let REPORT = "G:/GCModeller/test/virtualcellular/debug_audit_report.json";
let RESULT = "G:/GCModeller/test/virtualcellular/dose_trajectory_result.txt";

let TARGET = "G00001";
let CELLS = 60;
let STEPS = 40;
let TOP = 10;
let SEED = 20261202;

# 长表行数：(帧数) x 焦点基因数；样本长表再乘细胞数
let EXPECTED_ROWS = (STEPS + 1) * TOP;
let EXPECTED_SAMPLES = EXPECTED_ROWS * CELLS;

let passes = 0;
let failures = 0;

# ============================================================
print("[STEP] 1/8 读取 fixture 元数据并装配细胞元数据");
# ============================================================
# sample_info 是样本分组标签；其余列全部进 metadata 字典，
# 后续 assembly_options 的 group_field / reference / contrast 都从这些列取。
# metadata 的 row.names 必须是样本 ID。

let meta_table = read.csv(META);
let n_cells = nrow(meta_table);

if (n_cells == 240) {
    print("[PASS] the fixture metadata covers 240 cells");
    passes = passes + 1;
} else {
    print(`[FAIL] the fixture metadata has ${n_cells} rows, expected 240`);
    failures = failures + 1;
}

let cell_ids = meta_table$cell;
let cluster_ids = as.character(meta_table$cluster);

let samples = sampleInfo(
    ID = cell_ids,
    sample_name = cell_ids,
    sample_info = cluster_ids,
    metadata = data.frame(
        row.names = cell_ids,
        cluster = cluster_ids,
        phase = as.character(meta_table$phase)));

let cellmeta = VirtualCellular::as_cellmeta(samples);

# ============================================================
print("[STEP] 2/8 流式加载表达矩阵并装配模型");
# ============================================================
# limit = 0 表示不做分层限流抽样。

let exp = VirtualCellular::load_expr(EXPR, cellmeta, group_by = "cluster", limit = 0);

let assembly = VirtualCellular::assembly_options(
    group_field = "cluster",
    reference = "cluster==CL0",
    contrasts = c("late=cluster==CL3;cluster==CL0", "mid=cluster==CL2;cluster==CL0"),
    response_targets = c("G00001", "G00002", "G00003", "G00004"),
    min_cells = 10);

let model = VirtualCellular::model.build(exp, assembly, seed = SEED);

let genes = VirtualCellular::model.genes(model);
let perturbations = VirtualCellular::model.perturbations(model);
let n_genes = length(genes);

print(`[INFO] genes = ${n_genes}, pseudo-perturbations = ${length(perturbations)}`);

if (n_genes == 300) {
    print("[PASS] the model gene axis matches the fixture");
    passes = passes + 1;
} else {
    print(`[FAIL] the model gene axis has ${n_genes} gene(s), expected 300`);
    failures = failures + 1;
}

# 应答分层面板 <gene>_high 是 ResponseCoupling（松弛层的 W）的唯一来源，
# 缺了它轨迹会退化成一阶弛豫——所以这条必须先立住。
if (any(perturbations == "G00001_high")) {
    print("[PASS] the response panel <gene>_high is present in the model");
    passes = passes + 1;
} else {
    print("[FAIL] the model carries no G00001_high response panel");
    failures = failures + 1;
}

# ============================================================
print("[STEP] 3/8 as_perturbation（默认 dose = 1）");
# ============================================================
# threads = 1：外层脚本串行调用，避免嵌套并行把 CPU 打满。

let pert = VirtualCellular::as_perturbation(model, cells = CELLS, seed = SEED, threads = 1);

# ============================================================
print("[STEP] 4/8 向后兼容：三参调用 <=> dose = 1");
# ============================================================
# 这是整批改动里最容易出事的一条：如果 dose 的默认值或裁剪顺序写错，
# 历史脚本（K:\hsa\20261201\cellularai_build.R）的结论就会整体漂移。

let block_legacy = VirtualCellular::perturbation.cells(pert, c(TARGET), cells = CELLS);
let block_dose1 = VirtualCellular::perturbation.cells(pert, c(TARGET), cells = CELLS, dose = 1);

VirtualCellular::export.de(block_legacy, DE_LEGACY);
VirtualCellular::export.de(block_dose1, DE_DOSE1);

let de_legacy = read.csv(DE_LEGACY);
let de_dose1 = read.csv(DE_DOSE1);

# export.de 按 |fold change| 降序写，所以第 1 行就是变化最大的基因（= 靶基因）
let legacy_top_gene = de_legacy$gene[1];
let legacy_top_lfc = de_legacy$log2fc[1];
let dose1_top_lfc = de_dose1$log2fc[1];
let legacy_rows = nrow(de_legacy);
let dose1_rows = nrow(de_dose1);

print(`[INFO] legacy: ${legacy_rows} row(s), top = ${legacy_top_gene}, lfc = ${legacy_top_lfc}`);
print(`[INFO] dose=1: ${dose1_rows} row(s), top lfc = ${dose1_top_lfc}`);

if (legacy_top_gene == TARGET) {
    print("[PASS] the top changed gene is the target");
    passes = passes + 1;
} else {
    print(`[FAIL] the top changed gene is ${legacy_top_gene}, expected ${TARGET}`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(legacy_top_lfc, dose1_top_lfc, "the legacy 3-arg call equals dose = 1 bitwise")) {
    passes = passes + 1;
} else {
    print(`[FAIL] dose = 1 changed the result: ${legacy_top_lfc} vs ${dose1_top_lfc}`);
    failures = failures + 1;
}

if (legacy_rows == dose1_rows) {
    print("[PASS] both runs report the same gene count");
    passes = passes + 1;
} else {
    print("[FAIL] the two runs disagree on the gene count");
    failures = failures + 1;
}

# ============================================================
print("[STEP] 5/8 剂量-响应曲线（dose_response）");
# ============================================================
# top = 1：排名由 TopByMaxZ 在各剂量上统一算一次，所以四个剂量拿到的是同一个基因，
# 行序 = doses 的入参顺序（0 / 0.5 / 1 / 2）。

let curve = VirtualCellular::perturbation.dose_response(pert, c(TARGET),
    doses = c(0, 0.5, 1, 2),
    cells = CELLS,
    top = 1);

print(curve);

let curve_rows = nrow(curve);
let curve_gene = curve$gene[1];
let curve_dose = curve$dose;
let curve_fc = abs(curve$fold_change);

print(`[INFO] dose grid  : ${curve_dose}`);
print(`[INFO] |fold chg|: ${curve_fc}`);

if (curve_rows == 4) {
    print("[PASS] the dose response table has one row per dose");
    passes = passes + 1;
} else {
    print(`[FAIL] the dose response table has ${curve_rows} row(s), expected 4`);
    failures = failures + 1;
}

if (curve_gene == TARGET) {
    print("[PASS] the dose response table is keyed on the target gene");
    passes = passes + 1;
} else {
    print(`[FAIL] the dose response table is keyed on ${curve_gene}`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(0, curve_dose[1])) {
    print("[PASS] the first row is dose 0");
    passes = passes + 1;
} else {
    print(`[FAIL] the first row is dose ${curve_dose[1]}, expected 0`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(2, curve_dose[4])) {
    print("[PASS] the last row is dose 2 (the requested order is preserved)");
    passes = passes + 1;
} else {
    print(`[FAIL] the last row is dose ${curve_dose[4]}, expected 2`);
    failures = failures + 1;
}

# 剂量-响应曲线的基本形状：|fold change| 随剂量单调上升
if (curve_fc[1] < curve_fc[2]) {
    print("[PASS] dose 0.5 moves the target more than dose 0");
    passes = passes + 1;
} else {
    print(`[FAIL] dose 0.5 (${curve_fc[2]}) is not stronger than dose 0 (${curve_fc[1]})`);
    failures = failures + 1;
}

if (curve_fc[2] < curve_fc[3]) {
    print("[PASS] dose 1 moves the target more than dose 0.5");
    passes = passes + 1;
} else {
    print(`[FAIL] dose 1 (${curve_fc[3]}) is not stronger than dose 0.5 (${curve_fc[2]})`);
    failures = failures + 1;
}

# 高剂量会被 z 的夹取上界削平，所以只要求不塌陷（允许 1% 的回落）
if (curve_fc[4] >= curve_fc[3] * 0.99) {
    print("[PASS] the saturating tail does not collapse");
    passes = passes + 1;
} else {
    print(`[FAIL] dose 2 (${curve_fc[4]}) collapsed below dose 1 (${curve_fc[3]})`);
    failures = failures + 1;
}

write.csv(curve, file = CURVE_CSV);

# ============================================================
print("[STEP] 6/8 干预模式（mode）与非法剂量校验");
# ============================================================
# 敲除把靶基因的 z 钉在负值上，所以 fold_change 必须是负的。

let curve_ko = VirtualCellular::perturbation.dose_response(pert, c(TARGET),
    doses = c(0, 1),
    cells = CELLS,
    mode = "knockout",
    top = 1);

print(curve_ko);

let ko_fc = curve_ko$fold_change[2];

if (ko_fc < 0) {
    print("[PASS] knockout drives the target downward");
    passes = passes + 1;
} else {
    print(`[FAIL] knockout left the target at ${ko_fc}`);
    failures = failures + 1;
}

write.csv(curve_ko, file = CURVE_KO);

# 非法剂量 / 非法模式必须在入口就报错（而不是算出一堆 NaN）
let negative_dose_rejected = DebugAudit::check_throws({
    VirtualCellular::perturbation.cells(pert, c(TARGET), cells = 30, dose = -1);
}, "any", "a negative dose is rejected");

if (negative_dose_rejected) {
    passes = passes + 1;
} else {
    failures = failures + 1;
}

let bad_mode_rejected = DebugAudit::check_throws({
    VirtualCellular::perturbation.cells(pert, c(TARGET), cells = 30, mode = "explode");
}, "any", "an unknown intervention mode is rejected");

if (bad_mode_rejected) {
    passes = passes + 1;
} else {
    failures = failures + 1;
}

# ============================================================
print("[STEP] 7/8 伪时间轨迹（as_trajectory / perturbation.trajectory）");
# ============================================================
# 轨迹在基因均值 log2 空间迭代（显式松弛层），只对末态做一次合成。
# 长表行数 = (steps + 1) x 焦点基因数，行序是 step 优先、基因次之；
# 焦点基因的第一个永远是靶基因。

let traj = VirtualCellular::as_trajectory(pert, c(TARGET),
    cells = CELLS,
    steps = STEPS,
    omega = 0.5,
    tolerance = 0.001,
    top = TOP);

print(VirtualCellular::perturbation.info(traj));

let traj_table = VirtualCellular::perturbation.trajectory(pert, c(TARGET),
    cells = CELLS,
    steps = STEPS,
    omega = 0.5,
    tolerance = 0.001,
    top = TOP);

let traj_rows = nrow(traj_table);
let traj_cols = ncol(traj_table);

print(`[INFO] trajectory table shape = ${traj_rows} x ${traj_cols}`);

if (traj_rows == EXPECTED_ROWS) {
    print("[PASS] one row per (frame, focus gene)");
    passes = passes + 1;
} else {
    print(`[FAIL] the trajectory table has ${traj_rows} row(s), expected ${EXPECTED_ROWS}`);
    failures = failures + 1;
}

if (traj_cols == 7) {
    print("[PASS] the trajectory table carries the 7 documented columns");
    passes = passes + 1;
} else {
    print(`[FAIL] the trajectory table has ${traj_cols} column(s), expected 7`);
    failures = failures + 1;
}

let step_column = traj_table$step;
let pseudo_column = traj_table$pseudo_time;
let z_column = traj_table$log2_z;
let cpm_column = traj_table$mean_cpm;
let residual_column = traj_table$residual;

let first_gene = traj_table$gene[1];

if (first_gene == TARGET) {
    print("[PASS] the target gene is the first focus gene");
    passes = passes + 1;
} else {
    print(`[FAIL] the first focus gene is ${first_gene}, expected ${TARGET}`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(0, min(step_column))) {
    print("[PASS] the frame axis starts at 0");
    passes = passes + 1;
} else {
    print(`[FAIL] the frame axis starts at ${min(step_column)}`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(STEPS, max(step_column))) {
    print("[PASS] the frame axis ends at the step budget");
    passes = passes + 1;
} else {
    print(`[FAIL] the frame axis ends at ${max(step_column)}, expected ${STEPS}`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(0, min(pseudo_column))) {
    print("[PASS] the pseudo time starts at 0");
    passes = passes + 1;
} else {
    print(`[FAIL] the pseudo time starts at ${min(pseudo_column)}`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(1, max(pseudo_column))) {
    print("[PASS] the pseudo time ends at 1");
    passes = passes + 1;
} else {
    print(`[FAIL] the pseudo time ends at ${max(pseudo_column)}`);
    failures = failures + 1;
}

# 第 0 帧是干预前基线：log2 z 必须精确为 0
let baseline_z = z_column[1];

if (DebugAudit::are_equal(0, baseline_z)) {
    print("[PASS] frame 0 is the untouched baseline (log2 z = 0)");
    passes = passes + 1;
} else {
    print(`[FAIL] frame 0 carries a non-zero z (${baseline_z})`);
    failures = failures + 1;
}

if (DebugAudit::are_equal(0, residual_column[1])) {
    print("[PASS] frame 0 has no residual");
    passes = passes + 1;
} else {
    print(`[FAIL] frame 0 reports a residual of ${residual_column[1]}`);
    failures = failures + 1;
}

# 同一基因沿伪时间上升：靶基因在第 1 行（t=0）与第 1 + steps*TOP 行（t=steps）
let target_baseline_cpm = cpm_column[1];
let target_terminal_cpm = cpm_column[STEPS * TOP + 1];
let target_moved = max(abs(z_column));

print(`[INFO] target mean cpm: t0 = ${target_baseline_cpm}, t${STEPS} = ${target_terminal_cpm}`);
print(`[INFO] max |log2 z| along the trajectory = ${target_moved}`);

if (target_baseline_cpm < target_terminal_cpm) {
    print("[PASS] the target rises from the baseline to the terminal frame");
    passes = passes + 1;
} else {
    print(`[FAIL] the target does not rise: ${target_baseline_cpm} -> ${target_terminal_cpm}`);
    failures = failures + 1;
}

if (target_moved > 0.5) {
    print("[PASS] the perturbation actually propagates along the pseudo time axis");
    passes = passes + 1;
} else {
    print(`[FAIL] the trajectory barely moves (max |z| = ${target_moved})`);
    failures = failures + 1;
}

# 残差随时间收敛：末帧残差必须远小于第 1 帧
let first_residual = residual_column[TOP + 1];
let last_residual = residual_column[STEPS * TOP + 1];

print(`[INFO] residual: frame 1 = ${first_residual}, frame ${STEPS} = ${last_residual}`);

if (last_residual < first_residual) {
    print("[PASS] the relaxation contracts (residual decreases)");
    passes = passes + 1;
} else {
    print(`[FAIL] the residual grew: ${first_residual} -> ${last_residual}`);
    failures = failures + 1;
}

write.csv(traj_table, file = TRAJ_CSV);

# ============================================================
print("[STEP] 8/8 导出轨迹（export.trajectory）");
# ============================================================
# samples = TRUE 会写 (steps+1) x 焦点基因 x 细胞数 行的长表，
# 这里 = 41 x 10 x 60 = 24600 行，正好用来验证写出的行数。

VirtualCellular::export.trajectory(traj, TRAJ_DIR, format = "csv", samples = TRUE);

let mean_csv = file.path(TRAJ_DIR, "trajectory.mean.csv");
let samples_csv = file.path(TRAJ_DIR, "trajectory.samples.csv");
let terminal_dir = file.path(TRAJ_DIR, "terminal");

if (file.exists(mean_csv)) {
    print("[PASS] trajectory.mean.csv is written");
    passes = passes + 1;
} else {
    print("[FAIL] trajectory.mean.csv is missing");
    failures = failures + 1;
}

if (file.exists(samples_csv)) {
    print("[PASS] trajectory.samples.csv is written");
    passes = passes + 1;
} else {
    print("[FAIL] trajectory.samples.csv is missing");
    failures = failures + 1;
}

if (dir.exists(terminal_dir)) {
    print("[PASS] the terminal single cell matrix is exported");
    passes = passes + 1;
} else {
    print("[FAIL] the terminal matrix folder is missing");
    failures = failures + 1;
}

if (file.exists(mean_csv)) {
    let mean_back = read.csv(mean_csv);
    let mean_rows = nrow(mean_back);

    if (mean_rows == EXPECTED_ROWS) {
        print("[PASS] the mean table round trips with the documented row count");
        passes = passes + 1;
    } else {
        print(`[FAIL] the mean table has ${mean_rows} row(s), expected ${EXPECTED_ROWS}`);
        failures = failures + 1;
    }
}

if (file.exists(samples_csv)) {
    let samples_back = nrow(read.csv(samples_csv));

    if (samples_back == EXPECTED_SAMPLES) {
        print("[PASS] the sample table covers every (frame, focus gene, cell)");
        passes = passes + 1;
    } else {
        print(`[FAIL] the sample table has ${samples_back} row(s), expected ${EXPECTED_SAMPLES}`);
        failures = failures + 1;
    }
}

# ============================================================
print("[STEP] summary");
# ============================================================

let audit_failures = DebugAudit::failure_count();

writeLines(c(
    "# VirtualCellular dose / trajectory R# API test",
    `assertions passed : ${passes}`,
    `assertions failed : ${failures}`,
    `audit failures    : ${audit_failures}`,
    `target gene       : ${TARGET}`,
    `synthesized cells : ${CELLS}`,
    `pseudo time steps : ${STEPS}`,
    `focus genes       : ${TOP}`,
    "# artifacts: G:/GCModeller/test/virtualcellular/output/trajectory"
), con = RESULT);

DebugAudit::save_report(REPORT);

print(passes);
print(failures);

if (failures > 0) {
    stop("[FAIL] the dose / trajectory API test reported failures, see dose_trajectory_result.txt");
}

if (audit_failures > 0) {
    stop("[FAIL] the DebugAudit layer recorded failures, see debug_audit_report.json");
}

print("[PASS] VirtualCellular dose / trajectory api surface is reachable and self consistent");
print("=== done ===");
