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

    ''' <summary>
    ''' Residue level physico-chemical properties required by the energy function
    ''' and by the distance restraint predictor.
    ''' </summary>
    Public Module ResidueProperties

        ' Kyte-Doolittle hydropathy scale.
        Private ReadOnly hydropathy As New Dictionary(Of Char, Double) From {
            {"A"c, 1.8}, {"R"c, -4.5}, {"N"c, -3.5}, {"D"c, -3.5},
            {"C"c, 2.5}, {"Q"c, -3.5}, {"E"c, -3.5}, {"G"c, -0.4},
            {"H"c, -3.2}, {"I"c, 4.5}, {"L"c, 3.8}, {"K"c, -3.9},
            {"M"c, 1.9}, {"F"c, 2.8}, {"P"c, -1.6}, {"S"c, -0.8},
            {"T"c, -0.7}, {"W"c, -0.9}, {"Y"c, -1.3}, {"V"c, 4.2}
        }

        ' Chou-Fasman alpha helix propensity P(a).
        Private ReadOnly helixTable As New Dictionary(Of Char, Double) From {
            {"A"c, 1.42}, {"R"c, 0.98}, {"N"c, 0.67}, {"D"c, 1.01},
            {"C"c, 0.70}, {"Q"c, 1.11}, {"E"c, 1.51}, {"G"c, 0.57},
            {"H"c, 1.00}, {"I"c, 1.08}, {"L"c, 1.21}, {"K"c, 1.16},
            {"M"c, 1.45}, {"F"c, 1.13}, {"P"c, 0.57}, {"S"c, 0.77},
            {"T"c, 0.83}, {"W"c, 1.08}, {"Y"c, 0.69}, {"V"c, 1.06}
        }

        ' Chou-Fasman beta strand propensity P(b).
        Private ReadOnly strandTable As New Dictionary(Of Char, Double) From {
            {"A"c, 0.83}, {"R"c, 0.93}, {"N"c, 0.89}, {"D"c, 0.54},
            {"C"c, 1.19}, {"Q"c, 1.10}, {"E"c, 0.26}, {"G"c, 0.75},
            {"H"c, 0.87}, {"I"c, 1.60}, {"L"c, 1.30}, {"K"c, 0.74},
            {"M"c, 1.05}, {"F"c, 1.38}, {"P"c, 0.55}, {"S"c, 0.75},
            {"T"c, 1.19}, {"W"c, 1.37}, {"Y"c, 1.47}, {"V"c, 1.70}
        }

        Private ReadOnly chargeTable As New Dictionary(Of Char, Double) From {
            {"D"c, -1.0}, {"E"c, -1.0}, {"K"c, 1.0}, {"R"c, 1.0}, {"H"c, 0.35}
        }

        Public Function Hydrophobicity(aa As Char) As Double
            Dim value As Double = 0.0

            If hydropathy.TryGetValue(aa, value) Then
                Return value
            Else
                Return 0.0
            End If
        End Function

        Public Function Charge(aa As Char) As Double
            Dim value As Double = 0.0

            If chargeTable.TryGetValue(aa, value) Then
                Return value
            Else
                Return 0.0
            End If
        End Function

        Public Function Mass(aa As Char) As Double
            Dim value As Double = 0.0

            If AminoAcidObjUtility.OneChar2Mass.TryGetValue(aa, value) Then
                Return value
            Else
                Return 110.0
            End If
        End Function

        ''' <summary>Smoothed (five residues) helix propensity.</summary>
        Public Function HelixPropensity(sequence As ProteinSequence, index As Integer) As Double
            Dim total As Double = 0
            Dim count As Integer = 0

            For k As Integer = Math.Max(0, index - 2) To Math.Min(sequence.Length - 1, index + 2)
                Dim value As Double = 0.0

                If helixTable.TryGetValue(sequence.Residues(k), value) Then
                    total += value
                    count += 1
                End If
            Next

            Return If(count = 0, 1.0, total / count)
        End Function

        ''' <summary>Smoothed (five residues) strand propensity.</summary>
        Public Function StrandPropensity(sequence As ProteinSequence, index As Integer) As Double
            Dim total As Double = 0
            Dim count As Integer = 0

            For k As Integer = Math.Max(0, index - 2) To Math.Min(sequence.Length - 1, index + 2)
                Dim value As Double = 0.0

                If strandTable.TryGetValue(sequence.Residues(k), value) Then
                    total += value
                    count += 1
                End If
            Next

            Return If(count = 0, 1.0, total / count)
        End Function

        ''' <summary>Predicted secondary structure: 1 = helix, -1 = strand, 0 = coil.</summary>
        Public Function SecondaryStructure(sequence As ProteinSequence, index As Integer) As Integer
            Dim pa As Double = HelixPropensity(sequence, index)
            Dim pb As Double = StrandPropensity(sequence, index)

            If pa > 1.02 AndAlso pa > pb Then
                Return 1
            ElseIf pb > 1.02 AndAlso pb > pa Then
                Return -1
            Else
                Return 0
            End If
        End Function

        ''' <summary>Target CA(i-1)-CA(i)-CA(i+1) bond angle implied by local secondary structure.</summary>
        Public Function TargetBondAngle(sequence As ProteinSequence, index As Integer) As Double
            Select Case SecondaryStructure(sequence, index)
                Case 1
                    Return 91.0 * Math.PI / 180.0
                Case -1
                    Return 120.0 * Math.PI / 180.0
                Case Else
                    Return 110.0 * Math.PI / 180.0
            End Select
        End Function
    End Module
End Namespace
