// export R# package module type define for javascript/typescript language
//
//    imports "go.annotation" from "gokit";
//
// ref=gokit.annotation@gokit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * 
*/
declare namespace go.annotation {
   /**
    * assign the GO terms to the proteins based on the pfam protein domain annotation
    *  result and the pfam to GO mapping data.
    * 
    * 
     * @param annotations the pfam protein domain annotation result which is loaded by the
     *  ``read.pfam_string`` api from the pfam annotation csv table.
     * @param mapping the pfam to GO mapping data, can be the file path of the ``pfam2go.txt`` file,
     *  a vector of [toGO](cref:T:SMRUCC.genomics.Data.GeneOntology.Annotation.xref2go.toGO) records which is returned by ``read.pfam2go``,
     *  or a dictionary of the pfam id to GO terms mapping.
     * @param env the R# runtime environment object.
     * 
     * + default value Is ``null``.
     * @return a [AnnotationClusters](cref:T:SMRUCC.genomics.Data.GeneOntology.Annotation.AnnotationClusters) object which contains the GO annotation
     *  result for each protein in the input pfam annotation result.
   */
   function pfam2go(annotations: any, mapping: any, env?: object): object;
   module read {
      /**
       * parse the pfam to GO mapping data from the ``pfam2go.txt`` file.
       * 
       * 
        * @param file the file path of the ``pfam2go.txt`` mapping file.
        * @param env the R# runtime environment object.
        * 
        * + default value Is ``null``.
        * @return a vector of the [toGO](cref:T:SMRUCC.genomics.Data.GeneOntology.Annotation.xref2go.toGO) mapping records, one record for each
        *  pfam to GO term mapping line in the mapping file.
      */
      function pfam2go(file: string, env?: object): object;
   }
   module uniprot {
      /**
       * export ko to go mapping data from the uniprot database.
       * 
       * 
        * @param uniprot the data reader of the uniprot xml database file.
        * @param threshold the supports coverage threshold value.
        * 
        * + default value Is ``0.8``.
        * @param env -
        * 
        * + default value Is ``null``.
      */
      function ko2go(uniprot: object, threshold?: number, env?: object): object;
   }
}
