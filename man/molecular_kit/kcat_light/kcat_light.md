# kcat_light

## LightKcat
 
 A lightweight enzyme kinetic parameter predictor using compact protein/substrate
 descriptors and XGBoost regressors. It accepts only protein sequences and substrate
 SMILES, and returns the same `CataProPredictionSet` structure as CataPro.

+ [kcat_light_train](kcat_light/kcat_light_train.1) Trains the LightKcat model from the three CataPro kinetic CSV files in a directory.
+ [kcat_light_load](kcat_light/kcat_light_load.1) Loads a saved LightKcat model directory.
+ [kcat_light_dataset](kcat_light/kcat_light_dataset.1) Exports one fold of a CataPro kinetic dataset as a normalized data.frame with
+ [kcat_light_info](kcat_light/kcat_light_info.1) Queries the target metrics stored in a LightKcat model.
+ [kcat_light_config](kcat_light/kcat_light_config.1) Queries the feature and model configuration of a LightKcat model.
+ [kcat_light_predict](kcat_light/kcat_light_predict.1) Predicts kinetic parameters and returns the shared `CataProPredictionSet` object.
+ [kcat_light_predict_table](kcat_light/kcat_light_predict_table.1) Predicts kinetic parameters and returns a data.frame with the same columns as CataPro.
+ [kcat_light_predict_timed](kcat_light/kcat_light_predict_timed.1) Runs a timed LightKcat prediction and returns the prediction table with elapsed_ms
+ [kcat_light_catapro_timed](kcat_light/kcat_light_catapro_timed.1) Runs a timed CataPro prediction with an official fold sub-model and returns the
+ [kcat_light_metrics](kcat_light/kcat_light_metrics.1) Computes regression metrics for observed and predicted log10 values.
+ [kinetic_predict](kcat_light/kinetic_predict.1) Unified kinetic prediction entry point. Use `backend = "catapro"` or
