# ============================================================
# Protein 3D visualization R# API test
#
# Tested APIs:
#   pdb::read.pdb
#   pdb::protein_render_modes
#   pdb::protein_theme
#   pdb::protein_scene
#   pdb::protein_viewer
#   pdb::render_protein
#   pdb::plot_protein
#   pdb::plot_protein_file
#
# Run:
#   cd G:\GCModeller\src\R-sharp\App\net10.0
#   & ".\R#.exe" "G:\GCModeller\test\protein_visualization_api_test.R" --attach "G:\GCModeller" --debug=none
#
# Prerequisite:
#   dotnet build "G:\GCModeller\src\GCModeller.slnx" -c Rsharp_app_release -p:Platform=x64
# ============================================================

imports "pdb" from "molecular_kit";
imports "DebugAudit" from "devkit";

let out_dir = "G:/GCModeller/test/protein_visualization_test_output";
let report_dir = "G:/GCModeller/test/protein_visualization_report";
let pdb_file = "G:/GCModeller/src/GCModeller/data/MoleculeKit/ProteinStructureView/test/output/pdb/1CRN.pdb";
let text_report = file.path(report_dir, "protein_visualization_report.txt");
let json_report = file.path(report_dir, "debug_audit_report.json");

dir.create(out_dir, recursive = TRUE, showWarnings = FALSE);
dir.create(report_dir, recursive = TRUE, showWarnings = FALSE);

DebugAudit::reset();
DebugAudit::mark("pdb input", pdb_file);
DebugAudit::mark("image output", out_dir);

print("[STEP] 1/4 load cached PDB structure");
let structure = pdb::read.pdb(pdb_file);
DebugAudit::capture_as("structure", structure);
if (DebugAudit::test(DebugAudit::value_text(structure) != "", "pdb object loaded") != TRUE) {
    stop("[FAIL] pdb object was not loaded");
}

print("[STEP] 2/4 inspect render modes");
let modes = pdb::protein_render_modes();
DebugAudit::capture_as("render_modes", modes);
if (DebugAudit::test(length(modes) == 7, "seven render modes are exported") != TRUE) {
    stop("[FAIL] unexpected render mode count");
}

print("[STEP] 3/4 create scene, theme and reusable viewer");
let scene = pdb::protein_scene(structure);
let theme = pdb::protein_theme(
    background = "FFFFFF",
    title_color = "333333",
    title_font_size = 14,
    padding = 18,
    surface_color = "element",
    surface_threshold = 0.36);
let viewer = pdb::protein_viewer(structure, theme = theme);

DebugAudit::capture_as("scene", scene);
DebugAudit::capture_as("theme", theme);
DebugAudit::capture_as("viewer", viewer);
if (DebugAudit::test(DebugAudit::value_text(scene) != "", "protein scene created") != TRUE) {
    stop("[FAIL] protein scene is empty");
}
if (DebugAudit::test(DebugAudit::value_text(theme) != "", "protein theme created") != TRUE) {
    stop("[FAIL] protein theme is empty");
}
if (DebugAudit::test(DebugAudit::value_text(viewer) != "", "protein viewer created") != TRUE) {
    stop("[FAIL] protein viewer is empty");
}

print("[STEP] 4/4 render all seven representations");
let lines = c("[PASS] protein visualization R# API test");

for (let mode in modes) {
    let png = file.path(out_dir, paste0("1CRN.", mode, ".png"));
    let saved = pdb::plot_protein(
        structure,
        png,
        mode = mode,
        width = 900,
        height = 700,
        theme = theme);
    let bytes = file.size(saved);
    DebugAudit::check(bytes > 0, paste("PNG should not be empty:", mode));
    lines <- c(lines, paste(mode, saved, bytes));
}

let viewer_png = file.path(out_dir, "1CRN.viewer.CaTrace.png");
let viewer_saved = pdb::render_protein(viewer, viewer_png, mode = "ca_trace", width = 900, height = 700);
let viewer_bytes = file.size(viewer_saved);
DebugAudit::check(viewer_bytes > 0, "viewer reuse should write CaTrace PNG");
lines <- c(lines, paste("viewer_ca_trace", viewer_saved, viewer_bytes));

let file_png = file.path(out_dir, "1CRN.from_file.Ribbon.png");
let file_saved = pdb::plot_protein_file(pdb_file, file_png, mode = "ribbon", width = 900, height = 700);
let file_bytes = file.size(file_saved);
DebugAudit::check(file_bytes > 0, "PDB file entry should write Ribbon PNG");
lines <- c(lines, paste("file_ribbon", file_saved, file_bytes));

print(DebugAudit::dump());
writeLines(lines, con = text_report);
DebugAudit::save_report(json_report);

let failures = DebugAudit::failure_count();
if (failures != 0) {
    stop(paste("[FAIL] unexpected DebugAudit failures:", failures));
}

print("[PASS] all protein visualization API checks passed");
