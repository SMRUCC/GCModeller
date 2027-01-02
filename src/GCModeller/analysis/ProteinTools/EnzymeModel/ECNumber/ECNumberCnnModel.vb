#Region "Microsoft.VisualBasic::ec-cnn-model, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\ECNumberCnnModel.vb"

' Shared-trunk CNN with one hierarchical multi-hot head per EnzymeClass (1..7).

Imports System.Globalization
Imports Microsoft.VisualBasic.MachineLearning.CNN
Imports Microsoft.VisualBasic.MachineLearning.CNN.data
Imports Microsoft.VisualBasic.MachineLearning.CNN.layers
Imports Microsoft.VisualBasic.MachineLearning.CNN.losslayers
Imports Microsoft.VisualBasic.MachineLearning.CNN.trainers
Imports Microsoft.VisualBasic.MachineLearning.DataStorage.ONNX
Imports Microsoft.VisualBasic.MachineLearning.DataStorage.ONNX.Proto
Imports Microsoft.VisualBasic.Math.SIMD

Namespace ECNumber

    ''' <summary>
    ''' Multi-task convolutional network: one shared feature trunk and seven hierarchical
    ''' EC output heads. Every head is trained only on samples routed to its EnzymeClass,
    ''' while all heads contribute gradients to the shared trunk.
    ''' </summary>
    Public Class ECNumberCnnModel

        Public Const HeadCount As Integer = 7

        ''' <summary>Training configuration.</summary>
        Public Property Options As ECNumberOptions

        ''' <summary>Hierarchical output vocabularies, keyed by EnzymeClass (1..7).</summary>
        Public Property Vocabularies As Dictionary(Of Integer, ECClassVocabulary)

        ''' <summary>Number of k-mer channels in the one-hot input tensor.</summary>
        Public Property InputChannels As Integer

        ''' <summary>Size of the amino-acid alphabet including the unknown bin.</summary>
        Public Property AlphabetSize As Integer

        ''' <summary>Underlying shared-trunk / multi-head network.</summary>
        Public Property Network As MultiHeadNetwork

        ''' <summary>Mean training loss of each epoch from the last <see cref="Train"/> call.</summary>
        Public Property LossHistory As Double()

        ''' <summary>Builds a fresh randomly initialized network from the given vocabularies.</summary>
        Public Shared Function Create(options As ECNumberOptions,
                                      vocabularies As Dictionary(Of Integer, ECClassVocabulary),
                                      inputChannels As Integer,
                                      alphabetSize As Integer) As ECNumberCnnModel
            Call Microsoft.VisualBasic.Math.RandomExtensions.SetSeed(options.Seed)

            Dim trunk As New LayerBuilder
            Call trunk.buildInputLayer(New Dimension(inputChannels, options.WindowMax), alphabetSize)

            For Each filters As Integer In options.ConvFilters
                Call trunk.buildConvLayer(options.KernelSize, filters, stride:=1, padding:=1)
                Call trunk.buildReLULayer()
                Call trunk.buildPoolLayer(options.PoolSize, options.PoolSize, padding:=0)
            Next

            Call trunk.buildFullyConnectedLayer(options.EmbeddingSize)
            Call trunk.buildTanhLayer()

            If options.Dropout > 0 Then
                Call trunk.buildDropoutLayer(options.Dropout)
            End If

            Dim heads As New List(Of NetworkHead)

            For c As Integer = 1 To HeadCount
                Dim vocab As ECClassVocabulary = vocabularies(c)
                Dim width As Integer = Math.Max(1, vocab.VectorSize)
                Dim branch As New LayerBuilder(trunk.OutputShape)

                Call branch.buildFullyConnectedLayer(width)
                Call branch.buildRegressionLayer()

                Dim all As List(Of Layer) = CType(branch, List(Of Layer))
                Dim lossLayer As LossLayer = DirectCast(all.Last(), LossLayer)
                Dim body As Layer() = all.Take(all.Count - 1).ToArray

                Call heads.Add(New NetworkHead With {
                    .Name = $"EC{c}",
                    .Layers = body,
                    .Loss = lossLayer,
                    .Weight = If(vocab.VectorSize > 0, 1.0R, 0.0R)
                })
            Next

            Return New ECNumberCnnModel With {
                .Options = options,
                .Vocabularies = vocabularies,
                .InputChannels = inputChannels,
                .AlphabetSize = alphabetSize,
                .Network = New MultiHeadNetwork(trunk, heads)
            }
        End Function

        ''' <summary>
        ''' Trains the shared trunk and all seven heads on flattened CNN images and per-class targets.
        ''' </summary>
        ''' <param name="images">Flat one-hot gapped k-mer inputs.</param>
        ''' <param name="headTargets">
        ''' For each sample, an array of seven multi-hot target vectors (one per EnzymeClass).
        ''' </param>
        Public Sub Train(images As Double()(),
                         headTargets As Double()()(),
                         Optional log As Action(Of String) = Nothing)
            If images Is Nothing OrElse images.Length = 0 Then
                Throw New ArgumentException("CNN training images cannot be empty", NameOf(images))
            End If
            If headTargets Is Nothing OrElse headTargets.Length <> images.Length Then
                Throw New ArgumentException("image and target counts differ", NameOf(headTargets))
            End If

            Dim width As Integer = Network.TotalOutputDimension
            Dim flatTargets As Double()() = New Double(images.Length - 1)() {}

            For i As Integer = 0 To images.Length - 1
                flatTargets(i) = New Double(width - 1) {}
                Dim offset As Integer = 0

                For h As Integer = 0 To HeadCount - 1
                    Dim part As Double() = headTargets(i)(h)
                    Call Array.Copy(part, 0, flatTargets(i), offset, part.Length)
                    offset += part.Length
                Next
            Next

            Dim solver As TrainerAlgorithm

            Select Case Options.Solver.ToLowerInvariant()
                Case "adam"
                    solver = New AdamTrainer(Options.BatchSize, Options.L2Decay)
                Case "adagrad"
                    solver = New AdaGradTrainer(Options.BatchSize, Options.L2Decay)
                Case Else
                    solver = New SGDTrainer(Options.BatchSize, Options.L2Decay)
            End Select

            solver.learning_rate = Options.LearningRate
            solver.momentum = Options.Momentum

            Dim trainer As New MultiHeadTrainer(Network, solver) With {
                .InputShift = Options.InputShift
            }

            LossHistory = trainer.Train(images, flatTargets, Options.Epochs, Options.Seed, log)
        End Sub

        ''' <summary>
        ''' Streams the full training set through the CNN: one-hot gapped k-mer images are encoded in
        ''' parallel on the fly and consumed immediately by the optimizer, keeping memory bounded.
        ''' On multi-core machines this runs data-parallel bulk-synchronous training: several weight
        ''' replicas train in parallel and their weights are averaged + broadcast every round, so all
        ''' CPU cores stay busy throughout the whole epoch.
        ''' </summary>
        ''' <param name="samples">All training samples (positives with their EnzymeClass and negatives).</param>
        ''' <param name="epochs">Number of passes over the complete dataset.</param>
        ''' <param name="chunkSize">Samples encoded per chunk in single-replica mode.</param>
        ''' <param name="log">Optional progress callback.</param>
        Public Sub TrainStreaming(samples As ECSample(),
                                  Optional epochs As Integer = 0,
                                  Optional chunkSize As Integer = 0,
                                  Optional log As Action(Of String) = Nothing)
            If samples Is Nothing OrElse samples.Length = 0 Then
                Throw New ArgumentException("CNN training samples cannot be empty", NameOf(samples))
            End If

            Call EnsureThreads()

            Dim workers As Integer = Options.EffectiveCnnWorkers()
            Dim nEpochs As Integer = If(epochs > 0, epochs, Options.Epochs)

            If workers > 1 AndAlso samples.Length >= workers * 8 Then
                Call TrainBsp(samples, nEpochs, workers, log)
            Else
                Call TrainSerial(samples, nEpochs, If(chunkSize > 0, chunkSize, Options.CnnChunkSize), log)
            End If
        End Sub

        Private Function CreateSolver() As TrainerAlgorithm
            Dim solver As TrainerAlgorithm

            Select Case Options.Solver.ToLowerInvariant()
                Case "adam"
                    solver = New AdamTrainer(Options.BatchSize, Options.L2Decay)
                Case "adagrad"
                    solver = New AdaGradTrainer(Options.BatchSize, Options.L2Decay)
                Case Else
                    solver = New SGDTrainer(Options.BatchSize, Options.L2Decay)
            End Select

            solver.learning_rate = Options.LearningRate
            solver.momentum = Options.Momentum
            Return solver
        End Function

        ''' <summary>
        ''' Data-parallel bulk-synchronous SGD: <paramref name="workers"/> weight replicas each train
        ''' <see cref="ECNumberOptions.CnnRoundBatch"/> samples per round in parallel; after every round
        ''' the parameters are averaged across all replicas and broadcast back, keeping replicas in sync.
        ''' </summary>
        Private Sub TrainBsp(samples As ECSample(), nEpochs As Integer, workers As Integer,
                             log As Action(Of String))
            Dim width As Integer = Network.TotalOutputDimension
            Dim batch As Integer = Math.Max(1, Options.BatchSize)
            Dim roundBatch As Integer = Math.Max(batch, Options.CnnRoundBatch)

            ' keep gradients aligned: each round processes a multiple of batch_size samples per replica
            roundBatch = ((roundBatch + batch - 1) \ batch) * batch

            ' ensure enough thread-pool workers for replica tasks
            Dim tpMin As Integer = Math.Max(Options.EffectiveThreads() * 2, workers + 32)
            Call System.Threading.ThreadPool.SetMinThreads(tpMin, tpMin)

            ' replicas are single-threaded; disable nested filter packing parallelism so
            ' no thread-pool work is nested inside the replica-parallel loop
            Dim previousFilterParallelism As Boolean = ConvolutionLayer.ParallelFilters
            ConvolutionLayer.ParallelFilters = False

            Try
                Call TrainBspLoop(samples, nEpochs, workers, roundBatch, width, log)
            Finally
                ConvolutionLayer.ParallelFilters = previousFilterParallelism
            End Try
        End Sub

        Private Sub TrainBspLoop(samples As ECSample(), nEpochs As Integer, workers As Integer,
                                 roundBatch As Integer, width As Integer, log As Action(Of String))
            Dim networks As MultiHeadNetwork() = New MultiHeadNetwork(workers - 1) {}
            Dim trainers As MultiHeadTrainer() = New MultiHeadTrainer(workers - 1) {}
            Dim replicas As New List(Of ECNumberCnnModel)

            networks(0) = Network
            trainers(0) = New MultiHeadTrainer(Network, CreateSolver()) With {.InputShift = Options.InputShift}

            For w As Integer = 1 To workers - 1
                Dim replica As ECNumberCnnModel = ECNumberCnnModel.Create(Options, Vocabularies, InputChannels, AlphabetSize)

                Call CopyWeights(Network, replica.Network)
                networks(w) = replica.Network
                trainers(w) = New MultiHeadTrainer(replica.Network, CreateSolver()) With {.InputShift = Options.InputShift}
                Call replicas.Add(replica)
            Next

            ' cache parameter block views once: the weight arrays they expose are live storage
            Dim blocks As BackPropResult()() = New BackPropResult(workers - 1)() {}

            For w As Integer = 0 To workers - 1
                blocks(w) = networks(w).BackPropagationResult.ToArray()
            Next

            Call log?.Invoke($"[cnn] BSP parallel training: {workers} replicas x {roundBatch} samples/round, threads={Options.EffectiveThreads()}")

            Dim random As New Random(Options.Seed)
            Dim indices As Integer() = Enumerable.Range(0, samples.Length).ToArray()
            Dim history As New List(Of Double)
            Dim roundSize As Integer = workers * roundBatch

            For epoch As Integer = 1 To nEpochs
                For i As Integer = indices.Length - 1 To 1 Step -1
                    Dim j As Integer = random.Next(i + 1)
                    Dim tmp As Integer = indices(i)

                    indices(i) = indices(j)
                    indices(j) = tmp
                Next

                Dim epochWatch As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
                Dim epochLoss As Double = 0
                Dim roundCount As Integer = CInt(Math.Ceiling(indices.Length / CDbl(roundSize)))
                Dim roundIndex As Integer = 0

                For roundStart As Integer = 0 To indices.Length - 1 Step roundSize
                    Dim roundWatch As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
                    Dim count As Integer = Math.Min(roundSize, indices.Length - roundStart)
                    Dim roundSamples As Integer() = New Integer(count - 1) {}

                    Call Array.Copy(indices, roundStart, roundSamples, 0, count)

                    ' 1) encode this round's one-hot images in parallel on every core
                    Dim roundImages As Double()() = roundSamples.AsParallel() _
                        .Select(Function(idx) ECNumberDatasetBuilder.CnnImage(samples(idx).Sequence, Options)) _
                        .ToArray()
                    Dim roundTargets As Double()() = New Double(count - 1)() {}

                    For i As Integer = 0 To count - 1
                        roundTargets(i) = FlattenTargets(samples(roundSamples(i)), width)
                    Next

                    Dim encodeMs As Long = roundWatch.ElapsedMilliseconds
                    Dim trainWatch As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()

                    ' 2) train the replicas in parallel: one slice per replica
                    Dim workerLoss As Double() = New Double(workers - 1) {}

                    Call System.Threading.Tasks.Parallel.For(0, workers,
                        Sub(w)
                            Dim start As Integer = w * roundBatch
                            Dim len As Integer = Math.Min(roundBatch, count - start)

                            If len <= 0 Then Return

                            Dim imgs As Double()() = New Double(len - 1)() {}
                            Dim tgts As Double()() = New Double(len - 1)() {}

                            For j As Integer = 0 To len - 1
                                imgs(j) = roundImages(start + j)
                                tgts(j) = roundTargets(start + j)
                            Next

                            ' each replica worker is single-threaded: suppress nested SIMD/tensor
                            ' parallelism so no thread-pool work contends with the other replicas
                            Dim losses As Double()

                            Using SimdParallel.SerialScope()
                                losses = trainers(w).Train(imgs, tgts, 1, Options.Seed + w)
                            End Using

                            workerLoss(w) = losses(0) * len
                        End Sub)

                    ' 3) synchronize: average parameters across replicas and broadcast
                    Dim trainMs As Long = trainWatch.ElapsedMilliseconds
                    Dim syncWatch As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()

                    Call AverageWeights(blocks)

                    Dim roundLoss As Double = workerLoss.Sum() / Math.Max(count, 1)
                    epochLoss += roundLoss * count
                    roundIndex += 1

                    Call log?.Invoke($"[cnn] epoch {epoch}/{nEpochs} round {roundIndex}/{roundCount} " &
                                     $"loss={roundLoss:G6} n={count} encode={encodeMs}ms train={trainMs}ms sync={syncWatch.ElapsedMilliseconds}ms {watchText(roundWatch)}")
                Next

                epochWatch.Stop()

                Dim mean As Double = epochLoss / Math.Max(indices.Length, 1)

                Call history.Add(mean)
                Call log?.Invoke($"[cnn] epoch {epoch}/{nEpochs} mean_loss={mean:G6} n={indices.Length} {watchText(epochWatch)}")
            Next

            LossHistory = history.ToArray()
        End Sub

        ''' <summary>Copies every parameter block from one network to another identical network.</summary>
        Private Shared Sub CopyWeights(fromNetwork As MultiHeadNetwork, toNetwork As MultiHeadNetwork)
            Dim src As BackPropResult() = fromNetwork.BackPropagationResult.ToArray()
            Dim dst As BackPropResult() = toNetwork.BackPropagationResult.ToArray()

            For b As Integer = 0 To Math.Min(src.Length, dst.Length) - 1
                Call Array.Copy(src(b).Weights, dst(b).Weights, Math.Min(src(b).Weights.Length, dst(b).Weights.Length))
                Call dst(b).NotifyModified()
            Next
        End Sub

        ''' <summary>Averages the parameter blocks of all replicas in place (all replicas end identical).</summary>
        Private Shared Sub AverageWeights(blocks As BackPropResult()())
            Dim count As Integer = blocks.Length

            If count <= 1 Then Return

            Dim master As BackPropResult() = blocks(0)

            For b As Integer = 0 To master.Length - 1
                Dim wLen As Integer = master(b).Weights.Length
                Dim acc As Double() = New Double(wLen - 1) {}

                For w As Integer = 0 To count - 1
                    Dim src As Double() = blocks(w)(b).Weights
                    Dim n As Integer = Math.Min(wLen, src.Length)

                    For j As Integer = 0 To n - 1
                        acc(j) += src(j)
                    Next
                Next

                Dim inv As Double = 1.0 / count

                For j As Integer = 0 To wLen - 1
                    acc(j) *= inv
                Next

                For w As Integer = 0 To count - 1
                    Dim dst As Double() = blocks(w)(b).Weights
                    Call Array.Copy(acc, dst, Math.Min(wLen, dst.Length))
                    Call blocks(w)(b).NotifyModified()
                Next
            Next
        End Sub

        ''' <summary>Single-replica serial streaming trainer (fallback for small datasets / 1 worker).</summary>
        Private Sub TrainSerial(samples As ECSample(), nEpochs As Integer, nChunk As Integer, log As Action(Of String))
            Dim width As Integer = Network.TotalOutputDimension
            Dim solver As TrainerAlgorithm = CreateSolver()
            Dim trainer As New MultiHeadTrainer(Network, solver) With {
                .InputShift = Options.InputShift
            }
            Dim random As New Random(Options.Seed)
            Dim indices As Integer() = Enumerable.Range(0, samples.Length).ToArray()
            Dim history As New List(Of Double)
            Dim epochWatch As Diagnostics.Stopwatch

            For epoch As Integer = 1 To nEpochs
                For i As Integer = indices.Length - 1 To 1 Step -1
                    Dim j As Integer = random.Next(i + 1)
                    Dim tmp As Integer = indices(i)

                    indices(i) = indices(j)
                    indices(j) = tmp
                Next

                epochWatch = Diagnostics.Stopwatch.StartNew()
                Dim epochLoss As Double = 0
                Dim chunkCount As Integer = CInt(Math.Ceiling(indices.Length / CDbl(nChunk)))
                Dim chunkIndex As Integer = 0

                For start As Integer = 0 To indices.Length - 1 Step nChunk
                    Dim chunk As Integer() = indices.Skip(start).Take(nChunk).ToArray()
                    Dim chunkWatch As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()

                    ' parallel on-demand encoding of the chunk
                    Dim images As Double()() = chunk.AsParallel() _
                        .Select(Function(idx) ECNumberDatasetBuilder.CnnImage(samples(idx).Sequence, Options)) _
                        .ToArray()
                    Dim targets As Double()() = New Double(chunk.Length - 1)() {}

                    For i As Integer = 0 To chunk.Length - 1
                        targets(i) = FlattenTargets(samples(chunk(i)), width)
                    Next

                    Dim losses As Double() = trainer.Train(images, targets, 1, Options.Seed)

                    epochLoss += losses.Sum()
                    chunkIndex += 1

                    Call log?.Invoke($"[cnn] epoch {epoch}/{nEpochs} chunk {chunkIndex}/{chunkCount} " &
                                     $"loss={losses(0):G6} {watchText(chunkWatch)}")
                Next

                epochWatch.Stop()

                Dim mean As Double = epochLoss / Math.Max(indices.Length, 1)

                Call history.Add(mean)
                Call log?.Invoke($"[cnn] epoch {epoch}/{nEpochs} mean_loss={mean:G6} n={indices.Length} {watchText(epochWatch)}")
            Next

            LossHistory = history.ToArray()
        End Sub

        ''' <summary>Builds the flat concatenated multi-hot target vector of one sample.</summary>
        Private Function FlattenTargets(sample As ECSample, width As Integer) As Double()
            Dim flat As Double() = New Double(width - 1) {}
            Dim offset As Integer = 0

            If sample.PrimaryLabel Is Nothing Then
                Return flat
            End If

            For c As Integer = 1 To HeadCount
                Dim part As Double() = Vocabularies(c).TargetVector(sample.PrimaryLabel)

                Call Array.Copy(part, 0, flat, offset, part.Length)
                offset += part.Length
            Next

            Return flat
        End Function

        Private Shared Function watchText(w As Diagnostics.Stopwatch) As String
            Return $"{w.ElapsedMilliseconds} ms"
        End Function

        ''' <summary>Configures the CNN convolution worker threads (0 = every visible core).</summary>
        Public Sub EnsureThreads(Optional threads As Integer = 0)
            Dim n As Integer = If(threads > 0, threads, Options.EffectiveThreads())

            If ConvolutionalNN.GetThreads() <> n Then
                Call ConvolutionalNN.SetThreads(n)
            End If
        End Sub

        ''' <summary>Builds the DataBlock for one flat input image (applying the input shift).</summary>
        Public Function CreateInputBlock(image As Double()) As DataBlock
            Dim input As InputLayer = Network.input
            Dim block As New DataBlock(input.dims.x, input.dims.y, input.out_depth, 0)
            Dim shifted As Double() = New Double(image.Length - 1) {}

            For i As Integer = 0 To image.Length - 1
                shifted(i) = image(i) + Options.InputShift
            Next

            Call block.addImageData(shifted, 1.0)
            Return block
        End Function

        ''' <summary>Predicts the raw multi-hot outputs of all seven heads for one image.</summary>
        Public Function PredictHeads(image As Double()) As Dictionary(Of Integer, Double())
            Call EnsureThreads()

            Dim outputs As Double()() = Network.predictHeads(CreateInputBlock(image))
            Dim result As New Dictionary(Of Integer, Double())

            For h As Integer = 0 To outputs.Length - 1
                result(h + 1) = outputs(h)
            Next

            Return result
        End Function

        ''' <summary>
        ''' 将共享 trunk + 7 个 head 的 CNN 网络导出为单个 ONNX 模型文件（含 7 个输出节点 EC1..EC7）。
        ''' </summary>
        ''' <param name="path">目标 ONNX 文件路径。</param>
        Public Sub ExportOnnx(path As String)
            Dim dir As String = IO.Path.GetDirectoryName(path)

            If Not String.IsNullOrEmpty(dir) AndAlso Not IO.Directory.Exists(dir) Then
                Call IO.Directory.CreateDirectory(dir)
            End If

            Dim options As New OnnxExportOptions With {
                .ModelName = "ec_number_cnn",
                .WeightPrecision = TensorDataType.Float64
            }

            Call OnnxExport.Save(Network, path, options)
        End Sub

        ''' <summary>
        ''' 保存 ONNX 网络模型、词表与超参数到指定目录。
        ''' </summary>
        Public Sub Save(directory As String)
            Call IO.Directory.CreateDirectory(directory)
            Call Options.Save(IO.Path.Combine(directory, "options.txt"))
            Call ExportOnnx(IO.Path.Combine(directory, "cnn.onnx"))

            Dim lines As New List(Of String) From {
                $"inputChannels={InputChannels}",
                $"alphabetSize={AlphabetSize}",
                $"windowMax={Options.WindowMax}",
                $"onnx=cnn.onnx"
            }

            For h As Integer = 0 To Network.Heads.Length - 1
                Dim head As NetworkHead = Network.Heads(h)
                Dim c As Integer = h + 1

                Call Vocabularies(c).Save(IO.Path.Combine(directory, $"vocab_{c}.txt"))
                Call lines.Add($"head={c}|{head.Name}|{head.Weight.ToString("R", CultureInfo.InvariantCulture)}")
            Next

            Call IO.File.WriteAllLines(IO.Path.Combine(directory, "cnn_manifest.txt"), lines)
        End Sub

        ''' <summary>从 ONNX 模型文件、词表与超参数恢复 CNN。</summary>
        Public Shared Function Load(directory As String) As ECNumberCnnModel
            Dim manifest As String = IO.Path.Combine(directory, "cnn_manifest.txt")

            If Not IO.File.Exists(manifest) Then
                Throw New IO.FileNotFoundException("CNN manifest not found", manifest)
            End If

            Dim opt As ECNumberOptions = ECNumberOptions.Load(IO.Path.Combine(directory, "options.txt"))
            Dim inputChannels As Integer = 0
            Dim alphabetSize As Integer = 0
            Dim onnxFile As String = "cnn.onnx"
            Dim vocabs As New Dictionary(Of Integer, ECClassVocabulary)

            For Each line As String In IO.File.ReadAllLines(manifest)
                Dim eq As Integer = line.IndexOf("="c)

                If eq <= 0 Then Continue For

                Dim key As String = line.Substring(0, eq)
                Dim val As String = line.Substring(eq + 1)

                Select Case key
                    Case "inputChannels" : inputChannels = Integer.Parse(val)
                    Case "alphabetSize" : alphabetSize = Integer.Parse(val)
                    Case "onnx" : onnxFile = val
                    Case "head"
                        Dim parts As String() = val.Split("|"c)
                        Dim c As Integer = Integer.Parse(parts(0))

                        vocabs(c) = ECClassVocabulary.Load(IO.Path.Combine(directory, $"vocab_{c}.txt"), c)
                End Select
            Next

            Dim onnxPath As String = IO.Path.Combine(directory, onnxFile)

            If Not IO.File.Exists(onnxPath) Then
                Throw New IO.FileNotFoundException("CNN ONNX model not found", onnxPath)
            End If

            Dim network As MultiHeadNetwork = OnnxImport.LoadMultiHead(onnxPath)

            Return New ECNumberCnnModel With {
                .Options = opt,
                .InputChannels = inputChannels,
                .AlphabetSize = alphabetSize,
                .Vocabularies = vocabs,
                .Network = network
            }
        End Function
    End Class

End Namespace

#End Region
