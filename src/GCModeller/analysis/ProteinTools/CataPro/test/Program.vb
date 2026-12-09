Imports System.IO
Imports System.Linq
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Features
Imports SMRUCC.genomics.Analysis.CataPro.Inference
Imports SMRUCC.genomics.Analysis.CataPro.Training
Imports SMRUCC.genomics.Analysis.Embedding
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps
Imports Microsoft.VisualBasic.Data.Framework.Extensions
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace CataPro.Test

    ''' <summary>Python 版 predict.py 的输入表格行。</summary>
    Public Class PredictionInput

        <Column("Enzyme_id")>
        Public Property EnzymeId As String

        <Column("type")>
        Public Property Type As String

        <Column("sequence")>
        Public Property Sequence As String

        <Column("smiles")>
        Public Property Smiles As String

    End Class

    ''' <summary>CataPro 复现版的命令行入口：train / predict / demo。</summary>
    Public Module Program

        Private Const DefaultDataRoot As String = "C:\Users\Administrator\Downloads\CataPro-master"
        Private Const TransformerModel As String = "C:\Users\Administrator\Downloads\trfm_12_23000.pkl"
        Private Const TransformerVocab As String = "C:\Users\Administrator\Downloads\KcatNet-main\KcatNet-main\utils\vocab.pkl"

        Public Sub Main(args As String())
            Environment.ExitCode = execute(args)
        End Sub

        Private Function execute(args As String()) As Integer
            If args.Length = 0 Then
                Call printUsage()
                Return 1
            End If

            Dim options As Dictionary(Of String, String) = parseOptions(args.Skip(1).ToArray())

            Select Case args(0).ToLowerInvariant()
                Case "train"
                    Return runTrain(options, False)
                Case "predict"
                    Return runPredict(options, False)
                Case "predict-official"
                    Return runPredictOfficial(options)
                Case "demo"
                    Return runDemo(options)
                Case Else
                    Call printUsage()
                    Return 1
            End Select
        End Function

        Private Sub printUsage()
            Call Console.WriteLine("CataPro VB.NET reproduction")
            Call Console.WriteLine("  train   --data-root <dir> --output <dir> [--samples N] [--folds 0,1] [--epochs N] [--batch N]")
            Call Console.WriteLine("  predict --input <csv> --model <dir> --out <csv>")
            Call Console.WriteLine("  predict-official --input <csv> --models <dir> --prot-t5 <dir> --molt5 <dir> --out <csv>")
            Call Console.WriteLine("  demo    [--data-root <dir>] [--work <dir>] [--samples N] [--epochs N] [--hashed]")
        End Sub

        Private Function runDemo(options As Dictionary(Of String, String)) As Integer
            Dim reportDir As String = optionOf(options, "report", Path.Combine(AppContext.BaseDirectory, "report"))
            Directory.CreateDirectory(reportDir)

            Call DebugAudit.Reset()
            Call DebugAudit.Mark("CataPro algorithm-level reproduction demo started")
            Call configureGpu(options)

            Dim rc As Integer = runTrain(options, True)

            If rc = 0 Then
                rc = runPredict(options, True)
            End If

            Dim reportPath As String = Path.Combine(reportDir, "debug-audit.json")

            Call DebugAudit.SaveReport(reportPath)
            Call File.WriteAllText(Path.Combine(reportDir, "debug-audit-pretty.json"), DebugAudit.ToJson())
            Call Console.WriteLine($"DebugAudit report: {reportPath}, failures={DebugAudit.FailureCount}")

            Return If(DebugAudit.FailureCount > 0, DebugAudit.FailureCount, rc)
        End Function

        Private Function runTrain(options As Dictionary(Of String, String), verify As Boolean) As Integer
            Call configureGpu(options)

            Dim dataRoot As String = optionOf(options, "data-root", DefaultDataRoot)
            Dim work As String = optionOf(options, "work", Path.Combine(AppContext.BaseDirectory, "catapro-work"))
            Dim modelRoot As String = optionOf(options, "output", Path.Combine(work, "models"))
            Dim samples As Integer = optionOf(options, "samples", If(verify, 40, 0))
            Dim epochs As Integer = optionOf(options, "epochs", If(verify, 3, 150))
            Dim batch As Integer = optionOf(options, "batch", 64)
            Dim folds As IEnumerable(Of Integer) = foldList(optionOf(options, "folds", "0,1"))

            Directory.CreateDirectory(work)

            Dim enzyme As IFeatureProvider(Of String) = resolveEnzymeProvider(options, work)
            Dim substrate As IFeatureProvider(Of String) = resolveSubstrateProvider(options, work)
            Dim builder As New FeatureBuilder(enzyme, substrate)
            Dim datasetDir As String = Path.Combine(dataRoot, "datasets")
            Dim kcatData As CataProDataset = DatasetLoader.Load(
                Path.Combine(datasetDir, "kcat-data_0.4simi-10fold.csv"), CataProTarget.Kcat, samples, folds)
            Dim kmData As CataProDataset = DatasetLoader.Load(
                Path.Combine(datasetDir, "Km-data_0.4simi-10fold.csv"), CataProTarget.Km, samples, folds)
            Dim activityData As CataProDataset = DatasetLoader.Load(
                Path.Combine(datasetDir, "kcat-over-Km-data_0.4simi-10fold.csv"), CataProTarget.Activity, samples, folds)

            If verify Then
                Call DebugAudit.Test(kcatData.Count > 0 AndAlso kmData.Count > 0 AndAlso activityData.Count > 0,
                                     "三个数据集都应加载出样本")
                Call DebugAudit.Test(kcatData.Folds.Distinct().All(Function(f) f = 0 OrElse f = 1),
                                     "demo 只应包含指定的两折")
            End If

            Dim kcatFeatures As Double(,) = builder.Build(kcatData.Samples)
            Dim kmFeatures As Double(,) = builder.Build(kmData.Samples)
            Dim activityFeatures As Double(,) = builder.Build(activityData.Samples)

            If verify Then
                Call DebugAudit.AreEqual(FeatureBuilder.Dimension, kcatFeatures.GetLength(1), "kcat 特征维度")
                Call DebugAudit.AreEqual(FeatureBuilder.Dimension, kmFeatures.GetLength(1), "Km 特征维度")
                Call DebugAudit.AreEqual(FeatureBuilder.Dimension, activityFeatures.GetLength(1), "activity 特征维度")
                Call DebugAudit.AreEqual(MaccsFingerprint.Dimension,
                                         MaccsFingerprint.Compute(kcatData.Samples(0).Smiles).Length, "MACCS 位宽")
                Call DebugAudit.Test(allFinite(kcatFeatures), "特征矩阵不应包含 NaN/Infinity")

                Dim cachePath As String = Path.Combine(work, "kcat-features.bin")

                Call builder.WriteCache(cachePath, kcatData.Samples)

                Using reader = FeatureBuilder.OpenCache(cachePath)
                    Dim cached As Double() = FeatureBuilder.ReadRow(reader, 0)
                    Call DebugAudit.AreEqual(FeatureBuilder.Dimension, cached.Length, "特征缓存行宽")
                    Call DebugAudit.Test(System.Math.Abs(cached(0) - kcatFeatures(0, 0)) < 0.000000001,
                                         "特征缓存往返应保持数值")
                End Using
            End If

            Dim trainer As New Trainer(modelRoot)
            Dim kcatReport = trainer.TrainKinetic(kcatData, kcatFeatures, folds, epochs, 0.001, batch)
            Dim kmReport = trainer.TrainKinetic(kmData, kmFeatures, folds, epochs, 0.001, batch)
            Dim activityReport = trainer.TrainActivity(kcatData, kcatFeatures, kmData, kmFeatures,
                                                        activityData, activityFeatures, folds, epochs, 0.001, batch)

            Call Console.WriteLine($"trained: kcat={kcatReport.Folds.Count}, km={kmReport.Folds.Count}, activity={activityReport.Folds.Count} folds")

            If verify Then
                Call DebugAudit.Test(kcatReport.Folds.Count > 0, "kcat 至少训练出一折")
                Call DebugAudit.Test(kmReport.Folds.Count > 0, "Km 至少训练出一折")
                Call DebugAudit.Test(activityReport.Folds.Count > 0, "activity 至少训练出一折")
                Call DebugAudit.Test(activityReport.Folds.All(Function(f) f.RMSE >= 0), "RMSE 应为非负有限值")
                Call DebugAudit.Mark("demo.metrics",
                                     String.Join("; ", activityReport.Folds.Select(
                                         Function(f) $"fold{f.Fold}:pcc={f.Pcc:G4},scc={f.Scc:G4},rmse={f.RMSE:G4}")))
            End If

            Return 0
        End Function

        Private Function runPredictOfficial(options As Dictionary(Of String, String)) As Integer
            Dim dataRoot As String = optionOf(options, "data-root", DefaultDataRoot)
            Dim input As String = optionOf(options, "input", Path.Combine(dataRoot, "samples", "sample_inp.csv"))
            Dim modelRoot As String = optionOf(options, "models", Path.Combine(dataRoot, "models"))
            Dim protT5 As String = optionOf(options, "prot-t5", "K:\prot_t5_xl_half_uniref50-enc")
            Dim molt5 As String = optionOf(options, "molt5", "K:\molt5-base-smiles2caption")
            Dim output As String = optionOf(options, "out", Path.Combine(AppContext.BaseDirectory, "catapro-official.csv"))

            Dim rows As List(Of PredictionInput) = input.LoadCsv(Of PredictionInput)(explicit:=True, mute:=True)
            Dim samples As New List(Of CataProSample)

            For Each row As PredictionInput In rows
                samples.Add(New CataProSample With {
                    .UniProtID = row.EnzymeId,
                    .EnzymeType = row.Type,
                    .Sequence = row.Sequence,
                    .Smiles = row.Smiles
                })
            Next

            Call Console.WriteLine($"loading ProtT5 encoder: {protT5}")
            Dim enzyme As New ProtT5EncoderProvider(protT5)

            Call Console.WriteLine($"loading MolT5 encoder: {molt5}")
            Dim substrate As New MolT5EncoderProvider(molt5)

            Dim features As Double(,) = New FeatureBuilder(enzyme, substrate).Build(samples)

            Call Console.WriteLine($"loading official folds: {modelRoot}")
            Dim pipeline As New OfficialCataProPipeline(modelRoot)
            Dim predicted As List(Of PredictionRow) = pipeline.Predict(samples, features)

            Call CataProEngine.SavePredictions(output, predicted)
            Call Console.WriteLine($"predicted {predicted.Count} sample(s), folds={pipeline.FoldCount} -> {output}")

            Return If(predicted.All(Function(r) Not Double.IsNaN(r.LogKcat) AndAlso
                                                 Not Double.IsNaN(r.LogKm) AndAlso
                                                 Not Double.IsNaN(r.LogActivity)), 0, 1)
        End Function

        Private Function runPredict(options As Dictionary(Of String, String), verify As Boolean) As Integer
            Call configureGpu(options)

            Dim modelRoot As String = optionOf(options, "model",
                                               optionOf(options, "output",
                                                        Path.Combine(optionOf(options, "work",
                                                            Path.Combine(AppContext.BaseDirectory, "catapro-work")), "models")))
            Dim input As String = optionOf(options, "input",
                                           Path.Combine(optionOf(options, "data-root", DefaultDataRoot),
                                                        "samples", "sample_inp.csv"))
            Dim output As String = optionOf(options, "out", Path.Combine(AppContext.BaseDirectory, "catapro-predictions.csv"))
            Dim work As String = optionOf(options, "work", Path.Combine(AppContext.BaseDirectory, "catapro-work"))

            Dim rows As List(Of PredictionInput) = input.LoadCsv(Of PredictionInput)(explicit:=True, mute:=True)
            Dim samples As New List(Of CataProSample)

            For Each row As PredictionInput In rows
                samples.Add(New CataProSample With {
                    .UniProtID = row.EnzymeId,
                    .EnzymeType = row.Type,
                    .Sequence = row.Sequence,
                    .Smiles = row.Smiles
                })
            Next

            If samples.Count = 0 Then
                Throw New InvalidOperationException("预测输入表没有可用样本：" & input)
            End If

            Dim enzyme As IFeatureProvider(Of String) = resolveEnzymeProvider(options, work)
            Dim substrate As IFeatureProvider(Of String) = resolveSubstrateProvider(options, work)
            Dim features As Double(,) = New FeatureBuilder(enzyme, substrate).Build(samples)
            Dim engine As New CataProEngine(modelRoot)
            Dim predicted As List(Of PredictionRow) = engine.Predict(samples, features)

            Call CataProEngine.SavePredictions(output, predicted)
            Call Console.WriteLine($"predicted {predicted.Count} sample(s) -> {output}")

            If verify Then
                Dim header As String = File.ReadAllLines(output)(0)
                Call DebugAudit.AreEqual("fasta_id,smiles,pred_log10[kcat(s^-1)],pred_log10[Km(mM)],pred_log10[kcat/Km(s^-1mM^-1)]",
                                         header, "预测 CSV 表头")
                Call DebugAudit.AreEqual(samples.Count, predicted.Count, "预测行数")
                Call DebugAudit.Test(engine.Folds.Length > 0, "至少加载了一折模型")
                Call DebugAudit.Test(predicted.All(Function(r) Not Double.IsNaN(r.LogKcat) AndAlso
                                                              Not Double.IsNaN(r.LogKm) AndAlso
                                                              Not Double.IsNaN(r.LogActivity)),
                                     "预测值不应为 NaN")

                Dim again As List(Of PredictionRow) = engine.Predict(samples, features)
                Call DebugAudit.AreEqual(predicted(0).LogActivity, again(0).LogActivity, "相同输入应得到相同预测")
                Call DebugAudit.Mark("predict.sample", $"{predicted(0).FastaId}: kcat={predicted(0).LogKcat:G4}, Km={predicted(0).LogKm:G4}, kcat/Km={predicted(0).LogActivity:G4}")
            End If

            Return 0
        End Function

        Private Sub configureGpu(options As Dictionary(Of String, String))
            If optionOf(options, "cpu-only", "false") = "true" Then
                Call DebugAudit.Mark("gpu.backend", "CPU only (--cpu-only)")
                Return
            End If

            Dim device As Integer = optionOf(options, "device", 0)

            If GpuBackend.TryEnable(device) Then
                Call DebugAudit.Mark("gpu.backend", "CUDA:" & GpuBackend.BackendName)
                Call Console.WriteLine($"GPU backend: {GpuBackend.BackendName}")
            Else
                Call DebugAudit.Mark("gpu.fallback", GpuBackend.LastError)
                Call Console.WriteLine($"GPU unavailable, using {GpuBackend.BackendName}: {GpuBackend.LastError}")
            End If
        End Sub

        Private Function resolveEnzymeProvider(options As Dictionary(Of String, String),
                                               work As String) As IFeatureProvider(Of String)
            Dim folder As String = optionOf(options, "protein-t5", Path.Combine(work, "t5-protein"))

            If t5ModelExists(folder) Then
                Try
                    Dim provider As New ProteinT5FeatureProvider(folder)
                    Call DebugAudit.Mark("protein.provider", "T5:" & folder)
                    Return provider
                Catch ex As Exception
                    Call DebugAudit.Mark("protein.t5.fallback", ex.GetType().Name & ": " & ex.Message)
                End Try
            End If

            Call DebugAudit.Mark("protein.provider", "ProteinGridEnzymeProvider")
            Return New ProteinGridEnzymeProvider()
        End Function

        Private Function resolveSubstrateProvider(options As Dictionary(Of String, String),
                                                  work As String) As IFeatureProvider(Of String)
            If optionOf(options, "hashed", "false") = "true" Then
                Call DebugAudit.Mark("substrate.provider", "HashedSmilesSubstrateProvider")
                Return New HashedSmilesSubstrateProvider()
            End If

            Dim folder As String = optionOf(options, "smiles-t5", Path.Combine(work, "t5-smiles"))

            If t5ModelExists(folder) Then
                Try
                    Dim provider As New SmilesT5FeatureProvider(folder)
                    Call DebugAudit.Mark("substrate.provider", "T5:" & folder)
                    Return provider
                Catch ex As Exception
                    Call DebugAudit.Mark("substrate.t5.fallback", ex.GetType().Name & ": " & ex.Message)
                End Try
            End If

            If File.Exists(TransformerModel) AndAlso File.Exists(TransformerVocab) Then
                Try
                    Dim provider As New SmilesTransformerSubstrateProvider(TransformerModel, TransformerVocab)
                    Call DebugAudit.Mark("substrate.provider", "SMILES transformer")
                    Return provider
                Catch ex As Exception
                    Call DebugAudit.Mark("substrate.fallback", ex.GetType().Name & ": " & ex.Message)
                End Try
            End If

            Call DebugAudit.Mark("substrate.provider", "HashedSmilesSubstrateProvider")
            Return New HashedSmilesSubstrateProvider()
        End Function

        Private Function t5ModelExists(folder As String) As Boolean
            Return File.Exists(Path.Combine(folder, "model.pt")) AndAlso
                   File.Exists(Path.Combine(folder, "config.json")) AndAlso
                   File.Exists(Path.Combine(folder, "vocab.json"))
        End Function

        Private Function optionOf(options As Dictionary(Of String, String), key As String, defaultValue As String) As String
            Dim value As String = Nothing

            If options.TryGetValue(key, value) Then Return value
            Return defaultValue
        End Function

        Private Function optionOf(options As Dictionary(Of String, String), key As String, defaultValue As Integer) As Integer
            Dim value As String = Nothing
            Dim parsed As Integer

            If options.TryGetValue(key, value) AndAlso Integer.TryParse(value, parsed) Then
                Return parsed
            End If

            Return defaultValue
        End Function

        Private Function foldList(text As String) As IEnumerable(Of Integer)
            Return text.Split(","c).Select(Function(part) Integer.Parse(part.Trim()))
        End Function

        Private Function parseOptions(args As String()) As Dictionary(Of String, String)
            Dim result As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            Dim i As Integer = 0

            While i < args.Length
                Dim item As String = args(i)

                If Not item.StartsWith("--") Then
                    i += 1
                    Continue While
                End If

                Dim index As Integer = item.IndexOf("="c)

                If index > 2 Then
                    result(item.Substring(2, index - 2)) = item.Substring(index + 1)
                ElseIf i + 1 < args.Length AndAlso Not args(i + 1).StartsWith("--") Then
                    result(item.Substring(2)) = args(i + 1)
                    i += 1
                Else
                    result(item.Substring(2)) = "true"
                End If

                i += 1
            End While

            Return result
        End Function

        Private Function allFinite(matrix As Double(,)) As Boolean
            For i As Integer = 0 To matrix.GetLength(0) - 1
                For j As Integer = 0 To matrix.GetLength(1) - 1
                    If Double.IsNaN(matrix(i, j)) OrElse Double.IsInfinity(matrix(i, j)) Then
                        Return False
                    End If
                Next
            Next

            Return True
        End Function

    End Module

End Namespace
