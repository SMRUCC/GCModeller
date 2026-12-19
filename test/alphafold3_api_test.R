# ============================================================
# AlphaFold3 R# API end-to-end test
#
# Tested exports (molecular_kit::alphafold3):
#   alphafold3::af3_alphafold_entry
#   alphafold3::af3_download_alphafold_model
#   alphafold3::af3_pdb_sequence
#   alphafold3::af3_sequence_from_pdb
#   alphafold3::af3_sequence
#   alphafold3::af3_sequence_from_fasta
#   alphafold3::af3_to_fasta
#   alphafold3::af3_options
#   alphafold3::af3_predict
#   alphafold3::af3_primary
#   alphafold3::af3_sample_metrics
#   alphafold3::af3_result_info
#   alphafold3::af3_save_pdb
#   alphafold3::af3_sample_pdb
#   alphafold3::af3_ccd_table
#   alphafold3::af3_compare_pdb
#
# Rendering APIs from molecular_kit::pdb:
#   pdb::read.pdb
#   pdb::plot_protein
#
# Flow (uses reduced inference settings for fast reproducible verification:
# 0 recycles, 1 sample, 10 diffusion steps and an exact-length token bucket):
#   1. download a reference PDB model from the AlphaFold DB web API
#   2. extract the one-letter protein sequence from the downloaded PDB
#   3. run AlphaFold3 inference on the extracted sequence
#   4. render the reference and predicted structures to PNG
#   5. compare the reproduction with the official structure
#
# Run:
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\alphafold3_api_test.R" --attach "G:\GCModeller" --debug=none
#
# Prerequisite:
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "alphafold3" from "molecular_kit";
imports "pdb" from "molecular_kit";
imports "DebugAudit" from "devkit";

DebugAudit::reset();

let root = "G:/GCModeller/test";
let out_dir = file.path(root, "alphafold3_api_test_output");
let report_txt = file.path(root, "alphafold3_api_test_report.txt");
let report_json = file.path(root, "alphafold3_api_test_report.json");

dir.create(out_dir, recursive = TRUE, showWarnings = FALSE);

let weights = "C:/Users/Administrator/Downloads/af3.bin.zst";
let ccd_msgpack = "C:/Users/Administrator/Downloads/af3_ccd_resources/ccd.msgpack";
let ccd_cif = "C:/Users/Administrator/Downloads/af3_ccd_resources/components.cif";
let accession = "P0A7P5";

let ref_pdb_file = file.path(out_dir, "AF-P0A7P5-F1-model_v6.pdb");
let predicted_pdb_file = file.path(out_dir, "AF3_prediction_P0A7P5.pdb");
let fasta_file = file.path(out_dir, "P0A7P5.fasta");
let ref_png_file = file.path(out_dir, "P0A7P5.reference.ribbon.png");
let predicted_png_file = file.path(out_dir, "P0A7P5.af3_prediction.ribbon.png");
let comparison_csv = file.path(out_dir, "structure_comparison.csv");

let report_lines = c("[PASS] AlphaFold3 R# API end-to-end test");

print("[STEP] 0/7 check required input files");
if (!file.exists(weights)) {
    stop(paste("[FAIL] AlphaFold3 weights file not found:", weights));
}
if (!file.exists(ccd_msgpack)) {
    stop(paste("[FAIL] external ccd.msgpack not found:", ccd_msgpack));
}
if (!file.exists(ccd_cif)) {
    stop(paste("[FAIL] external components.cif not found:", ccd_cif));
}
DebugAudit::mark("weights", weights);
DebugAudit::mark("accession", accession);
DebugAudit::mark("output_directory", out_dir);

print("[STEP] 1/7 inspect embedded and external CCD resources");
let ccd_embedded = alphafold3::af3_ccd_table();
DebugAudit::check(nrow(ccd_embedded) == 20, "embedded CCD resource contains 20 standard residues");
DebugAudit::mark("embedded_ccd_residues", nrow(ccd_embedded));
report_lines <- c(report_lines, paste("embedded_ccd_residues", nrow(ccd_embedded)));

let ccd_msgpack_table = alphafold3::af3_ccd_table(ccd_msgpack);
DebugAudit::check(nrow(ccd_msgpack_table) == 20, "ccd.msgpack resource contains 20 standard residues");
DebugAudit::mark("msgpack_ccd_residues", nrow(ccd_msgpack_table));
report_lines <- c(report_lines, paste("msgpack_ccd_residues", nrow(ccd_msgpack_table)));

let ccd_cif_table = alphafold3::af3_ccd_table(ccd_cif);
DebugAudit::check(nrow(ccd_cif_table) == 20, "components.cif resource contains 20 standard residues");
DebugAudit::mark("cif_ccd_residues", nrow(ccd_cif_table));
report_lines <- c(report_lines, paste("cif_ccd_residues", nrow(ccd_cif_table)));

if (nrow(ccd_embedded) != 20 || nrow(ccd_msgpack_table) != 20 || nrow(ccd_cif_table) != 20) {
    stop("[FAIL] CCD resource tables are incomplete");
}

print("[STEP] 2/7 download reference structure through the AlphaFold DB web API");
let entry = alphafold3::af3_alphafold_entry(accession);
let official_sequence = [entry]::sequence;
let entity_id = [entry]::modelEntityId;
let official_plddt = [entry]::globalMetricValue;
print(entry);
print(official_sequence);
DebugAudit::check(entity_id == "AF-P0A7P5-F1", "AlphaFold DB entry returned by web API");
let official_length = [entry]::uniprotEnd;
DebugAudit::mark("official_sequence_length", official_length);
DebugAudit::mark("official_global_plddt", official_plddt);

let downloaded = alphafold3::af3_download_alphafold_model(accession, ref_pdb_file, format = "PDB");
print(downloaded);
DebugAudit::check(file.exists(downloaded), "reference PDB downloaded from AlphaFold DB");
if (!file.exists(downloaded)) {
    stop(paste("[FAIL] failed to download reference PDB:", downloaded));
}
let ref_bytes = file.size(downloaded);
DebugAudit::check(ref_bytes > 0, "downloaded reference PDB is not empty");
report_lines <- c(report_lines,
    paste("alphafold_entry", entity_id),
    paste("official_sequence_value", official_sequence),
    paste("official_global_plddt", official_plddt),
    paste("reference_pdb", downloaded),
    paste("reference_pdb_bytes", ref_bytes));

print("[STEP] 3/7 extract the protein sequence from the downloaded PDB");
let pdb_sequence = alphafold3::af3_pdb_sequence(ref_pdb_file, chain_id = "A");
let sequence_object = alphafold3::af3_sequence_from_pdb(ref_pdb_file, chain_id = "A", title = accession);
let sequence_length = [sequence_object]::Length;
let sequence_value = [sequence_object]::Sequence;
print(pdb_sequence);
print(sequence_length);
DebugAudit::check(sequence_length == 46, "extracted sequence length is 46 residues");
DebugAudit::check(sequence_value == pdb_sequence, "af3_sequence_from_pdb sequence matches af3_pdb_sequence");
DebugAudit::check(pdb_sequence == official_sequence, "sequence extracted from PDB matches the AlphaFold DB sequence");
if (sequence_value != official_sequence) {
    stop("[FAIL] sequence extracted from the downloaded PDB does not match the official AlphaFold entry sequence");
}

let direct_sequence = alphafold3::af3_sequence(pdb_sequence, title = accession);
DebugAudit::check([direct_sequence]::Length == sequence_length, "af3_sequence wraps the raw one-letter sequence");
let fasta_text = alphafold3::af3_to_fasta(sequence_object, header = accession);
writeLines(fasta_text, con = fasta_file);
let fasta_sequence = alphafold3::af3_sequence_from_fasta(fasta_file);
DebugAudit::check([fasta_sequence]::Sequence == sequence_value, "FASTA round-trip preserves the extracted sequence");
report_lines <- c(report_lines,
    paste("extracted_sequence_length", sequence_length),
    paste("extracted_sequence", pdb_sequence),
    paste("fasta_output_file", fasta_file));

print("[STEP] 4/7 build AlphaFold3 inference options");
let options = alphafold3::af3_options(
    weights = weights,
    ccd_resource = ccd_msgpack,
    use_gpu = TRUE,
    seed = 42,
    num_recycles = 0,
    num_samples = 1,
    diffusion_steps = 10,
    buckets = c(sequence_length),
    max_tokens = 128,
    chain_id = "A",
    title = paste("AlphaFold3 reproduction of", accession)
);
print(options);
DebugAudit::check([options]::NumSamples == 1, "options request one diffusion sample");
DebugAudit::check([options]::NumRecycles == 0, "options disable extra trunk recycles");
DebugAudit::check([options]::DiffusionSteps == 10, "options request ten diffusion steps");
DebugAudit::check([options]::CcdResourcePath == ccd_msgpack, "options use the external CCD msgpack resource");
report_lines <- c(report_lines,
    paste("options_weights", [options]::WeightsPath),
    paste("options_ccd_resource", [options]::CcdResourcePath),
    paste("options_buckets", paste([options]::Buckets, collapse = ",")),
    paste("options_seed", [options]::Seed));

print("[STEP] 5/7 run AlphaFold3 inference on the extracted sequence");
let result = alphafold3::af3_predict(pdb_sequence, options = options);
let result_info = alphafold3::af3_result_info(result);
print(result_info);
DebugAudit::check(nrow(result_info) == 1, "af3_result_info returns one row");
DebugAudit::check(result_info$sample_count[1] == 1, "one AlphaFold3 diffusion sample produced");
DebugAudit::check(result_info$sequence_length[1] == sequence_length, "result sequence length matches input sequence");

let sample = alphafold3::af3_primary(result);
let sample_metrics = alphafold3::af3_sample_metrics(sample);
print(sample_metrics);
let atom_count = sample_metrics$atom_count[1];
let residue_count = sample_metrics$residue_count[1];
let mean_lddt = sample_metrics$mean_lddt[1];
let min_lddt = sample_metrics$min_lddt[1];
let max_lddt = sample_metrics$max_lddt[1];
DebugAudit::check(atom_count > 0, "predicted model contains atoms");
DebugAudit::check(residue_count == sequence_length, "predicted model residue count matches the input sequence");
DebugAudit::check(!is.na(mean_lddt) && mean_lddt >= 0 && mean_lddt <= 100, "predicted mean pLDDT is within [0, 100]");
DebugAudit::check(min_lddt >= 0 && max_lddt <= 100, "predicted pLDDT range is within [0, 100]");
if (atom_count < 1 || residue_count != sequence_length) {
    stop("[FAIL] predicted model is incomplete");
}

let saved_pdb = alphafold3::af3_save_pdb(result, predicted_pdb_file);
DebugAudit::check(file.exists(saved_pdb), "predicted PDB file written");
if (!file.exists(saved_pdb)) {
    stop(paste("[FAIL] predicted PDB file not found:", saved_pdb));
}
let predicted_pdb_bytes = file.size(saved_pdb);
DebugAudit::check(predicted_pdb_bytes > 0, "predicted PDB file is not empty");
let sample_pdb = alphafold3::af3_sample_pdb(sample);
DebugAudit::check(DebugAudit::value_text(sample_pdb) != "", "sample exposes a parsed PDB object");
report_lines <- c(report_lines,
    paste("prediction_sample_count", result_info$sample_count[1]),
    paste("prediction_used_gpu", result_info$used_gpu[1]),
    paste("prediction_gpu_error", result_info$gpu_error[1]),
    paste("prediction_elapsed_seconds", result_info$elapsed_seconds[1]),
    paste("prediction_atom_count", atom_count),
    paste("prediction_residue_count", residue_count),
    paste("prediction_mean_lddt", mean_lddt),
    paste("prediction_min_lddt", min_lddt),
    paste("prediction_max_lddt", max_lddt),
    paste("predicted_pdb", saved_pdb),
    paste("predicted_pdb_size", predicted_pdb_bytes));

print("[STEP] 6/7 render reference and predicted structures with the pdb module");
let reference_structure = pdb::read.pdb(ref_pdb_file);
let reference_png = pdb::plot_protein(
    reference_structure,
    ref_png_file,
    mode = "ribbon",
    width = 900,
    height = 700);
let reference_png_bytes = file.size(reference_png);
DebugAudit::check(file.exists(reference_png), "reference structure PNG rendered");
DebugAudit::check(reference_png_bytes > 0, "reference structure PNG is not empty");
print(reference_png);

let predicted_png = pdb::plot_protein(
    sample_pdb,
    predicted_png_file,
    mode = "ribbon",
    width = 900,
    height = 700);
let predicted_png_bytes = file.size(predicted_png);
DebugAudit::check(file.exists(predicted_png), "predicted structure PNG rendered");
DebugAudit::check(predicted_png_bytes > 0, "predicted structure PNG is not empty");
print(predicted_png);
report_lines <- c(report_lines,
    paste("reference_png_path", reference_png),
    paste("reference_png_size", reference_png_bytes),
    paste("predicted_png_path", predicted_png),
    paste("predicted_png_size", predicted_png_bytes));

print("[STEP] 7/7 compare the official structure with the AlphaFold3 reproduction");
let comparison = alphafold3::af3_compare_pdb(ref_pdb_file, saved_pdb, chain_id = "A");
print(comparison);
let comparison_table = as.data.frame(comparison);
print(comparison_table);
write.csv(comparison_table, file = comparison_csv, row.names = FALSE);

let sequence_identity = comparison_table$sequence_identity[1];
let ca_rmsd = comparison_table$ca_rmsd[1];
let ref_residue_count = comparison_table$reference_residue_count[1];
let pred_residue_count = comparison_table$predicted_residue_count[1];
let ref_atom_count = comparison_table$reference_atom_count[1];
let pred_atom_count = comparison_table$predicted_atom_count[1];
let ref_mean_plddt = comparison_table$reference_mean_plddt[1];
let pred_mean_plddt = comparison_table$predicted_mean_plddt[1];
let mean_plddt_diff = comparison_table$mean_plddt_abs_diff[1];

DebugAudit::check(!is.na(sequence_identity) && sequence_identity > 0.999, "predicted sequence identity to reference is one");
DebugAudit::check(ref_residue_count == pred_residue_count && pred_residue_count == sequence_length, "residue counts match the input sequence");
DebugAudit::check(ref_atom_count > 0 && pred_atom_count > 0, "both structures contain atom records");
DebugAudit::check(!is.na(ca_rmsd) && ca_rmsd >= 0, "C-alpha RMSD after superposition is a non-negative finite number");
DebugAudit::check(ca_rmsd < 100, "predicted structure is compact at molecular scale (CA RMSD < 100 A)");
DebugAudit::check(!is.na(ref_mean_plddt) && !is.na(pred_mean_plddt), "official and predicted pLDDT statistics are available");
DebugAudit::check(!is.na(mean_plddt_diff) && mean_plddt_diff >= 0, "mean pLDDT absolute difference is available");
DebugAudit::check(file.exists(comparison_csv), "comparison CSV written");

report_lines <- c(report_lines,
    paste("comparison_sequence_identity", sequence_identity),
    paste("reference_residue_count", ref_residue_count),
    paste("predicted_residue_count", pred_residue_count),
    paste("reference_atom_count", ref_atom_count),
    paste("predicted_atom_count", pred_atom_count),
    paste("ca_rmsd_angstrom", ca_rmsd),
    paste("reference_mean_plddt", ref_mean_plddt),
    paste("predicted_mean_plddt", pred_mean_plddt),
    paste("mean_plddt_abs_diff", mean_plddt_diff),
    paste("comparison_csv_path", comparison_csv));

print(DebugAudit::dump());
writeLines(report_lines, con = report_txt);
DebugAudit::save_report(report_json);

let failures = DebugAudit::failure_count();
print(paste("DebugAudit failures:", failures));
if (failures != 0) {
    stop(paste("[FAIL] unexpected DebugAudit failures:", failures));
}

print("[PASS] AlphaFold3 R# API end-to-end test passed");
