imports "docking" from "molecular_kit";
imports "Vina" from "molecular_kit";
imports "DebugAudit" from "devkit";

let out_dir = "G:/GCModeller/test/docking_workflow_test_output";
DebugAudit::reset();

print("[STEP] run docking report workflow");
let summary = docking::run_docking_report(
    "MTESPTTHHGAAPPDSVATPV",
    "CCO",
    out_dir,
    protein_name = "test_protein",
    substrate_name = "ethanol",
    mutations = "A1G",
    log_kcat = 0.5,
    log_km = -0.2,
    log_activity = 0.7,
    sa_iterations = 60,
    lbfgs_iterations = 40,
    restarts = 1,
    fold_seed = 42,
    exhaustiveness = 2,
    steps_per_run = 5,
    num_modes = 2,
    box_half = 10.0,
    docking_seed = 42,
    mmgbsa = TRUE,
    na = TRUE);
print(summary);

let files = c(
    file.path(out_dir, "structure", "optimized_protein.pdb"),
    file.path(out_dir, "structure", "substrate_ligand.pdb"),
    file.path(out_dir, "docking", "docking_poses.csv"),
    file.path(out_dir, "docking", "docking_report.json"),
    file.path(out_dir, "docking", "pose_top.pdb"),
    file.path(out_dir, "docking", "complex_top.pdb"),
    file.path(out_dir, "docking", "contacts.csv"),
    file.path(out_dir, "figures", "protein_structure.png"),
    file.path(out_dir, "figures", "ligand_2d.png"),
    file.path(out_dir, "figures", "ligand_3d.png"),
    file.path(out_dir, "figures", "complex_overview.png"),
    file.path(out_dir, "figures", "binding_pocket.png"),
    file.path(out_dir, "figures", "docking_scores.png"),
    file.path(out_dir, "figures", "interactions.png"),
    file.path(out_dir, "docking_report.docx"));

for (let f in files) {
    let exists = file.exists(f);
    DebugAudit::check(exists, paste("missing file:", f));
    if (!exists) { stop(paste("[FAIL] missing file:", f)); }
}

print("[PASS] docking report workflow test");
DebugAudit::save_report("G:/GCModeller/test/docking_workflow_test_report.json");
