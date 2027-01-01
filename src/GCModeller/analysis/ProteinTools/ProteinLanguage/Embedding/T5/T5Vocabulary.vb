Imports System.IO
Imports System.Text.Json
Imports SMRUCC.genomics.Molecule.SMILES.SmilesSyntax

Namespace T5

    Public Enum T5SequenceKind
        Protein
        Smiles
    End Enum

    ''' <summary>T5 使用的自建词表。</summary>
    Public Class T5Vocabulary

        Public Const PadToken As String = "<pad>"
        Public Const EosToken As String = "<eos>"
        Public Const UnkToken As String = "<unk>"
        Public Const SentinelToken As String = "<extra_id_0>"

        Public Property Tokens As New List(Of String)

        Public ReadOnly Property Count As Integer
            Get
                Return Tokens.Count
            End Get
        End Property

        Public ReadOnly Property PadId As Integer
            Get
                Return 0
            End Get
        End Property

        Public ReadOnly Property EosId As Integer
            Get
                Return 1
            End Get
        End Property

        Public ReadOnly Property UnkId As Integer
            Get
                Return 2
            End Get
        End Property

        Public ReadOnly Property SentinelId As Integer
            Get
                Return 3
            End Get
        End Property

        Private ReadOnly Property Index As Dictionary(Of String, Integer)
            Get
                Return _index
            End Get
        End Property

        Private _index As Dictionary(Of String, Integer)

        Public Sub New()
            Tokens.AddRange({PadToken, EosToken, UnkToken, SentinelToken})
            rebuildIndex()
        End Sub

        ''' <summary>按氨基酸字符构建固定蛋白词表。</summary>
        Public Shared Function CreateProtein() As T5Vocabulary
            Dim vocab As New T5Vocabulary

            For Each aa As Char In "ACDEFGHIKLMNPQRSTVWYX"
                Call vocab.Add(aa.ToString())
            Next

            Return vocab
        End Function

        ''' <summary>从 SMILES 语料构建分子词表。</summary>
        Public Shared Function CreateSmiles(texts As IEnumerable(Of String), Optional maxTokens As Integer = 256) As T5Vocabulary
            Dim counts As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For Each text As String In texts
                For Each token As String In SmilesTokenizer.Split(text)
                    Dim count As Integer = 0

                    Call counts.TryGetValue(token, count)
                    counts(token) = count + 1
                Next
            Next

            Dim vocab As New T5Vocabulary

            For Each item As KeyValuePair(Of String, Integer) In counts.OrderByDescending(Function(x) x.Value).
                                                                      ThenBy(Function(x) x.Key).
                                                                      Take(maxTokens)
                Call vocab.Add(item.Key)
            Next

            Return vocab
        End Function

        Public Sub Add(token As String)
            If String.IsNullOrEmpty(token) OrElse _index.ContainsKey(token) Then Return

            Tokens.Add(token)
            _index(token) = Tokens.Count - 1
        End Sub

        Public Function TokenToId(token As String) As Integer
            Dim id As Integer

            If _index.TryGetValue(token, id) Then Return id
            Return UnkId
        End Function

        Public Function IdToToken(id As Integer) As String
            If id < 0 OrElse id >= Tokens.Count Then Return UnkToken
            Return Tokens(id)
        End Function

        Public Sub Save(path As String)
            Dim options As New JsonSerializerOptions With {.WriteIndented = True}
            File.WriteAllText(path, JsonSerializer.Serialize(Me, options))
        End Sub

        Public Shared Function Load(path As String) As T5Vocabulary
            Dim vocab As T5Vocabulary = JsonSerializer.Deserialize(Of T5Vocabulary)(File.ReadAllText(path))
            Call vocab.rebuildIndex()
            Return vocab
        End Function

        Private Sub rebuildIndex()
            _index = New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To Tokens.Count - 1
                _index(Tokens(i)) = i
            Next
        End Sub

    End Class

    ''' <summary>编码后的定长 token 序列。</summary>
    Public Class T5TokenizedText

        Public Property Ids As Integer()
        Public Property Mask As Boolean()
        Public Property Length As Integer

    End Class

    ''' <summary>蛋白字符级 / SMILES 语法级 tokenizer。</summary>
    Public Class T5Tokenizer

        Private Const AminoAcids As String = "ACDEFGHIKLMNPQRSTVWYX"

        Public Property Vocabulary As T5Vocabulary
        Public Property SeqLen As Integer

        Public Sub New(vocabulary As T5Vocabulary, seqLen As Integer)
            Me.Vocabulary = vocabulary
            Me.SeqLen = seqLen
        End Sub

        Public Function EncodeProtein(text As String) As T5TokenizedText
            Dim ids As New List(Of Integer)

            For Each ch As Char In If(text, "").ToUpperInvariant()
                If AminoAcids.IndexOf(ch) >= 0 Then
                    ids.Add(Vocabulary.TokenToId(ch.ToString()))
                ElseIf Char.IsLetter(ch) Then
                    ids.Add(Vocabulary.TokenToId("X"))
                End If

                If ids.Count >= SeqLen - 1 Then Exit For
            Next

            Return pad(ids)
        End Function

        Public Function EncodeSmiles(text As String) As T5TokenizedText
            Dim ids As New List(Of Integer)

            For Each token As String In SmilesTokenizer.Split(If(text, ""))
                ids.Add(Vocabulary.TokenToId(token))
                If ids.Count >= SeqLen - 1 Then Exit For
            Next

            Return pad(ids)
        End Function

        Public Function Decode(ids As IEnumerable(Of Integer)) As String
            Return String.Join(" ", ids.Where(Function(id) id <> Vocabulary.PadId).
                                        Select(Function(id) Vocabulary.IdToToken(id)))
        End Function

        Private Function pad(ids As List(Of Integer)) As T5TokenizedText
            Dim result As Integer() = New Integer(SeqLen - 1) {}
            Dim mask As Boolean() = New Boolean(SeqLen - 1) {}

            For i As Integer = 0 To System.Math.Min(ids.Count, SeqLen - 1) - 1
                result(i) = ids(i)
                mask(i) = True
            Next

            result(System.Math.Min(ids.Count, SeqLen - 1)) = Vocabulary.EosId
            mask(System.Math.Min(ids.Count, SeqLen - 1)) = True

            Return New T5TokenizedText With {
                .Ids = result,
                .Mask = mask,
                .Length = System.Math.Min(ids.Count + 1, SeqLen)
            }
        End Function

    End Class

End Namespace
