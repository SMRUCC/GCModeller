Imports System.IO
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal
Imports CataProFeatures = SMRUCC.genomics.Analysis.CataPro.Features
Imports CataProModels = SMRUCC.genomics.Analysis.CataPro.Models
Imports CataProOfficial = SMRUCC.genomics.Analysis.CataPro.Models.Official
Imports CataProData = SMRUCC.genomics.Analysis.CataPro.Data

''' <summary>
    ''' 已加载的 ProtT5 / MolT5 编码器句柄。
    ''' </summary>
    Public Class CataProT5Model

        Public Property ProtDirectory As String
        Public Property Molt5Directory As String

        Public Property Prot As CataProFeatures.ProtT5EncoderProvider
        Public Property Molt As CataProFeatures.MolT5EncoderProvider

        Public ReadOnly Property Dimension As Integer
            Get
                Return 1959
            End Get
        End Property

    End Class

    ''' <summary>
    ''' 一批「酶序列 + 底物 SMILES」对应的 1959 维 CataPro 特征。
    ''' </summary>
    Public Class CataProFeatureSet

        Public Property Ids As String()
        Public Property Smiles As String()
        Public Property Values As Double(,)

        Public ReadOnly Property Rows As Integer
            Get
                Return If(Values Is Nothing, 0, Values.GetLength(0))
            End Get
        End Property

        Public ReadOnly Property Dimension As Integer
            Get
                Return If(Values Is Nothing, 0, Values.GetLength(1))
            End Get
        End Property

        Friend Function AsMatrix() As NumericMatrix
            Return New NumericMatrix(Values)
        End Function

    End Class

    ''' <summary>
    ''' 已训练的 CataPro 三个头（kcat / Km / activity）。
    ''' </summary>
    Public Class CataProTrainedModels

        Public Property Kcat As CataProModels.KineticMlp
        Public Property Km As CataProModels.KineticMlp
        Public Property Activity As CataProModels.ActivityCorrectionModel

        Public Function Predict(features As CataProFeatureSet) As CataProPredictionSet
            Dim x = features.AsMatrix()
            Dim kcatValues = Kcat.Predict(x)
            Dim kmValues = Km.Predict(x)
            Dim activityValues = Activity.Predict(x)

            Return New CataProPredictionSet With {
                .Ids = features.Ids,
                .Smiles = features.Smiles,
                .Kcat = kcatValues,
                .Km = kmValues,
                .Activity = activityValues
            }
        End Function

    End Class

    ''' <summary>预测结果向量集合，用于构造 data.frame。</summary>
    Public Class CataProPredictionSet

        Public Property Ids As String()
        Public Property Smiles As String()
        Public Property Kcat As Double()
        Public Property Km As Double()
        Public Property Activity As Double()

    End Class

<Package("catapro", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module catapro_tools

    ''' <summary>
    ''' 加载 ProtT5 与 MolT5 编码器，返回可复用的句柄。
    ''' </summary>
    ''' <param name="prot_t5">ProtT5 模型目录（config.json + pytorch_model.bin + spiece.model）。</param>
    ''' <param name="molt5">MolT5 模型目录（config.json + pytorch_model.bin + tokenizer.json）。</param>
    ''' <param name="env">R# 运行时环境。</param>
    ''' <example>let t5 = catapro_t5_load("K:/prot_t5_xl_half_uniref50-enc", "K:/molt5-base-smiles2caption");</example>
    <ExportAPI("catapro_t5_load")>
    <RApiReturn(GetType(CataProT5Model))>
    Public Function cataproT5Load(prot_t5 As String, molt5 As String,
                                 Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(prot_t5) OrElse String.IsNullOrWhiteSpace(molt5) Then
            Return RInternal.debug.stop("both the ProtT5 and MolT5 model directory are required!", env)
        End If

        Try
            Return New CataProT5Model With {
                .ProtDirectory = prot_t5,
                .Molt5Directory = molt5,
                .Prot = New CataProFeatures.ProtT5EncoderProvider(prot_t5),
                .Molt = New CataProFeatures.MolT5EncoderProvider(molt5)
            }
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load the T5 encoders: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>查询 T5 句柄的基本信息。</summary>
    <ExportAPI("catapro_t5_info")>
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
    ''' 把「酶序列 + 底物 SMILES」编码成 1959 维特征。
    ''' </summary>
    <ExportAPI("catapro_features")>
    <RApiReturn(GetType(CataProFeatureSet))>
    Public Function cataproFeatures(t5 As CataProT5Model, sequences As String(), smiles As String(),
                                    Optional ids As String() = Nothing,
                                    Optional env As Environment = Nothing) As Object
        If t5 Is Nothing Then Return RInternal.debug.stop("the T5 handle is nothing!", env)

        Dim errorMessage As String = Nothing
        Dim features = buildFeatures(t5, sequences, smiles, ids, errorMessage)

        If features Is Nothing Then Return RInternal.debug.stop(errorMessage, env)

        Return features
    End Function

    ''' <summary>查询特征集合的行数/维度与前若干 id。</summary>
    <ExportAPI("catapro_feature_info")>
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

    ''' <summary>把特征集合导出为 data.frame（fasta_id/smiles/f0..f1958）。</summary>
    <ExportAPI("catapro_features_table")>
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

    ''' <summary>加载官方 10 折模型集合。</summary>
    <ExportAPI("catapro_official_load")>
    <RApiReturn(GetType(CataProOfficial.OfficialModelSet))>
    Public Function cataproOfficialLoad(models As String,
                                        Optional env As Environment = Nothing) As Object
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
    ''' 从「蛋白序列 + 代谢物 SMILES」直接做官方权重推理。
    ''' </summary>
    <ExportAPI("catapro_predict")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproPredict(t5 As CataProT5Model, sequences As String(), smiles As String(),
                                   models As String,
                                   Optional ids As String() = Nothing,
                                   Optional env As Environment = Nothing) As Object
        If t5 Is Nothing Then Return RInternal.debug.stop("the T5 handle is nothing!", env)

        Dim errorMessage As String = Nothing
        Dim features = buildFeatures(t5, sequences, smiles, ids, errorMessage)

        If features Is Nothing Then Return RInternal.debug.stop(errorMessage, env)

        Try
            Dim official = CataProOfficial.OfficialModelSet.Load(models)
            Dim prediction = predictOfficial(official, features)

            Return predictionTable(prediction)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to predict the kinetic parameters: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>用已加载的官方模型对特征集合做推理。</summary>
    <ExportAPI("catapro_predict_official")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproPredictOfficial(official As CataProOfficial.OfficialModelSet,
                                          features As CataProFeatureSet,
                                          Optional env As Environment = Nothing) As Object
        If official Is Nothing Then Return RInternal.debug.stop("the official model is nothing!", env)
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Return predictionTable(predictOfficial(official, features))
    End Function

    ''' <summary>用已训练的 kcat/Km/activity 头对特征集合做推理。</summary>
    <ExportAPI("catapro_predict_trained")>
    <RApiReturn(GetType(dataframe))>
    Public Function cataproPredictTrained(trained As CataProTrainedModels,
                                          features As CataProFeatureSet,
                                          Optional env As Environment = Nothing) As Object
        If trained Is Nothing Then Return RInternal.debug.stop("the trained model is nothing!", env)
        If features Is Nothing Then Return RInternal.debug.stop("the feature set is nothing!", env)

        Return predictionTable(trained.Predict(features))
    End Function

    ''' <summary>
    ''' 从特征矩阵训练单个 kcat/Km 头并保存为 JSON。
    ''' </summary>
    <ExportAPI("catapro_train_kinetic")>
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
    ''' 训练 kcat / Km / activity 三个头并保存到目录（kcat.json、km.json、activity.json）。
    ''' </summary>
    <ExportAPI("catapro_train")>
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
    ''' 从「蛋白序列 + SMILES + 标签」一步完成特征计算与训练。
    ''' </summary>
    <ExportAPI("catapro_train_pairs")>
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
        Dim features = buildFeatures(t5, sequences, smiles, ids, errorMessage)

        If features Is Nothing Then Return RInternal.debug.stop(errorMessage, env)

        Return cataproTrain(features, kcat, km, activity, output,
                            epochs, learningRate, batchSize, alpha, seed, env)
    End Function

    ''' <summary>从目录加载已训练的 kcat / Km / activity 头。</summary>
    <ExportAPI("catapro_model_load")>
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

    ''' <summary>把已训练的三个头写入目录。</summary>
    <ExportAPI("catapro_model_save")>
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

    Private Function buildFeatures(t5 As CataProT5Model, sequences As String(), smiles As String(),
                                   ids As String(), ByRef errorMessage As String) As CataProFeatureSet
        If t5 Is Nothing Then
            errorMessage = "the T5 handle is nothing!"
            Return Nothing
        End If
        If sequences Is Nothing OrElse sequences.Length = 0 Then
            errorMessage = "the sequence vector is empty!"
            Return Nothing
        End If
        If smiles Is Nothing OrElse smiles.Length <> sequences.Length Then
            errorMessage = "the SMILES vector length must equal the sequence vector length!"
            Return Nothing
        End If

        Dim n As Integer = sequences.Length

        If ids Is Nothing OrElse ids.Length <> n Then
            ids = Enumerable.Range(1, n).Select(Function(i) "sample" & i).ToArray()
        End If

        Try
            Dim samples As New List(Of CataProData.CataProSample)

            For i As Integer = 0 To n - 1
                samples.Add(New CataProData.CataProSample With {
                    .UniProtID = ids(i),
                    .EnzymeType = "wild",
                    .Sequence = sequences(i),
                    .Smiles = smiles(i)
                })
            Next

            Dim builder As New CataProFeatures.FeatureBuilder(t5.Prot, t5.Molt)

            Return New CataProFeatureSet With {
                .Ids = ids,
                .Smiles = smiles,
                .Values = builder.Build(samples)
            }
        Catch ex As Exception
            errorMessage = $"failed to compute the CataPro features: {ex.Message}"
            Return Nothing
        End Try
    End Function

    Private Function predictOfficial(official As CataProOfficial.OfficialModelSet,
                                     features As CataProFeatureSet) As CataProPredictionSet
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
