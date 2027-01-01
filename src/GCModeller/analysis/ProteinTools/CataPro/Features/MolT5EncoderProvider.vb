Imports System.IO
Imports Microsoft.VisualBasic.Data.NLP.ChineseTokenizer.SentencePiece
Imports Microsoft.VisualBasic.MachineLearning.Features
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Transformer.T5
Imports SMRUCC.genomics.Model.ProteinLanguage.T5

Namespace Features

    ''' <summary>
    ''' MolT5 encoder feature provider that mean-pools the token states of the SMILES <c>last_hidden_state</c> (excluding the EOS token) into a 768-dimensional vector.
    ''' </summary>
    Public Class MolT5EncoderProvider
        Implements IFeatureProvider(Of String)

        ''' <summary>
        ''' The loaded MolT5 model used for SMILES encoding.
        ''' </summary>
        Private ReadOnly model As T5Model
        ''' <summary>
        ''' The MolT5 tokenizer used to convert SMILES strings into token identifiers.
        ''' </summary>
        Private ReadOnly tokenizer As MolT5Tokenizer

        ''' <summary>
        ''' Initializes a new MolT5 encoder provider by loading the model configuration, tokenizer, and PyTorch encoder checkpoint from a directory.
        ''' </summary>
        ''' <param name="modelDirectory">Directory containing <c>config.json</c>, <c>pytorch_model.bin</c>, and <c>tokenizer.json</c>.</param>
        ''' <exception cref="DirectoryNotFoundException">Thrown when <paramref name="modelDirectory"/> does not exist.</exception>
        ''' <exception cref="FileNotFoundException">Thrown when <c>pytorch_model.bin</c> is missing.</exception>
        Public Sub New(modelDirectory As String)
            If Not Directory.Exists(modelDirectory) Then
                Throw New DirectoryNotFoundException("MolT5 模型目录不存在：" & modelDirectory)
            Else
                Call $"start to load smiles molT5 model from {modelDirectory} ({StringFormats.Lanudry(modelDirectory.DirectoryTotalSize)})".debug
            End If

            Dim configFile As String = Path.Combine(modelDirectory, "config.json")
            Dim weightFile As String = Path.Combine(modelDirectory, "pytorch_model.bin")

            If Not File.Exists(weightFile) Then
                Throw New FileNotFoundException("缺少 pytorch_model.bin", weightFile)
            End If

            Dim config As T5Config = T5Config.FromJson(configFile, encoderOnly:=True)

            model = New T5Model(config, 42)
            tokenizer = New MolT5Tokenizer(modelDirectory)

            Dim state = PtFile.LoadStateDict(weightFile)

            T5Checkpoint.LoadEncoder(model, state.AsTensors(), strict:=True)
        End Sub

        ''' <summary>
        ''' Gets the output feature dimension of the MolT5 encoder (768).
        ''' </summary>
        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 768
            End Get
        End Property

        ''' <summary>
        ''' Encodes a batch of SMILES strings into a matrix of 768-dimensional MolT5 features.
        ''' </summary>
        ''' <param name="values">The SMILES strings to encode.</param>
        ''' <returns>A two-dimensional matrix with one row per input SMILES string and 768 columns.</returns>
        Public Function EncodeBatch(values As IEnumerable(Of String)) As Double(,) Implements IFeatureProvider(Of String).EncodeBatch
            Dim list As List(Of String) = values.ToList()
            Dim result(list.Count - 1, Dimension - 1) As Double

            For i As Integer = 0 To list.Count - 1
                Dim tokens = tokenizer.Encode(list(i))
                Dim encoded = encode(tokens)

                Call copyMean(encoded, result, i)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Encodes a single SMILES string into a 768-dimensional MolT5 feature vector.
        ''' </summary>
        ''' <param name="value">The SMILES string to encode.</param>
        ''' <returns>The 768-dimensional feature vector.</returns>
        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

        ''' <summary>
        ''' Runs the MolT5 encoder on the tokenized SMILES input and returns the hidden states.
        ''' </summary>
        ''' <param name="tokens">The tokenized SMILES input.</param>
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
