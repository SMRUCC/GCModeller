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
   /** list all supported protein structure render mode tokens */
   function protein_render_modes(): string[];
   /** create a drawing theme for the protein structure viewer */
   function protein_theme(background?: string, title_color?: string, title_font_size?: number, padding?: number, camera_x?: number, camera_y?: number, camera_z?: number, field_of_view?: number, surface_color?: string, surface_threshold?: number, env?: object): object;
   /** compile a parsed PDB object into a normalised protein rendering scene */
   function protein_scene(pdb: object, model_index?: number, env?: object): object;
   /** create a protein structure viewer from a parsed PDB object */
   function protein_viewer(pdb: object, theme?: object, model_index?: number, env?: object): object;
   /** render an existing protein viewer object into a PNG image file */
   function render_protein(viewer: object, png_file: string, mode?: string, width?: number, height?: number, env?: object): string;
   /** render a parsed PDB object into a PNG image file in one step */
   function plot_protein(pdb: object, png_file: string, mode?: string, width?: number, height?: number, theme?: object, model_index?: number, env?: object): string;
   /** load a local PDB file and render it into a PNG image file */
   function plot_protein_file(pdb_file: string, png_file: string, mode?: string, width?: number, height?: number, theme?: object, model_index?: number, env?: object): string;
}
