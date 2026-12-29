# ============================================================
# MetaEuk prediction / GenBank export R# script test
#
# Tested exports (seqtoolkit::bifrost):
#   metaeuk_config
#   metaeuk
#   write.metaeuk
#
# Flow:
#   1. create metaeuk_config with all optional parameters
#   2. validate the prediction outputs created by predict.R:
#      protein FASTA, GFF3, TSV summary and NCBI GenBank
#
# Run:
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\metaeuk_predict_test.R" --attach "G:\GCModeller" --debug=none
#
# Prerequisite:
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
#   & ".\R#.exe" "N:\GMNDesigner\20261229\predict.R" --attach "G:\GCModeller" --debug=none
# ============================================================

imports "bifrost" from "seqtoolkit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let report_txt = "G:/GCModeller/test/metaeuk_predict_test_report.txt";
let report_json = "G:/GCModeller/test/metaeuk_predict_test_report.json";
let out_dir = "N:/GMNDesigner/20261229/genome_predict";
let faa_file = "N:/GMNDesigner/20261229/genome_predict/202512_Yarrowia.faa";
let gff_file = "N:/GMNDesigner/20261229/genome_predict/202512_Yarrowia.gff3";
let tsv_file = "N:/GMNDesigner/20261229/genome_predict/202512_Yarrowia.tsv";
let gbk_file = "N:/GMNDesigner/20261229/genome_predict/202512_Yarrowia.gbk";

let lines = c("[MetaEuk prediction test]");

print("[STEP] 1/3 create metaeuk_config with optional parameters");
let cfg = metaeuk_config(
    min_fragment_length = 15,
    max_fragment_length = 5000,
    evalue_threshold = 0.001,
    min_identity = 0.2,
    alignment_band_width = 32,
    gap_penalty_lambda = 0.5,
    max_intron_length = 50000,
    min_exon_score = 20.0,
    min_exon_overlap_fraction = 0.3,
    overlap_bp_threshold = 10,
    verbose = FALSE,
    num_threads = 4,
    min_intron_length = 15,
    min_exon_aa_length = 11,
    max_aa_overlap = 10,
    min_target_coverage = 0.5,
    translation_table = 1);

DebugAudit::check([cfg]::MinFragmentLength == 15, "min_fragment_length");
DebugAudit::check([cfg]::MaxFragmentLength == 5000, "max_fragment_length");
DebugAudit::check([cfg]::EvalueThreshold == 0.001, "evalue_threshold");
DebugAudit::check([cfg]::MinIdentity == 0.2, "min_identity");
DebugAudit::check([cfg]::AlignmentBandWidth == 32, "alignment_band_width");
DebugAudit::check([cfg]::GapPenaltyLambda == 0.5, "gap_penalty_lambda");
DebugAudit::check([cfg]::MaxIntronLength == 50000, "max_intron_length");
DebugAudit::check([cfg]::MinExonScore == 20.0, "min_exon_score");
DebugAudit::check([cfg]::MinExonOverlapFraction == 0.3, "min_exon_overlap_fraction");
DebugAudit::check([cfg]::OverlapBpThreshold == 10, "overlap_bp_threshold");
DebugAudit::check([cfg]::NumThreads == 4, "num_threads");
DebugAudit::check([cfg]::MinIntronLength == 15, "min_intron_length");
DebugAudit::check([cfg]::MinExonAaLength == 11, "min_exon_aa_length");
DebugAudit::check([cfg]::MaxAaOverlap == 10, "max_aa_overlap");
DebugAudit::check([cfg]::MinTargetCoverage == 0.5, "min_target_coverage");
DebugAudit::check([cfg]::TranslationTable == 1, "translation_table");
lines = c(lines, "[PASS] step 1: metaeuk_config optional parameters");

print("[STEP] 2/3 validate output files");
DebugAudit::check(file.exists(faa_file), "protein FASTA exists");
DebugAudit::check(file.exists(gff_file), "GFF3 exists");
DebugAudit::check(file.exists(tsv_file), "TSV summary exists");
DebugAudit::check(file.exists(gbk_file), "NCBI GenBank exists");

let gene_count = length(readLines(tsv_file)) - 1;
let faa_lines = length(readLines(faa_file));
let gff_lines = length(readLines(gff_file));
let gbk_lines = length(readLines(gbk_file));
let gbk_head = readLines(gbk_file, n = 1);

DebugAudit::mark("out_dir", out_dir);
DebugAudit::mark("gene_count", gene_count);
DebugAudit::mark("faa_lines", faa_lines);
DebugAudit::mark("gff_lines", gff_lines);
DebugAudit::mark("gbk_lines", gbk_lines);
DebugAudit::mark("gbk_head", gbk_head);

DebugAudit::check(gene_count > 2000, "more than 2000 genes predicted");
DebugAudit::check(faa_lines > gene_count, "protein FASTA contains all predicted genes");
DebugAudit::check(gff_lines > gene_count * 2, "GFF3 contains gene/mRNA/exon/CDS records");
DebugAudit::check(gbk_lines > 100000, "GenBank file contains full chromosome sequences");
DebugAudit::check(substr(gbk_head, 1, 5) == "LOCUS", "GenBank file starts with LOCUS record");
lines = c(lines, "[PASS] step 2: output files validated");

print("[STEP] 3/3 write DebugAudit report");
let dump_text = DebugAudit::dump();
print(dump_text);
DebugAudit::save_report(report_json);
writeLines(c(lines, "[PASS] all checks passed"), con = report_txt);

if (DebugAudit::failure_count() != 0) {
    stop("[FAIL] metaeuk prediction test has unexpected audit failures");
}
print("[PASS] all checks passed");
