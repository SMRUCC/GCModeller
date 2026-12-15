Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Transformer
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT
Imports SMRUCC.genomics.Molecule.SMILES.DeepLearning.Corpus
Imports SMRUCC.genomics.Molecule.SMILES.DeepLearning.Features
Imports SMRUCC.genomics.Molecule.SMILES
Imports SMRUCC.genomics.Molecule.SMILES.Graph
Imports SMRUCC.genomics.Molecule.SMILES.SmilesSyntax
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace Features

    ''' <summary>
    ''' A local fallback for the MolT5 encoder that uses a SMILES Transformer fingerprint instead.
    ''' </summary>
    ''' <remarks>
    ''' The official 1024-dimensional fingerprint is composed of three 256-dimensional blocks (mean, max, and first) so that the resulting feature vector has 768 dimensions.
    ''' </remarks>
    Public Class SmilesTransformerSubstrateProvider : Implements IFeatureProvider(Of String)

        ''' <summary>
        ''' The SMILES Transformer fingerprint extractor.
        ''' </summary>
        Private ReadOnly extractor As SmilesTransformerFingerprint

        ''' <summary>
        ''' Attempts to load the official SMILES Transformer weights and vocabulary from disk.
        ''' </summary>
        ''' <param name="modelPath">Path to the SMILES Transformer weight file.</param>
        ''' <param name="vocabPath">Path to the SMILES vocabulary pickle file.</param>
        ''' <param name="seqLen">Maximum sequence length used by the transformer; defaults to 220.</param>
        ''' <exception cref="FileNotFoundException">Thrown when <paramref name="modelPath"/> or <paramref name="vocabPath"/> does not exist.</exception>
        ''' <remarks>Failure during model construction is thrown to the caller, which decides whether to fall back to another provider.</remarks>
        Public Sub New(modelPath As String, vocabPath As String, Optional seqLen As Integer = 220)
            If Not File.Exists(modelPath) Then Throw New FileNotFoundException("SMILES transformer 权重不存在", modelPath)
            If Not File.Exists(vocabPath) Then Throw New FileNotFoundException("SMILES 词表不存在", vocabPath)

            Dim tensors As Dictionary(Of String, Tensor) = PtLegacyFile.LoadStateDict(modelPath).AsTensors()
            Dim vocab As WordVocab = VocabPickleReader.Load(vocabPath)
            Dim hidden As Integer = tensors("embed.weight").Shape(1)
            Dim layers As Integer = countLayers(tensors)
            Dim dff As Integer = tensors("trfm.encoder.layers.0.linear1.weight").Shape(0)
            Dim model As New SequenceTransformer(tensors("embed.weight").Shape(0), hidden, layers, 4, dff, seqLen, 0.1, False, 42)

            Call TransformerStateDict.Apply(model, tensors, strict:=False)
            extractor = New SmilesTransformerFingerprint(model, vocab, seqLen)
        End Sub

        ''' <summary>
        ''' Gets the output feature dimension (768).
        ''' </summary>
        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 768
            End Get
        End Property

        ''' <summary>
        ''' Encodes a batch of SMILES strings into a matrix of 768-dimensional SMILES Transformer features.
        ''' </summary>
        ''' <param name="values">The SMILES strings to encode.</param>
        ''' <returns>A two-dimensional matrix with one row per input SMILES string and 768 columns.</returns>
        ''' <exception cref="InvalidOperationException">Thrown when the extracted fingerprint dimensions cannot be compressed to 768.</exception>
        Public Function EncodeBatch(values As IEnumerable(Of String)) As Double(,) Implements IFeatureProvider(Of String).EncodeBatch
            Dim list As List(Of String) = values.ToList()
            Dim result(list.Count - 1, Dimension - 1) As Double

            If list.Count = 0 Then Return result

            Dim raw As Double(,) = extractor.Encode(list, batchSize:=64).Matrix
            Dim block As Integer = raw.GetLength(1) \ 4

            If block * 3 <> Dimension Then
                Throw New InvalidOperationException($"SMILES transformer 指纹维度 {raw.GetLength(1)} 无法压缩为 {Dimension} 维")
            End If

            For i As Integer = 0 To list.Count - 1
                For b As Integer = 0 To 2
                    For j As Integer = 0 To block - 1
                        result(i, b * block + j) = raw(i, b * block + j)
                    Next
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Encodes a single SMILES string into a 768-dimensional feature vector.
        ''' </summary>
        ''' <param name="value">The SMILES string to encode.</param>
        ''' <returns>The 768-dimensional feature vector.</returns>
        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

        ''' <summary>
        ''' Counts the number of transformer encoder layers present in the loaded state dictionary.
        ''' </summary>
        ''' <param name="tensors">The state dictionary of the SMILES Transformer model.</param>
        ''' <returns>The number of encoder layers, or zero when no layer keys are found.</returns>
        Private Shared Function countLayers(tensors As Dictionary(Of String, Tensor)) As Integer
            Dim maxLayer As Integer = -1

            For Each key As String In tensors.Keys
                If Not key.StartsWith("trfm.encoder.layers.") Then Continue For

                Dim parts As String() = key.Split("."c)
                Dim index As Integer

                If parts.Length > 3 AndAlso Integer.TryParse(parts(3), index) Then
                    maxLayer = System.Math.Max(maxLayer, index)
                End If
            Next

            Return maxLayer + 1
        End Function

    End Class

    ''' <summary>
    ''' A deterministic fallback used when no external MolT5 weights are available; it combines hashed SMILES tokens and Morgan ranks with molecular graph descriptors to produce a 768-dimensional normalized vector.
    ''' </summary>
    Public Class HashedSmilesSubstrateProvider : Implements IFeatureProvider(Of String)

        ''' <summary>
        ''' The number of hash buckets used for hashed token and Morgan rank features.
        ''' </summary>
        Private Const Buckets As Integer = 736
        ''' <summary>
        ''' The total output feature dimension of the hashed fallback provider.
        ''' </summary>
        Private Const FeatureCount As Integer = 768

        ''' <summary>
        ''' Gets the output feature dimension (768).
        ''' </summary>
        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return FeatureCount
            End Get
        End Property

        ''' <summary>
        ''' Encodes a batch of SMILES strings into a matrix of 768-dimensional hashed features.
        ''' </summary>
        ''' <param name="values">The SMILES strings to encode.</param>
        ''' <returns>A two-dimensional matrix with one row per input SMILES string and 768 columns.</returns>
        Public Function EncodeBatch(values As IEnumerable(Of String)) As Double(,) Implements IFeatureProvider(Of String).EncodeBatch
            Dim list As List(Of String) = values.ToList()
            Dim result(list.Count - 1, FeatureCount - 1) As Double

            For i As Integer = 0 To list.Count - 1
                Dim vector As Double() = encodeOne(list(i))
                For j As Integer = 0 To vector.Length - 1
                    result(i, j) = vector(j)
                Next
            Next

            Return result
        End Function

        ''' <summary>
        ''' Encodes a single SMILES string into a 768-dimensional hashed feature vector.
        ''' </summary>
        ''' <param name="value">The SMILES string to encode.</param>
        ''' <returns>The 768-dimensional L2-normalized feature vector.</returns>
        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return encodeOne(value)
        End Function

        ''' <summary>
        ''' Computes the deterministic hashed feature vector for one SMILES string.
        ''' </summary>
        ''' <param name="smiles">The SMILES string to encode.</param>
        ''' <returns>The 768-dimensional L2-normalized feature vector, with a sentinel value in the final dimension when parsing fails.</returns>
        Private Shared Function encodeOne(smiles As String) As Double()
            Dim vector As Double() = New Double(FeatureCount - 1) {}
            Dim graph As MoleculeGraph = Nothing

            If MoleculeIO.TryParse(smiles, graph) Then
                For Each rank As String In graph.MorganRanks()
                    vector(hashIndex(rank)) += 1.0
                Next

                vector(FeatureCount - 4) = graph.AtomCount
                vector(FeatureCount - 3) = graph.BondCount
                vector(FeatureCount - 2) = graph.Rings().Count
                vector(FeatureCount - 1) = graph.MolecularFormula().Length
            Else
                vector(FeatureCount - 1) = -1.0
            End If

            Dim tokens As String() = SmilesTokenizer.Split(smiles)

            For i As Integer = 0 To tokens.Length - 1
                vector(hashIndex(tokens(i))) += 1.0

                If i < tokens.Length - 1 Then
                    vector(hashIndex(tokens(i) & tokens(i + 1))) += 0.5
                End If
            Next

            Dim norm As Double = 0

            For Each value As Double In vector
                norm += value * value
            Next

            norm = System.Math.Sqrt(norm)

            If norm > 0 Then
                For i As Integer = 0 To vector.Length - 1
                    vector(i) /= norm
                Next
            End If

            Return vector
        End Function

        ''' <summary>
        ''' Computes an FNV-1a hash bucket index in the range [0, <see cref="Buckets"/>) for a token string.
        ''' </summary>
        ''' <param name="text">The token or feature string to hash.</param>
        ''' <returns>A zero-based bucket index.</returns>
        Private Shared Function hashIndex(text As String) As Integer
            Dim hash As ULong = 2166136261UL

            For Each ch As Char In text
                hash = ((hash Xor CULng(AscW(ch))) * 16777619UL) And &HFFFFFFFFUL
            Next

            Return CInt(hash Mod CULng(Buckets))
        End Function

    End Class

End Namespace
