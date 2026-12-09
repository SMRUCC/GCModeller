Imports System.IO
Imports Microsoft.VisualBasic.Data.NLP.ChineseTokenizer.SentencePiece
Imports Microsoft.VisualBasic.MachineLearning.Features
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Transformer.T5

Namespace Features

    ''' <summary>
    ''' ProtT5-XL 编码器特征：last_hidden_state 去掉 EOS 后的均值池化（1024 维）。
    ''' </summary>
    Public Class ProtT5EncoderProvider
        Implements IFeatureProvider(Of String)

        Private ReadOnly model As T5Model
        Private ReadOnly tokenizer As SentencePieceModel

        Public Sub New(modelDirectory As String)
            If Not Directory.Exists(modelDirectory) Then
                Throw New DirectoryNotFoundException("ProtT5 模型目录不存在：" & modelDirectory)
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

        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 1024
            End Get
        End Property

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

        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

        Private Function encode(tokens As T5TokenIds) As Tensor
            Dim seqLen As Integer = System.Math.Max(tokens.Length, 1)
            Dim ids(0, seqLen - 1) As Integer
            Dim mask(0, seqLen - 1) As Boolean

            For t As Integer = 0 To tokens.Length - 1
                ids(0, t) = tokens.Ids(t)
                mask(0, t) = True
            Next

            Return model.Encode(ids, mask)
        End Function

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
