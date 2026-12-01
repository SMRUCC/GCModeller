# ============================================================
# metaTraits 全量训练脚本（1195 基因组 × 2652 表型）
#
# 内存要点（优化前会在 128GB 机器上直接耗尽内存）：
#   1. 不要再用 read.pfam_proteomes() 把全部蛋白质组读进 R 变量：
#      直接把目录传给 pfam.embedding / phenotype.problem，底层会按计数流式
#      读取，每个基因组解析完立即释放。
#   2. train.phenotype_models(dir = ...) 是流式训练：每训练完一个表型立即写盘
#      并释放模型对象，峰值内存与表型总数无关。
#   3. load.trait_models(lazy = TRUE) 只读索引，预测时按需加载单个模型。
#   4. make_predicts(models, 目录) 以「模型外层、基因组内层」的方式预测，
#      同一时刻内存中只有一个模型。
#
# 运行前建议：先跑 trait_svm_subset.R 确认管线可用（24 个基因组的子集）。
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";

let pfam_dir = "K:\cultral_medium\bacterials";
let repo = "Z:/metaTraits/";

let traits = metaTraits::load.trait_annotations(c(
    "K:\cultral_medium\gtdb_species_summary_bacterials.tsv",
    "K:\cultral_medium\ncbi_species_summary_bacterials.tsv"));
let trait_info = metaTraits::load.phenotype_traits("G:\GCModeller\data\phenotype_traits_and_types.csv");

# 目录输入 = 流式计数；minGenomes 提高可以显著缩小词表（省内存也更快）
let embedding = metaTraits::pfam.embedding(pfam_dir, minGenomes = 1);

# threads 不写 = 自动使用全部 CPU 逻辑核（再按内存预算收敛）。
# 单表型内部（基学习器 × 交叉验证折）也会自动分配剩余槽位。
# 如果想更快拿到第一版模型，可以加 compact = TRUE：XGBoost 轮数 30 -> 10、
# 随机森林树数 100 -> 30（XGBoost 是单表型里最慢且无法并行的成员）。
let svm = trait_info
    |> phenotype.problem(traits, pfam_dir, embedding)
    |> train.phenotype_models(dir = repo, verbose = TRUE)
;

print(svm);

# 流式训练已经把模型写进 repo 了，这里再调用一次是幂等的（不会重复写盘）
svm |> save.trait_models(dir = repo);

# 预测：懒加载 + 批量预测（模型外层循环）
svm = load.trait_models(repo = repo, lazy = TRUE);

let test = svm |> make_predicts(pfam_dir);

test
    |> phenotype_result(models = svm)
    |> jsonlite::toJSON()
    |> writeLines(con = "Z:/metaTraits/test_result.json");
