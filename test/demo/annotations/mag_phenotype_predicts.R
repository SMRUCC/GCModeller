# ============================================================
# MAG 细胞表型预测注释（模型：G:\cell-render\data\phypat+PGL）
#
# 输入：
#   K:\cultral_medium\20261206\03_pfam\per_MAG   —— 215 个 MAG，各含 pfam_annotation.csv
#   K:\cultral_medium\20261206\05_taxonomy\mag_taxonomy.tsv —— MAG 的 7 级分类
# 输出（K:\cultral_medium\20261206\07_phenotypes）：
#   tables\mag_phenotypes_wide.csv   每行一个 MAG，列 = 35 个细胞表型的预测
#   tables\mag_phenotypes_long.csv   每行一个 (MAG, 表型)
#   tables\coverage.csv             MAG 的 Pfam 命中数与 "No robust majority" 比例
#   per_MAG\<MAG>.json              每个 MAG 的完整 TraitPrediction 数组
#   run_report.json                 DebugAudit 审计报告
#
# 涉及的 API：
#   load.trait_models(lazy = TRUE) / load.pfam_vocabulary / make_predicts(traits = ...)
#   其中 traits 过滤会让未选中的模型包完全不读盘（35/343）。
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

# Morphology 12 + Physiology 2 + Environmental preferences 20 + Safety 1 = 35
let cell_traits = c(
    "gram positive", "gram negative", "cell shape", "cell color", "cell color: yellow pigment",
    "flagellum arrangement", "cell length", "cell width", "cell length maximum", "cell length minimum",
    "cell width maximum", "cell width minimum",
    "presence of motility", "sporulation",
    "aerotolerant", "obligate aerobic", "obligate anaerobic", "acidophilic", "thermophilic", "capnophilic",
    "facultative anaerobe", "temperature growth", "temperature maximum", "temperature minimum",
    "pH growth", "pH maximum", "pH minimum", "salinity growth", "salinity maximum", "salinity minimum",
    "oxygen preference", "temperature preference", "pH preference", "salinity preference",
    "biosafety level"
);

let rank_cols = c("domain", "phylum", "class", "order", "family", "genus", "species");

print("[STEP] 1/6 prepare output folders");

let table_dir = file.path(out_dir, "tables");
let mag_out_dir = file.path(out_dir, "per_MAG");

if (!dir.exists(table_dir)) {
    dir.create(table_dir, recursive = TRUE);
}
if (!dir.exists(mag_out_dir)) {
    dir.create(mag_out_dir, recursive = TRUE);
}

print("[STEP] 2/6 load models (lazy) and vocabulary");

let svm = load.trait_models(repo, lazy = TRUE, verbose = TRUE);
let vocabulary = load.pfam_vocabulary(repo);

print(vocabulary);

DebugAudit::check(length(cell_traits) == 35, "35 cell phenotype traits are requested");

print("[STEP] 3/6 load MAG taxonomy");

let taxonomy = read.table(taxonomy_file, header = TRUE);
let taxonomy_mags = taxonomy[["MAG"]];

print(length(taxonomy_mags));

print("[STEP] 4/6 predict 215 MAGs (only the 35 selected models are loaded)");

let predicts = make_predicts(svm, mags_dir, traits = cell_traits);
let mags = names(predicts);

print(length(mags));
DebugAudit::mark("mags:predicted", length(mags));
DebugAudit::mark("traits:requested", length(cell_traits));

DebugAudit::check(length(mags) == 215, "215 MAGs are predicted");
DebugAudit::check(length(setdiff(mags, taxonomy_mags)) == 0, "every predicted MAG has a taxonomy row");
DebugAudit::check(length(setdiff(taxonomy_mags, mags)) == 0, "every taxonomy MAG is predicted");

print("[STEP] 5/6 write wide / long tables and per-MAG json");

let header_wide = "MAG";
let header_long = "MAG,domain,phylum,class,order,family,genus,species,trait_name,data_type,unit,group_1,group_2,predict,confidence";

for (let r in rank_cols) {
    header_wide = paste0(header_wide, ",", r);
}
for (let t in cell_traits) {
    header_wide = paste0(header_wide, ",", t);
}

let wide_lines = c(header_wide);
let long_lines = c(header_long);
let coverage_lines = c("MAG,n_pfams,n_no_robust_majority,ratio");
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
    if (length(trait_col) != 35) {
        DebugAudit::check(FALSE, paste0(mag, " returns ", length(trait_col), " traits instead of 35"));
    }

    # 预测数组的顺序是 index.json 里的训练顺序，不是 cell_traits 的顺序：
    # 用 match 把每一列按 cell_traits 重新对齐，宽表的表头才是对的
    let idx = match(cell_traits, trait_col);

    if (length(which(idx == -1)) != 0) {
        stop(paste0("[FAIL] some requested traits are missing in ", mag));
    }
    if (length(reference_traits) == 0) {
        reference_traits = trait_col;
    }

    let tid = ti[1];
    let taxo = paste0(taxonomy[["domain"]][tid], ",", taxonomy[["phylum"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["class"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["order"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["family"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["genus"]][tid]);
    taxo = paste0(taxo, ",", taxonomy[["species"]][tid]);

    let wide = paste0(mag, ",", taxo);
    let no_robust = 0;

    for (let k in seq(1, length(cell_traits))) {
        let slot = idx[k];

        wide = paste0(wide, ",", pred_col[slot]);

        # R# 的 paste0 会把同一个字面量参数当成重名参数（Key: "," 冲突），
        # 所以这里一行一个分隔符，不要在一次调用里重复写 ","
        let line = paste0(mag, ",", taxo);
        line = paste0(line, ",", cell_traits[k]);
        line = paste0(line, ",", dtype_col[slot]);
        line = paste0(line, ",", unit_col[slot]);
        line = paste0(line, ",", g1_col[slot]);
        line = paste0(line, ",", g2_col[slot]);
        line = paste0(line, ",", pred_col[slot]);
        line = paste0(line, ",", conf_col[slot]);

        long_lines = c(long_lines, line);

        if (pred_col[slot] == "No robust majority") {
            no_robust = no_robust + 1;
        }
    }

    wide_lines = c(wide_lines, wide);

    let n_pfams = nrow(pfam_counts[[mag]]);
    let ratio = round(no_robust / length(trait_col), 4);
    let cov = paste0(mag, ",", n_pfams);

    cov = paste0(cov, ",", no_robust);
    cov = paste0(cov, ",", ratio);

    coverage_lines = c(coverage_lines, cov);

    writeLines(jsonlite::toJSON(one), con = file.path(mag_out_dir, paste0(mag, ".json")));
}

print(wide_lines[2]);

print("[STEP] 6/6 write files and report");

writeLines(wide_lines, con = file.path(table_dir, "mag_phenotypes_wide.csv"));
writeLines(long_lines, con = file.path(table_dir, "mag_phenotypes_long.csv"));
writeLines(coverage_lines, con = file.path(table_dir, "coverage.csv"));

DebugAudit::mark("rows:wide", length(wide_lines) - 1);
DebugAudit::mark("rows:long", length(long_lines) - 1);
DebugAudit::check(length(wide_lines) - 1 == 215, "wide table has 215 data rows");
DebugAudit::check(length(long_lines) - 1 == 215 * 35, "long table has 215 x 35 data rows");
DebugAudit::check(length(reference_traits) == 35, "reference trait order has 35 traits");
DebugAudit::check(length(which(match(cell_traits, reference_traits) == -1)) == 0,
                  "every requested cell phenotype is predicted");
DebugAudit::check(length(which(match(reference_traits, cell_traits) == -1)) == 0,
                  "every predicted trait is a requested cell phenotype");

DebugAudit::save_report(file.path(out_dir, "run_report.json"));

print(DebugAudit::dump());

let failures = DebugAudit::failure_count();

if (failures != 0) {
    stop(paste0("[FAIL] ", failures, " assertion(s) failed, see run_report.json"));
}

print("[PASS] MAG cell phenotype prediction finished");
