# ============================================================
# gokit pfam2go GO annotation R# script test
#
# 目的：验证基于 PfamString 注释结果和 pfam2go.txt 的基因组 GO 注释流程
#   - go.annotation::read.pfam2go 解析 pfam2go.txt 映射表
#   - go.annotation::pfam2go 基于 PfamString 注释结果完成 GO 注释
#     （mapping 参数支持映射文件路径或 read.pfam2go 返回的映射对象）
#   - as.data.frame(AnnotationClusters) 导出蛋白水平注释表格
#
# 涉及的 API：
#   seqtoolkit::read.pfam_string      读取 Pfam.csv 为 PfamString 向量
#   go.annotation::read.pfam2go       解析 pfam2go.txt
#   go.annotation::pfam2go            Pfam 结构域注释 -> GO 注释
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\gokit_pfam2go_test.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "proteinKit" from "seqtoolkit";
imports "go.annotation" from "gokit";
imports "DebugAudit" from "devkit";

let pfam_csv = "N:/GMNDesigner/Acetoin/models_test2/tmp/CP073066/Pfam.csv";
let pfam2go_txt = "G:/GCModeller/data/pfam/pfam2go.txt";
let report = "G:/GCModeller/test/gokit_pfam2go_report.txt";
let audit_report = "G:/GCModeller/test/gokit_pfam2go_report.json";
let out_csv = "G:/GCModeller/test/gokit_pfam2go_output/go_annotation.csv";
let lines = c("[gokit pfam2go GO annotation test]");

DebugAudit::reset();

print("[STEP] 1/4 load pfam domain annotation table");
let pfam = read.pfam_string(pfam_csv);
let n_proteins = length(pfam);
DebugAudit::mark("pfam.proteins", n_proteins);
print(paste0("loaded proteins: ", n_proteins));
DebugAudit::check(n_proteins == 2298, "Pfam.csv should contain 2298 proteins");
lines = c(lines, paste0("[PASS] step 1: loaded ", n_proteins, " proteins"));

print("[STEP] 2/4 parse pfam2go mapping");
let mappings = go.annotation::read.pfam2go(pfam2go_txt);
let map_df = as.data.frame(mappings);
let n_map_records = nrow(map_df);
let n_map_go = length(unique(map_df$go_id));
let map_preview = head(map_df, 6);
print(map_preview);
DebugAudit::capture(map_preview);
DebugAudit::mark("pfam2go.records", n_map_records);
DebugAudit::mark("pfam2go.go_terms", n_map_go);
DebugAudit::check(n_map_records == 9906, "pfam2go.txt should contain 9906 mapping records");
DebugAudit::check(n_map_go == 2574, "pfam2go mapping should contain 2574 unique GO terms");
lines = c(lines, paste0("[PASS] step 2: parsed ", n_map_records, " pfam2go mapping records, ", n_map_go, " unique GO terms"));

print("[STEP] 3/4 assign GO terms using mapping file path");
let clusters = go.annotation::pfam2go(pfam, pfam2go_txt);
let table = as.data.frame(clusters);
let n_annotated = sum(table$n_go > 0);
let n_assignments = sum(table$n_go);
let table_preview = head(table, 10);
print(table_preview);
DebugAudit::capture(table_preview);
DebugAudit::mark("annotation.proteins", nrow(table));
DebugAudit::mark("annotation.annotated", n_annotated);
DebugAudit::mark("annotation.assignments", n_assignments);
DebugAudit::check(nrow(table) == 2298, "annotation table should contain 2298 proteins");
DebugAudit::check(n_annotated == 2092, "2092 proteins should be annotated with GO terms");
DebugAudit::check(n_assignments == 17906, "total unique protein-GO term assignments should be 17906");
lines = c(lines, paste0("[PASS] step 3: annotated ", n_annotated, " proteins with ", n_assignments, " GO term assignments"));

print("[STEP] 4/4 assign GO terms using parsed mapping vector");
let clusters2 = go.annotation::pfam2go(pfam, mappings);
let table2 = as.data.frame(clusters2);
let n_assignments2 = sum(table2$n_go);
DebugAudit::mark("annotation.vector.assignments", n_assignments2);
DebugAudit::check(nrow(table2) == 2298, "parsed mapping annotation table should contain 2298 proteins");
DebugAudit::check(n_assignments2 == 17906, "parsed mapping should produce the same GO assignments");
DebugAudit::check(sum(table2$n_go == table$n_go) == 2298, "parsed mapping and file mapping results should be identical");
lines = c(lines, "[PASS] step 4: parsed mapping vector produces the same annotation result");

write.csv(table, file = out_csv, row.names = TRUE);

DebugAudit::save_report(audit_report);
print(DebugAudit::dump());

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] unexpected DebugAudit failures");
}

lines = c(lines, "[PASS] all checks passed");
writeLines(lines, con = report);
print("[PASS] all checks passed");
print(paste0("[PASS] report: ", report));
print(paste0("[PASS] audit: ", audit_report));
print(paste0("[PASS] table: ", out_csv));
