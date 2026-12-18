// export R# package module type define for javascript/typescript language
//
//    imports "pdb" from "molecular_kit";
//
// ref=molecular_kit.pdbTools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * 
*/
declare namespace pdb {
   /**
    * list the small molecule ligand compound data from the given protein 
    *  structure object
    * 
    * 
     * @param pdb a [PDB](cref:T:SMRUCC.genomics.Data.RCSB.PDB.PDB) protein structure object for list its ligand 
     *  compound data.
     * @param key the compound name for filter the ligand data.
     * 
     * + default value Is ``null``.
     * @param number the sequence number of the target ligand for filter the ligand data, a 
     *  negative value means no filter.
     * 
     * + default value Is ``-1``.
     * @return a vector of the [HETRecord](cref:T:SMRUCC.genomics.Data.RCSB.PDB.Keywords.Het.HETRecord) ligand compound object 
     *  when no filter condition is specified, or the single ligand compound 
     *  object that matches the given compound name and sequence number.
   */
   function ligands(pdb: object, key?: string, number?: object): object;
   /**
    * parse the pdb struct data from a given document text data
    * 
    * 
     * @param pdb_txt the PDB document text data for parse as the protein structure object 
     *  model.
     * @param safe catch and ignore the exception when the parsing is failed? if this 
     *  parameter is TRUE, then a NULL value will be returned instead of 
     *  throwing an exception when the given document text data is invalid.
     * 
     * + default value Is ``false``.
     * @param verbose print the verbose log message of the parsing progress?
     * 
     * + default value Is ``false``.
     * @return a [PDB](cref:T:SMRUCC.genomics.Data.RCSB.PDB.PDB) protein structure object model that parsed from 
     *  the given PDB document text data; NULL will be returned when the 
     *  parsing is failed and the ``safe`` parameter is TRUE.
   */
   function parse_pdb(pdb_txt: string, safe?: boolean, verbose?: boolean): object;
   /**
    * get the geometry center coordinates of the given protein structure 
    *  object
    * 
    * 
     * @param pdb a [PDB](cref:T:SMRUCC.genomics.Data.RCSB.PDB.PDB) protein structure object for evaluate its centroid 
     *  coordinates.
     * @param as_vector returns the centroid coordinates as a numeric vector? if this 
     *  parameter is FALSE(the default value), then a [Point3D](cref:T:SMRUCC.genomics.Data.RCSB.PDB.Keywords.Point3D) 
     *  coordinates object will be returned.
     * 
     * + default value Is ``false``.
     * @return the centroid coordinates of the given protein structure object.
   */
   function pdb_centroid(pdb: object, as_vector?: boolean): object|number;
   /**
    * get structure models inside the given pdb object
    * 
    * 
     * @param pdb a [PDB](cref:T:SMRUCC.genomics.Data.RCSB.PDB.PDB) protein structure object for get its structure 
     *  models, which is created by the ``parse_pdb`` or ``read.pdb`` api.
     * @return a vector of the structure model data that inside the given pdb object, 
     *  each structure model element is a collection of the 
     *  [Atom](cref:T:SMRUCC.genomics.Data.RCSB.PDB.Keywords.Atom) atom object.
   */
   function pdb_models(pdb: object): object;
   /**
    * render a parsed PDB object into a PNG image file in one step.
    * 
    * 
     * @param pdb the parsed PDB structure object.
     * @param png_file the output PNG file path.
     * @param mode one of the tokens returned by ``protein_render_modes``.
     * 
     * + default value Is ``'ribbon'``.
     * @param width image width in pixels.
     * 
     * + default value Is ``1200``.
     * @param height image height in pixels.
     * 
     * + default value Is ``900``.
     * @param theme an optional [ProteinTheme](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinTheme) object.
     * 
     * + default value Is ``null``.
     * @param model_index the model index of a multi-model PDB file.
     * 
     * + default value Is ``0``.
     * @param env the R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return the full path of the generated PNG file.
   */
   function plot_protein(pdb: object, png_file: string, mode?: string, width?: object, height?: object, theme?: any, model_index?: object, env?: object): string;
   /**
    * load a local PDB file and render it into a PNG image file.
    * 
    * 
     * @param pdb_file the local PDB file path.
     * @param png_file the output PNG file path.
     * @param mode one of the tokens returned by ``protein_render_modes``.
     * 
     * + default value Is ``'ribbon'``.
     * @param width image width in pixels.
     * 
     * + default value Is ``1200``.
     * @param height image height in pixels.
     * 
     * + default value Is ``900``.
     * @param theme an optional [ProteinTheme](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinTheme) object.
     * 
     * + default value Is ``null``.
     * @param model_index the model index of a multi-model PDB file.
     * 
     * + default value Is ``0``.
     * @param env the R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return the full path of the generated PNG file.
   */
   function plot_protein_file(pdb_file: string, png_file: string, mode?: string, width?: object, height?: object, theme?: any, model_index?: object, env?: object): string;
   /**
    * list all supported protein structure render mode tokens.
    * 
    * 
     * @return a character vector of render mode names that can be passed to the
     *  ``mode`` parameter of ``plot_protein`` and ``render_protein``.
   */
   function protein_render_modes(): string;
   /**
    * compile a parsed PDB object into a normalised protein rendering scene.
    * 
    * 
     * @param pdb the parsed PDB structure object.
     * @param model_index the model index of a multi-model PDB file.
     * 
     * + default value Is ``0``.
     * @param env the R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return a [ProteinScene](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinScene) object.
   */
   function protein_scene(pdb: object, model_index?: object, env?: object): object;
   /**
    * create a drawing theme for the protein structure viewer.
    * 
    * 
     * @param background background colour in hex format, for example ``FFFFFF``.
     * 
     * + default value Is ``'FFFFFF'``.
     * @param title_color caption colour in hex format.
     * 
     * + default value Is ``'555555'``.
     * @param title_font_size caption font size in points.
     * 
     * + default value Is ``15``.
     * @param padding caption padding in pixels.
     * 
     * + default value Is ``24``.
     * @param camera_x camera rotation around the X axis.
     * 
     * + default value Is ``12``.
     * @param camera_y camera rotation around the Y axis.
     * 
     * + default value Is ``-8``.
     * @param camera_z camera rotation around the Z axis.
     * 
     * + default value Is ``0``.
     * @param field_of_view camera field of view.
     * 
     * + default value Is ``320``.
     * @param surface_color surface colouring mode: uniform, element, bfactor, charge, chain or hydrophobicity.
     * 
     * + default value Is ``'element'``.
     * @param surface_threshold isosurface threshold of the Gaussian molecular surface.
     * 
     * + default value Is ``0.36000001430511475``.
     * @param env the R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return a [ProteinTheme](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinTheme) object.
   */
   function protein_theme(background?: string, title_color?: string, title_font_size?: number, padding?: object, camera_x?: number, camera_y?: number, camera_z?: number, field_of_view?: number, surface_color?: string, surface_threshold?: number, env?: object): object;
   /**
    * create a protein structure viewer from a parsed PDB object.
    * 
    * 
     * @param pdb the parsed PDB structure object.
     * @param theme an optional [ProteinTheme](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinTheme) object created by ``protein_theme``.
     * 
     * + default value Is ``null``.
     * @param model_index the model index of a multi-model PDB file.
     * 
     * + default value Is ``0``.
     * @param env the R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return a [ProteinViewer](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinViewer) object.
   */
   function protein_viewer(pdb: object, theme?: any, model_index?: object, env?: object): object;
   module read {
      /**
       * Reads a Protein Data Bank (PDB) file and parses it into a PDB object model.
       * 
       * 
        * @param file A file path string or Stream object representing the PDB file to read.
        * @param safe 
        * + default value Is ``false``.
        * @param env The R runtime environment for error handling and resource management.
        * 
        * + default value Is ``null``.
        * @return Returns a parsed [PDB](cref:T:SMRUCC.genomics.Data.RCSB.PDB.PDB) object if successful. Returns a [Message](cref:T:SMRUCC.Rsharp.Runtime.Components.Message) 
        *  error object if file loading fails due to invalid path or format issues.
      */
      function pdb(file: any, safe?: boolean, env?: object): object;
   }
   /**
    * render an existing protein viewer object into a PNG image file.
    * 
    * 
     * @param viewer a [ProteinViewer](cref:T:SMRUCC.genomics.MoleculeKit.ProteinStructureView.ProteinViewer) object.
     * @param png_file the output PNG file path.
     * @param mode one of the tokens returned by ``protein_render_modes``.
     * 
     * + default value Is ``'ribbon'``.
     * @param width image width in pixels.
     * 
     * + default value Is ``1200``.
     * @param height image height in pixels.
     * 
     * + default value Is ``900``.
     * @param env the R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return the full path of the generated PNG file.
   */
   function render_protein(viewer: object, png_file: string, mode?: string, width?: object, height?: object, env?: object): string;
}
