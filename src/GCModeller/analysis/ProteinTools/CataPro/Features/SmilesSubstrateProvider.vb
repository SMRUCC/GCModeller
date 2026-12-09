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
    ''' 用 SMILES Transformer 指纹作为 MolT5 的本地替代：
    ''' 官方 1024 维指纹的 mean/max/first 三个 256 维块拼成 768 维。
    ''' </summary>
    Public Class SmilesTransformerSubstrateProvider : Implements IFeatureProvider(Of String)

        Private ReadOnly extractor As SmilesTransformerFingerprint

        ''' <summary>尝试加载官方 trfm 权重；失败时抛出异常，由调用方决定是否回退。</summary>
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

        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 768
            End Get
        End Property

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

        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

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
    ''' 无外部权重时的确定性回退：SMILES token / Morgan 秩的哈希特征 + 分子图描述子，输出 768 维。
    ''' </summary>
    Public Class HashedSmilesSubstrateProvider : Implements IFeatureProvider(Of String)

        Private Const Buckets As Integer = 736
        Private Const FeatureCount As Integer = 768

        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return FeatureCount
            End Get
        End Property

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

        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return encodeOne(value)
        End Function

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

        Private Shared Function hashIndex(text As String) As Integer
            Dim hash As ULong = 2166136261UL

            For Each ch As Char In text
                hash = ((hash Xor CULng(AscW(ch))) * 16777619UL) And &HFFFFFFFFUL
            Next

            Return CInt(hash Mod CULng(Buckets))
        End Function

    End Class

End Namespace
