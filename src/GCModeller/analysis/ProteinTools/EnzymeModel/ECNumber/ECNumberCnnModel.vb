#Region "Microsoft.VisualBasic::ec-cnn-model, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\ECNumberCnnModel.vb"

' Shared-trunk CNN with one hierarchical multi-hot head per EnzymeClass (1..7).

Imports System.Globalization
Imports Microsoft.VisualBasic.MachineLearning.CNN
Imports Microsoft.VisualBasic.MachineLearning.CNN.data
Imports Microsoft.VisualBasic.MachineLearning.CNN.layers
Imports Microsoft.VisualBasic.MachineLearning.CNN.losslayers
Imports Microsoft.VisualBasic.MachineLearning.CNN.trainers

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
            Dim outputs As Double()() = Network.predictHeads(CreateInputBlock(image))
            Dim result As New Dictionary(Of Integer, Double())

            For h As Integer = 0 To outputs.Length - 1
                result(h + 1) = outputs(h)
            Next

            Return result
        End Function

        ''' <summary>Saves trunk, heads, vocabularies and options in one model directory.</summary>
        Public Sub Save(directory As String)
            Call IO.Directory.CreateDirectory(directory)
            Call Options.Save(IO.Path.Combine(directory, "options.txt"))

            Dim lines As New List(Of String) From {
                $"inputChannels={InputChannels}",
                $"alphabetSize={AlphabetSize}",
                $"windowMax={Options.WindowMax}"
            }

            Dim trunkLayers As New List(Of Layer)

            For i As Integer = 0 To Network.TrunkLayerCount - 1
                Call trunkLayers.Add(Network.Layer(i))
            Next

            Dim trunkCnn As New ConvolutionalNN(trunkLayers)

            Using stream As New IO.FileStream(IO.Path.Combine(directory, "trunk.cnn"), IO.FileMode.Create, IO.FileAccess.Write)
                Call SaveModelCNN.Write(trunkCnn, stream)
            End Using

            For h As Integer = 0 To Network.Heads.Length - 1
                Dim head As NetworkHead = Network.Heads(h)
                Dim c As Integer = h + 1
                Dim fileName As String = $"head_{c}.cnn"
                Dim all As New List(Of Layer)

                Call all.AddRange(head.Layers)
                Call all.Add(head.Loss)

                Using stream As New IO.FileStream(IO.Path.Combine(directory, fileName), IO.FileMode.Create, IO.FileAccess.Write)
                    Call SaveModelCNN.Write(New ConvolutionalNN(all), stream)
                End Using

                Call Vocabularies(c).Save(IO.Path.Combine(directory, $"vocab_{c}.txt"))
                Call lines.Add($"head={c}|{head.Name}|{head.Weight.ToString("R", CultureInfo.InvariantCulture)}|{fileName}")
            Next

            Call IO.File.WriteAllLines(IO.Path.Combine(directory, "cnn_manifest.txt"), lines)
        End Sub

        ''' <summary>Restores trunk, heads, vocabularies and options from a model directory.</summary>
        Public Shared Function Load(directory As String) As ECNumberCnnModel
            Dim manifest As String = IO.Path.Combine(directory, "cnn_manifest.txt")

            If Not IO.File.Exists(manifest) Then
                Throw New IO.FileNotFoundException("CNN manifest not found", manifest)
            End If

            Dim opt As ECNumberOptions = ECNumberOptions.Load(IO.Path.Combine(directory, "options.txt"))
            Dim inputChannels As Integer = 0
            Dim alphabetSize As Integer = 0
            Dim heads As New List(Of NetworkHead)
            Dim vocabs As New Dictionary(Of Integer, ECClassVocabulary)

            For Each line As String In IO.File.ReadAllLines(manifest)
                Dim eq As Integer = line.IndexOf("="c)

                If eq <= 0 Then Continue For

                Dim key As String = line.Substring(0, eq)
                Dim val As String = line.Substring(eq + 1)

                Select Case key
                    Case "inputChannels" : inputChannels = Integer.Parse(val)
                    Case "alphabetSize" : alphabetSize = Integer.Parse(val)
                    Case "head"
                        Dim parts As String() = val.Split("|"c)
                        Dim c As Integer = Integer.Parse(parts(0))

                        Using stream As New IO.FileStream(IO.Path.Combine(directory, parts(3)), IO.FileMode.Open, IO.FileAccess.Read)
                            Dim cnn As ConvolutionalNN = ReadModelCNN.Read(stream)
                            Dim body As Layer() = Enumerable.Range(0, cnn.LayerNum - 1).Select(Function(i) cnn.Layer(i)).ToArray
                            Dim lossLayer As LossLayer = DirectCast(cnn.Layer(cnn.LayerNum - 1), LossLayer)

                            Call heads.Add(New NetworkHead With {
                                .Name = parts(1),
                                .Layers = body,
                                .Loss = lossLayer,
                                .Weight = Double.Parse(parts(2), CultureInfo.InvariantCulture)
                            })
                        End Using

                        vocabs(c) = ECClassVocabulary.Load(IO.Path.Combine(directory, $"vocab_{c}.txt"), c)
                End Select
            Next

            Dim trunkCnn As ConvolutionalNN

            Using stream As New IO.FileStream(IO.Path.Combine(directory, "trunk.cnn"), IO.FileMode.Open, IO.FileAccess.Read)
                trunkCnn = ReadModelCNN.Read(stream)
            End Using

            Dim trunkBuilder As New LayerBuilder(initialized:=True)

            For i As Integer = 0 To trunkCnn.LayerNum - 1
                Call trunkBuilder.add(trunkCnn.Layer(i))
            Next

            Return New ECNumberCnnModel With {
                .Options = opt,
                .InputChannels = inputChannels,
                .AlphabetSize = alphabetSize,
                .Vocabularies = vocabs,
                .Network = New MultiHeadNetwork(trunkBuilder, heads)
            }
        End Function
    End Class

End Namespace

#End Region
