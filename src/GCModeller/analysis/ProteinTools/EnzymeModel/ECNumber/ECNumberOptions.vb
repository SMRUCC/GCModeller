#Region "Microsoft.VisualBasic::ec-number-options, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\ECNumberOptions.vb"

' Hyper-parameters for the two-level EC number prediction pipeline.

Imports System.Globalization
Imports SMRUCC.genomics.Model.ProteinLanguage.Kmer

Namespace ECNumber

    ''' <summary>
    ''' Configuration of the EC number prediction pipeline (k-mer features, level-1 ensemble,
    ''' shared-trunk CNN, soft/top-k routing and class imbalance handling).
    ''' </summary>
    Public Class ECNumberOptions

        ''' <summary>Spaced seeds used by the level-1 count vectorizer (k=2, span=4 -&gt; 1600 dims).</summary>
        Public Property CountMasks As String() = New String() {"1010", "1001", "1100", "0110"}

        ''' <summary>Spaced seeds used by the CNN one-hot tensor (k=3, span=5 -&gt; 12 channels x 21 residues).</summary>
        Public Property Masks As String() = New String() {"10101", "11010", "10011", "11100"}

        ''' <summary>Unknown residue policy for the level-1 count vector.</summary>
        Public Property CountPolicy As UnknownResiduePolicy = UnknownResiduePolicy.SkipWindow

        ''' <summary>Approximate ambiguous residues (B-&gt;D, Z-&gt;E) before k-mer encoding.</summary>
        Public Property ApproximateAmbiguous As Boolean = True

        ''' <summary>Stratified folds for the OOF stacking meta-learner.</summary>
        Public Property StackFolds As Integer = 3

        ''' <summary>Include an XGBoost base learner in the level-1 stacking ensemble.</summary>
        Public Property UseXGBoost As Boolean = False

        ''' <summary>Negative-to-positive sampling ratio when fitting each level-1 binary ensemble.</summary>
        Public Property NegativeRatio As Double = 1.0

        ''' <summary>Maximum number of training samples per EnzymeClass (0 = no cap).</summary>
        Public Property MaxSamplesPerClass As Integer = 0

        ''' <summary>Whether level-1 uses soft/top-k routing (False = hard routing ablation).</summary>
        Public Property SoftRouting As Boolean = True

        ''' <summary>Minimum level-1 class probability required to enter a branch.</summary>
        Public Property ClassThreshold As Double = 0.15

        ''' <summary>Minimum head output score required to accept a decoded EC level.</summary>
        Public Property DecodeThreshold As Double = 0.35

        ''' <summary>Maximum number of branches run for one sequence.</summary>
        Public Property TopK As Integer = 2

        ''' <summary>Fixed number of gapped-kmer windows fed into the CNN (shorter sequences are zero-padded).</summary>
        Public Property WindowMax As Integer = 64

        ''' <summary>Filters of each convolutional block in the shared trunk.</summary>
        Public Property ConvFilters As Integer() = New Integer() {16}

        ''' <summary>Convolution kernel side length.</summary>
        Public Property KernelSize As Integer = 3

        ''' <summary>Max-pooling window and stride.</summary>
        Public Property PoolSize As Integer = 2

        ''' <summary>Width of the shared embedding layer (trunk output).</summary>
        Public Property EmbeddingSize As Integer = 16

        ''' <summary>Dropout probability applied after the trunk embedding.</summary>
        Public Property Dropout As Double = 0.1

        ''' <summary>Number of CNN epochs.</summary>
        Public Property Epochs As Integer = 5

        ''' <summary>Learning rate of the CNN optimizer.</summary>
        Public Property LearningRate As Double = 0.01

        ''' <summary>Momentum of the CNN optimizer.</summary>
        Public Property Momentum As Double = 0.9

        ''' <summary>Weight update interval of the CNN optimizer.</summary>
        Public Property BatchSize As Integer = 8

        ''' <summary>Optimizer name: adam, sgd or adagrad.</summary>
        Public Property Solver As String = "adam"

        ''' <summary>L2 regularization strength of the CNN optimizer.</summary>
        Public Property L2Decay As Single = 0.001F

        ''' <summary>Constant added to CNN inputs to cancel DataBlock.addImageData's -0.5 shift.</summary>
        Public Property InputShift As Double = 0.5

        ''' <summary>EC level-4 classes observed fewer than this many times are merged into their parent level-3 label.</summary>
        Public Property MinSamplesPerEC As Integer = 2

        ''' <summary>Fraction of samples held out for validation.</summary>
        Public Property ValidationRatio As Double = 0.2

        ''' <summary>Maximum number of enzyme sequences read from the positive FASTA (0 = all).</summary>
        Public Property MaxSamples As Integer = 0

        ''' <summary>Maximum number of negative (non-enzyme) sequences read (0 = all).</summary>
        Public Property MaxNegatives As Integer = 0

        ''' <summary>Random seed used for splitting, sampling and shuffling.</summary>
        Public Property Seed As Integer = 42

        ''' <summary>
        ''' Worker threads for parallel encoding / convolution (0 = auto, uses every visible CPU core).
        ''' </summary>
        Public Property Threads As Integer = 0

        ''' <summary>
        ''' Maximum level-1 training positives per EnzymeClass (0 = all). Kernel based learners do not
        ''' scale to the full dataset, so production runs typically cap this at a few tens of thousands.
        ''' </summary>
        Public Property Level1MaxPerClass As Integer = 0

        ''' <summary>Level-1 subsets larger than this many samples skip the RBF-SVM base learner.</summary>
        Public Property Level1SvmLimit As Integer = 6000

        ''' <summary>Number of CNN training samples encoded per streaming chunk (memory = chunk x image size).</summary>
        Public Property CnnChunkSize As Integer = 16384

        ''' <summary>Maximum number of samples used by end-to-end evaluation (0 = all).</summary>
        Public Property MaxEvalSamples As Integer = 2000

        ''' <summary>
        ''' Number of parallel CNN training replicas (0 = auto, half of the effective thread count).
        ''' Each replica trains its own batch stream; weights are averaged and broadcast every round.
        ''' </summary>
        Public Property CnnParallelWorkers As Integer = 0

        ''' <summary>Samples processed by one CNN replica per synchronization round.</summary>
        Public Property CnnRoundBatch As Integer = 256

        ''' <summary>Resolves the effective worker thread count (0 = all visible cores).</summary>
        Public Function EffectiveThreads() As Integer
            Return If(Threads > 0, Threads, Environment.ProcessorCount)
        End Function

        ''' <summary>Resolves the number of parallel CNN training replicas.</summary>
        Public Function EffectiveCnnWorkers() As Integer
            Dim threads As Integer = EffectiveThreads()
            Dim w As Integer = If(CnnParallelWorkers > 0, CnnParallelWorkers, threads)
            Return Math.Max(1, Math.Min(w, threads))
        End Function

        ''' <summary>Saves hyper-parameters as a simple key=value manifest.</summary>
        Public Sub Save(path As String)
            Dim lines As New List(Of String) From {
                $"countMasks={String.Join(";", CountMasks)}",
                $"masks={String.Join(";", Masks)}",
                $"countPolicy={CInt(CountPolicy)}",
                $"approximateAmbiguous={ApproximateAmbiguous}",
                $"stackFolds={StackFolds}",
                $"useXGBoost={UseXGBoost}",
                $"negativeRatio={NegativeRatio.ToString("R", CultureInfo.InvariantCulture)}",
                $"maxSamplesPerClass={MaxSamplesPerClass}",
                $"softRouting={SoftRouting}",
                $"classThreshold={ClassThreshold.ToString("R", CultureInfo.InvariantCulture)}",
                $"decodeThreshold={DecodeThreshold.ToString("R", CultureInfo.InvariantCulture)}",
                $"topK={TopK}",
                $"windowMax={WindowMax}",
                $"convFilters={String.Join(";", ConvFilters)}",
                $"kernelSize={KernelSize}",
                $"poolSize={PoolSize}",
                $"embeddingSize={EmbeddingSize}",
                $"dropout={Dropout.ToString("R", CultureInfo.InvariantCulture)}",
                $"epochs={Epochs}",
                $"learningRate={LearningRate.ToString("R", CultureInfo.InvariantCulture)}",
                $"momentum={Momentum.ToString("R", CultureInfo.InvariantCulture)}",
                $"batchSize={BatchSize}",
                $"solver={Solver}",
                $"l2Decay={L2Decay.ToString("R", CultureInfo.InvariantCulture)}",
                $"inputShift={InputShift.ToString("R", CultureInfo.InvariantCulture)}",
                $"minSamplesPerEC={MinSamplesPerEC}",
                $"validationRatio={ValidationRatio.ToString("R", CultureInfo.InvariantCulture)}",
                $"maxSamples={MaxSamples}",
                $"maxNegatives={MaxNegatives}",
                $"seed={Seed}",
                $"threads={Threads}",
                $"level1MaxPerClass={Level1MaxPerClass}",
                $"level1SvmLimit={Level1SvmLimit}",
                $"cnnChunkSize={CnnChunkSize}",
                $"maxEvalSamples={MaxEvalSamples}",
                $"cnnParallelWorkers={CnnParallelWorkers}",
                $"cnnRoundBatch={CnnRoundBatch}"
            }

            Call IO.File.WriteAllLines(path, lines)
        End Sub

        ''' <summary>Loads hyper-parameters written by <see cref="Save"/>.</summary>
        Public Shared Function Load(path As String) As ECNumberOptions
            Dim opt As New ECNumberOptions

            For Each line As String In IO.File.ReadAllLines(path)
                Dim eq As Integer = line.IndexOf("="c)

                If eq <= 0 Then Continue For

                Dim key As String = line.Substring(0, eq)
                Dim val As String = line.Substring(eq + 1)

                Select Case key
                    Case "countMasks" : opt.CountMasks = val.Split(";"c)
                    Case "masks" : opt.Masks = val.Split(";"c)
                    Case "countPolicy" : opt.CountPolicy = CType(Integer.Parse(val), UnknownResiduePolicy)
                    Case "approximateAmbiguous" : opt.ApproximateAmbiguous = Boolean.Parse(val)
                    Case "stackFolds" : opt.StackFolds = Integer.Parse(val)
                    Case "useXGBoost" : opt.UseXGBoost = Boolean.Parse(val)
                    Case "negativeRatio" : opt.NegativeRatio = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "maxSamplesPerClass" : opt.MaxSamplesPerClass = Integer.Parse(val)
                    Case "softRouting" : opt.SoftRouting = Boolean.Parse(val)
                    Case "classThreshold" : opt.ClassThreshold = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "decodeThreshold" : opt.DecodeThreshold = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "topK" : opt.TopK = Integer.Parse(val)
                    Case "windowMax" : opt.WindowMax = Integer.Parse(val)
                    Case "convFilters" : opt.ConvFilters = val.Split(";"c).Select(Function(s) Integer.Parse(s)).ToArray
                    Case "kernelSize" : opt.KernelSize = Integer.Parse(val)
                    Case "poolSize" : opt.PoolSize = Integer.Parse(val)
                    Case "embeddingSize" : opt.EmbeddingSize = Integer.Parse(val)
                    Case "dropout" : opt.Dropout = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "epochs" : opt.Epochs = Integer.Parse(val)
                    Case "learningRate" : opt.LearningRate = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "momentum" : opt.Momentum = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "batchSize" : opt.BatchSize = Integer.Parse(val)
                    Case "solver" : opt.Solver = val
                    Case "l2Decay" : opt.L2Decay = Single.Parse(val, CultureInfo.InvariantCulture)
                    Case "inputShift" : opt.InputShift = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "minSamplesPerEC" : opt.MinSamplesPerEC = Integer.Parse(val)
                    Case "validationRatio" : opt.ValidationRatio = Double.Parse(val, CultureInfo.InvariantCulture)
                    Case "maxSamples" : opt.MaxSamples = Integer.Parse(val)
                    Case "maxNegatives" : opt.MaxNegatives = Integer.Parse(val)
                    Case "seed" : opt.Seed = Integer.Parse(val)
                    Case "threads" : opt.Threads = Integer.Parse(val)
                    Case "level1MaxPerClass" : opt.Level1MaxPerClass = Integer.Parse(val)
                    Case "level1SvmLimit" : opt.Level1SvmLimit = Integer.Parse(val)
                    Case "cnnChunkSize" : opt.CnnChunkSize = Integer.Parse(val)
                    Case "maxEvalSamples" : opt.MaxEvalSamples = Integer.Parse(val)
                    Case "cnnParallelWorkers" : opt.CnnParallelWorkers = Integer.Parse(val)
                    Case "cnnRoundBatch" : opt.CnnRoundBatch = Integer.Parse(val)
                End Select
            Next

            Return opt
        End Function
    End Class

End Namespace

#End Region
