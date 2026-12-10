# ============================================================
# ProteinOptimizer R# API test
#
# 目的：验证 molecular_kit 的 protein_optimizer 模块：
#   protein_optimizer_new / protein_optimize_step / protein_optimize_run /
#   protein_optimize_front / protein_optimize_best /
#   protein_optimize_history / protein_optimize_stop / protein_optimize_status
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\protein_optimizer_api_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\workbench\R#\molecular_kit\molecular_kit.vbproj" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "protein_optimizer" from "molecular_kit";
imports "DebugAudit" from "devkit";

let report = "G:/GCModeller/test/protein_optimizer_api_report.txt";
let lines = c("[ProteinOptimizer API test]");

print("[STEP] 1/6 create optimizer session");
let session = protein_optimizer::protein_optimizer_new(
    "K:/prot_t5_xl_half_uniref50-enc",
    "K:/molt5-base-smiles2caption",
    "C:/Users/Administrator/Downloads/CataPro-master/models",
    "MTESPTTHHGAAPPDSVATPV",
    "CCO",
    name = "api_test",
    population = 4,
    generations = 2,
    max_evaluations = 12,
    max_mutations = 2,
    seed = 42,
    algorithm = "sa");

let status = protein_optimizer::protein_optimize_status(session);
print(status);

if (nrow(status) != 1) {
    stop("[FAIL] status should contain one row");
}
if (status$algorithm != "SA") {
    stop("[FAIL] algorithm should be SA");
}
lines = c(lines, "[PASS] step 1: session created");

print("[STEP] 2/6 advance one generation");
let history = protein_optimizer::protein_optimize_step(session, 1);
print(history);

if (nrow(history) < 1) {
    stop("[FAIL] history should contain at least one generation");
}
lines = c(lines, "[PASS] step 2: step advanced");

print("[STEP] 3/6 inspect current Pareto front");
let front = protein_optimizer::protein_optimize_front(session);
print(front);

if (nrow(front) < 1) {
    stop("[FAIL] Pareto front should not be empty");
}
if (ncol(front) < 6) {
    stop("[FAIL] front table should contain mutation and kinetic columns");
}
lines = c(lines, "[PASS] step 3: front is not empty");

print("[STEP] 4/6 run to completion");
let finalFront = protein_optimizer::protein_optimize_run(session, 2, 12);
print(finalFront);

if (nrow(finalFront) < 1) {
    stop("[FAIL] final front should not be empty");
}
lines = c(lines, "[PASS] step 4: run finished");

print("[STEP] 5/6 best by kcat/Km and history");
let best = protein_optimizer::protein_optimize_best(session);
print(best);

if (nrow(best) != 1) {
    stop("[FAIL] best should contain exactly one row");
}

let allHistory = protein_optimizer::protein_optimize_history(session);
print(allHistory);

if (nrow(allHistory) < 1) {
    stop("[FAIL] history should not be empty");
}
lines = c(lines, "[PASS] step 5: best + history");

print("[STEP] 6/6 stop and final status");
let stopped = protein_optimizer::protein_optimize_stop(session);
let finalStatus = protein_optimizer::protein_optimize_status(session);
print(finalStatus);

if (stopped != TRUE) {
    stop("[FAIL] stop should return TRUE");
}
lines = c(lines, "[PASS] step 6: stop");

DebugAudit::save_report("G:/GCModeller/test/protein_optimizer_api_report.json");

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] unexpected DebugAudit failures");
}

lines = c(lines, "[PASS] all checks passed");
writeLines(lines, con = report);
print("[PASS] all checks passed");
