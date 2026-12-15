// export R# package module type define for javascript/typescript language
//
//    imports "molecular" from "molecular_kit";
//
// ref=molecular_kit.molecular_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * molecule structure toolkit for the R# scripting language: SMILES/InChI parsing, 
 *  molecular graph query, 2D/3D coordinates calculation, PDB structure export and 
 *  the 2D/3D molecule structure plot.
 * 
 * > the ``plot`` function overloading of the [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) and 
 * >  [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) array is attached in the `Main` function
 * >  of current package module.
*/
declare namespace molecular {
   /**
    * expand all of the implicit hydrogens of the given molecule graph as the 
    *  explicit hydrogen atoms
    * 
    * 
     * @param mol the target molecule graph object
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return the given molecule graph object with the explicit hydrogen atoms
   */
   function add_hydrogens(mol: object, env?: object): object;
   module as {
      /**
       * convert the given molecule graph as the PDB molecule structure object
       * 
       * 
        * @param mol the target molecule graph object
        * @param res_name the residue name, default is ``UNL``
        * 
        * + default value Is ``'UNL'``.
        * @param chain the chain identifier, default is ``A``
        * 
        * + default value Is ``'A'``.
        * @param res_seq the residue sequence number, default is 1
        * 
        * + default value Is ``1``.
        * @param hetatm write the atom data as the ``HETATM`` record? default is TRUE, a FALSE 
        *  value means the ``ATOM`` record will be used.
        * 
        * + default value Is ``true``.
        * @param include_h keep the hydrogen atoms in the exported structure? default is TRUE
        * 
        * + default value Is ``true``.
        * @param ensure_3d auto run the 3D coordinates embedding when the molecule graph has no 3D 
        *  coordinates? default is TRUE
        * 
        * + default value Is ``true``.
        * @param title the structure title, a NULL value means use the molecular formula
        * 
        * + default value Is ``null``.
        * @param env the R# runtime environment
        * 
        * + default value Is ``null``.
        * @return a PDB molecule structure object
      */
      function pdb(mol: object, res_name?: string, chain?: string, res_seq?: object, hetatm?: boolean, include_h?: boolean, ensure_3d?: boolean, title?: string, env?: object): object;
   }
   /**
    * create a molecule structure plot theme object which can be reused by the 
    *  ``plot``, ``save_png`` and ``save_svg`` function via the ``theme`` argument
    * 
    * 
     * @param bg the canvas background color, default is ``white``
     * 
     * + default value Is ``'white'``.
     * @param bond_color the chemical bond color, default is ``#222222``
     * 
     * + default value Is ``'#222222'``.
     * @param bond_width the chemical bond line width in pixel, default is 2
     * 
     * + default value Is ``2``.
     * @param bond_separation the parallel line spacing of the double/triple bond in pixel, default is 4
     * 
     * + default value Is ``4``.
     * @param font the atom label font name, default is ``Arial``
     * 
     * + default value Is ``'Arial'``.
     * @param atom_font_size the atom label font size in pixel, default is 16
     * 
     * + default value Is ``16``.
     * @param title_font_size the title font size in pixel, default is 15
     * 
     * + default value Is ``15``.
     * @param padding the canvas padding in pixel, default is 28
     * 
     * + default value Is ``28``.
     * @param show_title draw the structure text title on the top of the image? default is TRUE
     * 
     * + default value Is ``true``.
     * @param title_color the title text color, default is ``#808080``
     * 
     * + default value Is ``'#808080'``.
     * @param hide_carbon hide the carbon atom label? default is TRUE
     * 
     * + default value Is ``true``.
     * @param ball_scale the atom ball radius scale of the ball and stick model, default is 0.5
     * 
     * + default value Is ``0.5``.
     * @param spacefill_scale the atom ball radius scale of the space filling model, default is 1.0
     * 
     * + default value Is ``1``.
     * @param bond_radius the bond cylinder radius in the 3D model, default is 0.13
     * 
     * + default value Is ``0.13``.
     * @param auto_orient auto orient the molecule principal plane to the screen in the 3D plot? default is TRUE
     * 
     * + default value Is ``true``.
     * @param angle_x the 3D camera euler angle X in degree, default is 12
     * 
     * + default value Is ``12``.
     * @param angle_y the 3D camera euler angle Y in degree, default is -8
     * 
     * + default value Is ``-8``.
     * @param angle_z the 3D camera euler angle Z in degree, default is 0
     * 
     * + default value Is ``0``.
     * @param fov the 3D camera field of view, default is 320
     * 
     * + default value Is ``320``.
     * @param sphere_stacks the 3D sphere latitude segments, default is 10
     * 
     * + default value Is ``10``.
     * @param sphere_slices the 3D sphere longitude segments, default is 16
     * 
     * + default value Is ``16``.
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return a molecule structure plot theme object
   */
   function chem_theme(bg?: any, bond_color?: any, bond_width?: number, bond_separation?: number, font?: string, atom_font_size?: number, title_font_size?: number, padding?: object, show_title?: boolean, title_color?: any, hide_carbon?: boolean, ball_scale?: number, spacefill_scale?: number, bond_radius?: number, auto_orient?: boolean, angle_x?: number, angle_y?: number, angle_z?: number, fov?: number, sphere_stacks?: object, sphere_slices?: object, env?: object): object;
   /**
    * rebuild the 3D stereo coordinates of the given molecule graph, the 
    *  coordinate value is written into the ``x``, ``y`` and ``z`` data field 
    *  of the atom object directly
    * 
    * 
     * @param mol the target molecule graph object
     * @param iterations the force field relaxation iteration rounds, default is 600
     * 
     * + default value Is ``600``.
     * @param add_hydrogens expand the implicit hydrogens as the explicit hydrogen atoms before 
     *  the coordinates rebuilding? default is TRUE
     * 
     * + default value Is ``true``.
     * @param respect_stereo correct the stereo configuration by the chirality marker? default is TRUE
     * 
     * + default value Is ``true``.
     * @param seed the random seed value for the deterministic embedding result
     * 
     * + default value Is ``20240101``.
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return the given molecule graph object with the 3D coordinates updated
   */
   function embed3d(mol: object, iterations?: object, add_hydrogens?: boolean, respect_stereo?: boolean, seed?: object, env?: object): object;
   /**
    * rebuild the 2D plane coordinates of the given molecule graph, the 
    *  coordinate value is written into the ``x`` and ``y`` data field of 
    *  the atom object directly
    * 
    * 
     * @param mol the target molecule graph object
     * @param bond_length the normalized bond length value, default is 1.0
     * 
     * + default value Is ``1``.
     * @param iterations the force directed refinement iteration rounds, default is 300
     * 
     * + default value Is ``300``.
     * @param ideal_angle the ideal bond angle in degree, default is 120
     * 
     * + default value Is ``120``.
     * @param min_separation the minimum allowed distance between the non-bonded atoms in the bond 
     *  length unit, default is 0.85
     * 
     * + default value Is ``0.85``.
     * @param seed the random seed value for the deterministic layout result
     * 
     * + default value Is ``12345``.
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return the given molecule graph object with the 2D coordinates updated
   */
   function layout2d(mol: object, bond_length?: number, iterations?: object, ideal_angle?: number, min_separation?: number, seed?: object, env?: object): object;
   /**
    * get the atom table of the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return a dataframe object with the data fields: index, element, charge, isotope, 
     *  aromatic, hydrogen, degree, hybridization, x, y and z.
   */
   function molecule_atoms(mol: object): object;
   /**
    * get the chemical bond table of the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return a dataframe object with the data fields: a, b, order, aromatic, stereo 
     *  and ring. the atom index value in the ``a`` and ``b`` field is 0 based.
   */
   function molecule_bonds(mol: object): object;
   /**
    * get the connected components of the given molecule graph, this function 
    *  is useful for splitting the multiple component molecule data, example 
    *  as the salt form ``A.B``.
    * 
    * 
     * @param mol the target molecule graph object
     * @return a list object which contains the atom index vector of each component
   */
   function molecule_components(mol: object): any;
   /**
    * get the 3D coordinates table of the atoms in the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return a dataframe object with the data fields: index, element, x, y and z
   */
   function molecule_coordinates(mol: object): object;
   /**
    * get the structure text format of the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return the format name: ``smiles``, ``inchi`` or ``unknown``
   */
   function molecule_format(mol: object): string;
   /**
    * get the molecular formula of the given molecule graph(Hill notation, 
    *  implicit hydrogens are included)
    * 
    * 
     * @param mol the target molecule graph object
     * @return the molecular formula string, example as ``C6H6O``
   */
   function molecule_formula(mol: object): string;
   /**
    * get the minimum ring basis(SSSR) of the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return a list object which contains the atom index vector of each ring, the 
     *  atom index value is 0 based.
   */
   function molecule_rings(mol: object): any;
   /**
    * get the basic structure summary of the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return a dataframe object with a single data row and the data fields: formula, 
     *  weight, atoms, bonds, rings, components and warnings.
   */
   function molecule_summary(mol: object): object;
   /**
    * get the non-fatal warning messages that generated during the molecule 
    *  graph parsing and the coordinates rebuilding
    * 
    * 
     * @param mol the target molecule graph object
     * @return a character vector of the warning messages
   */
   function molecule_warnings(mol: object): string;
   /**
    * get the relative molecular weight of the given molecule graph
    * 
    * 
     * @param mol the target molecule graph object
     * @return the relative molecular weight value
   */
   function molecule_weight(mol: object): number;
   /**
    * parse the given InChI string as a molecule graph object
    * 
    * 
     * @param inchi the InChI string text
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return a [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) object, or a [Message](cref:T:SMRUCC.Rsharp.Runtime.Components.Message) 
     *  error object if the given InChI text is invalid.
   */
   function parse_inchi(inchi: string, env?: object): object;
   /**
    * parse the given structure text as a molecule graph object, the text 
    *  format(SMILES/InChI) is auto detected by default
    * 
    * 
     * @param text the SMILES or InChI string text
     * @param format the structure text format: ``smiles`` or ``inchi``; a NULL value 
     *  means auto detect the text format.
     * 
     * + default value Is ``null``.
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return a [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) object, or a [Message](cref:T:SMRUCC.Rsharp.Runtime.Components.Message) 
     *  error object if the given text is invalid.
   */
   function parse_molecule(text: string, format?: string, env?: object): object;
   /**
    * parse a vector of the structure text as a molecule graph collection
    * 
    * 
     * @param text the SMILES or InChI string vector
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return a vector of the [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) object which can be 
     *  used by the ``plot`` function directly.
   */
   function parse_molecules(text: string, env?: object): object;
   /**
    * parse the given SMILES string as a molecule graph object
    * 
    * 
     * @param smiles the SMILES string text
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return a [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) object, or a [Message](cref:T:SMRUCC.Rsharp.Runtime.Components.Message) 
     *  error object if the given SMILES text is invalid.
   */
   function parse_smiles(smiles: string, env?: object): object;
   module read {
      /**
       * read the structure text from a given text file(or a stream) and then 
       *  parse it as a molecule graph object
       * 
       * 
        * @param file a file path string or a [Stream](cref:T:System.IO.Stream) object which contains 
        *  the SMILES or InChI text data.
        * @param format the structure text format: ``smiles`` or ``inchi``; a NULL value 
        *  means auto detect the text format.
        * 
        * + default value Is ``null``.
        * @param env the R# runtime environment
        * 
        * + default value Is ``null``.
        * @return a [MoleculeGraph](cref:T:SMRUCC.genomics.Molecule.SMILES.Graph.MoleculeGraph) object, or a [Message](cref:T:SMRUCC.Rsharp.Runtime.Components.Message) 
        *  error object if the file could not be read or parsed.
      */
      function molecule(file: any, format?: string, env?: object): object;
   }
   /**
    * remove all of the hydrogen atoms from the given molecule graph and keep 
    *  the heavy atom skeleton only
    * 
    * 
     * @param mol the target molecule graph object
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return the given molecule graph object without the hydrogen atoms
   */
   function remove_hydrogens(mol: object, env?: object): object;
   /**
    * render the molecule structure as a PNG image file and then save it to 
    *  the given file path
    * 
    * 
     * @param mol the target molecule graph object
     * @param file the output png image file path, the directory will be created automatically
     * @param dim the plot dimension: 2 for the 2D skeleton formula, 3 for the 3D model
     * 
     * + default value Is ``2``.
     * @param mode the 3D render mode: ``ball_and_stick`` or ``space_filling``
     * 
     * + default value Is ``'ball_and_stick'``.
     * @param size the image size, example as ``1600,1200``
     * 
     * + default value Is ``'1200,1000'``.
     * @param theme the plot theme object that created by the ``chem_theme`` function
     * 
     * + default value Is ``null``.
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return TRUE if the image file is saved successfully
   */
   function save_png(mol: object, file: string, dim?: object, mode?: string, size?: any, theme?: any, env?: object): boolean;
   /**
    * render the molecule structure as a SVG vector image file and then save 
    *  it to the given file path
    * 
    * 
     * @param mol the target molecule graph object
     * @param file the output svg image file path, the directory will be created automatically
     * @param dim the plot dimension: 2 for the 2D skeleton formula, 3 for the 3D model
     * 
     * + default value Is ``2``.
     * @param mode the 3D render mode: ``ball_and_stick`` or ``space_filling``
     * 
     * + default value Is ``'ball_and_stick'``.
     * @param size the image size, example as ``1600,1200``
     * 
     * + default value Is ``'1200,1000'``.
     * @param theme the plot theme object that created by the ``chem_theme`` function
     * 
     * + default value Is ``null``.
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return TRUE if the image file is saved successfully
   */
   function save_svg(mol: object, file: string, dim?: object, mode?: string, size?: any, theme?: any, env?: object): boolean;
   module write {
      /**
       * convert the given molecule graph as the PDB structure file and then save 
       *  it to the given file path
       * 
       * 
        * @param mol the target molecule graph object
        * @param file the output PDB file path, the directory will be created automatically
        * @param res_name the residue name, default is ``UNL``
        * 
        * + default value Is ``'UNL'``.
        * @param chain the chain identifier, default is ``A``
        * 
        * + default value Is ``'A'``.
        * @param res_seq the residue sequence number, default is 1
        * 
        * + default value Is ``1``.
        * @param hetatm write the atom data as the ``HETATM`` record? default is TRUE
        * 
        * + default value Is ``true``.
        * @param include_h keep the hydrogen atoms in the exported structure? default is TRUE
        * 
        * + default value Is ``true``.
        * @param ensure_3d auto run the 3D coordinates embedding if the coordinates is missing? default is TRUE
        * 
        * + default value Is ``true``.
        * @param title the structure title, a NULL value means use the molecular formula
        * 
        * + default value Is ``null``.
        * @param env the R# runtime environment
        * 
        * + default value Is ``null``.
        * @return the full file path of the generated PDB file
      */
      function pdb(mol: object, file: string, res_name?: string, chain?: string, res_seq?: object, hetatm?: boolean, include_h?: boolean, ensure_3d?: boolean, title?: string, env?: object): string;
   }
   /**
    * write the given molecule graph as a SMILES string(Kekulé form)
    * 
    * 
     * @param mol the target molecule graph object
     * @param env the R# runtime environment
     * 
     * + default value Is ``null``.
     * @return the SMILES string text
   */
   function write_smiles(mol: object, env?: object): string;
}
