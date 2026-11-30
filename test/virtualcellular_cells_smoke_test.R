# ============================================================
# 单细胞结果输出冒烟测试（1200 细胞 + mtx/csv 导出）
#
# 目的：在真实模型上验证新 API（不涉及 4.6GB 表达矩阵的重扫描）：
#   1) as_perturbation 默认合成 1200 个细胞；
#   2) perturbation.cells 返回带单细胞矩阵的 block；
#   3) export.cells 默认写 mtx 三件套，可切 csv；
#   4) barcodes.tsv 行数 = 1200，genes.tsv 行数 = 基因轴长度；
#   5) 同一 seed 两次结果一致。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\virtualcellular_cells_smoke_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\workbench\R#\biosystem\biosystem.vbproj" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports ["VirtualCellular"] from "biosystem";

let model_zip = "K:/hsa/20261130/npc-model.zip";
let out_dir = "G:/GCModeller/test/virtualcellular_cells";
let report_txt = paste(out_dir, "cells_report.txt", sep = "/");
let target = "BATF";
let cells = 1200;
let seed = 20261126;

print("[CELLS] 1/5 打开模型包");

let model = VirtualCellular::model.open(model_zip);
let genes = VirtualCellular::model.genes(model);

print(paste("[CELLS] genes =", length(genes)));

print("[CELLS] 2/5 包装扰动实验（默认 cells = 1200）");

let pert = VirtualCellular::as_perturbation(model, seed = seed);

print("[CELLS] 3/5 合成单细胞结果");

let block = VirtualCellular::perturbation.cells(pert, c(target));

print(VirtualCellular::perturbation.info(block));

print("[CELLS] 4/5 导出 mtx 与 csv");

let mtx_dir = paste(out_dir, "mtx", sep = "/");
let csv_dir = paste(out_dir, "csv", sep = "/");

VirtualCellular::export.cells(block, mtx_dir, format = "mtx");
VirtualCellular::export.cells(block, csv_dir, format = "csv");

VirtualCellular::export.de(block, paste(mtx_dir, "de.csv", sep = "/"));
VirtualCellular::export.summary(block, paste(mtx_dir, "summary.csv", sep = "/"), top_n = 50);

let barcodes = readLines(paste(mtx_dir, "barcodes.tsv", sep = "/"));
let features = readLines(paste(mtx_dir, "genes.tsv", sep = "/"));
let mtx_lines = readLines(paste(mtx_dir, "matrix.mtx", sep = "/"));

print(paste("[CELLS] barcodes =", length(barcodes)));
print(paste("[CELLS] genes =", length(features)));
print(paste("[CELLS] mtx lines =", length(mtx_lines)));

if (length(barcodes) != cells) {
    stop(paste("[FAIL] barcodes.tsv 行数应为", cells));
}

if (length(features) != length(genes)) {
    stop("[FAIL] genes.tsv 行数与基因轴长度不一致");
}

if (length(mtx_lines) < 3) {
    stop("[FAIL] matrix.mtx 至少应有 3 行（header + 维度 + 条目）");
}

print("[CELLS] 5/5 同 seed 复现");

let again = VirtualCellular::perturbation.cells(pert, c(target));

VirtualCellular::export.cells(again, paste(out_dir, "mtx2", sep = "/"), format = "mtx");

let first_mtx = readLines(paste(mtx_dir, "matrix.mtx", sep = "/"));
let second_mtx = readLines(paste(out_dir, "mtx2", "matrix.mtx", sep = "/"));

let diff = 0;

if (length(first_mtx) != length(second_mtx)) {
    diff = 1;
} else {
    for (i in 1:length(first_mtx)) {
        if (first_mtx[i] != second_mtx[i]) {
            diff = diff + 1;
        }
    }
}

print(paste("[CELLS] mtx 不一致的行数 =", diff));

if (diff > 0) {
    stop("[FAIL] 同一 seed 的两次单细胞结果应当完全一致");
}

writeLines(
    c(
        paste("[PASS] genes =", length(genes)),
        paste("[PASS] synthetic cells =", length(barcodes)),
        paste("[PASS] mtx entries =", length(mtx_lines) - 3),
        VirtualCellular::perturbation.info(block),
        paste("[PASS] output =", out_dir)
    ),
    con = report_txt);

print("[PASS] 单细胞结果冒烟测试完成");
