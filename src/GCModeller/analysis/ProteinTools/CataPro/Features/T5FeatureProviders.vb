Imports SMRUCC.genomics.Analysis.Embedding.T5
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace Features

    ''' <summary>T5 编码器特征提供器的公共实现：last_hidden_state 的非 pad token 均值池化。</summary>
    Public MustInherit Class T5FeatureProviderBase
        Implements IFeatureProvider(Of String)

        Protected ReadOnly Trainer As T5Trainer
        Private ReadOnly outputDimension As Integer

        Protected Sub New(modelDirectory As String, kind As T5SequenceKind, expectedDimension As Integer)
            Trainer = T5Trainer.LoadModel(modelDirectory, kind)
            outputDimension = expectedDimension

            If Trainer.Model.Config.DModel <> expectedDimension Then
                Throw New InvalidOperationException(
                    $"T5 模型宽度 {Trainer.Model.Config.DModel} 与 CataPro 要求的 {expectedDimension} 维不一致")
            End If
        End Sub

        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return outputDimension
            End Get
        End Property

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

                Dim encoded As Tensor = Trainer.Model.Encode(ids, mask)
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

        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

        Protected MustOverride Function tokenize(text As String) As T5TokenizedText

    End Class

    ''' <summary>ProtT5 复现模型的 CataPro 适配器（1024 维）。</summary>
    Public Class ProteinT5FeatureProvider : Inherits T5FeatureProviderBase

        Public Sub New(modelDirectory As String)
            MyBase.New(modelDirectory, T5SequenceKind.Protein, 1024)
        End Sub

        Protected Overrides Function tokenize(text As String) As T5TokenizedText
            Return Trainer.Tokenizer.EncodeProtein(text)
        End Function

    End Class

    ''' <summary>MolT5 复现模型的 CataPro 适配器（768 维）。</summary>
    Public Class SmilesT5FeatureProvider : Inherits T5FeatureProviderBase

        Public Sub New(modelDirectory As String)
            MyBase.New(modelDirectory, T5SequenceKind.Smiles, 768)
        End Sub

        Protected Overrides Function tokenize(text As String) As T5TokenizedText
            Return Trainer.Tokenizer.EncodeSmiles(text)
        End Function

    End Class

End Namespace
