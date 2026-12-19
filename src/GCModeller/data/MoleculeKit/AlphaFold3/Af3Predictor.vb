''' <summary>
''' Entry points for AlphaFold3-based protein structure prediction.
''' </summary>
''' <remarks>
''' First implementation stage: public API skeleton. The inference pipeline is added incrementally
''' by the IO/Features/Model/Runtime modules of this project.
''' </remarks>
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

        Throw New NotImplementedException(
            "AlphaFold3 inference pipeline is not yet wired: weight reader, feature builder, model and CUDA backend are being ported step by step.")
    End Function

    Private Sub ValidateOptions(options As Af3Options)
        If String.IsNullOrEmpty(options.WeightsPath) AndAlso String.IsNullOrEmpty(options.ModelDirectory) Then
            Throw New InvalidOperationException("Af3Options.WeightsPath or ModelDirectory must be specified")
        End If
        If options.NumRecycles < 0 Then Throw New ArgumentOutOfRangeException(NameOf(options.NumRecycles))
        If options.NumSamples < 1 Then Throw New ArgumentOutOfRangeException(NameOf(options.NumSamples))
        If options.DiffusionSteps < 1 Then Throw New ArgumentOutOfRangeException(NameOf(options.DiffusionSteps))
        If options.MaxTokens < 1 Then Throw New ArgumentOutOfRangeException(NameOf(options.MaxTokens))
    End Sub

End Module
