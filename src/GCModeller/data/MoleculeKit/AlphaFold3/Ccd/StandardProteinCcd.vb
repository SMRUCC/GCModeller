Imports System.IO
Imports System.Reflection
Imports System.Text.Json
Imports System.Text.Json.Serialization

Namespace Ccd

    Public NotInheritable Class CcdAtomEntry
        <JsonPropertyName("name")> Public Property Name As String
        <JsonPropertyName("element")> Public Property Element As String
        <JsonPropertyName("atomic_number")> Public Property AtomicNumber As Integer
        <JsonPropertyName("charge")> Public Property Charge As Integer
        <JsonPropertyName("x")> Public Property X As Double
        <JsonPropertyName("y")> Public Property Y As Double
        <JsonPropertyName("z")> Public Property Z As Double
        <JsonPropertyName("leaving")> Public Property Leaving As Boolean

        Public ReadOnly Property IsHydrogen As Boolean
            Get
                Return String.Equals(Element, "H", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(Element, "D", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property
    End Class

    Public NotInheritable Class CcdResidueEntry
        <JsonPropertyName("one_letter")> Public Property OneLetter As String
        <JsonPropertyName("aatype")> Public Property Aatype As Integer
        <JsonPropertyName("atoms")> Public Property Atoms As CcdAtomEntry()
        <JsonPropertyName("bonds")> Public Property Bonds As String()()
    End Class

    Friend NotInheritable Class CcdResourceFile
        <JsonPropertyName("amino_acids")> Public Property AminoAcids As Dictionary(Of String, CcdResidueEntry)
    End Class

    ''' <summary>
    ''' Standard 20 amino-acid CCD subset used to build AF3 atom layouts and reference features.
    ''' Loaded from the embedded resource <c>protein_ccd_standard20.json</c>.
    ''' </summary>
    Public NotInheritable Class StandardProteinCcd

        Public Const ResourceName As String = "protein_ccd_standard20.json"
        Public Const ChainTypeProtein As String = "polypeptide(L)"

        Private Shared ReadOnly LazyInstance As New Lazy(Of StandardProteinCcd)(AddressOf LoadEmbedded)

        Private ReadOnly m_aminoAcids As Dictionary(Of String, CcdResidueEntry)
        Private ReadOnly m_oneLetterToAatype As New Dictionary(Of Char, Integer) From {
            {"A"c, 0}, {"R"c, 1}, {"N"c, 2}, {"D"c, 3}, {"C"c, 4},
            {"Q"c, 5}, {"E"c, 6}, {"G"c, 7}, {"H"c, 8}, {"I"c, 9},
            {"L"c, 10}, {"K"c, 11}, {"M"c, 12}, {"F"c, 13}, {"P"c, 14},
            {"S"c, 15}, {"T"c, 16}, {"W"c, 17}, {"Y"c, 18}, {"V"c, 19}
        }

        Public Shared ReadOnly Property SharedInstance As StandardProteinCcd
            Get
                Return LazyInstance.Value
            End Get
        End Property

        Private Sub New(resource As CcdResourceFile)
            If resource Is Nothing OrElse resource.AminoAcids Is Nothing Then
                Throw New InvalidDataException("protein_ccd_standard20.json is missing amino acid definitions")
            End If
            m_aminoAcids = New Dictionary(Of String, CcdResidueEntry)(resource.AminoAcids, StringComparer.OrdinalIgnoreCase)
        End Sub

        Friend Sub New(residues As Dictionary(Of String, CcdResidueEntry))
            If residues Is Nothing OrElse residues.Count = 0 Then
                Throw New InvalidDataException("CCD resource contains no amino acid definitions")
            End If
            m_aminoAcids = New Dictionary(Of String, CcdResidueEntry)(residues, StringComparer.OrdinalIgnoreCase)
        End Sub

        ''' <summary>
        ''' Loads a CCD resource from an external file. Supported formats are AlphaFold3
        ''' <c>ccd.msgpack</c> and mmCIF (<c>components.cif</c>). The embedded JSON resource remains
        ''' the default when no path is supplied.
        ''' </summary>
        Public Shared Function LoadFromFile(path As String) As StandardProteinCcd
            Return CcdResourceLoader.Load(path)
        End Function

        Private Shared Function LoadEmbedded() As StandardProteinCcd
            Dim assemblyObj As System.Reflection.Assembly = GetType(StandardProteinCcd).Assembly
            Using stream As Stream = assemblyObj.GetManifestResourceStream(ResourceName)
                If stream Is Nothing Then
                    Dim names As String() = assemblyObj.GetManifestResourceNames()
                    Throw New InvalidOperationException(
                        $"embedded CCD resource '{ResourceName}' was not found (available: {String.Join(", ", names)})")
                End If
                Dim options As New JsonSerializerOptions With {.PropertyNameCaseInsensitive = True}
                Dim data As CcdResourceFile = JsonSerializer.Deserialize(Of CcdResourceFile)(stream, options)
                Return New StandardProteinCcd(data)
            End Using
        End Function

        Public ReadOnly Property ResidueNames As IEnumerable(Of String)
            Get
                Return m_aminoAcids.Keys
            End Get
        End Property

        Public Function TryGetResidue(resName As String, ByRef entry As CcdResidueEntry) As Boolean
            If String.IsNullOrEmpty(resName) Then Return False
            Return m_aminoAcids.TryGetValue(resName, entry)
        End Function

        Public Function GetResidue(resName As String) As CcdResidueEntry
            Dim entry As CcdResidueEntry = Nothing
            If Not TryGetResidue(resName, entry) Then
                Throw New KeyNotFoundException($"residue '{resName}' is not present in the standard protein CCD resource")
            End If
            Return entry
        End Function

        Public Function AatypeOf(oneLetter As Char) As Integer
            Dim code As Integer
            If Not m_oneLetterToAatype.TryGetValue(Char.ToUpperInvariant(oneLetter), code) Then
                Throw New ArgumentException($"unknown standard amino acid '{oneLetter}'", NameOf(oneLetter))
            End If
            Return code
        End Function

        Public Function OneLetterOf(resName As String) As String
            Return GetResidue(resName).OneLetter
        End Function

        ''' <summary>
        ''' AF3 atom-name character encoding: ASCII code minus 32, zero padded to 4 entries.
        ''' </summary>
        Public Shared Sub EncodeAtomNameChars(atomName As String, destination As Integer(), offset As Integer)
            For i As Integer = 0 To 3
                If atomName IsNot Nothing AndAlso i < atomName.Length Then
                    destination(offset + i) = AscW(atomName.Chars(i)) - 32
                Else
                    destination(offset + i) = 0
                End If
            Next
        End Sub

    End Class

End Namespace
