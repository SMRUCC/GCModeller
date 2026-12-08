Namespace T5

    ''' <summary>一条 span corruption 训练样本。</summary>
    Public Class T5Example

        Public Property EncoderIds As Integer()
        Public Property EncoderMask As Boolean()
        Public Property DecoderIds As Integer()
        Public Property DecoderMask As Boolean()
        Public Property Labels As Integer()

    End Class

    ''' <summary>
    ''' T5 span corruption：把连续 span 替换为单一 sentinel，解码器重建 span token。
    ''' </summary>
    Public Module T5SpanCorruption

        Public Function Corrupt(tokenized As T5TokenizedText, vocabulary As T5Vocabulary,
                                seqLen As Integer, random As Random,
                                Optional spanRate As Double = 0.15,
                                Optional meanSpan As Integer = 3) As T5Example
            Dim tokens As New List(Of Integer)

            For i As Integer = 0 To tokenized.Ids.Length - 1
                If tokenized.Mask(i) AndAlso tokenized.Ids(i) <> vocabulary.EosId Then
                    tokens.Add(tokenized.Ids(i))
                End If
            Next

            If tokens.Count = 0 Then tokens.Add(vocabulary.UnkId)

            Dim spans As New List(Of Tuple(Of Integer, Integer))
            Dim position As Integer = 0

            While position < tokens.Count
                If random.NextDouble() < spanRate Then
                    Dim length As Integer = System.Math.Max(1, random.Next(1, meanSpan + 1))
                    length = System.Math.Min(length, tokens.Count - position)
                    spans.Add(Tuple.Create(position, length))
                    position += length
                Else
                    position += 1
                End If
            End While

            If spans.Count = 0 Then
                spans.Add(Tuple.Create(random.Next(tokens.Count), 1))
            End If

            spans.Sort(Function(a, b) a.Item1.CompareTo(b.Item1))

            Dim encoder As New List(Of Integer)
            Dim target As New List(Of Integer)
            Dim cursor As Integer = 0

            For Each span As Tuple(Of Integer, Integer) In spans
                While cursor < span.Item1
                    encoder.Add(tokens(cursor))
                    cursor += 1
                End While

                encoder.Add(vocabulary.SentinelId)
                target.Add(vocabulary.SentinelId)

                For offset As Integer = 0 To span.Item2 - 1
                    target.Add(tokens(span.Item1 + offset))
                Next

                cursor = span.Item1 + span.Item2
            Next

            While cursor < tokens.Count
                encoder.Add(tokens(cursor))
                cursor += 1
            End While

            target.Add(vocabulary.SentinelId)
            encoder.Add(vocabulary.EosId)

            Return build(encoder, target, vocabulary, seqLen)
        End Function

        Private Function build(encoder As List(Of Integer), target As List(Of Integer),
                               vocabulary As T5Vocabulary, seqLen As Integer) As T5Example
            Dim encIds(seqLen - 1) As Integer
            Dim encMask(seqLen - 1) As Boolean

            For i As Integer = 0 To System.Math.Min(encoder.Count, seqLen) - 1
                encIds(i) = encoder(i)
                encMask(i) = True
            Next

            Dim decIds(seqLen - 1) As Integer
            Dim decMask(seqLen - 1) As Boolean
            Dim labels(seqLen - 1) As Integer

            For i As Integer = 0 To labels.Length - 1
                labels(i) = -100
            Next

            decIds(0) = vocabulary.PadId
            decMask(0) = True

            For i As Integer = 0 To System.Math.Min(target.Count, seqLen - 1) - 1
                decIds(i + 1) = target(i)
                decMask(i + 1) = True
                labels(i) = target(i)
            Next

            Return New T5Example With {
                .EncoderIds = encIds,
                .EncoderMask = encMask,
                .DecoderIds = decIds,
                .DecoderMask = decMask,
                .Labels = labels
            }
        End Function

    End Module

End Namespace
