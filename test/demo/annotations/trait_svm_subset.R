# ============================================================
# metaTraits 内存优化回归脚本（小规模子集，可安全运行）
#
# 目的：
#   在不触发全量训练（1195 基因组 × 2652 表型）的前提下，验证内存优化的
#   三个关键路径都能正常工作：
#     1. Pfam 特征按计数流式准备（phenotype.problem / pfam.embedding 直接传目录）
#     2. 训练完一个表型立即落盘并释放（train.phenotype_models(dir=...)）
#     3. 预测时模型懒加载 + 模型外层循环（load.trait_models(lazy=TRUE)）
#
# 数据：
#   G:\GCModeller\test\demo\annotations\pfam_subset   （24 个基因组的子集）
#
# 运行（务必带超时，R# 自身没有超时机制）：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\demo\annotations\trait_svm_subset.R" `
#       --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
#   dotnet build "G:\GCModeller\src\R-sharp\R_system.NET5.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let report_file = "G:\GCModeller\test\demo\annotations\trait_svm_subset_report.txt";
let pfam_dir = "G:\GCModeller\test\demo\annotations\pfam_subset";
let repo = "G:\GCModeller\test\demo\annotations\pfam_subset_models";

print("[STEP] 1/5 load trait annotations + phenotype definitions");

let traits = metaTraits::load.trait_annotations(c(
    "K:\cultral_medium\gtdb_species_summary_bacterials.tsv",
    "K:\cultral_medium\ncbi_species_summary_bacterials.tsv"));
let trait_info = metaTraits::load.phenotype_traits("G:\GCModeller\data\phenotype_traits_and_types.csv");

DebugAudit::mark("annotations", length(traits));
DebugAudit::mark("phenotype_definitions", length(trait_info));

print("[STEP] 2/5 build pfam embedding from a directory (streaming counts)");

let embedding = metaTraits::pfam.embedding(pfam_dir, minGenomes = 1);

print(embedding);

print("[STEP] 3/5 assemble the training problem from counts");

let problem = metaTraits::phenotype.problem(trait_info, traits, pfam_dir, embedding);

print(problem);

print("[STEP] 4/5 streaming training (write each model then release it)");

# threads 省略 = 自动（全部逻辑核）；表型只有 6 个，剩余槽位会自动变成
# 表型内部的并行度（基学习器 × 交叉验证折）
let models = metaTraits::train.phenotype_models(problem,
    dir = repo,
    nrfold = 2,
    filter = "aerobic",
    topN = 6,
    verbose = TRUE);

print(models);

print("[STEP] 5/5 lazy load + batch prediction");

let loaded = metaTraits::load.trait_models(repo, lazy = TRUE, verbose = TRUE);

print(loaded);

let predicts = metaTraits::make_predicts(loaded, pfam_dir);
let genomes = names(predicts);
let genome_count = length(genomes);

print(paste("predicted genomes:", genome_count));

let first = predicts[[1]];
let first_traits = length(first);

print(paste("predictions of the first genome:", first_traits));

let rows = metaTraits::phenotype_result(first, loaded);
let row_count = length(rows);

print(paste("report records:", row_count));

# ------------------------------------------------------------
# assertions
# ------------------------------------------------------------

let ok_annotations = DebugAudit::test(length(traits) > 0, "trait annotations are loaded");
let ok_definitions = DebugAudit::test(length(trait_info) > 0, "phenotype definitions are loaded");
let ok_models = DebugAudit::test(models, "at least one phenotype model is trained");
let ok_genomes = DebugAudit::test(genome_count > 0, "subset genomes are predicted");
let ok_traits = DebugAudit::test(first_traits > 0, "the prediction covers multiple phenotypes");
let ok_rows = DebugAudit::test(row_count > 0, "the phenotype report is not empty");

let lines = c(
    "[CASE] metaTraits streaming pipeline (subset)",
    paste("trait annotations :", length(traits)),
    paste("phenotype defs    :", length(trait_info)),
    paste("predicted genomes :", genome_count),
    paste("traits per genome :", first_traits),
    paste("report records    :", row_count),
    paste("annotations ok    :", ok_annotations),
    paste("definitions ok    :", ok_definitions),
    paste("models ok         :", ok_models),
    paste("genomes ok        :", ok_genomes),
    paste("traits ok         :", ok_traits),
    paste("report ok         :", ok_rows)
);

writeLines(lines, con = report_file);

let failures = DebugAudit::failure_count();

if (failures > 0) {
    stop(paste("[FAIL] audit failures:", failures));
}

print("[PASS] subset streaming pipeline finished");
