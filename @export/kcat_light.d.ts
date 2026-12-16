// export R# package module type define for javascript/typescript language
//
//    imports "kcat_light" from "molecular_kit";
//
// ref=molecular_kit.kcat_light_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * ## LightKcat
 *  
 *  A lightweight enzyme kinetic parameter predictor using compact protein/substrate
 *  descriptors and XGBoost regressors. It accepts only protein sequences and substrate
 *  SMILES, and returns the same `CataProPredictionSet` structure as CataPro.
 * 
*/
declare namespace kcat_light {
   /**
    * Runs a timed CataPro prediction with an official fold sub-model and returns the
    *  prediction table with total, feature extraction and inference timings.
    * 
    * 
     * @param ids 
     * + default value Is ``null``.
     * @param fold 
     * + default value Is ``0``.
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_catapro_timed(t5: object, official: any, sequences: string, smiles: string, ids?: string, fold?: object, env?: object): object;
   /**
    * Queries the feature and model configuration of a LightKcat model.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_config(model: object, env?: object): object;
   /**
    * Exports one fold of a CataPro kinetic dataset as a normalized data.frame with
    *  columns id, sequence, smiles and log10 label.
    * 
    * 
     * @param fold 
     * + default value Is ``-1``.
     * @param max_samples 
     * + default value Is ``0``.
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_dataset(data_dir: string, target: string, fold?: object, max_samples?: object, env?: object): object;
   /**
    * Queries the target metrics stored in a LightKcat model.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_info(model: object, env?: object): object;
   /**
    * Loads a saved LightKcat model directory.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_load(directory: string, env?: object): object;
   /**
    * Computes regression metrics for observed and predicted log10 values.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_metrics(observed: number, predicted: number, env?: object): object;
   /**
    * Predicts kinetic parameters and returns the shared `CataProPredictionSet` object.
    * 
    * 
     * @param ids 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_predict(model: object, sequences: string, smiles: string, ids?: string, env?: object): object;
   /**
    * Predicts kinetic parameters and returns a data.frame with the same columns as CataPro.
    * 
    * 
     * @param ids 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_predict_table(model: object, sequences: string, smiles: string, ids?: string, env?: object): object;
   /**
    * Runs a timed LightKcat prediction and returns the prediction table with elapsed_ms
    *  and per_sample_ms columns.
    * 
    * 
     * @param ids 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_predict_timed(model: object, sequences: string, smiles: string, ids?: string, env?: object): object;
   /**
    * Trains the LightKcat model from the three CataPro kinetic CSV files in a directory.
    * 
    * 
     * @param data_dir Directory containing the kcat, Km and kcat/Km CSV datasets.
     * @param output Directory where the trained model is saved.
     * @param fold Hold-out fold used for evaluation; use -1 to train on all rows.
     * 
     * + default value Is ``0``.
     * @param rounds Number of boosting rounds per regression head; defaults to 80.
     * 
     * + default value Is ``80``.
     * @param max_depth Maximum depth of each regression tree; defaults to 4.
     * 
     * + default value Is ``4``.
     * @param seed Random seed; defaults to 42.
     * 
     * + default value Is ``42``.
     * @param feature_profile Feature preset: `rich`/`v2` (default, 2207 dimensions), `balanced` (1039 dimensions), or `legacy`/`v1` (616 dimensions).
     * 
     * + default value Is ``'rich'``.
     * @param ensemble Number of XGBoost models per target averaged by the ensemble; defaults to 3.
     * 
     * + default value Is ``3``.
     * @param derive_activity If TRUE (default), activity is derived as log10 kcat - log10 Km at prediction time instead of using the separate activity head.
     * 
     * + default value Is ``true``.
     * @param regressors Optional subset of base regressors, e.g. c("xgboost", "random_forest", "svr", "bayesian", "mlr", "lasso", "ridge"); defaults to all except ridge.
     * 
     * + default value Is ``null``.
     * @param env 
     * + default value Is ``null``.
   */
   function kcat_light_train(data_dir: string, output: string, fold?: object, rounds?: object, max_depth?: object, seed?: object, feature_profile?: string, ensemble?: object, derive_activity?: boolean, regressors?: string, env?: object): object;
   /**
    * Unified kinetic prediction entry point. Use `backend = "catapro"` or
    *  `backend = "light"` to switch the predictor without changing the result table schema.
    * 
    * 
     * @param sequences Protein sequences.
     * @param smiles Substrate SMILES strings aligned with sequences.
     * @param backend Backend name: catapro or light.
     * 
     * + default value Is ``'catapro'``.
     * @param model LightKcat model/directory, or CataPro official model set/directory.
     * 
     * + default value Is ``null``.
     * @param t5 Loaded CataPro T5 handle, required only by the catapro backend.
     * 
     * + default value Is ``null``.
     * @param ids Optional sample identifiers.
     * 
     * + default value Is ``null``.
     * @param fold For catapro, use one fold sub-model when >= 0; otherwise average all folds.
     * 
     * + default value Is ``-1``.
     * @param env 
     * + default value Is ``null``.
   */
   function kinetic_predict(sequences: string, smiles: string, backend?: string, model?: any, t5?: any, ids?: string, fold?: object, env?: object): object;
}
