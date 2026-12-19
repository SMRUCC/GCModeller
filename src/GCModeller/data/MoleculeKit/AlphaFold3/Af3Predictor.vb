Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Features
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.IO
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Model
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Output
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Parameters
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Runtime

''' <summary>
''' Entry points for AlphaFold3-based protein structure prediction.
''' </summary>
Public Module Af3Predictor

    ''' <summary>
    ''' Predict a single-chain protein structure from a standard 20-letter amino-acid sequence.
    ''' </summary>
    Public Function Predict(sequence As String,
                            Optional options As Af3Options = Nothing) As Af3Result
        Return Predict(New Af3Sequence(sequence), options)
    End Function

    ''' <summary>
    ''' Read the first sequence from a FASTA file and predict its structure.
    ''' </summary>
    Public Function PredictFasta(fastaFile As String,
                                 Optional options As Af3Options = Nothing) As Af3Result
        Return Predict(Af3Sequence.FromFasta(fastaFile), options)
    End Function

    ''' <summary>
    ''' Predict a single-chain protein structure using the AlphaFold3 inference pipeline.
    ''' </summary>
    Public Function Predict(sequence As Af3Sequence,
                            Optional options As Af3Options = Nothing) As Af3Result
        If sequence Is Nothing Then Throw New ArgumentNullException(NameOf(sequence))
        Dim opt As Af3Options = If(options, New Af3Options()).Clone()
        ValidateOptions(opt)

        Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()

        Dim weightPath As String = If(String.IsNullOrEmpty(opt.WeightsPath), opt.ModelDirectory, opt.WeightsPath)
        Dim paramStore As Af3ParamStore = Af3WeightsReader.Read(weightPath)
        Dim weights As New Af3Weights(paramStore)
        Dim features As Af3Features = Af3FeatureBuilder.Build(sequence, opt)
        Dim model As New Af3Model(weights, features, opt)
        Dim usedGpu As Boolean = False
        Dim gpuError As String = Nothing
        Dim output As Af3ModelOutput

        If opt.UseGpu AndAlso Not opt.UseCpu Then
            usedGpu = Af3CudaRuntime.TryEnable()
            If Not usedGpu Then gpuError = Af3CudaRuntime.LastError
        End If

        Try
            output = model.Run()
        Finally
            If usedGpu Then Af3CudaRuntime.Disable()
        End Try

        Dim samples(output.Samples.Length - 1) As Af3Sample
        For i As Integer = 0 To output.Samples.Length - 1
            Dim pred As Af3SamplePrediction = output.Samples(i)
            Dim title As String = If(String.IsNullOrEmpty(opt.Title), sequence.Title, opt.Title)
            Dim mol = Af3PdbBuilder.BuildModel(features, pred.TokenAtomCoordinates, pred.PredictedLddt,
                                               "AF3", opt.ChainId)
            Dim pdb = Af3PdbBuilder.BuildPdb(mol, title)
            samples(i) = New Af3Sample With {
                .Sequence = sequence,
                .Model = mol,
                .Pdb = pdb,
                .TokenAtomCoordinates = pred.TokenAtomCoordinates,
                .PredictedLddt = pred.PredictedLddt,
                .UsedGpu = usedGpu
            }
        Next

        clock.Stop()
        For Each s As Af3Sample In samples
            s.ElapsedSeconds = clock.Elapsed.TotalSeconds
        Next

        Return New Af3Result With {
            .Sequence = sequence,
            .Options = opt,
            .Samples = samples,
            .ElapsedSeconds = clock.Elapsed.TotalSeconds,
            .UsedGpu = usedGpu,
            .GpuError = gpuError
        }
    End Function

    Private Sub ValidateOptions(options As Af3Options)
        If String.IsNullOrEmpty(options.WeightsPath) AndAlso String.IsNullOrEmpty(options.ModelDirectory) Then
            Throw New InvalidOperationException("Af3Options.WeightsPath or ModelDirectory must be specified")
        End If
        If options.NumRecycles < 0 Then Throw New ArgumentOutOfRangeException(NameOf(options.NumRecycles))
        If options.NumSamples < 1 Then Throw New ArgumentOutOfRangeException(NameOf(options.NumSamples))
        If options.DiffusionSteps < 1 Then Throw New ArgumentOutOfRangeException(NameOf(options.DiffusionSteps))
        If options.MaxTokens < 1 Then Throw New ArgumentOutOfRangeException(NameOf(options.MaxTokens))
        If Not String.IsNullOrWhiteSpace(options.CcdResourcePath) AndAlso
           Not System.IO.File.Exists(options.CcdResourcePath) Then
            Throw New System.IO.FileNotFoundException(
                $"CCD resource file not found: '{options.CcdResourcePath}'", options.CcdResourcePath)
        End If
    End Sub

End Module
