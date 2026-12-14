# ============================================================
# CataPro 生产脚本 1/2：酶催化活性参数预测
#
# 输入 CSV 必须包含三列（列名大小写敏感）：
#   fasta_id, sequence, smiles
# 示例：
#   fasta_id,sequence,smiles
#   seq1,MTESPTTHHGAAPPDSVATPV,CCO
#
# 输出：
#   /opt/catapro/output/catapro_predictions.csv
#
# 运行（R# 运行时路径按实际安装位置调整）：
#   cd /opt/Rsharp/App/net10.0
#   ./R# /opt/scripts/catapro_predict.R --attach /opt/GCModeller --debug=none
# ============================================================

imports "catapro" from "molecular_kit";

# ---------------- 生产环境配置 ----------------
let prot_t5 = "/opt/t5/prot_t5_xl_half_uniref50-enc";
let molt5 = "/opt/t5/molt5-base-smiles2caption";
let models = "/opt/catapro/models";

let input_csv = "/opt/catapro/input/predict_input.csv";
let output_dir = "/opt/catapro/output";
let output_csv = "/opt/catapro/output/catapro_predictions.csv";

print("[STEP] 1/4 check input");
if (!file.exists(input_csv)) {
    stop(paste0("[FAIL] input csv not found: ", input_csv));
}

let input = read.csv(input_csv);
print(paste0("[INFO] input rows: ", nrow(input)));

if (nrow(input) == 0) {
    stop("[FAIL] input csv is empty");
}
if (!any(names(input) == "fasta_id")) {
    stop("[FAIL] input csv must contain column: fasta_id");
}
if (!any(names(input) == "sequence")) {
    stop("[FAIL] input csv must contain column: sequence");
}
if (!any(names(input) == "smiles")) {
    stop("[FAIL] input csv must contain column: smiles");
}

let sequences = input$sequence;
let smiles = input$smiles;
let ids = input$fasta_id;

if (length(sequences) != length(smiles)) {
    stop("[FAIL] sequence and smiles length mismatch");
}

print("[STEP] 2/4 load T5 encoders");
let t5 = catapro::catapro_t5_load(prot_t5, molt5);
print(catapro::catapro_t5_info(t5));

print("[STEP] 3/4 load official CataPro models and predict");
let result = catapro::catapro_predict(
    t5,
    sequences,
    smiles,
    models,
    ids = ids);

print(result);
print(paste0("[INFO] predictions: ", nrow(result)));

if (nrow(result) != nrow(input)) {
    stop("[FAIL] prediction rows do not match input rows");
}

print("[STEP] 4/4 write result");
if (!file.exists(output_dir)) {
    dir.create(output_dir, recursive = TRUE, showWarnings = FALSE);
}

write.csv(result, file = output_csv, row.names = FALSE);

print(paste0("[PASS] predictions written: ", output_csv));
print("[NOTE] columns kcat / Km / kcat_over_Km are log10 values.");
