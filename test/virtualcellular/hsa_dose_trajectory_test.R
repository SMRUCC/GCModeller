# ============================================================
# 真实模型（hsa full30409）剂量效应 + 伪时间轴导出测试
# ============================================================
#
# 【目的】
#   用 K:\hsa\20261201\result\full30409\model\cellularai-model.zip 这份**训练好的真实模型**，
#   对 marker_genes.md 里点到的经典癌症基因做一次端到端导出：
#     1) 剂量-响应：dose = 0 / 0.25 / 0.5 / 1 / 2 五点，各合成 300 个细胞；
#     2) 伪时间轴：dose = 1 上跑 40 帧显式松弛，导出逐步均值、单细胞长表、末态矩阵。
#
# 【被测 API】（src/workbench/R#/biosystem/virtualCellular.vb）
#   VirtualCellular::model.open / model.genes / model.perturbations
#   VirtualCellular::as_perturbation(model, cells, seed, threads, context, dose)
#   VirtualCellular::perturbation.dose_response(experiment, genes, doses, cells, mode, top)
#   VirtualCellular::as_trajectory(experiment, genes, cells, mode, dose, steps, omega, tolerance, top)
#   VirtualCellular::export.trajectory(traj, dir, format, samples)
#   VirtualCellular::perturbation.info(block | traj)
#
# 【运行】
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\virtualcellular\hsa_dose_trajectory_test.R" --attach "G:\GCModeller"
#
#   前置：assembly\net10.0 下的 biosystem.dll 与
#   SMRUCC.genomics.Analysis.VirtualCellular.dll 必须是最新的：
#     dotnet build "G:\GCModeller\src\workbench\R#\biosystem\biosystem.vbproj" -c Rsharp_app_release -p:Platform=x64
#   本脚本只做测试，不修改引擎与 R# 包的任何代码。
#
# 【实测规模（本机，2026-12-02）】
#   model.open  ≈ 26 s（1.02 GB 模型包，controls.bin 解压 2.86 GB）
#   单次合成    ≈ 38 s（18,533 基因 × 300 细胞）
#   全量 10 基因 = 10 × (5 剂量 + 1 轨迹) = 60 次合成 ≈ 38 分钟 + 加载。
#   PILOT 开关可先跑 1 个基因（2 剂量 + 1 轨迹）验证耗时与产物。
#
# 【重要：这个模型的上游签名只有 4 个基因】
#   训练时 response_targets 只声明了 CD3D / MS4A1 / LYZ / COL1A1（cellularai_build.R:59），
#   所以模型的应答分层面板只有这 4 个 <gene>_high。对 TP53 等 10 个靶基因做扰动时
#   ResponsePanel() 找不到同名面板 ⇒ 下游响应项为 0，z* 只有靶基因自身被改动；
#   松弛层的耦合阵 W 仍由那 4 个面板构成，但与靶基因无关，轨迹接近一阶弛豫。
#   因此断言**只覆盖**：靶基因自身随剂量单调 / 饱和、轨迹收敛到合成终态
#   （末端 log2 z ≈ 名义幅度 ±8）、帧轴 / 基线 / 残差 / 导出文件形状。
#   **不断言"下游基因传播"**——那需要重新训练时把这些基因加进 response_targets。
#
# 【一个容易踩的坑：dose_response 的 top 不是"靶基因优先"】
#   `top` 是按**各剂量的 DE z-score 最大值**排名的（TopByMaxZ，口径为 |FC|/SD），
#   低表达基因（TP53 只有 60 CPM）的 |z| 可能远小于某个高方差基因，
#   因此靶基因**不一定**进入前 N。本脚本用 `DOSAGE_TOP = 0`（全基因组）拿到完整表，
#   再从每个剂量块里按**基因名**定位靶基因的行——不依赖排名。
#
# 【产物】K:\hsa\20261201\result\full30409\dose_traj\
#   dose\<GENE>.<mode>.dose.csv        全基因组 × 5 剂量的完整长表（DOSAGE_TOP = 0）
#   dose\target_dose_series.csv        靶基因自己的剂量-响应曲线（10 × 5 = 50 行）
#   dose_summary.csv                   一基因一行：|FC|@dose0 / @dose1 / 峰值、单调性、饱和判定
#   traj\<GENE>.<mode>\trajectory.mean.csv      41 帧 × 20 焦点基因
#   traj\<GENE>.<mode>\trajectory.samples.csv   41 × 20 × 300 ≈ 12.3 万行
#   traj\<GENE>.<mode>\terminal\                末态单细胞计数矩阵（csv）
#   trajectory_summary.csv             一基因一行：收敛帧号 / 残差 / 末端 log2 z / CPM 起止
#   test_result.txt                    逐条 [PASS]/[FAIL] + 每个基因的 perturbation.info
#   debug_audit_report.json            DebugAudit 报告
#
# 【判读要点】
#   * dose = 0 表示"没有扰动"（全基因组 z = 0），dose = 1 是与改动前逐位等价的标称强度。
#   * 轨迹 t = 0 帧是干预前基线（log2_z 恒为 0），t = steps 帧等于真正合成出来的细胞。
#   * converged_at = 残差首次归零的帧（引擎收敛后把剩余帧复制成同一状态）。
#   * 轨迹断言读的是**导出文件的回读结果**（trajectory.mean.csv），
#     所以"断言通过"同时证明"落盘的数据是对的"，且不额外多跑一次合成。
#   * perturbation.info 里的 gain 是耦合增益 α：α‖W‖ ≤ 0.25。
#     本模型 gain ≈ 0.05，说明签名面板的谱半径约 5（不做归一的话轨迹会振荡）。
# ============================================================

imports "VirtualCellular" from "biosystem";
imports "DebugAudit" from "devkit";

DebugAudit::reset();
DebugAudit::max_events(50000);

# ============================ 参数块 ============================

let PILOT = FALSE;

let MODEL_ZIP = "K:/hsa/20261201/result/full30409/model/cellularai-model.zip";

# 10 个经典癌症基因（marker_genes.md）：前 4 个是癌基因，后 6 个是抑癌 / DNA 修复基因
let GENES = c("EGFR", "ERBB2", "KRAS", "MYC", "TP53", "PTEN", "APC", "VHL", "CDKN2A", "BRCA1");
let MODES = c("overexpression", "overexpression", "overexpression", "overexpression",
              "knockout", "knockout", "knockout", "knockout", "knockout", "knockout");
let CLASSES = c("oncogene", "oncogene", "oncogene", "oncogene",
                "TSG", "TSG", "TSG", "TSG", "TSG", "DNA-repair");

# 标称目标 log2（dose = 1 时的靶基因幅度，与 CellularAIPerturbation.TargetZ 的硬编码一致）
let NOMINAL = c(8, 8, 8, 8, -8, -8, -8, -8, -8, -8);

let CELLS = 300;                       # 与训练脚本 SYNTH_CELLS 一致
let DOSES = c(0, 0.25, 0.5, 1, 2);     # 5 点剂量网格
let DOSAGE_TOP = 0;                    # 0 = 全基因组（靶基因可能排名靠后，必须用全量）
let TRAJ_STEPS = 40;
let TRAJ_OMEGA = 0.5;
let TRAJ_TOL = 0.001;
let TRAJ_TOP = 20;                     # 0 = 全基因组（会产生 ~8 GB 单细胞表，禁止）
let EXPORT_SAMPLES = TRUE;
let SEED = 20261201;

let OUT_DIR = "K:/hsa/20261201/result/full30409/dose_traj";

# ============================ 试跑模式 ============================

if (PILOT) {
    GENES = c("TP53");
    MODES = c("knockout");
    CLASSES = c("TSG");
    NOMINAL = c(-8);
    DOSES = c(0, 1);
    DOSAGE_TOP = 0;
    TRAJ_TOP = 10;
    OUT_DIR = "K:/hsa/20261201/result/full30409/dose_traj_pilot";
}

let N_TARGETS = length(GENES);
let N_DOSES = length(DOSES);
let N_FRAMES = TRAJ_STEPS + 1;
let DOSE_FIRST = DOSES[1];
let DOSE_TEXT = paste(DOSES, collapse = ", ");

let DOSE_DIR = file.path(OUT_DIR, "dose");
let TRAJ_DIR = file.path(OUT_DIR, "traj");
let RESULT = file.path(OUT_DIR, "test_result.txt");
let REPORT = file.path(OUT_DIR, "debug_audit_report.json");
let DOSE_SERIES = file.path(DOSE_DIR, "target_dose_series.csv");
let DOSE_SUMMARY = file.path(OUT_DIR, "dose_summary.csv");
let TRAJ_SUMMARY = file.path(OUT_DIR, "trajectory_summary.csv");

dir.create(OUT_DIR, showWarnings = FALSE, recursive = TRUE);
dir.create(DOSE_DIR, showWarnings = FALSE, recursive = TRUE);
dir.create(TRAJ_DIR, showWarnings = FALSE, recursive = TRUE);

let passes = 0;
let failures = 0;

# 靶基因剂量曲线（长表：target / mode / dose / abs_fold_change / z_score）
let x_target = c();
let x_mode = c();
let x_dose = c();
let x_fc = c();
let x_z = c();

# 汇总表（一基因一行）
let s_gene = c();
let s_mode = c();
let s_class = c();
let s_fc0 = c();
let s_fc1 = c();
let s_fcmax = c();
let s_mono = c();
let s_sat = c();
let s_at = c();
let t_gene = c();
let t_mode = c();
let t_frames = c();
let t_converged = c();
let t_conv_at = c();
let t_res_first = c();
let t_res_last = c();
let t_z_term = c();
let t_cpm0 = c();
let t_cpmT = c();
let info_lines = c();

print("=== hsa real-model dose / pseudotime export test ===");
print(paste("[INFO] pilot mode =", PILOT));
print(paste("[INFO] start at", Sys.time()));
print(paste("[INFO] genes =", N_TARGETS, "| cells =", CELLS, "| dose grid =", DOSE_TEXT, "| frames =", N_FRAMES));
print(paste("[INFO] output =", OUT_DIR));

# ============================================================
# 1/5 加载模型
# ============================================================

print("[STEP] 1/5 model.open");
print(paste("[INFO] load start", Sys.time()));

if (file.exists(MODEL_ZIP)) {
    print("[PASS] the model package exists");
    passes = passes + 1;
} else {
    print(`[FATAL] model package not found: ${MODEL_ZIP}`);
    stop("[FATAL] the model package does not exist");
}

let model = VirtualCellular::model.open(MODEL_ZIP);

print(paste("[INFO] load done ", Sys.time()));

let genes = VirtualCellular::model.genes(model);
let n_genes = length(genes);
let panels = VirtualCellular::model.perturbations(model);
let n_panels = length(panels);

print(paste("[INFO] gene axis    =", n_genes));
print(paste("[INFO] pseudo-perts =", n_panels));
print("[INFO] panel names:");
print(panels);

if (n_genes == 18533) {
    print("[PASS] the gene axis matches the training matrix (18533)");
    passes = passes + 1;
} else {
    print(`[FAIL] gene axis has ${n_genes}, expected 18533`);
    failures = failures + 1;
}

if (n_panels > 0) {
    print("[PASS] the model carries pseudo-perturbation panels");
    passes = passes + 1;
} else {
    print("[FAIL] the model carries no pseudo-perturbation panel");
    failures = failures + 1;
}

# 每个靶基因必须在轴上
let missing = 0;
let hit = 0;

for (i in 1:N_TARGETS) {
    hit = 0;

    for (j in 1:n_genes) {
        if (genes[j] == GENES[i]) {
            hit = hit + 1;
        }
    }

    if (hit == 0) {
        print(`[FAIL] ${GENES[i]} is not on the model gene axis`);
        failures = failures + 1;
        missing = missing + 1;
    }
}

if (missing == 0) {
    print(`[PASS] all ${N_TARGETS} target genes are on the gene axis`);
    passes = passes + 1;
} else {
    print(`[FAIL] ${missing} target gene(s) are missing from the axis`);
}

# ============================================================
# 2/5 建立扰动实验对象
# ============================================================

print("[STEP] 2/5 as_perturbation");

let pert = VirtualCellular::as_perturbation(model, cells = CELLS, seed = SEED, threads = 0);

# ============================================================
# 3/5 + 4/5 逐基因：剂量响应 + 伪时间轨迹
# ============================================================

let gene = "";
let mode = "";
let nominal = 0.0;
let tag = "";
let curve = NULL;
let fc_target = c();
let z_target = c();
let n_block = 0;
let at_target = -1;
let row = 0;
let mono = 0;
let saturated = 0;
let fc_peak = 0.0;
let dose_csv = "";
let n_curve = 0;
let n_expect = 0;
let traj = NULL;
let traj_info = "";
let traj_out = "";
let mean_csv = "";
let samples_csv = "";
let terminal_dir = "";
let mean_back = NULL;
let mean_rows = 0;
let mean_expect = 0;
let z_col = c();
let cpm_col = c();
let res_col = c();
let step_col = c();
let z0 = 0.0;
let zT = 0.0;
let cpm0 = 0.0;
let cpmT = 0.0;
let res1 = 0.0;
let resT = 0.0;
let z_err = 0.0;
let conv_at = -1;
let sample_expect = 0;
let sample_rows = 0;

for (i in 1:N_TARGETS) {
    gene = GENES[i];
    mode = MODES[i];
    nominal = NOMINAL[i];
    tag = paste(gene, mode, sep = ".");

    print(paste("[STEP] 3/5 dose", tag, "| wall", Sys.time()));

    # ---------- 剂量响应 ----------
    curve = VirtualCellular::perturbation.dose_response(pert, c(gene),
        doses = DOSES,
        cells = CELLS,
        mode = mode,
        top = DOSAGE_TOP);

    dose_csv = file.path(DOSE_DIR, paste(tag, "dose.csv", sep = "."));
    write.csv(curve, file = dose_csv, row_names = FALSE);

    n_curve = nrow(curve);

    if (DOSAGE_TOP > 0) {
        n_expect = N_DOSES * DOSAGE_TOP;
    } else {
        n_expect = N_DOSES * n_genes;
    }

    if (n_curve == n_expect) {
        print(`[PASS] ${tag}: dose table has ${n_curve} row(s)`);
        passes = passes + 1;
    } else {
        print(`[FATAL] ${tag}: dose table has ${n_curve} row(s), expected ${n_expect}`);
        stop(paste("[FATAL] unexpected dose table shape for", tag));
    }

    if (curve$dose[1] == DOSE_FIRST) {
        print(`[PASS] ${tag}: the dose grid starts at ${DOSE_FIRST}`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: the first dose is ${curve$dose[1]}`);
        failures = failures + 1;
    }

    # 每个剂量块的大小，以及靶基因在块内的行号（按基因名定位，不依赖 z 排名）
    n_block = n_curve / N_DOSES;
    at_target = -1;

    for (k in 1:n_block) {
        if (at_target < 0) {
            if (curve$gene[k] == gene) {
                at_target = k;
            }
        }
    }

    if (at_target > 0) {
        print(`[PASS] ${tag}: the target sits at row ${at_target} of each dose block`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: the target is missing from the dose table`);
        failures = failures + 1;
    }

    fc_target = c();
    z_target = c();

    for (k in 1:N_DOSES) {
        row = (k - 1) * n_block + at_target;
        fc_target = c(fc_target, abs(curve$fold_change[row]));
        z_target = c(z_target, curve$z_score[row]);
        x_target = c(x_target, gene);
        x_mode = c(x_mode, mode);
        x_dose = c(x_dose, DOSES[k]);
        x_fc = c(x_fc, abs(curve$fold_change[row]));
        x_z = c(x_z, curve$z_score[row]);
    }

    print(paste("[INFO]", tag, "|FC| of the target by dose =", fc_target));
    print(paste("[INFO]", tag, "|  z-score of the target by dose =", z_target));

    mono = 1;

    for (k in 2:N_DOSES) {
        if (fc_target[k] + 0.000001 < fc_target[k - 1]) {
            mono = 0;
        }
    }

    if (mono == 1) {
        print(`[PASS] ${tag}: |fold change| rises monotonically with dose`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: |fold change| is not monotonic`);
        failures = failures + 1;
    }

    # 饱和判定：最后一个剂量相对前一个剂量的增量小于 1%
    saturated = 0;

    if (abs(fc_target[N_DOSES] - fc_target[N_DOSES - 1]) < fc_target[N_DOSES] * 0.01) {
        saturated = 1;
    }

    # dose = 0 应当几乎不动（相对顶剂量）
    if (fc_target[1] < fc_target[N_DOSES] * 0.5) {
        print(`[PASS] ${tag}: dose 0 moves the target far less than the top dose`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: dose 0 already moves the target as much as the top dose`);
        failures = failures + 1;
    }

    fc_peak = fc_target[1];

    for (k in 1:N_DOSES) {
        if (fc_target[k] > fc_peak) {
            fc_peak = fc_target[k];
        }
    }

    s_gene = c(s_gene, gene);
    s_mode = c(s_mode, mode);
    s_class = c(s_class, CLASSES[i]);
    s_fc0 = c(s_fc0, fc_target[1]);
    s_fc1 = c(s_fc1, fc_target[N_DOSES - 1]);
    s_fcmax = c(s_fcmax, fc_peak);
    s_mono = c(s_mono, mono);
    s_sat = c(s_sat, saturated);
    s_at = c(s_at, at_target);

    # ---------- 伪时间轨迹 ----------
    print(paste("[STEP] 4/5 trajectory", tag, "| wall", Sys.time()));

    traj = VirtualCellular::as_trajectory(pert, c(gene),
        cells = CELLS,
        mode = mode,
        dose = 1,
        steps = TRAJ_STEPS,
        omega = TRAJ_OMEGA,
        tolerance = TRAJ_TOL,
        top = TRAJ_TOP);

    traj_info = VirtualCellular::perturbation.info(traj);
    print(paste("[INFO]", traj_info));
    info_lines = c(info_lines, paste(tag, "|", traj_info));

    traj_out = file.path(TRAJ_DIR, tag);
    VirtualCellular::export.trajectory(traj, traj_out, format = "csv", samples = EXPORT_SAMPLES);

    mean_csv = file.path(traj_out, "trajectory.mean.csv");
    samples_csv = file.path(traj_out, "trajectory.samples.csv");
    terminal_dir = file.path(traj_out, "terminal");

    if (file.exists(mean_csv)) {
        print(`[PASS] ${tag}: trajectory.mean.csv written`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: trajectory.mean.csv missing`);
        failures = failures + 1;
    }

    if (dir.exists(terminal_dir)) {
        print(`[PASS] ${tag}: terminal matrix written`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: terminal matrix missing`);
        failures = failures + 1;
    }

    if (EXPORT_SAMPLES) {
        if (file.exists(samples_csv)) {
            print(`[PASS] ${tag}: trajectory.samples.csv written`);
            passes = passes + 1;
        } else {
            print(`[FAIL] ${tag}: trajectory.samples.csv missing`);
            failures = failures + 1;
        }
    }

    # ---------- 用导出的均值表本身做断言 ----------
    mean_expect = N_FRAMES * TRAJ_TOP;
    mean_back = read.csv(mean_csv);
    mean_rows = nrow(mean_back);

    if (mean_rows == mean_expect) {
        print(`[PASS] ${tag}: mean table has ${mean_rows} row(s) = ${N_FRAMES} x ${TRAJ_TOP}`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: mean table has ${mean_rows} row(s), expected ${mean_expect}`);
        failures = failures + 1;
    }

    # 样本长表只在第一个基因上完整核对（12 万行的 read.csv 每次要好几秒）
    if (EXPORT_SAMPLES) {
        if (file.exists(samples_csv)) {
            if (i == 1) {
                sample_expect = N_FRAMES * TRAJ_TOP * CELLS;
                sample_rows = nrow(read.csv(samples_csv));

                if (sample_rows == sample_expect) {
                    print(`[PASS] ${tag}: sample table has ${sample_rows} row(s) = frames x focus x cells`);
                    passes = passes + 1;
                } else {
                    print(`[FAIL] ${tag}: sample table has ${sample_rows} row(s), expected ${sample_expect}`);
                    failures = failures + 1;
                }
            }
        }
    }

    step_col = mean_back$step;
    z_col = mean_back$log2_z;
    cpm_col = mean_back$mean_cpm;
    res_col = mean_back$residual;

    # 靶基因行：(t) * TRAJ_TOP + 1（焦点基因的第一个永远是靶基因）
    z0 = z_col[1];
    zT = z_col[TRAJ_STEPS * TRAJ_TOP + 1];
    cpm0 = cpm_col[1];
    cpmT = cpm_col[TRAJ_STEPS * TRAJ_TOP + 1];
    res1 = res_col[TRAJ_TOP + 1];
    resT = res_col[TRAJ_STEPS * TRAJ_TOP + 1];

    if (abs(z0) < 0.000000001) {
        print(`[PASS] ${tag}: frame 0 is the untouched baseline (log2 z = 0)`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: frame 0 has log2 z = ${z0}`);
        failures = failures + 1;
    }

    if (min(step_col) == 0) {
        if (max(step_col) == TRAJ_STEPS) {
            print(`[PASS] ${tag}: frame axis spans 0 .. ${TRAJ_STEPS}`);
            passes = passes + 1;
        } else {
            print(`[FAIL] ${tag}: frame axis ends at ${max(step_col)}`);
            failures = failures + 1;
        }
    } else {
        print(`[FAIL] ${tag}: frame axis starts at ${min(step_col)}`);
        failures = failures + 1;
    }

    # 末端 log2 z 必须落在标称幅度上（±8）：这是"轨迹收敛到合成终态"的直接证据
    z_err = abs(zT - nominal);

    print(paste("[INFO]", tag, "| terminal log2 z =", zT, "| nominal =", nominal, "| err =", z_err));

    if (z_err <= 0.05) {
        print(`[PASS] ${tag}: the terminal frame sits on the synthesized target (+-8)`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: terminal log2 z is ${zT}, off by ${z_err}`);
        failures = failures + 1;
    }

    # 方向：过表达应上升、敲除应下降
    if (nominal > 0) {
        if (cpmT > cpm0) {
            print(`[PASS] ${tag}: overexpressed target rises (${cpm0} -> ${cpmT} cpm)`);
            passes = passes + 1;
        } else {
            print(`[FAIL] ${tag}: overexpressed target does not rise (${cpm0} -> ${cpmT})`);
            failures = failures + 1;
        }
    } else {
        if (cpmT < cpm0) {
            print(`[PASS] ${tag}: knocked-out target falls (${cpm0} -> ${cpmT} cpm)`);
            passes = passes + 1;
        } else {
            print(`[FAIL] ${tag}: knocked-out target does not fall (${cpm0} -> ${cpmT})`);
            failures = failures + 1;
        }
    }

    # 残差：首帧远大于末帧，且末帧归零（= 收敛后复制状态）
    conv_at = -1;

    if (resT == 0) {
        for (k in 1:TRAJ_STEPS) {
            if (conv_at < 0) {
                if (res_col[k * TRAJ_TOP + 1] == 0) {
                    conv_at = k;
                }
            }
        }
    }

    if (resT < res1) {
        print(`[PASS] ${tag}: the relaxation contracts (${res1} -> ${resT})`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: residual did not contract (${res1} -> ${resT})`);
        failures = failures + 1;
    }

    if (conv_at > 0) {
        print(`[PASS] ${tag}: converged at frame ${conv_at}`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: did not converge inside the ${TRAJ_STEPS}-frame budget`);
        failures = failures + 1;
    }

    # NaN 检查：一旦有 NaN，max() 返回 NaN，比较为 FALSE
    if (max(abs(z_col)) < 50) {
        print(`[PASS] ${tag}: the trajectory carries no NaN / runaway value`);
        passes = passes + 1;
    } else {
        print(`[FAIL] ${tag}: the trajectory carries NaN or a runaway value`);
        failures = failures + 1;
    }

    t_gene = c(t_gene, gene);
    t_mode = c(t_mode, mode);
    t_frames = c(t_frames, TRAJ_STEPS);
    t_converged = c(t_converged, conv_at > 0);
    t_conv_at = c(t_conv_at, conv_at);
    t_res_first = c(t_res_first, res1);
    t_res_last = c(t_res_last, resT);
    t_z_term = c(t_z_term, zT);
    t_cpm0 = c(t_cpm0, cpm0);
    t_cpmT = c(t_cpmT, cpmT);

    print(paste("[DONE]", tag, "| wall", Sys.time()));
}

# ============================================================
# 5/5 汇总
# ============================================================

print("[STEP] 5/5 summary");

let series = data.frame(
    target = x_target,
    mode = x_mode,
    dose = x_dose,
    abs_fold_change = x_fc,
    z_score = x_z);

write.csv(series, file = DOSE_SERIES, row_names = FALSE);
print(paste("[INFO] target dose series rows =", nrow(series)));

let dose_sum = data.frame(
    gene = s_gene,
    mode = s_mode,
    classification = s_class,
    block_row = s_at,
    abs_fc_dose0 = s_fc0,
    abs_fc_dose1 = s_fc1,
    abs_fc_max = s_fcmax,
    monotonic = s_mono,
    saturated_by_last_dose = s_sat);

write.csv(dose_sum, file = DOSE_SUMMARY, row_names = FALSE);

let traj_sum = data.frame(
    gene = t_gene,
    mode = t_mode,
    frames = t_frames,
    converged = t_converged,
    converged_at = t_conv_at,
    residual_first = t_res_first,
    residual_last = t_res_last,
    terminal_log2_z = t_z_term,
    target_cpm_t0 = t_cpm0,
    target_cpm_terminal = t_cpmT);

write.csv(traj_sum, file = TRAJ_SUMMARY, row_names = FALSE);

print(dose_sum);
print(traj_sum);

# ---- 结果文件 ----

let audit_failures = DebugAudit::failure_count();
let finished = Sys.time();

writeLines(c(
    "# hsa real-model dose / pseudotime export test",
    `model package     : ${MODEL_ZIP}`,
    `gene axis         : ${n_genes}`,
    `targets           : ${N_TARGETS}`,
    `synthesized cells : ${CELLS}`,
    `dose grid         : ${DOSE_TEXT}`,
    `trajectory        : ${N_FRAMES} frame(s), omega=${TRAJ_OMEGA}, tolerance=${TRAJ_TOL}, focus=${TRAJ_TOP}`,
    `assertions passed : ${passes}`,
    `assertions failed : ${failures}`,
    `audit failures    : ${audit_failures}`,
    `finished at       : ${finished}`,
    "#",
    "# per-gene perturbation.info",
    info_lines,
    "#",
    "# artifacts",
    `dose tables       : ${DOSE_DIR}`,
    `target dose curve : ${DOSE_SERIES}`,
    `trajectories      : ${TRAJ_DIR}`,
    `dose summary      : ${DOSE_SUMMARY}`,
    `traj summary      : ${TRAJ_SUMMARY}`,
    "# note: the model only carries CD3D / MS4A1 / LYZ / COL1A1 response panels,",
    "#       so downstream propagation from these 10 targets is NOT expected."
), con = RESULT);

DebugAudit::save_report(REPORT);

print(passes);
print(failures);

if (failures > 0) {
    stop("[FAIL] the dose / trajectory export test reported failures, see test_result.txt");
}

print("[PASS] the dose response and pseudotime export completed on the real model");
print("=== done ===");
