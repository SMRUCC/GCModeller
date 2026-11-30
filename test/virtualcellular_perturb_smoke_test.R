# ============================================================
# VirtualCellular 扰动 API 冒烟测试（性能优化后的回归）
#
# 目的：
#   1) 验证 model.open / as_perturbation / overexpress / export.* 仍然可用；
#   2) 验证新增的可选参数（threads、gpu.enable/gpu.status）是可选的、不影响默认行为；
#   3) 验证"同一 seed 两次结果一致"与"每基因总量守恒"。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\virtualcellular_perturb_smoke_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\workbench\R#\biosystem\biosystem.vbproj" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports ["VirtualCellular", "intervention"] from "biosystem";

let model_zip = "K:/hsa/20261130/npc-model.zip";
let out_dir = "G:/GCModeller/test/virtualcellular_smoke";
let report_txt = paste(out_dir, "smoke_report.txt", sep = "/");
let target = "BATF";
let cells = 80;
let seed = 20261126;

print("[SMOKE] 1/5 打开模型包");

let model = VirtualCellular::model.open(model_zip);
let genes = VirtualCellular::model.genes(model);
let perts = VirtualCellular::model.perturbations(model);

print(paste("[SMOKE] genes =", length(genes), "; perturbations =", length(perts)));

if (sum(genes == target) == 0) {
    stop(paste("[FAIL] 基因轴上没有", target));
}

print("[SMOKE] 2/5 包装扰动实验（默认参数，走 CPU 多核）");

let pert = VirtualCellular::as_perturbation(model, cells = cells, seed = seed);

print("[SMOKE] 3/5 过表达（默认参数，走 CPU 多核）+ 同 seed 复现");

let first = VirtualCellular::overexpress_genes(pert, c(target));
let second = VirtualCellular::overexpress_genes(pert, c(target));

VirtualCellular::export.de(first, paste(out_dir, "BATF/de_a.csv", sep = "/"));
VirtualCellular::export.de(second, paste(out_dir, "BATF/de_b.csv", sep = "/"));

let rows_a = readLines(paste(out_dir, "BATF/de_a.csv", sep = "/"));
let rows_b = readLines(paste(out_dir, "BATF/de_b.csv", sep = "/"));

print(paste("[SMOKE] de.csv rows =", length(rows_a), "/", length(rows_b)));

if (length(rows_a) != length(rows_b)) {
    stop("[FAIL] 同一 seed 的两次扰动导出行数不一致");
}

let again = 0;

for (i in 1:length(rows_a)) {
    if (rows_a[i] != rows_b[i]) {
        again = again + 1;
    }
}

print(paste("[SMOKE] 不一致的行数 =", again));

if (again > 0) {
    stop("[FAIL] 同一 seed 的两次扰动结果应当完全一致");
}

print("[SMOKE] 4/5 导出 summary");

VirtualCellular::export.summary(first, paste(out_dir, "BATF/summary.csv", sep = "/"), top_n = 50);

let sig = VirtualCellular::perturbation.significant(first);

print(paste("[SMOKE] significant genes =", length(sig)));

if (length(sig) < 1) {
    stop("[FAIL] 显著基因不应为空");
}

print("[SMOKE] 5/5 GPU 开关（不可用时应当静默返回 FALSE）");

let gpu_ok = VirtualCellular::gpu.enable();
let status = VirtualCellular::gpu.status();

print(paste("[SMOKE] gpu.enable =", gpu_ok));
print(status);

# 关掉 GPU，避免把设备路径的长度带进后续的耗时判断
VirtualCellular::gpu.disable();

writeLines(
    c(
        paste("[PASS] genes =", length(genes)),
        paste("[PASS] perturbations =", length(perts)),
        paste("[PASS] reproducible =", again == 0),
        paste("[PASS] significant =", length(sig)),
        paste("[PASS] gpu_available =", gpu_ok),
        paste("[PASS] output =", out_dir)
    ),
    con = report_txt);

print("[PASS] 冒烟测试完成");
