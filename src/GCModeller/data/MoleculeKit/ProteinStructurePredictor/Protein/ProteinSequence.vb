Imports System.Text
Imports SMRUCC.genomics.SequenceModel.Polypeptides

Namespace ProteinStructure

    ''' <summary>
    ''' A validated protein sequence used by the folding pipeline. Whitespace and
    ''' terminal stop markers are removed and all residue letters are uppercase.
    ''' </summary>
    Public NotInheritable Class ProteinSequence

        Private ReadOnly m_residues As Char()
        Private ReadOnly m_title As String

        Public ReadOnly Property Title As String
            Get
                Return m_title
            End Get
        End Property

        Public ReadOnly Property Residues As Char()
            Get
                Return m_residues
            End Get
        End Property

        Public ReadOnly Property Length As Integer
            Get
                Return m_residues.Length
            End Get
        End Property

        Public Sub New(sequence As String, Optional title As String = Nothing)
            If String.IsNullOrWhiteSpace(sequence) Then
                Throw New ArgumentException("protein sequence is empty", NameOf(sequence))
            End If

            Dim residues As New List(Of Char)()

            For Each ch As Char In sequence.ToUpperInvariant()
                If Char.IsWhiteSpace(ch) OrElse ch = "*"c Then
                    Continue For
                End If

                If Not AminoAcidObjUtility.OneChar2Mass.ContainsKey(ch) Then
                    Throw New ArgumentException($"invalid amino acid letter '{ch}' in protein sequence", NameOf(sequence))
                End If

                residues.Add(ch)
            Next

            If residues.Count < 3 Then
                Throw New ArgumentException("protein sequence needs at least three residues", NameOf(sequence))
            End If

            m_residues = residues.ToArray()
            m_title = If(title, "protein")
        End Sub

        ''' <summary>
        ''' Read a protein sequence with the Bio.Assembly FASTA reader.
        ''' </summary>
        Public Shared Function FromFasta(file As String, Optional index As Integer = 0) As ProteinSequence
            Dim fasta As SMRUCC.genomics.SequenceModel.FASTA.FastaFile =
                SMRUCC.genomics.SequenceModel.FASTA.FastaFile.Read(file)

            If fasta Is Nothing OrElse fasta.Count <= index Then
                Throw New System.IO.FileNotFoundException($"no FASTA sequence at index {index} in '{file}'", file)
            End If

            Dim item As SMRUCC.genomics.SequenceModel.FASTA.FastaSeq = fasta(index)

            Return New ProteinSequence(item.SequenceData, item.Title)
        End Function

        ''' <summary>
        ''' Parse a FASTA formatted text block (a single sequence).
        ''' </summary>
        Public Shared Function FromFastaText(text As String) As ProteinSequence
            Dim item As SMRUCC.genomics.SequenceModel.FASTA.FastaSeq =
                SMRUCC.genomics.SequenceModel.FASTA.FastaSeq.TryParse(text)

            If item Is Nothing Then
                Throw New ArgumentException("invalid FASTA text", NameOf(text))
            End If

            Return New ProteinSequence(item.SequenceData, item.Title)
        End Function

        ''' <summary>
        ''' Construct the one letter sequence string with an optional FASTA header.
        ''' </summary>
        Public Function ToFasta(Optional header As String = Nothing) As String
            Dim sb As New StringBuilder()

            If Not String.IsNullOrEmpty(header) Then
                Call sb.AppendLine(">" & header)
            Else
                Call sb.AppendLine(">" & m_title)
            End If

            For i As Integer = 0 To m_residues.Length - 1 Step 60
                Call sb.AppendLine(New String(m_residues, i, Math.Min(60, m_residues.Length - i)))
            Next

            Return sb.ToString()
        End Function

        Public Overrides Function ToString() As String
            Return $"{m_title} ({m_residues.Length} aa)"
        End Function
    End Class

End Namespace
