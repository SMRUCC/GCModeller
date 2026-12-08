# ============================================================
# 微生物群落交叉喂养网络 R# 脚本测试
#
# 验证内容：
#   1. load_report 可以把 per_MAG 目录下的全部菌株表型注释加载为 CLR 对象；
#   2. crossfeed_network 可以基于这些注释组装交叉喂养网络；
#   3. crossfeed_edges / links / nodes / resources 可以导出四张表；
#   4. write.crossfeed 可以把四张表落盘为 CSV。
#
# 运行：
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\demo\annotations\mag_crossfeed.R" --attach "G:\GCModeller" --debug=none
#
# 前置：
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

require(GCModeller);

imports "metaTraits" from "annotationKit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let mag_dir = "K:\cultral_medium\20261206\07_phenotypes\per_MAG";
let out_dir = "G:\GCModeller\test\crossfeed_output";
let report_file = "G:\GCModeller\test\crossfeed_output\crossfeed_test_report.json";

print("[STEP] 1/6 load the phenotype reports");

let files = list.files(mag_dir, pattern = "*.json");

if (length(files) == 0) {
    stop("[FAIL] no phenotype report file was found in the per_MAG directory");
}

print(length(files));

files = as.list(files, names = basename(files));

let strains_phenotype = lapply(tqdm(files), path => load_report(path));

print(str(strains_phenotype));

if (DebugAudit::test(length(strains_phenotype) == length(files), "all strains were loaded") != TRUE) {
    stop("[FAIL] the loaded strain count is not equal to the file count");
}

print("[STEP] 2/6 build the cross-feeding network");

let net = metaTraits::crossfeed_network(strains_phenotype, minSpecificity = 0.3);

print(net);

DebugAudit::mark("network", net);

print("[STEP] 3/6 export the resource-level edges");

let edges = metaTraits::crossfeed_edges(net);

print(nrow(edges));
print(edges);

let edges_ok = DebugAudit::test(nrow(edges) > 0, "the cross-feeding network has edges");

if (edges_ok != TRUE) {
    stop("[FAIL] the cross-feeding network has no edge at all");
}

let edge_frame = as.data.frame(net);

print(nrow(edge_frame));

if (DebugAudit::test(nrow(edge_frame) == nrow(edges), "as.data.frame of the network equals the edge table") != TRUE) {
    stop("[FAIL] as.data.frame of the cross-feeding network is inconsistent with crossfeed_edges");
}

print("[STEP] 4/6 export the strain-pair links");

let links = metaTraits::crossfeed_links(net);

print(nrow(links));
print(links);

if (DebugAudit::test(nrow(links) > 0, "the aggregated links table is not empty") != TRUE) {
    stop("[FAIL] the aggregated links table is empty");
}

if (DebugAudit::test(nrow(links) <= nrow(edges), "the aggregated link count does not exceed the edge count") != TRUE) {
    stop("[FAIL] the aggregated link count exceeds the resource-level edge count");
}

print("[STEP] 5/6 export the node degree and the resource diagnostics");

let nodes = metaTraits::crossfeed_nodes(net);

print(nrow(nodes));
print(nodes);

if (DebugAudit::test(nrow(nodes) == length(files), "every strain is a node of the network") != TRUE) {
    stop("[FAIL] the node count does not match the strain count");
}

let resources = metaTraits::crossfeed_resources(net);

print(nrow(resources));
print(resources);

if (DebugAudit::test(nrow(resources) > 0, "the resource diagnostics table is not empty") != TRUE) {
    stop("[FAIL] the resource diagnostics table is empty");
}

print("[STEP] 6/6 write the network tables to disk");

let written = metaTraits::write.crossfeed(net, out_dir);

print(written);

let outputs = list.files(out_dir, pattern = "*.csv");

print(basename(outputs));

if (DebugAudit::test(length(outputs) == 4, "four network tables were written to disk") != TRUE) {
    stop("[FAIL] the cross-feeding network tables were not written correctly");
}

DebugAudit::save_report(report_file);

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] unexpected audit failures");
}

print("[PASS] all cross-feeding network checks passed");
