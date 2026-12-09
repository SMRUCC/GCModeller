Imports System.IO
Imports Microsoft.VisualBasic.MachineLearning.PyTorch.PT
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.Transformer.T5

Namespace T5

    ''' <summary>从零训练 T5 编码器-解码器，并负责 config/vocab/state_dict 的落盘与加载。</summary>
    Public Class T5Trainer

        Public Property Model As T5Model
        Public Property Vocabulary As T5Vocabulary
        Public Property Tokenizer As T5Tokenizer
        Public Property Kind As T5SequenceKind

        Public Sub New(model As T5Model, vocabulary As T5Vocabulary, kind As T5SequenceKind)
            Me.Model = model
            Me.Vocabulary = vocabulary
            Me.Kind = kind
            Tokenizer = New T5Tokenizer(vocabulary, model.Config.SeqLen)
        End Sub

        Public Function CreateExamples(texts As IEnumerable(Of String), random As Random) As List(Of T5Example)
            Dim result As New List(Of T5Example)

            For Each text As String In texts
                Dim tokenized As T5TokenizedText = If(Kind = T5SequenceKind.Protein,
                                                      Tokenizer.EncodeProtein(text),
                                                      Tokenizer.EncodeSmiles(text))
                result.Add(T5SpanCorruption.Corrupt(tokenized, Vocabulary, Model.Config.SeqLen, random))
            Next

            Return result
        End Function

        Public Function Train(examples As IList(Of T5Example), Optional epochs As Integer = 1,
                              Optional batchSize As Integer = 4, Optional learningRate As Double = 0.001,
                              Optional seed As Integer = 42,
                              Optional log As Action(Of Integer, Double) = Nothing) As Double()
            Dim history As New List(Of Double)
            Dim random As New Random(seed)
            Dim order As Integer() = Enumerable.Range(0, examples.Count).ToArray()
            Dim stepCounter As Integer = 1

            For epoch As Integer = 1 To epochs
                shuffle(order, random)
                Dim total As Double = 0
                Dim seen As Integer = 0

                For start As Integer = 0 To examples.Count - 1 Step batchSize
                    Dim count As Integer = System.Math.Min(batchSize, examples.Count - start)
                    Dim encIds(count - 1, Model.Config.SeqLen - 1) As Integer
                    Dim encMask(count - 1, Model.Config.SeqLen - 1) As Boolean
                    Dim decIds(count - 1, Model.Config.SeqLen - 1) As Integer
                    Dim decMask(count - 1, Model.Config.SeqLen - 1) As Boolean
                    Dim labels(count - 1, Model.Config.SeqLen - 1) As Integer

                    For i As Integer = 0 To count - 1
                        Dim example = examples(order(start + i))

                        For t As Integer = 0 To Model.Config.SeqLen - 1
                            encIds(i, t) = example.EncoderIds(t)
                            encMask(i, t) = example.EncoderMask(t)
                            decIds(i, t) = example.DecoderIds(t)
                            decMask(i, t) = example.DecoderMask(t)
                            labels(i, t) = example.Labels(t)
                        Next
                    Next

                    Dim loss = Model.TrainStep(encIds, decIds, encMask, decMask, labels, learningRate, stepCounter)
                    total += loss * count
                    seen += count
                    stepCounter += 1
                Next

                Dim epochLoss As Double = If(seen = 0, Double.NaN, total / seen)
                history.Add(epochLoss)
                Call log?.Invoke(epoch, epochLoss)
            Next

            Return history.ToArray()
        End Function

        Public Sub SaveModel(folder As String)
            Call Directory.CreateDirectory(folder)
            Model.Config.Save(Path.Combine(folder, "config.json"))
            Vocabulary.Save(Path.Combine(folder, "vocab.json"))
            PtFile.Save(Path.Combine(folder, "model.pt"), T5StateDict.Export(Model), PtElementType.Float64)
        End Sub

        Public Shared Function LoadModel(folder As String, kind As T5SequenceKind) As T5Trainer
            Dim configPath As String = Path.Combine(folder, "config.json")
            Dim vocabPath As String = Path.Combine(folder, "vocab.json")
            Dim weightPath As String = Path.Combine(folder, "model.pt")

            If Not File.Exists(configPath) OrElse Not File.Exists(vocabPath) OrElse Not File.Exists(weightPath) Then
                Throw New FileNotFoundException("T5 模型目录不完整：" & folder)
            End If

            Dim config As T5Config = T5Config.Load(configPath)
            Dim vocab As T5Vocabulary = T5Vocabulary.Load(vocabPath)
            config.VocabSize = vocab.Count

            Dim model As New T5Model(config)
            Dim tensors As Dictionary(Of String, Tensor) = PtFile.LoadStateDict(weightPath).AsTensors()
            Call T5StateDict.Import(model, tensors, strict:=True)

            Return New T5Trainer(model, vocab, kind)
        End Function

        Private Shared Sub shuffle(order As Integer(), random As Random)
            For i As Integer = order.Length - 1 To 1 Step -1
                Dim j As Integer = random.Next(i + 1)
                Dim value As Integer = order(i)
                order(i) = order(j)
                order(j) = value
            Next
        End Sub

    End Class

End Namespace
