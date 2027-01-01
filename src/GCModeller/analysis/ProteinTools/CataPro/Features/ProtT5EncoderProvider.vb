Imports System.IO
Imports Microsoft.VisualBasic.Data.NLP.ChineseTokenizer.SentencePiece
Imports Microsoft.VisualBasic.MachineLearning.Features
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Transformer.T5
Imports SMRUCC.genomics.Model.ProteinLanguage.T5

Namespace Features

    ''' <summary>
    ''' ProtT5-XL encoder feature provider that mean-pools the token states of the sequence <c>last_hidden_state</c> (excluding the EOS token) into a 1024-dimensional vector.
    ''' </summary>
    Public Class ProtT5EncoderProvider
        Implements IFeatureProvider(Of String)

        ''' <summary>
        ''' The loaded ProtT5 model used for protein sequence encoding.
        ''' </summary>
        Private ReadOnly model As T5Model
        ''' <summary>
        ''' The SentencePiece tokenizer used to convert protein sequences into token identifiers.
        ''' </summary>
        Private ReadOnly tokenizer As SentencePieceModel

        ''' <summary>
        ''' Initializes a new ProtT5 encoder provider by loading the model configuration, SentencePiece tokenizer, and PyTorch encoder checkpoint from a directory.
        ''' </summary>
        ''' <param name="modelDirectory">Directory containing <c>config.json</c>, <c>pytorch_model.bin</c>, and <c>spiece.model</c>.</param>
        ''' <exception cref="DirectoryNotFoundException">Thrown when <paramref name="modelDirectory"/> does not exist.</exception>
        ''' <exception cref="FileNotFoundException">Thrown when <c>pytorch_model.bin</c> is missing.</exception>
        Public Sub New(modelDirectory As String)
            If Not Directory.Exists(modelDirectory) Then
                Throw New DirectoryNotFoundException("ProtT5 模型目录不存在：" & modelDirectory)
            Else
                Call $"start to load prot T5 model from {modelDirectory} ({StringFormats.Lanudry(modelDirectory.DirectoryTotalSize)})".debug
            End If

            Dim configFile As String = Path.Combine(modelDirectory, "config.json")
            Dim weightFile As String = Path.Combine(modelDirectory, "pytorch_model.bin")
            Dim spieceFile As String = Path.Combine(modelDirectory, "spiece.model")

            If Not File.Exists(weightFile) Then
                Throw New FileNotFoundException("缺少 pytorch_model.bin", weightFile)
            End If

            Dim config As T5Config = T5Config.FromJson(configFile, encoderOnly:=True)

            model = New T5Model(config, 42)
            tokenizer = SentencePieceModel.Load(spieceFile)

            Dim state = PtFile.LoadStateDict(weightFile)

            T5Checkpoint.LoadEncoder(model, state.AsTensors(), strict:=True)
        End Sub

        ''' <summary>
        ''' Gets the output feature dimension of the ProtT5 encoder (1024).
        ''' </summary>
        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 1024
            End Get
        End Property

        ''' <summary>
        ''' Encodes a batch of protein amino acid sequences into a matrix of 1024-dimensional ProtT5 features.
        ''' </summary>
        ''' <param name="values">The protein sequences to encode.</param>
        ''' <returns>A two-dimensional matrix with one row per input sequence and 1024 columns.</returns>
        Public Function EncodeBatch(values As IEnumerable(Of String)) As Double(,) Implements IFeatureProvider(Of String).EncodeBatch
            Dim list As List(Of String) = values.ToList()
            Dim result(list.Count - 1, Dimension - 1) As Double

            For i As Integer = 0 To list.Count - 1
                Dim tokens = tokenizer.EncodeProtein(list(i))
                Dim encoded = encode(tokens)

                Call copyMean(encoded, result, i)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Encodes a single protein sequence into a 1024-dimensional ProtT5 feature vector.
        ''' </summary>
        ''' <param name="value">The protein amino acid sequence to encode.</param>
        ''' <returns>The 1024-dimensional feature vector.</returns>
        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

        ''' <summary>
        ''' Runs the ProtT5 encoder on the tokenized protein sequence and returns the hidden states.
        ''' </summary>
        ''' <param name="tokens">The tokenized protein sequence.</param>
        ''' <returns>The encoder output tensor for a single sequence.</returns>
        Private Function encode(tokens As T5TokenIds) As Tensor
            Dim seqLen As Integer = System.Math.Max(tokens.Length, 1)
            Dim ids(0, seqLen - 1) As Integer
            Dim mask(0, seqLen - 1) As Boolean

            For t As Integer = 0 To tokens.Length - 1
                ids(0, t) = tokens.Ids(t)
                mask(0, t) = True
            Next

            Return T5MixedPrecisionEncoder.Encode(model, ids, mask)
        End Function

        ''' <summary>
        ''' Mean-pools the encoder hidden states, excluding the trailing EOS token, into one row of the target matrix.
        ''' </summary>
        ''' <param name="encoded">The encoder output tensor with shape (batch, sequence, dimension).</param>
        ''' <param name="target">The destination feature matrix.</param>
        ''' <param name="row">The destination row index.</param>
        Private Shared Sub copyMean(encoded As Tensor, target As Double(,), row As Integer)
            Dim seqLen As Integer = encoded.Shape(1)
            Dim count As Integer = System.Math.Max(seqLen - 1, 1)
            Dim src = encoded.Data

            For t As Integer = 0 To count - 1
                Dim offset As Integer = t * encoded.Shape(2)

                For d As Integer = 0 To encoded.Shape(2) - 1
                    target(row, d) += src(offset + d)
                Next
            Next

            For d As Integer = 0 To encoded.Shape(2) - 1
                target(row, d) /= count
            Next
        End Sub

    End Class

End Namespace
