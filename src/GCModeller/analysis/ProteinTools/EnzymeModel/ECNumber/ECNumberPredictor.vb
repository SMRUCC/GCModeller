#Region "Microsoft.VisualBasic::ec-predictor, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\ECNumberPredictor.vb"

' End-to-end two-level EC number predictor: level-1 ensemble + soft/top-k routed
' shared-trunk multi-head CNN, with model persistence and load/predict APIs.

Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace ECNumber

    ''' <summary>Prediction result for one protein sequence.</summary>
    Public Class ECPrediction

        ''' <summary>Sequence identifier (FASTA title).</summary>
        Public Property Id As String

        ''' <summary>Predicted EnzymeClass (0 = non-enzyme).</summary>
        Public Property EnzymeClass As Integer

        ''' <summary>Eight-dimensional level-1 probability vector P(c|x).</summary>
        Public Property ClassProbabilities As Double()

        ''' <summary>EnzymeClass branches actually evaluated for this sequence.</summary>
        Public Property RoutedClasses As Integer()

        ''' <summary>Top predicted EC number string (e.g. <c>1.1.1.1</c>), partial EC or <c>0.-.-.-</c>.</summary>
        Public Property PredictedEC As String

        ''' <summary>Confidence of <see cref="PredictedEC"/>.</summary>
        Public Property Score As Double

        ''' <summary>Ranked EC candidates from all routed branches.</summary>
        Public Property Candidates As ECDecodedLabel()
    End Class

    ''' <summary>
    ''' Complete EC number prediction model.
    ''' </summary>
    ''' <remarks>
    ''' Forward pass:
    ''' <list type="number">
    ''' <item>Gapped k-mer count vector -&gt; 8 one-vs-rest stacking ensembles -&gt; P(c|x), c in 0..7.</item>
    ''' <item>Soft / top-k routing selects all classes with P(c|x) &gt;= threshold (up to TopK).</item>
    ''' <item>Shared-trunk CNN computes P(ec | c, x) on selected heads and fuses them by
    ''' P(ec|x) = sum_c w_c * P(ec|c,x), with w_c = P(c|x) / sum_routed P(c|x).</item>
    ''' </list>
    ''' Setting <c>Options.SoftRouting = False</c> switches to hard top-1 routing for ablation.
    ''' </remarks>
    Public Class ECNumberPredictor

        Public Property Options As ECNumberOptions
        Public Property Level1 As EnzymeClassEnsemble
        Public Property Cnn As ECNumberCnnModel

        ''' <summary>
        ''' Trains both levels of the pipeline from an encoded <see cref="ECNumberDataset"/>.
        ''' </summary>
        Public Shared Function Train(dataset As ECNumberDataset,
                                     Optional options As ECNumberOptions = Nothing,
                                     Optional log As Action(Of String) = Nothing) As ECNumberPredictor
            If dataset Is Nothing Then Throw New ArgumentNullException(NameOf(dataset))

            Dim opt As ECNumberOptions = If(options, dataset.Options)

            If opt Is Nothing Then opt = New ECNumberOptions()

            Dim threads As Integer = opt.EffectiveThreads()

            ' enough thread-pool workers for nested per-class / per-fold / per-replica parallelism
            Dim tpMin As Integer = Math.Max(threads * 2, 32)
            Call System.Threading.ThreadPool.SetMinThreads(tpMin, tpMin)

            Call log?.Invoke($"[pipeline] worker threads: {threads}, cnn replicas: {opt.EffectiveCnnWorkers()}")

            ' level-1: per-class capped one-vs-rest fits with on-demand count-vector encoding
            Dim level1 As New EnzymeClassEnsemble()
            Call level1.Fit(dataset.Train,
                            Function(seq) ECNumberDatasetBuilder.CountVector(seq, opt),
                            opt, log)

            ' level-2: streaming shared-trunk CNN training over the complete training set
            Call log?.Invoke($"[cnn] building shared trunk + {ECNumberCnnModel.HeadCount} heads")
            Dim cnn As ECNumberCnnModel = ECNumberCnnModel.Create(
                opt, dataset.Vocabularies, dataset.InputChannels, dataset.AlphabetSize)
            Call cnn.TrainStreaming(dataset.Train, opt.Epochs, opt.CnnChunkSize, log)

            Return New ECNumberPredictor With {
                .Options = opt,
                .Level1 = level1,
                .Cnn = cnn
            }
        End Function

        ''' <summary>Predicts the EC number of a parsed FASTA sequence object.</summary>
        Public Function Predict(seq As FastaSeq, Optional forceHardRouting As Boolean = False) As ECPrediction
            If seq Is Nothing Then Throw New ArgumentNullException(NameOf(seq))
            Return Predict(seq.SequenceData, seq.Title, forceHardRouting)
        End Function

        ''' <summary>Predicts the EC number of a raw amino-acid sequence.</summary>
        Public Function Predict(sequence As String,
                                Optional id As String = Nothing,
                                Optional forceHardRouting As Boolean = False) As ECPrediction
            If String.IsNullOrWhiteSpace(sequence) Then
                Throw New ArgumentException("protein sequence cannot be empty", NameOf(sequence))
            End If

            Dim count As Double() = ECNumberDatasetBuilder.CountVector(sequence, Options)
            Dim prob As Double() = Level1.PredictProbabilities(count)
            Dim hard As Boolean = forceHardRouting OrElse Not Options.SoftRouting
            Dim routed As New List(Of Integer)

            If hard Then
                Dim best As Integer = Array.IndexOf(prob, prob.Max())

                If best >= 1 AndAlso prob(best) >= Options.ClassThreshold Then
                    Call routed.Add(best)
                End If
            Else
                Call routed.AddRange(
                    Enumerable.Range(1, ECNumberCnnModel.HeadCount) _
                        .Where(Function(c) prob(c) >= Options.ClassThreshold) _
                        .OrderByDescending(Function(c) prob(c)) _
                        .Take(Math.Max(1, Options.TopK)))
            End If

            Dim result As New ECPrediction With {
                .Id = id,
                .ClassProbabilities = CType(prob.Clone(), Double()),
                .RoutedClasses = routed.ToArray(),
                .EnzymeClass = If(routed.Count > 0, routed(0), 0)
            }

            If routed.Count = 0 Then
                result.PredictedEC = "0.-.-.-"
                result.Score = prob(0)
                result.Candidates = New ECDecodedLabel() {
                    New ECDecodedLabel With {.EC = result.PredictedEC, .Level = 0, .Score = prob(0)}
                }
                Return result
            End If

            Dim image As Double() = ECNumberDatasetBuilder.CnnImage(sequence, Options)
            Dim headOutputs As Dictionary(Of Integer, Double()) = Cnn.PredictHeads(image)
            Dim weightSum As Double = routed.Sum(Function(c) prob(c))
            Dim scores As New Dictionary(Of String, Double)(StringComparer.Ordinal)

            For Each c As Integer In routed
                Dim decoded As ECDecodedLabel = Cnn.Vocabularies(c).Decode(headOutputs(c), Options.DecodeThreshold)

                If decoded Is Nothing Then Continue For

                Dim w As Double = prob(c) / weightSum

                scores(decoded.EC) = scores.GetValueOrDefault(decoded.EC) + w * decoded.Score
            Next

            Dim candidates As ECDecodedLabel() = scores _
                .Select(Function(kv) New ECDecodedLabel With {
                    .EC = kv.Key,
                    .Level = ECLevel(kv.Key),
                    .Score = kv.Value
                }) _
                .OrderByDescending(Function(x) x.Score) _
                .ToArray

            result.Candidates = candidates

            If candidates.Length > 0 Then
                result.PredictedEC = candidates(0).EC
                result.Score = candidates(0).Score
                result.EnzymeClass = FirstDigit(result.PredictedEC)
            Else
                result.PredictedEC = "unknown"
                result.Score = 0.0R
                result.EnzymeClass = 0
            End If

            Return result
        End Function

        ''' <summary>Predicts EC numbers for a batch of FASTA sequences.</summary>
        Public Function PredictBatch(seqs As IEnumerable(Of FastaSeq)) As ECPrediction()
            Return seqs.Select(Function(s) Predict(s)).ToArray()
        End Function

        ''' <summary>Persists the full model (options, level-1 ensembles, shared-trunk CNN) to a directory.</summary>
        Public Sub SaveModel(directory As String)
            Call IO.Directory.CreateDirectory(directory)
            Call Options.Save(IO.Path.Combine(directory, "options.txt"))
            Call Level1.Save(IO.Path.Combine(directory, "level1"))
            Call Cnn.Save(IO.Path.Combine(directory, "cnn"))
        End Sub

        ''' <summary>Loads a full model previously written by <see cref="SaveModel"/>.</summary>
        Public Shared Function LoadModel(directory As String) As ECNumberPredictor
            Return New ECNumberPredictor With {
                .Options = ECNumberOptions.Load(IO.Path.Combine(directory, "options.txt")),
                .Level1 = EnzymeClassEnsemble.Load(IO.Path.Combine(directory, "level1")),
                .Cnn = ECNumberCnnModel.Load(IO.Path.Combine(directory, "cnn"))
            }
        End Function

        Private Shared Function ECLevel(ec As String) As Integer
            Return ec.Split("."c).Count(Function(part) part <> "-")
        End Function

        Private Shared Function FirstDigit(ec As String) As Integer
            Dim first As String = ec.Split("."c)(0)
            Dim value As Integer

            If Integer.TryParse(first, value) Then Return value
            Return 0
        End Function
    End Class

End Namespace

#End Region
