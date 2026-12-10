// export R# package module type define for javascript/typescript language
//
//    imports "catapro" from "molecular_kit";
//
// ref=molecular_kit.catapro_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
*/
declare namespace catapro {
   /**
     * @param env default value Is ``null``.
   */
   function catapro_feature_info(features: object, env?: object): object;
   /**
     * @param ids default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function catapro_features(t5: object, sequences: string, smiles: string, ids?: string, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_features_table(features: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_model_load(directory: string, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_model_save(trained: object, directory: string, env?: object): any;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_official_load(models: string, env?: object): object;
   /**
     * @param ids default value Is ``null``.
     * @param env default value Is ``null``.
   */
   function catapro_predict(t5: object, sequences: string, smiles: string, models: string, ids?: string, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_predict_official(official: object, features: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_predict_trained(trained: object, features: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_t5_info(t5: object, env?: object): object;
   /**
     * @param env default value Is ``null``.
   */
   function catapro_t5_load(prot_t5: string, molt5: string, env?: object): object;
   /**
     * @param epochs default value Is ``150``.
     * @param learningRate default value Is ``0.001``.
     * @param batchSize default value Is ``64``.
     * @param alpha default value Is ``0.4``.
     * @param seed default value Is ``42``.
     * @param env default value Is ``null``.
   */
   function catapro_train(features: object, kcat: number, km: number, activity: number, output: string, epochs?: object, learningRate?: number, batchSize?: object, alpha?: number, seed?: object, env?: object): object;
   /**
     * @param target default value Is ``'kcat'``.
     * @param epochs default value Is ``150``.
     * @param learningRate default value Is ``0.001``.
     * @param batchSize default value Is ``64``.
     * @param seed default value Is ``42``.
     * @param env default value Is ``null``.
   */
   function catapro_train_kinetic(features: object, labels: number, output: string, target?: string, epochs?: object, learningRate?: number, batchSize?: object, seed?: object, env?: object): object;
   /**
     * @param ids default value Is ``null``.
     * @param epochs default value Is ``150``.
     * @param learningRate default value Is ``0.001``.
     * @param batchSize default value Is ``64``.
     * @param alpha default value Is ``0.4``.
     * @param seed default value Is ``42``.
     * @param env default value Is ``null``.
   */
   function catapro_train_pairs(t5: object, sequences: string, smiles: string, kcat: number, km: number, activity: number, output: string, ids?: string, epochs?: object, learningRate?: number, batchSize?: object, alpha?: number, seed?: object, env?: object): object;
}
