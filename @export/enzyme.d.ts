// export R# package module type define for javascript/typescript language
//
//    imports "enzyme" from "molecular_kit";
//
// ref=molecular_kit.enzyme_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
*/
declare namespace enzyme {
   /**
     * @param take default value Is ``0``.
     * @param require_accession default value Is ``true``.
     * @param env default value Is ``null``.
   */
   function kcat_brenda_measurements(brenda: string, take?: object, require_accession?: boolean, env?: object): object;
   /**
     * @param cache default value Is ``null``.
     * @param rebuild default value Is ``false``.
     * @param env default value Is ``null``.
   */
   function kcat_chebi_index(obo: string, cache?: string, rebuild?: boolean, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function kcat_chebi_smiles(index: object, names: string, env?: object): string;
   /**
   */
   function kcat_chebi_unmatched(index: object): string;
   /**
     * @param chebi_cache default value Is ``null``.
     * @param uniprot_cache default value Is ``'uniprot-cache'``.
     * @param sample_size default value Is ``3000``.
     * @param train_ratio default value Is ``0.75``.
     * @param seed default value Is ``42``.
     * @param brenda_take default value Is ``0``.
     * @param concurrency default value Is ``8``.
     * @param timeout_ms default value Is ``15000``.
     * @param grid default value Is ``24``.
     * @param epochs default value Is ``25``.
     * @param index default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function kcat_dataset_build(brenda: string, chebi: string, chebi_cache?: string, uniprot_cache?: string, sample_size?: object, train_ratio?: number, seed?: object, brenda_take?: object, concurrency?: object, timeout_ms?: object, grid?: object, epochs?: object, index?: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function kcat_dataset_export(dataset: object, outputDir: string, env?: object): string;
   /**
     * @param part default value Is ``'all'``.
     * @param env default value Is ``null``.
   */
   function kcat_dataset_frame(dataset: object, part?: string, env?: object): object;
   /**
   */
   function kcat_dataset_statistics(dataset: object): string;
   /**
     * @param env default value Is ``null``.
   */
   function kcat_load_model(modelDir: string, env?: object): object;
   /**
     * @param part default value Is ``'test'``.
     * @param env default value Is ``null``.
   */
   function kcat_metrics(result: object, part?: string, env?: object): object;
   /**
   */
   function kcat_model(result: object): object;
   /**
     * @param product_smiles default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function kcat_predict(model: object, sequence: string, smiles: string, product_smiles?: string, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function kcat_roundtrip_drift(result: object, modelDir: string, env?: object): number;
   /**
     * @param env default value Is ``null``.
   */
   function kcat_save_model(model: object, outputDir: string, env?: object): string;
   /**
     * @param grid default value Is ``0``.
     * @param epochs default value Is ``0``.
     * @param seed default value Is ``-1``.
     * @param min_class_samples default value Is ``5``.
     * @param epoch_sample_size default value Is ``0``.
     * @param max_kernel_samples default value Is ``1200``.
     * @param env default value Is ``null``.
   */
   function kcat_train(dataset: object, grid?: object, epochs?: object, seed?: object, min_class_samples?: object, epoch_sample_size?: object, max_kernel_samples?: object, env?: object): object;
   /**
   */
   function kcat_training_summary(result: object): string;
}
