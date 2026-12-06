# ============================================================
# metaTraits 表型模型训练（同时兼容两种 Pfam 注释输入布局）
#
#   布局 A  bacterials
#     每个物种一级子目录，目录名 = 物种学名，目录内是 pfam_annotation.csv
#     → 一个物种一个样本（1195 个）
#
#   布局 B  bacterial_strains
#     根目录下直接平铺数十个 csv，文件名 = 菌株名
#     → 一个菌株一个样本（26196 个），不会合并到同一个物种下；
#        菌株通过「最长前缀」继承其物种的表型标注
#
# 重构后的 ProfileMatrix 调用链：
#   pfam_profile(dir, maxGenomes)              -> ProfileMatrix（自动识别两种布局）
#   pfam.embedding(matrix, minGenomes, encoding) -> PfamEmbedding
#   phenotype.problem(traits, annotations, matrix, embedding) -> TraitTrainingSet
#   train.phenotype_models(dataset, dir = ..., ipc = TRUE)    -> ModelLoader
#
# 断点续训：
#   训练开始就会把 pfam_vocabulary.json 与 index.json 写进仓库，之后每完成一个
#   表型再刷新一次索引，因此中断后仓库仍然可加载。重跑本脚本时若仓库里已有词表，
#   自动改用它（load.pfam_vocabulary）对齐新注释，并只训练尚未完成的表型。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "K:\cultral_medium\metaTraits_train_bacterials.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

# ------------------------------------------------------------
# 输入布局：TRUE = 菌株级（bacterial_strains），FALSE = 物种级（bacterials）
# 两种布局各自写进独立的模型仓库，避免样本语义混在一起
#
#   bacterial_strains 的每一行 csv 文件名即菌株名，一个菌株一个样本；
#   它通过「最长前缀」继承所属物种的表型标注（例如
#   Acetilactobacillus jinshanensis BJ01 匹配 Acetilactobacillus jinshanensis），
#   不同菌株不会被合并到一起。
# ------------------------------------------------------------
let use_strains = TRUE;

let layout_name = "bacterials";
let pfam_dir = here("bacterials");
let repo = here("metaTraits_bacterials");

if (use_strains) {
    layout_name = "bacterial_strains";
    pfam_dir = here("bacterial_strains");
    repo = here("metaTraits_strains");
}

let report = here("metaTraits_train_bacterials_report.json");

# ------------------------------------------------------------
# 校准旋钮（先小批量跑通，再逐步放量到 0 = 不限制）
# ------------------------------------------------------------
# 每个物种（属名 + 种加词）最多抽多少个菌株样本参与训练，0 = 不抽样。
# 菌株级数据里同一个物种常有几十上百个菌株，全量训练既慢又吃内存；
# 每个物种留几个代表样本即可覆盖物种内的表型多样性，其余样本留作验证
let strains_per_species = 5;
# 抽样随机种子：物种内按名字排序后洗牌，种子固定 => 抽到的样本完全可复现
let sample_seed = 1234;
# 额外的样本数量上限：按样本名排序后取前 N 个，0 = 不限制。
# 注意要大于 min_genomes，否则剪枝会把词表清空（dims=0，装配不出样本）
let max_strains = 0;
# 参与训练的表型数量上限（等价于 topN），0 = 全部（2652 个）
let max_traits = 0;
# 词表剪枝阈值：某个 PF 至少在多少个样本之中出现过才保留。
# 菌株级数据（2.6 万样本）取 10 会得到 1.3 万维，单表型稠密载荷超过 IPC 框架
# 2 GB 的流上限；提到 300 之后维度降到数千，低频 PF 本来就是噪声
let min_genomes = 350;
# 交叉验证折数
let nrfold = 5;
# 精简模式：XGBoost 轮数 / 随机森林树数减半，首版模型建议开启
let compact_mode = TRUE;
# IPC 并发子进程数（0 = 自动取 CPU 逻辑核数）
let n_threads = 20;

print("[STEP] 1/5 载入表型定义与表型标注");

let trait_info = metaTraits::load.phenotype_traits(
    system.file("data/phenotype_traits_and_types.csv", package = "GCModeller")
);
let traits = metaTraits::load.trait_annotations(
    c(
        here("gtdb_species_summary_bacterials.tsv"),
        here("ncbi_species_summary_bacterials.tsv")
    )
);

print(length(trait_info));
print(length(traits));

DebugAudit::mark("layout", layout_name);
DebugAudit::mark("traits", length(trait_info));
DebugAudit::mark("annotations", length(traits));

print("[STEP] 2/5 构建 Pfam 计数矩阵（ProfileMatrix）");

# perSpecies 抽样发生在「解析之前」：被裁掉的注释表根本不会被读进内存。
# 菌株级数据 2.6 万份按 5/物种 抽样后约 6 千份，训练耗时与内存降到约 1/4
let matrix = metaTraits::pfam_profile(
    pfam_dir,
    maxGenomes = max_strains,
    perSpecies = strains_per_species,
    sampleSeed = sample_seed
);

print(matrix);

print("[STEP] 3/5 构建词表与嵌入配置");

# 断点续训：仓库里已经落盘了词表时直接复用它（新注释按旧特征空间对齐），
# 只训练 index.json 里尚未完成的表型；没有词表时才按本轮矩阵重新剪枝。
# 训练一开始就会把词表和一份索引写进仓库，中断之后仓库依然可加载。
let embedding = NULL;
let vocabulary_mode = "rebuilt";

if (file.exists(file.path(repo, "pfam_vocabulary.json"))) {
    embedding = metaTraits::load.pfam_vocabulary(repo = repo);
    vocabulary_mode = "resumed";
} else {
    embedding = metaTraits::pfam.embedding(matrix, minGenomes = min_genomes, encoding = "normalized");
}

print(embedding);
DebugAudit::mark("vocabulary", vocabulary_mode);

print("[STEP] 4/5 装配训练集（菌株级布局下每个菌株是独立样本）");

let dataset = trait_info
|> phenotype.problem(traits, matrix, embedding)
;

# 输出形如 "1195 genomes, 2652 traits, ..."：
# 若 genomes 数量为 0，说明样本名与表型标注表的物种名没有匹配上
print(dataset);

print("[STEP] 5/5 训练表型模型（IPC 多进程）");

let svm = train.phenotype_models(
    dataset,
    dir = repo,
    topN = max_traits,
    nrfold = nrfold,
    compact = compact_mode,
    ipc = TRUE,
    threads = n_threads,
    resume_training = TRUE,
    verbose = TRUE
);

print(svm);

# 模型仓库必须可读（index.json 缺失会抛异常）
let restored = tryCatch(
    load.trait_models(repo = repo, lazy = TRUE),
    error = function(e) stop("[FAIL] the model repository can not be loaded")
);

print(restored);
DebugAudit::mark("reload", "ok");

let failures = DebugAudit::failure_count();

DebugAudit::save_report(report);
print(DebugAudit::dump());
print(report);

if (failures > 0) {
    stop("[FAIL] some assertions failed, see the debug audit report");
}

print("[PASS] metaTraits phenotype training finished");
