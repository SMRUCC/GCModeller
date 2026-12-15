# molecular

molecule structure toolkit for the R# scripting language: SMILES/InChI parsing, 
 molecular graph query, 2D/3D coordinates calculation, PDB structure export and 
 the 2D/3D molecule structure plot.
> the ``plot`` function overloading of the [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) and 
>  [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) array is attached in the `Main` function
>  of current package module.

+ [parse_smiles](molecular/parse_smiles.1) parse the given SMILES string as a molecule graph object
+ [parse_inchi](molecular/parse_inchi.1) parse the given InChI string as a molecule graph object
+ [parse_molecule](molecular/parse_molecule.1) parse the given structure text as a molecule graph object, the text 
+ [parse_molecules](molecular/parse_molecules.1) parse a vector of the structure text as a molecule graph collection
+ [read.molecule](molecular/read.molecule.1) read the structure text from a given text file(or a stream) and then 
+ [write_smiles](molecular/write_smiles.1) write the given molecule graph as a SMILES string(Kekulé form)
+ [molecule_format](molecular/molecule_format.1) get the structure text format of the given molecule graph
+ [molecule_formula](molecular/molecule_formula.1) get the molecular formula of the given molecule graph(Hill notation, 
+ [molecule_weight](molecular/molecule_weight.1) get the relative molecular weight of the given molecule graph
+ [molecule_atoms](molecular/molecule_atoms.1) get the atom table of the given molecule graph
+ [molecule_bonds](molecular/molecule_bonds.1) get the chemical bond table of the given molecule graph
+ [molecule_rings](molecular/molecule_rings.1) get the minimum ring basis(SSSR) of the given molecule graph
+ [molecule_components](molecular/molecule_components.1) get the connected components of the given molecule graph, this function 
+ [molecule_warnings](molecular/molecule_warnings.1) get the non-fatal warning messages that generated during the molecule 
+ [molecule_summary](molecular/molecule_summary.1) get the basic structure summary of the given molecule graph
+ [layout2d](molecular/layout2d.1) rebuild the 2D plane coordinates of the given molecule graph, the 
+ [embed3d](molecular/embed3d.1) rebuild the 3D stereo coordinates of the given molecule graph, the 
+ [add_hydrogens](molecular/add_hydrogens.1) expand all of the implicit hydrogens of the given molecule graph as the 
+ [remove_hydrogens](molecular/remove_hydrogens.1) remove all of the hydrogen atoms from the given molecule graph and keep 
+ [molecule_coordinates](molecular/molecule_coordinates.1) get the 3D coordinates table of the atoms in the given molecule graph
+ [as.pdb](molecular/as.pdb.1) convert the given molecule graph as the PDB molecule structure object
+ [write.pdb](molecular/write.pdb.1) convert the given molecule graph as the PDB structure file and then save 
+ [chem_theme](molecular/chem_theme.1) create a molecule structure plot theme object which can be reused by the 
+ [save_png](molecular/save_png.1) render the molecule structure as a PNG image file and then save it to 
+ [save_svg](molecular/save_svg.1) render the molecule structure as a SVG vector image file and then save 
