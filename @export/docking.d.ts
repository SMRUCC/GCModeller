// export R# package module type define for javascript/typescript language
//
//    imports "docking" from "molecular_kit";
//
// ref=molecular_kit.docking_workflow_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * End-to-end structure prediction, PDB-based molecular docking, visualization and Word report
 *  workflow for optimized protein sequences and substrates.
 * 
*/
declare namespace docking {
   /**
     * @param rank default value Is ``1``.
     * @param cutoff default value Is ``4.5``.
     * @param env default value Is ``null``.
   */
   function analyze_contacts(receptor_pdb: string, result: object, rank?: object, cutoff?: number, env?: object): object;
   /**
    * Run MiniDock docking from receptor PDB and substrate ligand PDB.
    * 
    * 
     * @param smiles 
     * + default value Is ``null``.
     * @param options 
     * + default value Is ``null``.
     * @param box_center 
     * + default value Is ``null``.
     * @param box_half 
     * + default value Is ``12``.
     * @param exhaustiveness 
     * + default value Is ``8``.
     * @param steps_per_run 
     * + default value Is ``30``.
     * @param num_modes 
     * + default value Is ``9``.
     * @param min_rmsd 
     * + default value Is ``1.5``.
     * @param seed 
     * + default value Is ``0``.
     * @param mmgbsa 
     * + default value Is ``false``.
     * @param nwat 
     * + default value Is ``0``.
     * @param mmgbsa_top 
     * + default value Is ``3``.
     * @param target_charge 
     * + default value Is ``0``.
     * @param env 
     * + default value Is ``null``.
   */
   function dock_pdb_files(receptor_pdb: string, ligand_pdb: string, smiles?: string, options?: any, box_center?: any, box_half?: number, exhaustiveness?: object, steps_per_run?: object, num_modes?: object, min_rmsd?: number, seed?: object, mmgbsa?: boolean, nwat?: object, mmgbsa_top?: object, target_charge?: number, env?: object): object;
   /**
    * Export docking poses table, JSON report, top pose PDB and complex PDB.
    * 
    * 
     * @param ligand_pdb 
     * + default value Is ``null``.
     * @param ligand 
     * + default value Is ``null``.
     * @param rank 
     * + default value Is ``1``.
     * @param env 
     * + default value Is ``null``.
   */
   function export_docking_outputs(result: object, receptor_pdb: string, output_dir: string, ligand_pdb?: string, ligand?: any, rank?: object, env?: object): object;
   /**
     * @param ligand_pdb default value Is ``null``.
     * @param rank default value Is ``1``.
     * @param cutoff default value Is ``5``.
     * @param width default value Is ``1600``.
     * @param height default value Is ``1200``.
     * @param mode default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function plot_binding_pocket(result: object, receptor_pdb: string, png_file: string, ligand_pdb?: string, rank?: object, cutoff?: number, width?: object, height?: object, mode?: object, env?: object): string;
   /**
     * @param ligand_pdb default value Is ``null``.
     * @param rank default value Is ``1``.
     * @param width default value Is ``1600``.
     * @param height default value Is ``1200``.
     * @param mode default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function plot_complex(result: object, receptor_pdb: string, png_file: string, ligand_pdb?: string, rank?: object, width?: object, height?: object, mode?: object, env?: object): string;
   /**
     * @param ligand_pdb default value Is ``null``.
     * @param rank default value Is ``1``.
     * @param width default value Is ``1600``.
     * @param height default value Is ``1200``.
     * @param env default value Is ``null``.
   */
   function plot_interactions(contacts: object, receptor_pdb: string, result: object, png_file: string, ligand_pdb?: string, rank?: object, width?: object, height?: object, env?: object): string;
   /**
     * @param width default value Is ``1600``.
     * @param height default value Is ``1000``.
     * @param env default value Is ``null``.
   */
   function plot_pose_scores(result: object, png_file: string, width?: object, height?: object, env?: object): string;
   /**
     * @param width default value Is ``1600``.
     * @param height default value Is ``1200``.
     * @param ligand_pdb default value Is ``null``.
     * @param mode default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function plot_protein_pdb(pdb_file: string, png_file: string, width?: object, height?: object, ligand_pdb?: string, mode?: object, env?: object): string;
   /**
    * Predict a coarse-grained protein 3D structure from sequence and save it as PDB.
    * 
    * 
     * @param sa_iterations 
     * + default value Is ``300``.
     * @param lbfgs_iterations 
     * + default value Is ``100``.
     * @param restarts 
     * + default value Is ``1``.
     * @param seed 
     * + default value Is ``42``.
     * @param use_tr_rosetta 
     * + default value Is ``true``.
     * @param tr_rosetta_weight 
     * + default value Is ``5``.
     * @param title 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function protein_to_pdb(sequence: string, pdb_file: string, sa_iterations?: object, lbfgs_iterations?: object, restarts?: object, seed?: object, use_tr_rosetta?: boolean, tr_rosetta_weight?: number, title?: string, env?: object): object;
   /**
    * One-shot workflow: sequence -> protein PDB, SMILES -> ligand PDB, docking, plots, report.
    * 
    * 
     * @param protein_name 
     * + default value Is ``'optimized'``.
     * @param substrate_name 
     * + default value Is ``''``.
     * @param mutations 
     * + default value Is ``''``.
     * @param log_kcat 
     * + default value Is ``null``.
     * @param log_km 
     * + default value Is ``null``.
     * @param log_activity 
     * + default value Is ``null``.
     * @param sa_iterations 
     * + default value Is ``300``.
     * @param lbfgs_iterations 
     * + default value Is ``100``.
     * @param restarts 
     * + default value Is ``1``.
     * @param fold_seed 
     * + default value Is ``42``.
     * @param use_tr_rosetta 
     * + default value Is ``true``.
     * @param exhaustiveness 
     * + default value Is ``4``.
     * @param steps_per_run 
     * + default value Is ``10``.
     * @param num_modes 
     * + default value Is ``5``.
     * @param box_center 
     * + default value Is ``null``.
     * @param box_half 
     * + default value Is ``12``.
     * @param docking_seed 
     * + default value Is ``42``.
     * @param mmgbsa 
     * + default value Is ``false``.
     * @param nwat 
     * + default value Is ``0``.
     * @param report_title 
     * + default value Is ``null``.
     * @param author 
     * + default value Is ``'GCModeller'``.
     * @param toc 
     * + default value Is ``true``.
     * @param structure_mode 
     * + default value Is ``null``.
     * @param width 
     * + default value Is ``1600``.
     * @param height 
     * + default value Is ``1200``.
     * @param env 
     * + default value Is ``null``.
   */
   function run_docking_report(sequence: string, smiles: string, output_dir: string, protein_name?: string, substrate_name?: string, mutations?: string, log_kcat?: any, log_km?: any, log_activity?: any, sa_iterations?: object, lbfgs_iterations?: object, restarts?: object, fold_seed?: object, use_tr_rosetta?: boolean, exhaustiveness?: object, steps_per_run?: object, num_modes?: object, box_center?: any, box_half?: number, docking_seed?: object, mmgbsa?: boolean, nwat?: object, report_title?: string, author?: string, toc?: boolean, structure_mode?: object, width?: object, height?: object, env?: object): object;
   /**
    * Generate a 3D ligand PDB from a SMILES string with embedded source metadata.
    * 
    * 
     * @param seed 
     * + default value Is ``20240101``.
     * @param res_name 
     * + default value Is ``'LIG'``.
     * @param chain 
     * + default value Is ``'L'``.
     * @param env 
     * + default value Is ``null``.
   */
   function substrate_to_pdb(smiles: string, pdb_file: string, seed?: object, res_name?: string, chain?: string, env?: object): object;
   /**
     * @param title default value Is ``null``.
     * @param author default value Is ``'GCModeller'``.
     * @param toc default value Is ``true``.
     * @param env default value Is ``null``.
   */
   function write_docking_report(workflow_dir: string, docx_file: string, title?: string, author?: string, toc?: boolean, env?: object): string;
}
