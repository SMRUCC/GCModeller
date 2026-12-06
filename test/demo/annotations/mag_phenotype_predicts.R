# ============================================================
# MAG 细胞表型预测注释（模型：G:\cell-render\data\phypat+PGL）
#
# 范围：模型仓库里**全部训练成功**的表型（343 个）× 全部 215 个 MAG。
#
# 输入：
#   K:\cultral_medium\20261206\03_pfam\per_MAG   —— 215 个 MAG，各含 pfam_annotation.csv
#   K:\cultral_medium\20261206\05_taxonomy\mag_taxonomy.tsv —— MAG 的 7 级分类
# 输出（K:\cultral_medium\20261206\07_phenotypes）：
#   tables\mag_phenotypes_wide.csv   每行一个 MAG，列 = 全部 trained 表型的预测
#   tables\mag_phenotypes_long.csv   每行一个 (MAG, 表型)
#   tables\coverage.csv             MAG 的 Pfam 命中数与 "No robust majority" 比例
#   per_MAG\<物种名>.json           每个 MAG 的完整 TraitPrediction 数组，
#                                  文件名使用 taxonomy 里的物种注释名
#                                  （物种空缺时退化为「属名 MAG_xxx」）
#   run_report.json                 DebugAudit 审计报告
#
# 涉及的 API：
#   jsonlite::fromJSON(index.json) 读出全部 status = trained 的表型名
#   load.trait_models(lazy = TRUE) / load.pfam_vocabulary / make_predicts(traits = ...)
#   其中 traits 过滤会让未选中的模型包完全不读盘（343/2662）。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\demo\annotations\mag_phenotype_predicts.R" --attach "G:\GCModeller" --debug=none
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let repo = "G:/cell-render/data/phypat+PGL";
let mags_dir = "K:/cultral_medium/20261206/03_pfam/per_MAG";
let taxonomy_file = "K:/cultral_medium/20261206/05_taxonomy/mag_taxonomy.tsv";
let out_dir = "K:/cultral_medium/20261206/07_phenotypes";

let rank_cols = c("domain", "phylum", "class", "order", "family", "genus", "species");

print("[STEP] 1/7 prepare output folders");

let table_dir = file.path(out_dir, "tables");
let mag_out_dir = file.path(out_dir, "per_MAG");

if (!dir.exists(table_dir)) {
    dir.create(table_dir, recursive = TRUE);
}
if (!dir.exists(mag_out_dir)) {
    dir.create(mag_out_dir, recursive = TRUE);
}

print("[STEP] 2/7 read the trained traits from index.json");

# index.json 里有 2662 条记录，其中 2319 条是 skipped（样本不足/单类别），
# 只挑 status = trained 的记录参与预测
let index = jsonlite::fromJSON(file.path(repo, "index.json"));
let trained_traits = c();

for (let record in index$models) {
    if (record$status == "trained") {
        trained_traits = c(trained_traits, record$trait_name);
    }
}

print(length(trained_traits));
print(trained_traits[1]);

DebugAudit::mark("traits:trained", length(trained_traits));
DebugAudit::check(length(trained_traits) > 0, "the model repository has trained traits");

print("[STEP] 3/7 load models (lazy) and vocabulary");

let svm = load.trait_models(repo, lazy = TRUE, verbose = TRUE);
let vocabulary = load.pfam_vocabulary(repo);

print(vocabulary);

print("[STEP] 4/7 load MAG taxonomy");

let taxonomy = read.table(taxonomy_file, header = TRUE);
let taxonomy_mags = taxonomy[["MAG"]];

print(length(taxonomy_mags));

print("[STEP] 5/7 predict 215 MAGs (only the trained models are loaded)");

let predicts = make_predicts(svm, mags_dir, traits = trained_traits);
let mags = names(predicts);

print(length(mags));
DebugAudit::mark("mags:predicted", length(mags));

DebugAudit::check(length(mags) == 215, "215 MAGs are predicted");
DebugAudit::check(length(setdiff(mags, taxonomy_mags)) == 0, "every predicted MAG has a taxonomy row");
DebugAudit::check(length(setdiff(taxonomy_mags, mags)) == 0, "every taxonomy MAG is predicted");

print("[STEP] 6/7 write wide / long tables and per-MAG json");

# CSV 转义：predict 值里可能含逗号（例如 "monotrichous, polar"），
# 表型名里也可能含逗号（"carbon source: 2,3-butanediol"）。
# R# 没有可用的 gsub，这里统一用 chr(34) 生成引号字段。
let quote = chr(c(34));
let display_traits = c();

for (let t in trained_traits) {
    let d = paste0(quote, t);
    d = paste0(d, quote);

    display_traits = c(display_traits, d);
}

let header_wide = "MAG";
let header_long = "MAG,domain,phylum,class,order,family,genus,species,trait_name,data_type,unit,group_1,group_2,predict,confidence";

for (let r in rank_cols) {
    header_wide = paste0(header_wide, ",", r);
}
for (let t in display_traits) {
    header_wide = paste0(header_wide, ",", t);
}

let wide_lines = c(header_wide);
let long_lines = c(header_long);
let coverage_lines = c("MAG,species_label,n_pfams,n_no_robust_majority,ratio");
let reference_traits = c();
let pfam_counts = read.pfam_counts(mags_dir);

for (let mag in mags) {
    let one = predicts[[mag]];
    let df = as.data.frame(one);
    let trait_col = rownames(df);
    let pred_col = df[["predict"]];
    let conf_col = df[["confidence"]];
    let dtype_col = df[["data_type"]];
    let unit_col = df[["unit"]];
    let g1_col = df[["group_1"]];
    let g2_col = df[["group_2"]];
    let ti = which(taxonomy_mags == mag);

    if (length(ti) != 1) {
        stop(paste0("[FAIL] taxonomy row not found for: ", mag));
    }
    if (length(trait_col) != length(trained_traits)) {
        DebugAudit::check(FALSE, paste0(mag, " returns ", length(trait_col), " traits instead of ", length(trained_traits)));
    }

    # 预测数组的顺序是 index.json 里的训练顺序：
    # 用 match 把每一列按 trained_traits 重新对齐，宽表的表头才是对的
    let idx = match(trained_traits, trait_col);

    if (length(which(idx == -1)) != 0) {
        stop(paste0("[FAIL] some trained traits are missing in ", mag));
    }
    if (length(reference_traits) == 0) {
        reference_traits = trait_col;
    }

    let tid = ti[1];

    # per_MAG 的 json 文件名用物种注释名；物种为空的 MAG 退化为「属名 MAG_xxx」
    let species = paste0(taxonomy[["species"]][tid]);
    let label = species;

    if (label == "") {
        label = paste0(taxonomy[["genus"]][tid], " ");
        label = paste0(label, mag);
    }

    let taxo = paste0(taxonomy[["domain"]][tid], ",", taxonomy[["phylum"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["class"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["order"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["family"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["genus"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["species"]][tid]);

    let wide = paste0(mag, ",", taxo);
    let mag_lines = c();
    let no_robust = 0;

    for (let k in seq(1, length(trained_traits))) {
        let slot = idx[k];
        let pv = paste0(quote, pred_col[slot]);

        pv = paste0(pv, quote);

        wide = paste0(wide, ",", pv);

        # R# 的 paste0 会把同一个字面量参数当成重名参数（Key: "," 冲突），
        # 所以这里一行一个分隔符，不要在一次调用里重复写 ","
        let line = paste0(mag, ",", taxo);
        line = paste0(line, ",", display_traits[k]);
        line = paste0(line, ",", dtype_col[slot]);
        line = paste0(line, ",", unit_col[slot]);
        line = paste0(line, ",", g1_col[slot]);
        line = paste0(line, ",", g2_col[slot]);
        line = paste0(line, ",", pv);
        line = paste0(line, ",", conf_col[slot]);

        if (k == 1) {
            mag_lines = c(line);
        } else {
            mag_lines = c(mag_lines, line);
        }

        if (pred_col[slot] == "No robust majority") {
            no_robust = no_robust + 1;
        }
    }

    wide_lines = c(wide_lines, wide);
    long_lines = c(long_lines, mag_lines);

    let n_pfams = nrow(pfam_counts[[mag]]);
    let ratio = round(no_robust / length(trained_traits), 4);
    let cov = paste0(mag, ",", label);

    cov = paste0(cov, ",", n_pfams);
    cov = paste0(cov, ",", no_robust);
    cov = paste0(cov, ",", ratio);

    coverage_lines = c(coverage_lines, cov);

    writeLines(jsonlite::toJSON(one), con = file.path(mag_out_dir, paste0(label, ".json")));
    write.csv(as.data.frame(one), file = file.path(mag_out_dir, paste0(label, ".csv")), row.names = TRUE);
}

print(wide_lines[2]);

print("[STEP] 7/7 write files and report");

writeLines(wide_lines, con = file.path(table_dir, "mag_phenotypes_wide.csv"));
writeLines(long_lines, con = file.path(table_dir, "mag_phenotypes_long.csv"));
writeLines(coverage_lines, con = file.path(table_dir, "coverage.csv"));

let expected_long = 215 * length(trained_traits);

DebugAudit::mark("rows:wide", length(wide_lines) - 1);
DebugAudit::mark("rows:long", length(long_lines) - 1);
DebugAudit::mark("rows:long-expected", expected_long);
DebugAudit::check(length(wide_lines) - 1 == 215, "wide table has 215 data rows");
DebugAudit::check(length(long_lines) - 1 == expected_long, "long table has 215 x trained traits data rows");
DebugAudit::check(length(reference_traits) == length(trained_traits), "reference trait order matches the trained trait count");
DebugAudit::check(length(which(match(trained_traits, reference_traits) == -1)) == 0,
                  "every trained trait is predicted");
DebugAudit::check(length(which(match(reference_traits, trained_traits) == -1)) == 0,
                  "every predicted trait is a trained trait");

DebugAudit::save_report(file.path(out_dir, "run_report.json"));

print(DebugAudit::dump());

let failures = DebugAudit::failure_count();

if (failures != 0) {
    stop(paste0("[FAIL] ", failures, " assertion(s) failed, see run_report.json"));
}

print("[PASS] MAG phenotype prediction finished");
