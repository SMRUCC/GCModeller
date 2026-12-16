Imports System.IO
Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Analysis.CataPro
Imports SMRUCC.genomics.Analysis.CataPro.Models.Official
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization
Imports CataProModels = SMRUCC.genomics.Analysis.CataPro.Models
Imports CataProOfficial = SMRUCC.genomics.Analysis.CataPro.Models.Official
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' ## CataPro
'''  
''' Predicting enzyme kinetic parameters is a crucial task in enzyme discovery and enzyme engineering. 
''' Here, we propose a new enzyme kinetic parameter prediction algorithm called CataPro, based on protein 
''' language models, small molecule language models, and molecular fingerprints. We collected the latest 
''' turnover number (kcat), Michaelis constant (Km), and catalytic efficiency (kcat/Km) data from the 
''' BRENDA and SABIO-RK databases. By clustering these data based on 0.4 protein sequence similarity, 
''' we obtained the corresponding 10-fold cross-validation datasets. CataPro was trained on these unbiased 
''' 10-fold cross-validation datasets, demonstrating superior performance compared to previous predictors 
''' in predicting kcat, Km, and kcat/Km.
''' </summary>
<Package("CataPro", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module catapro_tools

    ''' <summary>
    ''' Loads the ProtT5 and MolT5 encoders and returns a reusable T5 handle.
    ''' </summary>
    ''' <param name="prot_t5">Directory of the ProtT5 encoder model (config.json, pytorch_model.bin, and spiece.model).</param>
    ''' <param name="molt5">Directory of the MolT5 encoder model (config.json, pytorch_model.bin, and tokenizer.json).</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A <see cref="CataProT5Model"/> handle on success, or an R# error object when the model directories are missing or cannot be loaded.</returns>
    ''' <example>
    ''' <code>let t5 = catapro_t5_load("K:/prot_t5_xl_half_uniref50-enc", "K:/molt5-base-smiles2caption");</code>
    ''' </example>
    <ExportAPI("t5_load")>
    <RApiReturn(GetType(CataProT5Model))>
    Public Function cataproT5Load(prot_t5 As String, molt5 As String, Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(prot_t5) OrElse String.IsNullOrWhiteSpace(molt5) Then
            Return RInternal.debug.stop("both the ProtT5 and MolT5 model directory are required!", env)
        End If

        Try
            Return New CataProT5Model(protT5:=prot_t5, molt5)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load the T5 encoders: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Queries basic information about a loaded T5 encoder handle.
    ''' </summary>
    ''' <param name="t5">The T5 encoder handle returned by <c>catapro_t5_load</c>.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame with the columns <c>encoder</c>, <c>directory</c>, and <c>dimension</c> describing the ProtT5 and MolT5 encoders, or an R# error object when the handle is Nothing.</returns>
    <ExportAPI("t5_info")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproT5Info(t5 As CataProT5Model, Optional env As Environment = Nothing) As Object
        If t5 Is Nothing Then Return RInternal.debug.stop("the T5 handle is nothing!", env)

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("encoder", New String() {"prot_t5", "molt5"})
        Call table.columns.Add("directory", New String() {t5.ProtDirectory, t5.Molt5Directory})
        Call table.columns.Add("dimension", New Integer() {1024, 768})

        Return table
    End Function

    ''' <summary>
    ''' Encodes enzyme sequence and substrate SMILES pairs into 1959-dimensional feature vectors.
    ''' </summary>
    ''' <param name="t5">The T5 encoder handle used to encode protein sequences and substrate molecules.</param>
    ''' <param name="sequences">Wild-type or variant enzyme amino acid sequences.</param>
    ''' <param name="smiles">Substrate SMILES strings; the length must equal the length of <paramref name="sequences"/>.</param>
    ''' <param name="ids">Optional sample identifiers; defaults to <c>sample1</c> ... <c>sampleN</c> when omitted or mismatched in length.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A <see cref="CataProFeatureSet"/> containing the encoded features, or an R# error object when encoding fails.</returns>
    <ExportAPI("catapro_features")>
    <RApiReturn(GetType(CataProFeatureSet))>
    Public Function cataproFeatures(t5 As CataProT5Model, sequences As String(), smiles As String(),
                                    Optional ids As String() = Nothing,
                                    Optional env As Environment = Nothing) As Object
        If t5 Is Nothing Then Return RInternal.debug.stop("the T5 handle is nothing!", env)

        Dim errorMessage As String = Nothing
        Dim features = CataProFeatureSet.BuildFeatures(t5, sequences, smiles, ids, errorMessage)

        If features Is Nothing Then Return RInternal.debug.stop(errorMessage, env)

        Return features
    End Function

    ''' <summary>
    ''' Queries the row count and feature dimension of a CataPro feature set.
    ''' </summary>
    ''' <param name="features">The feature set returned by <c>catapro_features</c>.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame with the columns <c>rows</c> and <c>dimension</c>, or an R# error object when the feature set is Nothing.</returns>
    <ExportAPI("feature_info")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproFeatureInfo(features As CataProFeatureSet,
                                       Optional env As Environment = Nothing) As Object
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("rows", New Integer() {features.Rows})
        Call table.columns.Add("dimension", New Integer() {features.Dimension})

        Return table
    End Function

    ''' <summary>
    ''' Exports a CataPro feature set as a data.frame with columns <c>fasta_id</c>, <c>smiles</c>, and <c>f0</c> ... <c>f1958</c>.
    ''' </summary>
    ''' <param name="features">The feature set to export.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame whose rows correspond to samples and whose columns contain identifiers, SMILES strings, and individual feature values; or an R# error object when the feature set is Nothing.</returns>
    <ExportAPI("features_table")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproFeaturesTable(features As CataProFeatureSet,
                                         Optional env As Environment = Nothing) As Object
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("fasta_id", features.Ids)
        Call table.columns.Add("smiles", features.Smiles)

        For j As Integer = 0 To features.Dimension - 1
            Dim column(features.Rows - 1) As Double

            For i As Integer = 0 To features.Rows - 1
                column(i) = features.Values(i, j)
            Next

            Call table.columns.Add("f" & j, column)
        Next

        Return table
    End Function

    ''' <summary>
    ''' Loads the official CataPro 10-fold model set from a directory.
    ''' </summary>
    ''' <param name="models">Directory containing the official CataPro 10-fold model files.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>An <see cref="CataProOfficial.OfficialModelSet"/> instance, or an R# error object when the directory is invalid or loading fails.</returns>
    <ExportAPI("catapro_official_load")>
    <RApiReturn(GetType(CataProOfficial.OfficialModelSet))>
    Public Function cataproOfficialLoad(models As String, Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(models) Then
            Return RInternal.debug.stop("the official CataPro model directory is required!", env)
        End If

        Try
            Return CataProOfficial.OfficialModelSet.Load(models)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load the official CataPro models: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Predicts log-scale kinetic parameters directly from protein sequences and substrate SMILES using the official CataPro model weights.
    ''' </summary>
    ''' <param name="t5">The T5 encoder handle used for feature extraction.</param>
    ''' <param name="sequences">Enzyme amino acid sequences.</param>
    ''' <param name="smiles">Substrate SMILES strings aligned with <paramref name="sequences"/>.</param>
    ''' <param name="model">Directory containing the official CataPro 10-fold model files.</param>
    ''' <param name="ids">Optional sample identifiers; defaults to <c>sample1</c> ... <c>sampleN</c> when omitted or mismatched in length.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame with columns <c>fasta_id</c>, <c>smiles</c>, <c>kcat</c>, <c>Km</c>, and <c>kcat_over_Km</c> holding the predicted log kinetic values, or an R# error object on failure.</returns>
    <ExportAPI("catapro_predict")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproPredict(t5 As CataProT5Model, sequences As String(), smiles As String(),
                                   model As Object,
                                   Optional ids As String() = Nothing,
                                   Optional env As Environment = Nothing) As Object
        If t5 Is Nothing Then Return RInternal.debug.stop("the T5 handle is nothing!", env)

        Dim errorMessage As String = Nothing
        Dim features As CataProFeatureSet = CataProFeatureSet.BuildFeatures(t5, sequences, smiles, ids, errorMessage)
        Dim official As OfficialModelSet

        If features Is Nothing Then Return RInternal.debug.stop(errorMessage, env)

        If TypeOf model Is String Then
            official = CataProOfficial.OfficialModelSet.Load(CLRVector.asScalarCharacter(model))
        ElseIf TypeOf model Is OfficialModelSet Then
            official = DirectCast(model, OfficialModelSet)
        Else
            Return RInternal.debug.stop("the given model value is not valid, should be a model directory or model object!", env)
        End If

        Try
            Return official.cataproPredictOfficial(features, env)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to predict the kinetic parameters: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Runs inference with a single fold-specific official CataPro sub-model.
    ''' </summary>
    ''' <param name="official">The official model set returned by <c>catapro_official_load</c>.</param>
    ''' <param name="features">The CataPro feature set.</param>
    ''' <param name="fold">Zero-based fold index; only the corresponding fold sub-model is used.</param>
    ''' <param name="env">Optional R# runtime environment.</param>
    ''' <returns>A data.frame with columns <c>fasta_id</c>, <c>smiles</c>, <c>kcat</c>, <c>Km</c>, and <c>kcat_over_Km</c>.</returns>
    <ExportAPI("catapro_predict_official_fold")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproPredictOfficialFold(official As OfficialModelSet, features As CataProFeatureSet,
                                              fold As Integer, Optional env As Environment = Nothing) As Object
        If official Is Nothing Then Return RInternal.debug.stop("the official model is nothing!", env)
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Try
            Return predictionTable(predictOfficialFold(official, features, fold))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to predict with official fold {fold}: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Runs inference on a precomputed feature set using an already loaded official CataPro model set.
    ''' </summary>
    <ExportAPI("catapro_predict_official")>
    <RApiReturn(GetType(dataframe))>
    <Extension>
    Public Function cataproPredictOfficial(official As OfficialModelSet, features As CataProFeatureSet, Optional env As Environment = Nothing) As Object
        If official Is Nothing Then Return RInternal.debug.stop("the official model is nothing!", env)
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Return predictionTable(predictOfficial(official, features))
    End Function

    ''' <summary>
    ''' Runs inference on a feature set using the trained kcat, Km, and activity heads.
    ''' </summary>
    ''' <param name="trained">The trained model bundle returned by training or loading functions.</param>
    ''' <param name="features">The feature set to predict on.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame with columns <c>fasta_id</c>, <c>smiles</c>, <c>kcat</c>, <c>Km</c>, and <c>kcat_over_Km</c>, or an R# error object when an argument is Nothing.</returns>
    <ExportAPI("catapro_predict_trained")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproPredictTrained(trained As CataProTrainedModels, features As CataProFeatureSet, Optional env As Environment = Nothing) As Object
        If trained Is Nothing Then Return RInternal.debug.stop("the trained model is nothing!", env)
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Return predictionTable(trained.Predict(features))
    End Function

    ''' <summary>
    ''' Trains a single kinetic parameter head (kcat, Km, or activity) from a feature set and saves it as JSON.
    ''' </summary>
    ''' <param name="features">The training feature set.</param>
    ''' <param name="labels">Target label values; the length must equal <c>features.Rows</c>.</param>
    ''' <param name="output">Output directory where the trained head is written as <c>{target}.json</c>.</param>
    ''' <param name="target">Name of the target head, typically <c>kcat</c>, <c>km</c>, or <c>activity</c>; defaults to <c>kcat</c>.</param>
    ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
    ''' <param name="learningRate">Learning rate used by the optimizer; defaults to 0.001.</param>
    ''' <param name="batchSize">Mini-batch size used during training; defaults to 64.</param>
    ''' <param name="seed">Random seed for model initialization and training; defaults to 42.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>The trained <see cref="CataProModels.KineticMlp"/> model, or an R# error object when inputs are invalid or training fails.</returns>
    <ExportAPI("train_kinetic")>
    <RApiReturn(GetType(CataProModels.KineticMlp))>
    Public Function cataproTrainKinetic(features As CataProFeatureSet, labels As Double(),
                                        output As String,
                                        Optional target As String = "kcat",
                                        Optional epochs As Integer = 150,
                                        Optional learningRate As Double = 0.001,
                                        Optional batchSize As Integer = 64,
                                        Optional seed As Integer = 42,
                                        Optional env As Environment = Nothing) As Object
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)
        If labels Is Nothing OrElse labels.Length <> features.Rows Then
            Return RInternal.debug.stop("the label vector length must equal the feature rows!", env)
        End If
        If String.IsNullOrWhiteSpace(output) Then
            Return RInternal.debug.stop("the output directory is required!", env)
        End If

        Try
            Dim model As New CataProModels.KineticMlp(seed)

            Call model.Fit(features.AsMatrix(), labels, epochs, learningRate, batchSize)

            Call Directory.CreateDirectory(output)
            Call model.Save(Path.Combine(output, target & ".json"))

            Return model
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to train the '{target}' head: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Trains the kcat, Km, and activity heads and saves them to the output directory as <c>kcat.json</c>, <c>km.json</c>, and <c>activity.json</c>.
    ''' </summary>
    ''' <param name="features">The training feature set.</param>
    ''' <param name="kcat">Turnover number labels; the length must equal <c>features.Rows</c>.</param>
    ''' <param name="km">Michaelis constant labels; the length must equal <c>features.Rows</c>.</param>
    ''' <param name="activity">Catalytic efficiency (kcat/Km) labels; the length must equal <c>features.Rows</c>.</param>
    ''' <param name="output">Output directory where the three trained heads are saved.</param>
    ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
    ''' <param name="learningRate">Learning rate used by the optimizer; defaults to 0.001.</param>
    ''' <param name="batchSize">Mini-batch size used during training; defaults to 64.</param>
    ''' <param name="alpha">Weight of the activity correction term; defaults to 0.4.</param>
    ''' <param name="seed">Random seed for model initialization and training; defaults to 42.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A <see cref="CataProTrainedModels"/> bundle containing the trained heads, or an R# error object when inputs are invalid or training fails.</returns>
    <ExportAPI("train")>
    <RApiReturn(GetType(CataProTrainedModels))>
    Public Function cataproTrain(features As CataProFeatureSet,
                                 kcat As Double(), km As Double(), activity As Double(),
                                 output As String,
                                 Optional epochs As Integer = 150,
                                 Optional learningRate As Double = 0.001,
                                 Optional batchSize As Integer = 64,
                                 Optional alpha As Double = 0.4,
                                 Optional seed As Integer = 42,
                                 Optional env As Environment = Nothing) As Object
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)
        If kcat Is Nothing OrElse km Is Nothing OrElse activity Is Nothing Then
            Return RInternal.debug.stop("kcat/Km/activity label vectors are all required!", env)
        End If
        If kcat.Length <> features.Rows OrElse km.Length <> features.Rows OrElse activity.Length <> features.Rows Then
            Return RInternal.debug.stop("label vector lengths must equal the feature rows!", env)
        End If
        If String.IsNullOrWhiteSpace(output) Then
            Return RInternal.debug.stop("the output directory is required!", env)
        End If

        Try
            Dim x = features.AsMatrix()

            Dim kcatModel As New CataProModels.KineticMlp(seed)
            Dim kmModel As New CataProModels.KineticMlp(seed + 1)

            Call kcatModel.Fit(x, kcat, epochs, learningRate, batchSize)
            Call kmModel.Fit(x, km, epochs, learningRate, batchSize)

            Dim correction As New CataProModels.ActivityCorrectionModel(kcatModel, kmModel, alpha, seed + 2)

            Call correction.Fit(x, activity, epochs, learningRate, batchSize)

            Call Directory.CreateDirectory(output)
            Call kcatModel.Save(Path.Combine(output, "kcat.json"))
            Call kmModel.Save(Path.Combine(output, "km.json"))
            Call correction.Save(Path.Combine(output, "activity.json"))

            Return New CataProTrainedModels With {
                .Kcat = kcatModel,
                .Km = kmModel,
                .Activity = correction
            }
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to train the CataPro heads: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Performs feature extraction and training in one step from protein sequences, substrate SMILES, and kinetic labels.
    ''' </summary>
    ''' <param name="t5">The T5 encoder handle used for feature extraction.</param>
    ''' <param name="sequences">Enzyme amino acid sequences.</param>
    ''' <param name="smiles">Substrate SMILES strings aligned with <paramref name="sequences"/>.</param>
    ''' <param name="kcat">Turnover number labels; the length must equal the number of samples.</param>
    ''' <param name="km">Michaelis constant labels; the length must equal the number of samples.</param>
    ''' <param name="activity">Catalytic efficiency (kcat/Km) labels; the length must equal the number of samples.</param>
    ''' <param name="output">Output directory where the three trained heads are saved.</param>
    ''' <param name="ids">Optional sample identifiers; defaults to <c>sample1</c> ... <c>sampleN</c> when omitted or mismatched in length.</param>
    ''' <param name="epochs">Number of training epochs; defaults to 150.</param>
    ''' <param name="learningRate">Learning rate used by the optimizer; defaults to 0.001.</param>
    ''' <param name="batchSize">Mini-batch size used during training; defaults to 64.</param>
    ''' <param name="alpha">Weight of the activity correction term; defaults to 0.4.</param>
    ''' <param name="seed">Random seed for model initialization and training; defaults to 42.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A <see cref="CataProTrainedModels"/> bundle containing the trained heads, or an R# error object when feature extraction or training fails.</returns>
    <ExportAPI("train_pairs")>
    <RApiReturn(GetType(CataProTrainedModels))>
    Public Function cataproTrainPairs(t5 As CataProT5Model,
                                      sequences As String(), smiles As String(),
                                      kcat As Double(), km As Double(), activity As Double(),
                                      output As String,
                                      Optional ids As String() = Nothing,
                                      Optional epochs As Integer = 150,
                                      Optional learningRate As Double = 0.001,
                                      Optional batchSize As Integer = 64,
                                      Optional alpha As Double = 0.4,
                                      Optional seed As Integer = 42,
                                      Optional env As Environment = Nothing) As Object
        Dim errorMessage As String = Nothing
        Dim features As CataProFeatureSet = CataProFeatureSet.BuildFeatures(t5, sequences, smiles, ids, errorMessage)

        If features Is Nothing Then Return RInternal.debug.stop(errorMessage, env)

        Return cataproTrain(features, kcat, km, activity, output,
                            epochs, learningRate, batchSize, alpha, seed, env)
    End Function

    ''' <summary>
    ''' Loads the trained kcat, Km, and activity heads from a directory containing <c>kcat.json</c>, <c>km.json</c>, and <c>activity.json</c>.
    ''' </summary>
    ''' <param name="directory">Directory containing the trained model files.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A <see cref="CataProTrainedModels"/> bundle restored from disk, or an R# error object when the directory is incomplete or loading fails.</returns>
    <ExportAPI("model_load")>
    <RApiReturn(GetType(CataProTrainedModels))>
    Public Function cataproModelLoad(directory As String,
                                     Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(directory) Then
            Return RInternal.debug.stop("the model directory is required!", env)
        End If

        Dim kcatFile As String = Path.Combine(directory, "kcat.json")
        Dim kmFile As String = Path.Combine(directory, "km.json")
        Dim activityFile As String = Path.Combine(directory, "activity.json")

        If Not File.Exists(kcatFile) OrElse Not File.Exists(kmFile) OrElse Not File.Exists(activityFile) Then
            Return RInternal.debug.stop($"the model directory is incomplete: {directory}", env)
        End If

        Try
            Dim kcatModel = CataProModels.KineticMlp.Load(kcatFile)
            Dim kmModel = CataProModels.KineticMlp.Load(kmFile)
            Dim correction = CataProModels.ActivityCorrectionModel.Load(activityFile, kcatModel, kmModel)

            Return New CataProTrainedModels With {
                .Kcat = kcatModel,
                .Km = kmModel,
                .Activity = correction
            }
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load the trained models: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Saves the trained kcat, Km, and activity heads to a directory as <c>kcat.json</c>, <c>km.json</c>, and <c>activity.json</c>.
    ''' </summary>
    ''' <param name="trained">The trained model bundle to save.</param>
    ''' <param name="directory">Destination directory; it is created if it does not exist.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns><c>True</c> on success, or an R# error object when the model is Nothing or saving fails.</returns>
    <ExportAPI("model_save")>
    Public Function cataproModelSave(trained As CataProTrainedModels, directory As String,
                                     Optional env As Environment = Nothing) As Object
        If trained Is Nothing Then Return RInternal.debug.stop("the trained model is nothing!", env)
        If String.IsNullOrWhiteSpace(directory) Then
            Return RInternal.debug.stop("the output directory is required!", env)
        End If

        Try
            Call System.IO.Directory.CreateDirectory(directory)
            Call trained.Kcat.Save(Path.Combine(directory, "kcat.json"))
            Call trained.Km.Save(Path.Combine(directory, "km.json"))
            Call trained.Activity.Save(Path.Combine(directory, "activity.json"))

            Return True
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to save the trained models: {ex.Message}", env)
        End Try
    End Function

    Private Function predictOfficialFold(official As OfficialModelSet, features As CataProFeatureSet,
                                         fold As Integer) As CataProPredictionSet
        Dim kcat(features.Rows - 1) As Double
        Dim km(features.Rows - 1) As Double
        Dim activity(features.Rows - 1) As Double
        Dim values(features.Dimension - 1) As Double

        For i As Integer = 0 To features.Rows - 1
            For j As Integer = 0 To features.Dimension - 1
                values(j) = features.Values(i, j)
            Next

            Dim prediction = official.PredictFold(values, fold)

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

    Private Function predictOfficial(official As OfficialModelSet, features As CataProFeatureSet) As CataProPredictionSet
        Dim kcat(features.Rows - 1) As Double
        Dim km(features.Rows - 1) As Double
        Dim activity(features.Rows - 1) As Double
        Dim values(features.Dimension - 1) As Double

        For i As Integer = 0 To features.Rows - 1
            For j As Integer = 0 To features.Dimension - 1
                values(j) = features.Values(i, j)
            Next

            Dim prediction = official.Predict(values)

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

    Private Function predictionTable(prediction As CataProPredictionSet) As dataframe
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("fasta_id", prediction.Ids)
        Call table.columns.Add("smiles", prediction.Smiles)
        Call table.columns.Add("kcat", prediction.Kcat)
        Call table.columns.Add("Km", prediction.Km)
        Call table.columns.Add("kcat_over_Km", prediction.Activity)

        Return table
    End Function

End Module
