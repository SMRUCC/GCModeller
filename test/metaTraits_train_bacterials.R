# ============================================================
# metaTraits 全量训练（K:\cultral_medium\bacterials 数据）
#
# 与 trait.R 的差异：
#   1. pfam 注释文件名显式指定为 ``pfam_annotation.csv``
#      （bacterials 目录用的是这个名字，pfam 目录用的是 Pfam.csv）；
#   2. 显式指定 topN 便于先做校准再放量；
#   3. 训练走 IPC 多进程（ipc = TRUE），每一种表型运行在一个独立的 batch 子进程里。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\metaTraits_train_bacterials.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let data_dir = "K:\\cultral_medium";
let pfam_dir = "K:\\cultral_medium\\bacterials";
let pfam_file = "pfam_annotation.csv";
let repo = "K:\\cultral_medium\\metaTraits";
let report = "G:\\GCModeller\\test\\metaTraits_train_bacterials_report.json";

# 本次训练的表型数量上限：0 表示全部训练；先取小值做校准
let max_traits = 3;
# 精简模式（XGBoost 轮数 / 随机森林树数减半），全量首版训练建议开启
let compact_mode = TRUE;
# 交叉验证折数
let nrfold = 5;

print("[STEP] 1/4 load phenotype traits and annotations");

let trait_info = metaTraits::load.phenotype_traits(
    system.file("data/phenotype_traits_and_types.csv", package = "GCModeller")
);
let traits = metaTraits::load.trait_annotations(
    c(
        "K:\\cultral_medium\\gtdb_species_summary_bacterials.tsv",
        "K:\\cultral_medium\\ncbi_species_summary_bacterials.tsv"
    )
);

print(length(trait_info));
print(length(traits));

DebugAudit::mark("traits", length(trait_info));
DebugAudit::mark("annotations", length(traits));

print("[STEP] 2/4 build the pfam embedding (filename = pfam_annotation.csv)");

let embedding = metaTraits::pfam.embedding(pfam_dir, minGenomes = 10, filename = pfam_file);

print(embedding);
DebugAudit::mark("embedding", "created");

print("[STEP] 3/4 build the trait training dataset");

let dataset = trait_info
|> phenotype.problem(traits, pfam_dir, embedding, filename = pfam_file)
;

print(dataset);

print("[STEP] 4/4 train the phenotype models with the ipc multi-process mode");

let svm = train.phenotype_models(
    dataset,
    dir = repo,
    topN = max_traits,
    nrfold = nrfold,
    compact = compact_mode,
    ipc = TRUE,
    verbose = TRUE
);

print(svm);

let failures = DebugAudit::failure_count();

DebugAudit::save_report(report);
print(DebugAudit::dump());
print(report);

if (failures > 0) {
    stop("[FAIL] some assertions failed, see the debug audit report");
}

print("[PASS] metaTraits phenotype training finished");
