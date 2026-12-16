# CataPro

## CataPro
  
 Predicting enzyme kinetic parameters is a crucial task in enzyme discovery and enzyme engineering. 
 Here, we propose a new enzyme kinetic parameter prediction algorithm called CataPro, based on protein 
 language models, small molecule language models, and molecular fingerprints. We collected the latest 
 turnover number (kcat), Michaelis constant (Km), and catalytic efficiency (kcat/Km) data from the 
 BRENDA and SABIO-RK databases. By clustering these data based on 0.4 protein sequence similarity, 
 we obtained the corresponding 10-fold cross-validation datasets. CataPro was trained on these unbiased 
 10-fold cross-validation datasets, demonstrating superior performance compared to previous predictors 
 in predicting kcat, Km, and kcat/Km.

+ [t5_load](CataPro/t5_load.1) Loads the ProtT5 and MolT5 encoders and returns a reusable T5 handle.
+ [t5_info](CataPro/t5_info.1) Queries basic information about a loaded T5 encoder handle.
+ [catapro_features](CataPro/catapro_features.1) Encodes enzyme sequence and substrate SMILES pairs into 1959-dimensional feature vectors.
+ [feature_info](CataPro/feature_info.1) Queries the row count and feature dimension of a CataPro feature set.
+ [features_table](CataPro/features_table.1) Exports a CataPro feature set as a data.frame with columns `fasta_id`, `smiles`, and `f0` ... `f1958`.
+ [catapro_official_load](CataPro/catapro_official_load.1) Loads the official CataPro 10-fold model set from a directory.
+ [catapro_predict](CataPro/catapro_predict.1) Predicts log-scale kinetic parameters directly from protein sequences and substrate SMILES using the official CataPro model weights.
+ [catapro_predict_official_fold](CataPro/catapro_predict_official_fold.1) Runs inference with a single fold-specific official CataPro sub-model.
+ [catapro_predict_official](CataPro/catapro_predict_official.1) Runs inference on a precomputed feature set using an already loaded official CataPro model set.
+ [catapro_predict_trained](CataPro/catapro_predict_trained.1) Runs inference on a feature set using the trained kcat, Km, and activity heads.
+ [train_kinetic](CataPro/train_kinetic.1) Trains a single kinetic parameter head (kcat, Km, or activity) from a feature set and saves it as JSON.
+ [train](CataPro/train.1) Trains the kcat, Km, and activity heads and saves them to the output directory as `kcat.json`, `km.json`, and `activity.json`.
+ [train_pairs](CataPro/train_pairs.1) Performs feature extraction and training in one step from protein sequences, substrate SMILES, and kinetic labels.
+ [model_load](CataPro/model_load.1) Loads the trained kcat, Km, and activity heads from a directory containing `kcat.json`, `km.json`, and `activity.json`.
+ [model_save](CataPro/model_save.1) Saves the trained kcat, Km, and activity heads to a directory as `kcat.json`, `km.json`, and `activity.json`.
