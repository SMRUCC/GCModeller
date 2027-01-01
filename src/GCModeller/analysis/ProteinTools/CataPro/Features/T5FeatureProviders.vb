Imports Microsoft.VisualBasic.MachineLearning.Features
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports SMRUCC.genomics.Model.ProteinLanguage.T5

Namespace Features

    ''' <summary>
    ''' Base implementation of a T5 encoder feature provider that mean-pools non-padding, non-EOS token states from the model <c>last_hidden_state</c>.
    ''' </summary>
    Public MustInherit Class T5FeatureProviderBase
        Implements IFeatureProvider(Of String)

        ''' <summary>
        ''' The loaded T5 trainer holding the model and tokenizer.
        ''' </summary>
        Protected ReadOnly Trainer As T5Trainer
        ''' <summary>
        ''' The expected output hidden dimension of the T5 encoder.
        ''' </summary>
        Private ReadOnly outputDimension As Integer

        ''' <summary>
        ''' Loads the T5 model for the specified sequence kind and verifies that its hidden dimension matches the expected CataPro feature dimension.
        ''' </summary>
        ''' <param name="modelDirectory">Directory containing the T5 model files.</param>
        ''' <param name="kind">The sequence kind (protein or SMILES) used to load the matching tokenizer.</param>
        ''' <param name="expectedDimension">The expected encoder hidden size, 1024 for ProtT5 or 768 for MolT5.</param>
        ''' <exception cref="InvalidOperationException">Thrown when the loaded model hidden size differs from <paramref name="expectedDimension"/>.</exception>
        Protected Sub New(modelDirectory As String, kind As T5SequenceKind, expectedDimension As Integer)
            Trainer = T5Trainer.LoadModel(modelDirectory, kind)
            outputDimension = expectedDimension

            If Trainer.Model.Config.DModel <> expectedDimension Then
                Throw New InvalidOperationException(
                    $"T5 模型宽度 {Trainer.Model.Config.DModel} 与 CataPro 要求的 {expectedDimension} 维不一致")
            End If
        End Sub

        ''' <summary>
        ''' Gets the output feature dimension of the provider.
        ''' </summary>
        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return outputDimension
            End Get
        End Property

        ''' <summary>
        ''' Encodes a batch of text sequences into a matrix of mean-pooled T5 token embeddings.
        ''' </summary>
        ''' <param name="values">The protein sequences or SMILES strings to encode.</param>
        ''' <returns>A two-dimensional matrix with one row per input value and <see cref="Dimension"/> columns.</returns>
        Public Function EncodeBatch(values As IEnumerable(Of String)) As Double(,) Implements IFeatureProvider(Of String).EncodeBatch
            Dim list As List(Of String) = values.ToList()
            Dim result(list.Count - 1, outputDimension - 1) As Double
            Dim vocabulary As T5Vocabulary = Trainer.Vocabulary
            Dim seqLen As Integer = Trainer.Model.Config.SeqLen

            For i As Integer = 0 To list.Count - 1
                Dim tokenized As T5TokenizedText = tokenize(list(i))
                Dim ids(0, seqLen - 1) As Integer
                Dim mask(0, seqLen - 1) As Boolean

                For t As Integer = 0 To seqLen - 1
                    ids(0, t) = tokenized.Ids(t)
                    mask(0, t) = tokenized.Mask(t)
                Next

                Dim encoded As Tensor = T5MixedPrecisionEncoder.Encode(Trainer.Model, ids, mask)
                Dim count As Integer = 0

                For t As Integer = 0 To seqLen - 1
                    If Not mask(0, t) Then Continue For
                    If ids(0, t) = vocabulary.EosId OrElse ids(0, t) = vocabulary.PadId Then Continue For

                    For d As Integer = 0 To outputDimension - 1
                        result(i, d) += encoded.Data(t * outputDimension + d)
                    Next
                    count += 1
                Next

                If count = 0 Then count = 1

                For d As Integer = 0 To outputDimension - 1
                    result(i, d) /= count
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Encodes a single text sequence into a mean-pooled T5 feature vector.
        ''' </summary>
        ''' <param name="value">The protein sequence or SMILES string to encode.</param>
        ''' <returns>The feature vector of length <see cref="Dimension"/>.</returns>
        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

        ''' <summary>
        ''' Tokenizes a single input string using the tokenizer appropriate for the concrete provider.
        ''' </summary>
        ''' <param name="text">The protein sequence or SMILES string to tokenize.</param>
        ''' <returns>The tokenized sequence identifiers and attention mask.</returns>
        Protected MustOverride Function tokenize(text As String) As T5TokenizedText

    End Class

    ''' <summary>
    ''' CataPro adapter for the reimplemented ProtT5 model, producing 1024-dimensional protein features.
    ''' </summary>
    Public Class ProteinT5FeatureProvider : Inherits T5FeatureProviderBase

        ''' <summary>
        ''' Initializes a new ProtT5 feature provider from a model directory.
        ''' </summary>
        ''' <param name="modelDirectory">Directory containing the ProtT5 model files.</param>
        Public Sub New(modelDirectory As String)
            MyBase.New(modelDirectory, T5SequenceKind.Protein, 1024)
        End Sub

        ''' <summary>
        ''' Tokenizes a protein sequence using the T5 protein tokenizer.
        ''' </summary>
        ''' <param name="text">The protein amino acid sequence to tokenize.</param>
        ''' <returns>The tokenized protein sequence.</returns>
        Protected Overrides Function tokenize(text As String) As T5TokenizedText
            Return Trainer.Tokenizer.EncodeProtein(text)
        End Function

    End Class

    ''' <summary>
    ''' CataPro adapter for the reimplemented MolT5 model, producing 768-dimensional SMILES features.
    ''' </summary>
    Public Class SmilesT5FeatureProvider : Inherits T5FeatureProviderBase

        ''' <summary>
        ''' Initializes a new MolT5 feature provider from a model directory.
        ''' </summary>
        ''' <param name="modelDirectory">Directory containing the MolT5 model files.</param>
        Public Sub New(modelDirectory As String)
            MyBase.New(modelDirectory, T5SequenceKind.Smiles, 768)
        End Sub

        ''' <summary>
        ''' Tokenizes a SMILES string using the T5 SMILES tokenizer.
        ''' </summary>
        ''' <param name="text">The SMILES string to tokenize.</param>
        ''' <returns>The tokenized SMILES sequence.</returns>
        Protected Overrides Function tokenize(text As String) As T5TokenizedText
            Return Trainer.Tokenizer.EncodeSmiles(text)
        End Function

    End Class

End Namespace
