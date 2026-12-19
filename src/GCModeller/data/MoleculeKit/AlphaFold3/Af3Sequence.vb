Imports System.IO
Imports System.Text

''' <summary>
''' A validated single-chain protein sequence using only the 20 standard amino acids.
''' </summary>
Public NotInheritable Class Af3Sequence

    Private Shared ReadOnly StandardOneLetter As New HashSet(Of Char) From {
        "A"c, "R"c, "N"c, "D"c, "C"c, "Q"c, "E"c, "G"c, "H"c, "I"c,
        "L"c, "K"c, "M"c, "F"c, "P"c, "S"c, "T"c, "W"c, "Y"c, "V"c
    }

    Private Shared ReadOnly OneLetterToThree As New Dictionary(Of Char, String) From {
        {"A"c, "ALA"}, {"R"c, "ARG"}, {"N"c, "ASN"}, {"D"c, "ASP"}, {"C"c, "CYS"},
        {"Q"c, "GLN"}, {"E"c, "GLU"}, {"G"c, "GLY"}, {"H"c, "HIS"}, {"I"c, "ILE"},
        {"L"c, "LEU"}, {"K"c, "LYS"}, {"M"c, "MET"}, {"F"c, "PHE"}, {"P"c, "PRO"},
        {"S"c, "SER"}, {"T"c, "THR"}, {"W"c, "TRP"}, {"Y"c, "TYR"}, {"V"c, "VAL"}
    }

    Private ReadOnly m_residues As Char()
    Private ReadOnly m_title As String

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

    Public ReadOnly Property Title As String
        Get
            Return m_title
        End Get
    End Property

    ''' <summary>
    ''' One-letter sequence without whitespace or stop markers.
    ''' </summary>
    Public ReadOnly Property Sequence As String
        Get
            Return New String(m_residues)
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

            If Not StandardOneLetter.Contains(ch) Then
                Throw New ArgumentException(
                    $"invalid residue '{ch}' in standard amino-acid sequence (only A/R/N/D/C/Q/E/G/H/I/L/K/M/F/P/S/T/W/Y/V are supported)",
                    NameOf(sequence))
            End If

            Call residues.Add(ch)
        Next

        If residues.Count = 0 Then
            Throw New ArgumentException("protein sequence is empty after removing whitespace", NameOf(sequence))
        End If

        m_residues = residues.ToArray()
        m_title = If(String.IsNullOrEmpty(title), "protein", title)
    End Sub

    ''' <summary>
    ''' Read the first sequence from a FASTA file.
    ''' </summary>
    Public Shared Function FromFasta(file As String) As Af3Sequence
        If String.IsNullOrEmpty(file) Then Throw New ArgumentNullException(NameOf(file))
        If Not System.IO.File.Exists(file) Then Throw New FileNotFoundException($"FASTA file not found: '{file}'", file)

        Return FromFastaText(System.IO.File.ReadAllText(file))
    End Function

    ''' <summary>
    ''' Parse the first sequence from FASTA text (or a bare one-letter sequence).
    ''' </summary>
    Public Shared Function FromFastaText(text As String) As Af3Sequence
        If String.IsNullOrWhiteSpace(text) Then
            Throw New ArgumentException("FASTA text is empty", NameOf(text))
        End If

        Dim title As String = Nothing
        Dim seq As New StringBuilder()
        Dim foundHeader As Boolean = False

        For Each rawLine As String In text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(ControlChars.Lf)
            Dim line As String = rawLine.Trim()
            If line.Length = 0 Then Continue For

            If line.StartsWith(">"c) Then
                If foundHeader Then Exit For
                foundHeader = True
                title = line.Substring(1).Trim()
                If title.Length = 0 Then title = Nothing
                Continue For
            End If

            Call seq.Append(line)
        Next

        Return New Af3Sequence(seq.ToString(), title)
    End Function

    Public Shared Function ThreeLetterName(oneLetter As Char) As String
        Dim name As String = Nothing
        If Not OneLetterToThree.TryGetValue(Char.ToUpperInvariant(oneLetter), name) Then
            Throw New ArgumentException($"unknown standard amino acid '{oneLetter}'", NameOf(oneLetter))
        End If
        Return name
    End Function

    ''' <summary>
    ''' Returns the three-letter CCD names in sequence order.
    ''' </summary>
    Public Function ToThreeLetterNames() As String()
        Dim names(m_residues.Length - 1) As String
        For i As Integer = 0 To m_residues.Length - 1
            names(i) = ThreeLetterName(m_residues(i))
        Next
        Return names
    End Function

    Public Function ToFasta(Optional header As String = Nothing) As String
        Dim sb As New StringBuilder()
        Call sb.AppendLine(">" & If(String.IsNullOrEmpty(header), m_title, header))
        For i As Integer = 0 To m_residues.Length - 1 Step 60
            Call sb.AppendLine(New String(m_residues, i, Math.Min(60, m_residues.Length - i)))
        Next
        Return sb.ToString()
    End Function

    Public Overrides Function ToString() As String
        Return $"{m_title} ({m_residues.Length} aa)"
    End Function

End Class
