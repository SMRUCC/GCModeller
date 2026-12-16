// export R# package module type define for javascript/typescript language
//
//    imports "CataPro" from "molecular_kit";
//
// ref=molecular_kit.catapro_tools@molecular_kit, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null

/**
 * ## CataPro
 *   
 *  Predicting enzyme kinetic parameters is a crucial task in enzyme discovery and enzyme engineering. 
 *  Here, we propose a new enzyme kinetic parameter prediction algorithm called CataPro, based on protein 
 *  language models, small molecule language models, and molecular fingerprints. We collected the latest 
 *  turnover number (kcat), Michaelis constant (Km), and catalytic efficiency (kcat/Km) data from the 
 *  BRENDA and SABIO-RK databases. By clustering these data based on 0.4 protein sequence similarity, 
 *  we obtained the corresponding 10-fold cross-validation datasets. CataPro was trained on these unbiased 
 *  10-fold cross-validation datasets, demonstrating superior performance compared to previous predictors 
 *  in predicting kcat, Km, and kcat/Km.
 * 
*/
declare namespace CataPro {
   /**
    * Encodes enzyme sequence and substrate SMILES pairs into 1959-dimensional feature vectors.
    * 
    * 
     * @param t5 The T5 encoder handle used to encode protein sequences and substrate molecules.
     * @param sequences Wild-type or variant enzyme amino acid sequences.
     * @param smiles Substrate SMILES strings; the length must equal the length of **sequences**.
     * @param ids Optional sample identifiers; defaults to `sample1` ... `sampleN` when omitted or mismatched in length.
     * 
     * + default value Is ``null``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A [CataProFeatureSet](cref:T:SMRUCC.genomics.Analysis.CataPro.CataProFeatureSet) containing the encoded features, or an R# error object when encoding fails.
   */
   function catapro_features(t5: object, sequences: string, smiles: string, ids?: string, env?: object): object;
   /**
    * Loads the official CataPro 10-fold model set from a directory.
    * 
    * 
     * @param models Directory containing the official CataPro 10-fold model files.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return An [OfficialModelSet](cref:T:SMRUCC.genomics.Analysis.CataPro.Models.Official.OfficialModelSet) instance, or an R# error object when the directory is invalid or loading fails.
   */
   function catapro_official_load(models: string, env?: object): object;
   /**
    * Predicts log-scale kinetic parameters directly from protein sequences and substrate SMILES using the official CataPro model weights.
    * 
    * 
     * @param t5 The T5 encoder handle used for feature extraction.
     * @param sequences Enzyme amino acid sequences.
     * @param smiles Substrate SMILES strings aligned with **sequences**.
     * @param model Directory containing the official CataPro 10-fold model files.
     * @param ids Optional sample identifiers; defaults to `sample1` ... `sampleN` when omitted or mismatched in length.
     * 
     * + default value Is ``null``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame with columns `fasta_id`, `smiles`, `kcat`, `Km`, and `kcat_over_Km` holding the predicted log kinetic values, or an R# error object on failure.
   */
   function catapro_predict(t5: object, sequences: string, smiles: string, model: any, ids?: string, env?: object): object;
   /**
    * Runs inference on a precomputed feature set using an already loaded official CataPro model set.
    * 
    * 
     * @param env 
     * + default value Is ``null``.
   */
   function catapro_predict_official(official: object, features: object, env?: object): object;
   /**
    * Runs inference with a single fold-specific official CataPro sub-model.
    * 
    * 
     * @param official The official model set returned by `catapro_official_load`.
     * @param features The CataPro feature set.
     * @param fold Zero-based fold index; only the corresponding fold sub-model is used.
     * @param env Optional R# runtime environment.
     * 
     * + default value Is ``null``.
     * @return A data.frame with columns `fasta_id`, `smiles`, `kcat`, `Km`, and `kcat_over_Km`.
   */
   function catapro_predict_official_fold(official: object, features: object, fold: object, env?: object): object;
   /**
    * Runs inference on a feature set using the trained kcat, Km, and activity heads.
    * 
    * 
     * @param trained The trained model bundle returned by training or loading functions.
     * @param features The feature set to predict on.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame with columns `fasta_id`, `smiles`, `kcat`, `Km`, and `kcat_over_Km`, or an R# error object when an argument is Nothing.
   */
   function catapro_predict_trained(trained: object, features: object, env?: object): object;
   /**
    * Queries the row count and feature dimension of a CataPro feature set.
    * 
    * 
     * @param features The feature set returned by `catapro_features`.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame with the columns `rows` and `dimension`, or an R# error object when the feature set is Nothing.
   */
   function feature_info(features: object, env?: object): object;
   /**
    * Exports a CataPro feature set as a data.frame with columns `fasta_id`, `smiles`, and `f0` ... `f1958`.
    * 
    * 
     * @param features The feature set to export.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame whose rows correspond to samples and whose columns contain identifiers, SMILES strings, and individual feature values; or an R# error object when the feature set is Nothing.
   */
   function features_table(features: object, env?: object): object;
   /**
    * Loads the trained kcat, Km, and activity heads from a directory containing `kcat.json`, `km.json`, and `activity.json`.
    * 
    * 
     * @param directory Directory containing the trained model files.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A [CataProTrainedModels](cref:T:SMRUCC.genomics.Analysis.CataPro.CataProTrainedModels) bundle restored from disk, or an R# error object when the directory is incomplete or loading fails.
   */
   function model_load(directory: string, env?: object): object;
   /**
    * Saves the trained kcat, Km, and activity heads to a directory as `kcat.json`, `km.json`, and `activity.json`.
    * 
    * 
     * @param trained The trained model bundle to save.
     * @param directory Destination directory; it is created if it does not exist.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return `True` on success, or an R# error object when the model is Nothing or saving fails.
   */
   function model_save(trained: object, directory: string, env?: object): any;
   /**
    * Queries basic information about a loaded T5 encoder handle.
    * 
    * 
     * @param t5 The T5 encoder handle returned by `catapro_t5_load`.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A data.frame with the columns `encoder`, `directory`, and `dimension` describing the ProtT5 and MolT5 encoders, or an R# error object when the handle is Nothing.
   */
   function t5_info(t5: object, env?: object): object;
   /**
    * Loads the ProtT5 and MolT5 encoders and returns a reusable T5 handle.
    * 
    * 
     * @param prot_t5 Directory of the ProtT5 encoder model (config.json, pytorch_model.bin, and spiece.model).
     * @param molt5 Directory of the MolT5 encoder model (config.json, pytorch_model.bin, and tokenizer.json).
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A [CataProT5Model](cref:T:SMRUCC.genomics.Analysis.CataPro.CataProT5Model) handle on success, or an R# error object when the model directories are missing or cannot be loaded.
   */
   function t5_load(prot_t5: string, molt5: string, env?: object): object;
   /**
    * Trains the kcat, Km, and activity heads and saves them to the output directory as `kcat.json`, `km.json`, and `activity.json`.
    * 
    * 
     * @param features The training feature set.
     * @param kcat Turnover number labels; the length must equal `features.Rows`.
     * @param km Michaelis constant labels; the length must equal `features.Rows`.
     * @param activity Catalytic efficiency (kcat/Km) labels; the length must equal `features.Rows`.
     * @param output Output directory where the three trained heads are saved.
     * @param epochs Number of training epochs; defaults to 150.
     * 
     * + default value Is ``150``.
     * @param learningRate Learning rate used by the optimizer; defaults to 0.001.
     * 
     * + default value Is ``0.001``.
     * @param batchSize Mini-batch size used during training; defaults to 64.
     * 
     * + default value Is ``64``.
     * @param alpha Weight of the activity correction term; defaults to 0.4.
     * 
     * + default value Is ``0.4``.
     * @param seed Random seed for model initialization and training; defaults to 42.
     * 
     * + default value Is ``42``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A [CataProTrainedModels](cref:T:SMRUCC.genomics.Analysis.CataPro.CataProTrainedModels) bundle containing the trained heads, or an R# error object when inputs are invalid or training fails.
   */
   function train(features: object, kcat: number, km: number, activity: number, output: string, epochs?: object, learningRate?: number, batchSize?: object, alpha?: number, seed?: object, env?: object): object;
   /**
    * Trains a single kinetic parameter head (kcat, Km, or activity) from a feature set and saves it as JSON.
    * 
    * 
     * @param features The training feature set.
     * @param labels Target label values; the length must equal `features.Rows`.
     * @param output Output directory where the trained head is written as `{target}.json`.
     * @param target Name of the target head, typically `kcat`, `km`, or `activity`; defaults to `kcat`.
     * 
     * + default value Is ``'kcat'``.
     * @param epochs Number of training epochs; defaults to 150.
     * 
     * + default value Is ``150``.
     * @param learningRate Learning rate used by the optimizer; defaults to 0.001.
     * 
     * + default value Is ``0.001``.
     * @param batchSize Mini-batch size used during training; defaults to 64.
     * 
     * + default value Is ``64``.
     * @param seed Random seed for model initialization and training; defaults to 42.
     * 
     * + default value Is ``42``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return The trained [KineticMlp](cref:T:SMRUCC.genomics.Analysis.CataPro.Models.KineticMlp) model, or an R# error object when inputs are invalid or training fails.
   */
   function train_kinetic(features: object, labels: number, output: string, target?: string, epochs?: object, learningRate?: number, batchSize?: object, seed?: object, env?: object): object;
   /**
    * Performs feature extraction and training in one step from protein sequences, substrate SMILES, and kinetic labels.
    * 
    * 
     * @param t5 The T5 encoder handle used for feature extraction.
     * @param sequences Enzyme amino acid sequences.
     * @param smiles Substrate SMILES strings aligned with **sequences**.
     * @param kcat Turnover number labels; the length must equal the number of samples.
     * @param km Michaelis constant labels; the length must equal the number of samples.
     * @param activity Catalytic efficiency (kcat/Km) labels; the length must equal the number of samples.
     * @param output Output directory where the three trained heads are saved.
     * @param ids Optional sample identifiers; defaults to `sample1` ... `sampleN` when omitted or mismatched in length.
     * 
     * + default value Is ``null``.
     * @param epochs Number of training epochs; defaults to 150.
     * 
     * + default value Is ``150``.
     * @param learningRate Learning rate used by the optimizer; defaults to 0.001.
     * 
     * + default value Is ``0.001``.
     * @param batchSize Mini-batch size used during training; defaults to 64.
     * 
     * + default value Is ``64``.
     * @param alpha Weight of the activity correction term; defaults to 0.4.
     * 
     * + default value Is ``0.4``.
     * @param seed Random seed for model initialization and training; defaults to 42.
     * 
     * + default value Is ``42``.
     * @param env Optional R# runtime environment used for reporting errors.
     * 
     * + default value Is ``null``.
     * @return A [CataProTrainedModels](cref:T:SMRUCC.genomics.Analysis.CataPro.CataProTrainedModels) bundle containing the trained heads, or an R# error object when feature extraction or training fails.
   */
   function train_pairs(t5: object, sequences: string, smiles: string, kcat: number, km: number, activity: number, output: string, ids?: string, epochs?: object, learningRate?: number, batchSize?: object, alpha?: number, seed?: object, env?: object): object;
}
