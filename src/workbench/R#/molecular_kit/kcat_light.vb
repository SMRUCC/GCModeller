Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Analysis.CataPro
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.LightKcat
Imports SMRUCC.genomics.Analysis.CataPro.Models.Official
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports CataProOfficial = SMRUCC.genomics.Analysis.CataPro.Models.Official
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' ## LightKcat
''' 
''' A lightweight enzyme kinetic parameter predictor using compact protein/substrate
''' descriptors and XGBoost regressors. It accepts only protein sequences and substrate
''' SMILES, and returns the same <c>CataProPredictionSet</c> structure as CataPro.
''' </summary>
<Package("kcat_light", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module kcat_light_tools

    ''' <summary>
    ''' Trains the LightKcat model from the three CataPro kinetic CSV files in a directory.
    ''' </summary>
    ''' <param name="data_dir">Directory containing the kcat, Km and kcat/Km CSV datasets.</param>
    ''' <param name="output">Directory where the trained model is saved.</param>
    ''' <param name="fold">Hold-out fold used for evaluation; use -1 to train on all rows.</param>
    ''' <param name="rounds">Number of boosting rounds per regression head; defaults to 80.</param>
    ''' <param name="max_depth">Maximum depth of each regression tree; defaults to 4.</param>
    ''' <param name="seed">Random seed; defaults to 42.</param>
    ''' <param name="feature_profile">Feature preset: <c>rich</c>/<c>v2</c> (default, 2207 dimensions), <c>balanced</c> (1039 dimensions), or <c>legacy</c>/<c>v1</c> (616 dimensions).</param>
    ''' <param name="ensemble">Number of XGBoost models per target averaged by the ensemble; defaults to 3.</param>
    ''' <param name="derive_activity">If TRUE (default), activity is derived as log10 kcat - log10 Km at prediction time instead of using the separate activity head.</param>
    ''' <param name="regressors">Optional subset of base regressors, e.g. c("xgboost", "random_forest", "svr", "bayesian", "mlr", "lasso", "ridge"); defaults to all except ridge.</param>
    <ExportAPI("kcat_light_train")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightTrain(data_dir As String, output As String,
                                   Optional fold As Integer = 0,
                                   Optional rounds As Integer = 80,
                                   Optional max_depth As Integer = 4,
                                   Optional seed As Integer = 42,
                                   Optional feature_profile As String = "rich",
                                   Optional ensemble As Integer = 3,
                                   Optional derive_activity As Boolean = True,
                                   Optional regressors As String() = Nothing,
                                   Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(data_dir) OrElse Not Directory.Exists(data_dir) Then
            Return RInternal.debug.stop($"dataset directory not found: {data_dir}", env)
        End If
        If String.IsNullOrWhiteSpace(output) Then
            Return RInternal.debug.stop("the output model directory is required!", env)
        End If

        Dim featureOptions As LightKcatFeatureOptions

        Select Case If(feature_profile, "").Trim().ToLowerInvariant()
            Case "", "rich", "v2", "complex"
                featureOptions = LightKcatFeatureOptions.CreateRich()
            Case "balanced", "molecule", "v2-balanced"
                featureOptions = LightKcatFeatureOptions.CreateBalanced()
            Case "legacy", "v1", "standard"
                featureOptions = LightKcatFeatureOptions.CreateLegacy()
            Case Else
                Return RInternal.debug.stop($"unknown feature profile: {feature_profile} (use rich, balanced or legacy)", env)
        End Select

        Try
            Dim options As New LightKcatOptions With {
                .Features = featureOptions,
                .Rounds = rounds,
                .MaxDepth = max_depth,
                .Seed = seed,
                .EnsembleSize = ensemble,
                .DeriveActivity = derive_activity
            }

            If regressors IsNot Nothing AndAlso regressors.Length > 0 Then
                options.Regressors = regressors
            End If

            Dim model As New LightKcatModel(options)

            Call model.Fit(CataProTarget.Kcat,
                           DatasetLoader.Load(Path.Combine(data_dir, "kcat-data_0.4simi-10fold.csv"), CataProTarget.Kcat),
                           fold)
            Call model.Fit(CataProTarget.Km,
                           DatasetLoader.Load(Path.Combine(data_dir, "Km-data_0.4simi-10fold.csv"), CataProTarget.Km),
                           fold)
            Call model.Fit(CataProTarget.Activity,
                           DatasetLoader.Load(Path.Combine(data_dir, "kcat-over-Km-data_0.4simi-10fold.csv"), CataProTarget.Activity),
                           fold)

            Call model.SaveModel(output)
            Return infoTable(model)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to train LightKcat model: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Loads a saved LightKcat model directory.
    ''' </summary>
    <ExportAPI("kcat_light_load")>
    <RApiReturn(GetType(LightKcatModel))>
    Public Function kcatLightLoad(directory As String, Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(directory) Then
            Return RInternal.debug.stop("the LightKcat model directory is required!", env)
        End If

        Try
            Dim model As New LightKcatModel()
            Call model.LoadModel(directory)
            Return model
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load LightKcat model: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Exports one fold of a CataPro kinetic dataset as a normalized data.frame with
    ''' columns id, sequence, smiles and log10 label.
    ''' </summary>
    <ExportAPI("kcat_light_dataset")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightDataset(data_dir As String, target As String,
                                     Optional fold As Integer = -1,
                                     Optional max_samples As Integer = 0,
                                     Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(data_dir) OrElse Not Directory.Exists(data_dir) Then
            Return RInternal.debug.stop($"dataset directory not found: {data_dir}", env)
        End If

        Dim name As String = If(target, "").Trim().ToLowerInvariant()
        Dim file As String = Nothing
        Dim kind As CataProTarget

        Select Case name
            Case "kcat"
                file = "kcat-data_0.4simi-10fold.csv"
                kind = CataProTarget.Kcat
            Case "km"
                file = "Km-data_0.4simi-10fold.csv"
                kind = CataProTarget.Km
            Case "activity", "kcat_over_km"
                file = "kcat-over-Km-data_0.4simi-10fold.csv"
                kind = CataProTarget.Activity
            Case Else
                Return RInternal.debug.stop($"unknown kinetic target: {target}", env)
        End Select

        Try
            Dim folds As Integer() = If(fold >= 0, New Integer() {fold}, Nothing)
            Dim data As CataProDataset = DatasetLoader.Load(
                Path.Combine(data_dir, file), kind, -1, folds)
            Dim count As Integer = If(max_samples > 0, Math.Min(max_samples, data.Count), data.Count)
            Dim samples As CataProSample() = data.Samples.Take(count).ToArray()
            Dim labels As Double() = data.Labels.Take(count).ToArray()

            Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}

            Call table.columns.Add("id", samples.Select(Function(s) s.SampleId).ToArray())
            Call table.columns.Add("sequence", samples.Select(Function(s) s.Sequence).ToArray())
            Call table.columns.Add("smiles", samples.Select(Function(s) s.Smiles).ToArray())
            Call table.columns.Add("label", labels)

            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load dataset: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Queries the target metrics stored in a LightKcat model.
    ''' </summary>
    <ExportAPI("kcat_light_info")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightInfo(model As LightKcatModel, Optional env As Environment = Nothing) As Object
        If model Is Nothing Then Return RInternal.debug.stop("the LightKcat model is nothing!", env)

        Return infoTable(model)
    End Function

    ''' <summary>
    ''' Queries the feature and model configuration of a LightKcat model.
    ''' </summary>
    <ExportAPI("kcat_light_config")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightConfig(model As LightKcatModel, Optional env As Environment = Nothing) As Object
        If model Is Nothing Then Return RInternal.debug.stop("the LightKcat model is nothing!", env)
        If model.Encoder Is Nothing Then Return RInternal.debug.stop("the LightKcat encoder is nothing!", env)

        Dim features As LightKcatFeatureOptions = model.Encoder.Options
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}

        Call table.columns.Add("feature_version", New String() {features.Version})
        Call table.columns.Add("feature_dimension", New Integer() {model.Encoder.FeatureDimension})
        Call table.columns.Add("protein_dimension", New Integer() {model.Encoder.ProteinDimension})
        Call table.columns.Add("molecule_dimension", New Integer() {model.Encoder.MoleculeDimension})
        Call table.columns.Add("kmer_bits", New Integer() {features.KmerBits})
        Call table.columns.Add("kmer_size", New Integer() {features.KmerSize})
        Call table.columns.Add("full_dipeptide", New Boolean() {features.IncludeFullDipeptide})
        Call table.columns.Add("fingerprint_bits", New Integer() {features.FingerprintBits})
        Call table.columns.Add("fingerprint_radius", New Integer() {features.FingerprintRadius})
        Call table.columns.Add("maccs", New Boolean() {features.IncludeMaccs})
        Call table.columns.Add("rounds", New Integer() {model.Options.Rounds})
        Call table.columns.Add("max_depth", New Integer() {model.Options.MaxDepth})
        Call table.columns.Add("ensemble", New Integer() {model.Options.EnsembleSize})
        Call table.columns.Add("seed", New Integer() {model.Options.Seed})
        Call table.columns.Add("derive_activity", New Boolean() {model.Options.DeriveActivity})
        Call table.columns.Add("regressors", New String() {String.Join(",", model.Options.Regressors)})
        Call table.columns.Add("validation_ratio", New Double() {model.Options.ValidationRatio})

        Return table
    End Function

    ''' <summary>
    ''' Predicts kinetic parameters and returns the shared <c>CataProPredictionSet</c> object.
    ''' </summary>
    <ExportAPI("kcat_light_predict")>
    <RApiReturn(GetType(CataProPredictionSet))>
    Public Function kcatLightPredict(model As LightKcatModel, sequences As String(), smiles As String(),
                                     Optional ids As String() = Nothing,
                                     Optional env As Environment = Nothing) As Object
        If model Is Nothing Then Return RInternal.debug.stop("the LightKcat model is nothing!", env)
        If sequences Is Nothing OrElse smiles Is Nothing Then
            Return RInternal.debug.stop("sequences and smiles are required!", env)
        End If
        If sequences.Length <> smiles.Length Then
            Return RInternal.debug.stop("the sequences and smiles vectors must have the same length!", env)
        End If

        Try
            Return model.Predict(sequences, smiles, ids)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to predict with LightKcat model: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Predicts kinetic parameters and returns a data.frame with the same columns as CataPro.
    ''' </summary>
    <ExportAPI("kcat_light_predict_table")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightPredictTable(model As LightKcatModel, sequences As String(), smiles As String(),
                                          Optional ids As String() = Nothing,
                                          Optional env As Environment = Nothing) As Object
        Dim prediction As Object = kcatLightPredict(model, sequences, smiles, ids, env)

        If Not TypeOf prediction Is CataProPredictionSet Then Return prediction

        Return predictionTable(DirectCast(prediction, CataProPredictionSet))
    End Function

    ''' <summary>
    ''' Runs a timed LightKcat prediction and returns the prediction table with elapsed_ms
    ''' and per_sample_ms columns.
    ''' </summary>
    <ExportAPI("kcat_light_predict_timed")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightPredictTimed(model As LightKcatModel, sequences As String(), smiles As String(),
                                         Optional ids As String() = Nothing,
                                         Optional env As Environment = Nothing) As Object
        If model Is Nothing Then Return RInternal.debug.stop("the LightKcat model is nothing!", env)

        Try
            Dim watch As Stopwatch = Stopwatch.StartNew()
            Dim prediction As CataProPredictionSet = model.Predict(sequences, smiles, ids)
            watch.Stop()

            Dim table As dataframe = predictionTable(prediction)
            Dim n As Integer = Math.Max(1, sequences.Length)

            Call table.columns.Add("elapsed_ms", New Double() {watch.Elapsed.TotalMilliseconds})
            Call table.columns.Add("per_sample_ms", New Double() {watch.Elapsed.TotalMilliseconds / n})
            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"timed LightKcat prediction failed: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Runs a timed CataPro prediction with an official fold sub-model and returns the
    ''' prediction table with total, feature extraction and inference timings.
    ''' </summary>
    <ExportAPI("kcat_light_catapro_timed")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightCataproTimed(t5 As CataProT5Model, official As Object,
                                          sequences As String(), smiles As String(),
                                          Optional ids As String() = Nothing,
                                          Optional fold As Integer = 0,
                                          Optional env As Environment = Nothing) As Object
        If t5 Is Nothing Then Return RInternal.debug.stop("the T5 handle is nothing!", env)

        Try
            Dim models As CataProOfficial.OfficialModelSet = Nothing

            If TypeOf official Is CataProOfficial.OfficialModelSet Then
                models = DirectCast(official, CataProOfficial.OfficialModelSet)
            ElseIf TypeOf official Is String Then
                models = CataProOfficial.OfficialModelSet.Load(DirectCast(official, String))
            Else
                Return RInternal.debug.stop("official CataPro model set or directory is required!", env)
            End If

            Dim featureWatch As Stopwatch = Stopwatch.StartNew()
            Dim [error] As String = Nothing
            Dim features As CataProFeatureSet = CataProFeatureSet.BuildFeatures(t5, sequences, smiles, ids, [error])
            featureWatch.Stop()

            If features Is Nothing Then Return RInternal.debug.stop([error], env)

            Dim predictWatch As Stopwatch = Stopwatch.StartNew()
            Dim prediction As CataProPredictionSet = predictOfficialForFold(models, features, fold)
            predictWatch.Stop()

            Dim table As dataframe = predictionTable(prediction)
            Dim n As Integer = Math.Max(1, sequences.Length)
            Dim total As Double = featureWatch.Elapsed.TotalMilliseconds + predictWatch.Elapsed.TotalMilliseconds

            Call table.columns.Add("elapsed_ms", New Double() {total})
            Call table.columns.Add("feature_ms", New Double() {featureWatch.Elapsed.TotalMilliseconds})
            Call table.columns.Add("predict_ms", New Double() {predictWatch.Elapsed.TotalMilliseconds})
            Call table.columns.Add("per_sample_ms", New Double() {total / n})
            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"timed CataPro prediction failed: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Computes regression metrics for observed and predicted log10 values.
    ''' </summary>
    <ExportAPI("kcat_light_metrics")>
    <RApiReturn(GetType(dataframe))>
    Public Function kcatLightMetrics(observed As Double(), predicted As Double(),
                                     Optional env As Environment = Nothing) As Object
        If observed Is Nothing OrElse predicted Is Nothing OrElse observed.Length <> predicted.Length Then
            Return RInternal.debug.stop("observed and predicted vectors must have the same length!", env)
        End If

        Dim metrics As LightKcatMetrics = LightKcatModel.evaluate(observed, predicted)
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}

        Call table.columns.Add("n", New Integer() {metrics.Count})
        Call table.columns.Add("rmse", New Double() {metrics.Rmse})
        Call table.columns.Add("mae", New Double() {metrics.Mae})
        Call table.columns.Add("r2", New Double() {metrics.R2})
        Call table.columns.Add("pearson", New Double() {metrics.Pearson})
        Call table.columns.Add("spearman", New Double() {metrics.Spearman})

        Return table
    End Function

    ''' <summary>
    ''' Unified kinetic prediction entry point. Use <c>backend = "catapro"</c> or
    ''' <c>backend = "light"</c> to switch the predictor without changing the result table schema.
    ''' </summary>
    ''' <param name="sequences">Protein sequences.</param>
    ''' <param name="smiles">Substrate SMILES strings aligned with sequences.</param>
    ''' <param name="backend">Backend name: catapro or light.</param>
    ''' <param name="model">LightKcat model/directory, or CataPro official model set/directory.</param>
    ''' <param name="t5">Loaded CataPro T5 handle, required only by the catapro backend.</param>
    ''' <param name="ids">Optional sample identifiers.</param>
    ''' <param name="fold">For catapro, use one fold sub-model when >= 0; otherwise average all folds.</param>
    <ExportAPI("kinetic_predict")>
    <RApiReturn(GetType(dataframe))>
    Public Function kineticPredict(sequences As String(), smiles As String(),
                                   Optional backend As String = "catapro",
                                   Optional model As Object = Nothing,
                                   Optional t5 As Object = Nothing,
                                   Optional ids As String() = Nothing,
                                   Optional fold As Integer = -1,
                                   Optional env As Environment = Nothing) As Object
        If sequences Is Nothing OrElse smiles Is Nothing Then
            Return RInternal.debug.stop("sequences and smiles are required!", env)
        End If
        If sequences.Length <> smiles.Length Then
            Return RInternal.debug.stop("the sequences and smiles vectors must have the same length!", env)
        End If

        Dim name As String = If(backend, "").Trim().ToLowerInvariant()

        Try
            Select Case name
                Case "light", "kcat_light", "lightkcat"
                    Dim light As LightKcatModel = Nothing

                    If TypeOf model Is LightKcatModel Then
                        light = DirectCast(model, LightKcatModel)
                    ElseIf TypeOf model Is String Then
                        light = New LightKcatModel()
                        Call light.LoadModel(DirectCast(model, String))
                    Else
                        Return RInternal.debug.stop("the light backend requires a LightKcat model object or directory!", env)
                    End If

                    Return predictionTable(light.Predict(sequences, smiles, ids))

                Case "catapro", "t5"
                    If Not TypeOf t5 Is CataProT5Model Then
                        Return RInternal.debug.stop("the catapro backend requires a loaded T5 handle!", env)
                    End If

                    Dim official As CataProOfficial.OfficialModelSet = Nothing

                    If TypeOf model Is CataProOfficial.OfficialModelSet Then
                        official = DirectCast(model, CataProOfficial.OfficialModelSet)
                    ElseIf TypeOf model Is String Then
                        official = CataProOfficial.OfficialModelSet.Load(DirectCast(model, String))
                    Else
                        Return RInternal.debug.stop("the catapro backend requires an official model set or directory!", env)
                    End If

                    Dim [error] As String = Nothing
                    Dim features As CataProFeatureSet = CataProFeatureSet.BuildFeatures(
                        DirectCast(t5, CataProT5Model), sequences, smiles, ids, [error])

                    If features Is Nothing Then Return RInternal.debug.stop([error], env)

                    Return predictionTable(predictOfficialForFold(official, features, fold))

                Case Else
                    Return RInternal.debug.stop($"unknown kinetic prediction backend: {backend}", env)
            End Select
        Catch ex As Exception
            Return RInternal.debug.stop($"kinetic prediction failed ({backend}): {ex.Message}", env)
        End Try
    End Function

    Private Function predictOfficialForFold(official As OfficialModelSet, features As CataProFeatureSet,
                                            fold As Integer) As CataProPredictionSet
        Dim kcat(features.Rows - 1) As Double
        Dim km(features.Rows - 1) As Double
        Dim activity(features.Rows - 1) As Double
        Dim values(features.Dimension - 1) As Double

        For i As Integer = 0 To features.Rows - 1
            For j As Integer = 0 To features.Dimension - 1
                values(j) = features.Values(i, j)
            Next

            Dim prediction As OfficialPrediction

            If fold >= 0 Then
                prediction = official.PredictFold(values, fold)
            Else
                prediction = official.Predict(values)
            End If

            kcat(i) = prediction.LogKcat
            km(i) = prediction.LogKm
            activity(i) = prediction.LogActivity
        Next

        Return New CataProPredictionSet With {
            .Ids = features.Ids,
            .Smiles = features.Smiles,
            .Kcat = kcat,
            .Km = km,
            .Activity = activity
        }
    End Function

    Private Function infoTable(model As LightKcatModel) As dataframe
        Dim info As LightKcatHeadInfo() = model.GetHeadInfo()
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}

        Call table.columns.Add("target", info.Select(Function(i) i.Target).ToArray())
        Call table.columns.Add("serving_mode", info.Select(Function(i) servingMode(model, i.Target)).ToArray())
        Call table.columns.Add("models", info.Select(Function(i) If(i.Regressors Is Nothing, "", String.Join(",", i.Regressors))).ToArray())
        Call table.columns.Add("weights", info.Select(Function(i) formatWeights(i.Weights)).ToArray())
        Call table.columns.Add("train", info.Select(Function(i) i.TrainCount).ToArray())
        Call table.columns.Add("test", info.Select(Function(i) i.TestCount).ToArray())
        Call table.columns.Add("train_rmse", info.Select(Function(i) i.Train.Rmse).ToArray())
        Call table.columns.Add("train_r2", info.Select(Function(i) i.Train.R2).ToArray())
        Call table.columns.Add("rmse", info.Select(Function(i) i.Test.Rmse).ToArray())
        Call table.columns.Add("mae", info.Select(Function(i) i.Test.Mae).ToArray())
        Call table.columns.Add("r2", info.Select(Function(i) i.Test.R2).ToArray())
        Call table.columns.Add("pearson", info.Select(Function(i) i.Test.Pearson).ToArray())
        Call table.columns.Add("spearman", info.Select(Function(i) i.Test.Spearman).ToArray())

        Return table
    End Function

    Private Function formatWeights(weights As Double()) As String
        If weights Is Nothing OrElse weights.Length = 0 Then Return ""

        Return String.Join(",", weights.Select(Function(w) w.ToString("G4", System.Globalization.CultureInfo.InvariantCulture)))
    End Function

    Private Function servingMode(model As LightKcatModel, target As String) As String
        If model.Options.DeriveActivity AndAlso String.Equals(target, "activity", StringComparison.OrdinalIgnoreCase) Then
            Return "derived:kcat-Km"
        End If

        Return "head"
    End Function

    Private Function predictionTable(prediction As CataProPredictionSet) As dataframe
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}

        Call table.columns.Add("fasta_id", prediction.Ids)
        Call table.columns.Add("smiles", prediction.Smiles)
        Call table.columns.Add("kcat", prediction.Kcat)
        Call table.columns.Add("Km", prediction.Km)
        Call table.columns.Add("kcat_over_Km", prediction.Activity)

        Return table
    End Function

End Module
