# ============================================================
# metaTraits IPC 多进程训练 R# 脚本测试
#
# 验证内容：
#   1. train.phenotype_models(ipc = TRUE) 的多进程落盘路径可以正常产出模型仓库；
#   2. train.phenotype_models(ipc = FALSE) 的多线程路径产物与之一致（同样写出仓库）；
#   3. 产物可以被 load.trait_models 懒加载。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\metaTraits_ipc_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let pfam_dir = "K:\\cultral_medium\\pfam";
let ipc_repo = "K:\\cultral_medium\\ipc_test\\ipc";
let thr_repo = "K:\\cultral_medium\\ipc_test\\threads";
let ipc_index_file = "K:\\cultral_medium\\ipc_test\\ipc\\index.json";
let thr_index_file = "K:\\cultral_medium\\ipc_test\\threads\\index.json";
let report = "G:\\GCModeller\\test\\metaTraits_ipc_test_report.json";

print("[STEP] 1/5 load phenotype traits and annotations");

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

DebugAudit::check(length(trait_info) > 100, "phenotype traits table loaded");
DebugAudit::mark("traits", length(trait_info));

print("[STEP] 2/5 build the pfam embedding");

# minGenomes = 1 表示不剪枝（K:\cultral_medium 的数据量下这是唯一能得到非空词表的设置）
let embedding = metaTraits::pfam.embedding(pfam_dir, minGenomes = 1);

print(embedding);
DebugAudit::mark("embedding", "created");

print("[STEP] 3/5 build the trait training dataset");

let dataset = trait_info
|> phenotype.problem(traits, pfam_dir, embedding)
;

print(dataset);
DebugAudit::mark("dataset", "created");

print("[STEP] 4/5 train with the ipc multi-process mode");

let svm_ipc = train.phenotype_models(
    dataset,
    dir = ipc_repo,
    topN = 4,
    nrfold = 3,
    compact = TRUE,
    ipc = TRUE,
    verbose = TRUE
);

print(svm_ipc);

let ipc_index = tryCatch(readLines(ipc_index_file), error = function(e) c());
let ipc_ok = DebugAudit::test(length(ipc_index) > 0, "ipc repository wrote index.json");

if (ipc_ok != TRUE) {
    stop("[FAIL] ipc multi-process training did not write index.json");
}

DebugAudit::mark("ipc:index", length(ipc_index));

print("[STEP] 5/5 train with the in-process multi-thread mode");

let svm_thr = train.phenotype_models(
    dataset,
    dir = thr_repo,
    topN = 4,
    nrfold = 3,
    compact = TRUE,
    ipc = FALSE,
    verbose = TRUE
);

print(svm_thr);

let thr_index = tryCatch(readLines(thr_index_file), error = function(e) c());
let thr_ok = DebugAudit::test(length(thr_index) > 0, "threaded repository wrote index.json");

if (thr_ok != TRUE) {
    stop("[FAIL] multi-thread training did not write index.json");
}

DebugAudit::mark("threads:index", length(thr_index));

# 两条路径必须产出一致规模的 index.json（单行 json，长度一致才说明记录数相同）
let ipc_text = ipc_index[1];
let thr_text = thr_index[1];

DebugAudit::mark("ipc:index-chars", length(strsplit(ipc_text, "")));
DebugAudit::mark("threads:index-chars", length(strsplit(thr_text, "")));

# 逐条记录的 trait_name 数量必须一致（调度器换实现后产物结构不能变）
let ipc_records = length(strsplit(ipc_text, "trait_name")) - 1;
let thr_records = length(strsplit(thr_text, "trait_name")) - 1;

DebugAudit::mark("ipc:records", ipc_records);
DebugAudit::mark("threads:records", thr_records);

let same_records = DebugAudit::test(ipc_records == thr_records, "ipc 与 threads 的索引记录数量一致");

if (same_records != TRUE) {
    stop("[FAIL] the ipc and threads repositories have different model record counts");
}

# 仓库可以被懒加载（index.json 缺失时 ModelLoader 会抛异常，这里必须不抛）
let restored = tryCatch(
    load.trait_models(repo = ipc_repo, lazy = TRUE),
    error = function(e) stop("[FAIL] the ipc model repository can not be loaded")
);

print(restored);
DebugAudit::mark("ipc:reload", "ok");

let failures = DebugAudit::failure_count();

DebugAudit::save_report(report);
print(DebugAudit::dump());
print(report);

if (failures > 0) {
    stop("[FAIL] some assertions failed, see the debug audit report");
}

print("[PASS] metaTraits ipc training test passed");
