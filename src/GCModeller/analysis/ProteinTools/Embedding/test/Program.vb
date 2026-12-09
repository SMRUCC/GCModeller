Imports System.IO
Imports System.Linq
Imports SMRUCC.genomics.Analysis.Embedding
Imports SMRUCC.genomics.Analysis.Embedding.T5
Imports Microsoft.VisualBasic.MachineLearning.Transformer.T5
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow

Namespace Embedding.Test

    ''' <summary>Embedding 的 T5 训练/嵌入命令行与 DebugAudit 验证。</summary>
    Public Module Program

        Private Const DefaultDataRoot As String = "C:\Users\Administrator\Downloads\CataPro-master"

        Public Sub Main(args As String())
            Environment.ExitCode = execute(args)
        End Sub

        Private Function execute(args As String()) As Integer
            If args.Length = 0 Then
                Call usage()
                Return 1
            End If

            Dim options = parseOptions(args.Skip(1).ToArray())

            Select Case args(0).ToLowerInvariant()
                Case "demo"
                    Return runDemo(options)
                Case "train-protein"
                    Return runTrain(options, T5SequenceKind.Protein)
                Case "train-smiles"
                    Return runTrain(options, T5SequenceKind.Smiles)
                Case "embed"
                    Return runEmbed(options)
                Case Else
                    Call usage()
                    Return 1
            End Select
        End Function

        Private Sub usage()
            Call Console.WriteLine("T5 from-scratch trainer")
            Call Console.WriteLine("  demo         --data-root <dir> --work <dir> [--samples N]")
            Call Console.WriteLine("  train-protein --data-root <dir> --work <dir> [--samples N] [--epochs N] [--seq-len N]")
            Call Console.WriteLine("  train-smiles  --data-root <dir> --work <dir> [--samples N] [--epochs N] [--seq-len N]")
            Call Console.WriteLine("  embed        --model <dir> --text <text> [--kind protein|smiles]")
        End Sub

        Private Function runDemo(options As Dictionary(Of String, String)) As Integer
            Dim dataRoot As String = optionOf(options, "data-root", DefaultDataRoot)
            Dim work As String = optionOf(options, "work", Path.Combine(AppContext.BaseDirectory, "embedding-work"))
            Dim samples As Integer = optionOf(options, "samples", 40)
            Dim reportDir As String = Path.Combine(work, "report")

            Call Directory.CreateDirectory(work)
            Call Directory.CreateDirectory(reportDir)
            Call DebugAudit.Reset()
            Call DebugAudit.Mark("T5 from-scratch demo started")
            Call configureGpu(options)

            Dim corpus = CorpusBuilder.Load(dataRoot, samples, samples)

            Call DebugAudit.Test(corpus.Sequences.Count > 0, "应加载出蛋白序列")
            Call DebugAudit.Test(corpus.Smiles.Count > 0, "应加载出 SMILES")
            Call DebugAudit.AreEqual(25, corpus.ProteinVocabulary.Count, "蛋白词表大小")
            Call DebugAudit.Test(corpus.SmilesVocabulary.Count > 4, "SMILES 词表应包含实际 token")

            runOne(corpus.Sequences.Take(System.Math.Min(20, corpus.Sequences.Count)).ToList(),
                   corpus.ProteinVocabulary, T5SequenceKind.Protein, Path.Combine(work, "t5-protein-demo"))
            runOne(corpus.Smiles.Take(System.Math.Min(20, corpus.Smiles.Count)).ToList(),
                   corpus.SmilesVocabulary, T5SequenceKind.Smiles, Path.Combine(work, "t5-smiles-demo"))

            Call DebugAudit.SaveReport(Path.Combine(reportDir, "debug-audit.json"))
            Call File.WriteAllText(Path.Combine(reportDir, "debug-audit-pretty.json"), DebugAudit.ToJson())
            Call Console.WriteLine($"DebugAudit report: failures={DebugAudit.FailureCount}")

            Return If(DebugAudit.FailureCount > 0, DebugAudit.FailureCount, 0)
        End Function

        Private Sub runOne(texts As List(Of String), vocabulary As T5Vocabulary,
                           kind As T5SequenceKind, directory As String)
            Dim config As New T5Config With {
                .DModel = 64,
                .NHeads = 2,
                .DKv = 32,
                .NLayers = 2,
                .Dff = 128,
                .SeqLen = 32,
                .VocabSize = vocabulary.Count,
                .NumBuckets = 16,
                .MaxDistance = 64
            }
            Dim trainer As New T5Trainer(New T5Model(config, 42), vocabulary, kind)
            Dim examples = trainer.CreateExamples(texts, New Random(42))

            Call DebugAudit.Test(examples.Count > 0, kind.ToString() & " 应产生训练样本")
            Call DebugAudit.Test(examples(0).EncoderIds.Contains(vocabulary.SentinelId),
                                 kind.ToString() & " 编码器输入应包含 sentinel")
            Call DebugAudit.Test(examples(0).Labels.Contains(vocabulary.SentinelId),
                                 kind.ToString() & " 解码器标签应包含 sentinel")
            Call DebugAudit.AreEqual(vocabulary.PadId, examples(0).DecoderIds(0),
                                     kind.ToString() & " 解码器输入首位应为 pad")

            Dim history = trainer.Train(examples, epochs:=5, batchSize:=4, learningRate:=0.01, seed:=42)
            Call DebugAudit.Test(history.Length = 5, kind.ToString() & " 应记录 5 轮损失")
            Call DebugAudit.Test(Not Double.IsNaN(history(history.Length - 1)), kind.ToString() & " 损失不应为 NaN")
            Call DebugAudit.Test(history(history.Length - 1) < history(0), kind.ToString() & " 损失应下降")
            Call DebugAudit.Mark(kind.ToString() & ".loss", $"first={history(0):G4}, last={history(history.Length - 1):G4}")

            Dim ids(0, config.SeqLen - 1) As Integer
            Dim mask(0, config.SeqLen - 1) As Boolean

            For i As Integer = 0 To config.SeqLen - 1
                ids(0, i) = examples(0).EncoderIds(i)
                mask(0, i) = examples(0).EncoderMask(i)
            Next

            Dim encoded = trainer.Model.Encode(ids, mask)
            Call DebugAudit.AreEqual(3, encoded.Rank, kind.ToString() & " 编码输出应为 3 维")
            Call DebugAudit.AreEqual(config.DModel, encoded.Shape(2), kind.ToString() & " 编码维度")
            Call DebugAudit.Test(allFinite(encoded), kind.ToString() & " 编码输出应有限")

            Dim again = trainer.Model.Encode(ids, mask)
            Call DebugAudit.Test(sameValues(encoded, again, 0.000000001), kind.ToString() & " 编码应确定")

            trainer.SaveModel(directory)

            Dim loaded = T5Trainer.LoadModel(directory, kind)
            Dim reloaded = loaded.Model.Encode(ids, mask)
            Call DebugAudit.Test(sameValues(encoded, reloaded, 0.000000001), kind.ToString() & " 保存/加载后编码应一致")

            If GpuBackend.IsEnabled Then
                Call GpuBackend.Disable()
                Dim cpuEncoded = loaded.Model.Encode(ids, mask)
                Call DebugAudit.Test(maxDifference(encoded, cpuEncoded) < 0.01,
                                     kind.ToString() & " GPU/CPU 前向应在 fp32 容差内一致")
                Call GpuBackend.TryEnable()
            End If

            Call Console.WriteLine($"{kind}: params={trainer.Model.ParameterCount()}, loss {history(0):G4} -> {history(history.Length - 1):G4}")
        End Sub

        Private Function runTrain(options As Dictionary(Of String, String), kind As T5SequenceKind) As Integer
            Call configureGpu(options)

            Dim dataRoot As String = optionOf(options, "data-root", DefaultDataRoot)
            Dim work As String = optionOf(options, "work", Path.Combine(AppContext.BaseDirectory, "embedding-work"))
            Dim samples As Integer = optionOf(options, "samples", 0)
            Dim epochs As Integer = optionOf(options, "epochs", 1)
            Dim seqLen As Integer = optionOf(options, "seq-len", If(kind = T5SequenceKind.Protein, 128, 64))
            Dim dModel As Integer = optionOf(options, "d-model", If(kind = T5SequenceKind.Protein, 1024, 768))
            Dim layers As Integer = optionOf(options, "layers", 4)
            Dim heads As Integer = optionOf(options, "heads", 4)
            Dim dff As Integer = optionOf(options, "dff", 2048)
            Dim batch As Integer = optionOf(options, "batch", 4)
            Dim folder As String = optionOf(options, "output", Path.Combine(work, If(kind = T5SequenceKind.Protein, "t5-protein", "t5-smiles")))

            Dim corpus = CorpusBuilder.Load(dataRoot, samples, samples)
            Dim texts As List(Of String) = If(kind = T5SequenceKind.Protein, corpus.Sequences, corpus.Smiles)
            Dim vocabulary As T5Vocabulary = If(kind = T5SequenceKind.Protein, corpus.ProteinVocabulary, corpus.SmilesVocabulary)
            Dim config As New T5Config With {
                .DModel = dModel,
                .NHeads = heads,
                .DKv = dModel \ heads,
                .NLayers = layers,
                .Dff = dff,
                .SeqLen = seqLen,
                .VocabSize = vocabulary.Count
            }

            Dim trainer As New T5Trainer(New T5Model(config, 42), vocabulary, kind)
            Dim examples = trainer.CreateExamples(texts, New Random(42))
            Dim history = trainer.Train(examples, epochs, batch, 0.001, 42,
                                        Sub(epoch, loss) Console.WriteLine($"epoch {epoch}: loss={loss:G6}"))

            trainer.SaveModel(folder)
            Call Console.WriteLine($"{kind}: {examples.Count} examples, {epochs} epoch(s), saved to {folder}")
            Return 0
        End Function

        Private Function runEmbed(options As Dictionary(Of String, String)) As Integer
            Call configureGpu(options)

            Dim folder As String = optionOf(options, "model", "")
            Dim text As String = optionOf(options, "text", "ACDEFGHIKLMNPQRSTVWY")
            Dim kind As T5SequenceKind = If(optionOf(options, "kind", "protein").ToLowerInvariant() = "smiles",
                                           T5SequenceKind.Smiles, T5SequenceKind.Protein)
            Dim trainer = T5Trainer.LoadModel(folder, kind)
            Dim tokenized = If(kind = T5SequenceKind.Protein,
                               trainer.Tokenizer.EncodeProtein(text),
                               trainer.Tokenizer.EncodeSmiles(text))
            Dim ids(0, tokenized.Ids.Length - 1) As Integer
            Dim mask(0, tokenized.Ids.Length - 1) As Boolean

            For i As Integer = 0 To tokenized.Ids.Length - 1
                ids(0, i) = tokenized.Ids(i)
                mask(0, i) = tokenized.Mask(i)
            Next

            Dim encoded = trainer.Model.Encode(ids, mask)
            Call Console.WriteLine($"shape={String.Join("x", encoded.Shape)}, first={encoded.Data(0):G6}")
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

        Private Function maxDifference(a As Tensor, b As Tensor) As Double
            If Not a.Shape.SequenceEqual(b.Shape) Then Return Double.PositiveInfinity

            Dim maxDiff As Double = 0

            For i As Integer = 0 To a.Data.Length - 1
                maxDiff = System.Math.Max(maxDiff, System.Math.Abs(a.Data(i) - b.Data(i)))
            Next

            Return maxDiff
        End Function

        Private Function allFinite(tensor As Tensor) As Boolean
            For Each value As Double In tensor.Data
                If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then Return False
            Next
            Return True
        End Function

        Private Function sameValues(a As Tensor, b As Tensor, tolerance As Double) As Boolean
            If Not a.Shape.SequenceEqual(b.Shape) Then Return False

            For i As Integer = 0 To a.Data.Length - 1
                If System.Math.Abs(a.Data(i) - b.Data(i)) > tolerance Then Return False
            Next

            Return True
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

        Private Function optionOf(options As Dictionary(Of String, String), key As String, defaultValue As String) As String
            Dim value As String = Nothing
            If options.TryGetValue(key, value) Then Return value
            Return defaultValue
        End Function

        Private Function optionOf(options As Dictionary(Of String, String), key As String, defaultValue As Integer) As Integer
            Dim value As String = Nothing
            Dim parsed As Integer

            If options.TryGetValue(key, value) AndAlso Integer.TryParse(value, parsed) Then Return parsed
            Return defaultValue
        End Function

    End Module

End Namespace
