# Vina

molecular docking toolkit for the R# scripting language: the receptor/ligand 
 preparation, the AutoDock Vina scoring based pose search, the MM-GBSA / 
 Nwat-MMGBSA re-scoring and the docking result output.
> the docking algorithms are implemented in the ``MiniDock`` library project, 
>  current package module only provides the R# script interop layer: arguments 
>  parsing, pipeline orchestration, result tables and error wrapping.

+ [read.receptor](Vina/read.receptor.1) read the receptor protein structure from a given PDB file, and then 
+ [read.ligand](Vina/read.ligand.1) read the ligand structure from a given file and then prepare it for the 
+ [ligand_from_smiles](Vina/ligand_from_smiles.1) create the docking ligand molecule from a given SMILES/InChI structure 
+ [ligand_from_pdb](Vina/ligand_from_pdb.1) read a small molecule ligand from a PDB file written by the SMILES PDB exporter.
+ [dock_options](Vina/dock_options.1) create the docking search options object which can be reused by the 
+ [vina_dock](Vina/vina_dock.1) run the AutoDock Vina scoring based molecular docking between the given 
+ [vina_dock_files](Vina/vina_dock_files.1) run the molecular docking pipeline directly from the given receptor file 
+ [vina_dock_pdb](Vina/vina_dock_pdb.1) run small-molecule docking from a receptor PDB and a ligand PDB produced from SMILES.
+ [vina_atoms](Vina/vina_atoms.1) get the atom table of the given docking molecule object
+ [pose_atoms](Vina/pose_atoms.1) get the atom coordinates table of the given docking pose
+ [write_pose_pdb](Vina/write_pose_pdb.1) write the atom coordinates of the given docking pose as a PDB structure file
+ [write_complex_pdb](Vina/write_complex_pdb.1) write the receptor structure and a selected docking pose as one complex PDB file.
+ [write_dock_report](Vina/write_dock_report.1) write the docking result as a JSON report file, the report format is 
+ [vina_score](Vina/vina_score.1) evaluate the AutoDock Vina scoring function value of the given receptor 
+ [mmgbsa_score](Vina/mmgbsa_score.1) evaluate the MM-GBSA binding free energy of the given receptor and ligand 
+ [mmgbsa_complex](Vina/mmgbsa_complex.1) evaluate the MM-GBSA binding free energy for each ``MODEL`` frame of the 
+ [vina_atom_types](Vina/vina_atom_types.1) get the AutoDock Vina atom type parameter table which is used by the 
