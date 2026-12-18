# docking

End-to-end structure prediction, PDB-based molecular docking, visualization and Word report
 workflow for optimized protein sequences and substrates.

+ [protein_to_pdb](docking/protein_to_pdb.1) Predict a coarse-grained protein 3D structure from sequence and save it as PDB.
+ [substrate_to_pdb](docking/substrate_to_pdb.1) Generate a 3D ligand PDB from a SMILES string with embedded source metadata.
+ [dock_pdb_files](docking/dock_pdb_files.1) Run MiniDock docking from receptor PDB and substrate ligand PDB.
+ [export_docking_outputs](docking/export_docking_outputs.1) Export docking poses table, JSON report, top pose PDB and complex PDB.
+ [plot_protein_pdb](docking/plot_protein_pdb.1) 
+ [plot_complex](docking/plot_complex.1) 
+ [plot_binding_pocket](docking/plot_binding_pocket.1) 
+ [plot_pose_scores](docking/plot_pose_scores.1) 
+ [analyze_contacts](docking/analyze_contacts.1) 
+ [plot_interactions](docking/plot_interactions.1) 
+ [write_docking_report](docking/write_docking_report.1) 
+ [run_docking_report](docking/run_docking_report.1) One-shot workflow: sequence -> protein PDB, SMILES -> ligand PDB, docking, plots, report.
