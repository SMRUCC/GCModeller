Imports System.Globalization
Imports System.Linq
Imports System.IO
Imports Microsoft.VisualBasic.Data.IO.MessagePack
Imports SMRUCC.genomics.Data.RCSB.PDB.Cif

Namespace Ccd

    ''' <summary>
    ''' Parses external CCD resources in AlphaFold3 <c>ccd.msgpack</c> format or mmCIF
    ''' (<c>components.cif</c>) format and builds a <see cref="StandardProteinCcd"/> for the
    ''' protein-only AlphaFold3 feature pipeline.
    ''' </summary>
    Friend Module CcdResourceLoader

        Private ReadOnly StandardResidues As String() = {
            "ALA", "ARG", "ASN", "ASP", "CYS", "GLN", "GLU", "GLY", "HIS", "ILE",
            "LEU", "LYS", "MET", "PHE", "PRO", "SER", "THR", "TRP", "TYR", "VAL"
        }

        Private ReadOnly StandardOneLetter As String() = {
            "A", "R", "N", "D", "C", "Q", "E", "G", "H", "I",
            "L", "K", "M", "F", "P", "S", "T", "W", "Y", "V"
        }

        Private ReadOnly AtomicNumbers As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase) From {
            {"H", 1}, {"HE", 2}, {"LI", 3}, {"BE", 4}, {"B", 5}, {"C", 6}, {"N", 7}, {"O", 8},
            {"F", 9}, {"NE", 10}, {"NA", 11}, {"MG", 12}, {"AL", 13}, {"SI", 14}, {"P", 15}, {"S", 16},
            {"CL", 17}, {"AR", 18}, {"K", 19}, {"CA", 20}, {"SC", 21}, {"TI", 22}, {"V", 23}, {"CR", 24},
            {"MN", 25}, {"FE", 26}, {"CO", 27}, {"NI", 28}, {"CU", 29}, {"ZN", 30}, {"GA", 31}, {"GE", 32},
            {"AS", 33}, {"SE", 34}, {"BR", 35}, {"KR", 36}, {"RB", 37}, {"SR", 38}, {"Y", 39}, {"ZR", 40},
            {"NB", 41}, {"MO", 42}, {"TC", 43}, {"RU", 44}, {"RH", 45}, {"PD", 46}, {"AG", 47}, {"CD", 48},
            {"IN", 49}, {"SN", 50}, {"SB", 51}, {"TE", 52}, {"I", 53}, {"XE", 54}, {"CS", 55}, {"BA", 56},
            {"LA", 57}, {"CE", 58}, {"PR", 59}, {"ND", 60}, {"PM", 61}, {"SM", 62}, {"EU", 63}, {"GD", 64},
            {"TB", 65}, {"DY", 66}, {"HO", 67}, {"ER", 68}, {"TM", 69}, {"YB", 70}, {"LU", 71}, {"HF", 72},
            {"TA", 73}, {"W", 74}, {"RE", 75}, {"OS", 76}, {"IR", 77}, {"PT", 78}, {"AU", 79}, {"HG", 80},
            {"TL", 81}, {"PB", 82}, {"BI", 83}, {"PO", 84}, {"AT", 85}, {"RN", 86}, {"FR", 87}, {"RA", 88},
            {"AC", 89}, {"TH", 90}, {"PA", 91}, {"U", 92}
        }

        Private Enum CcdFileFormat
            Msgpack
            Cif
        End Enum

        Public Function Load(path As String) As StandardProteinCcd
            If String.IsNullOrWhiteSpace(path) Then
                Throw New ArgumentException("CCD resource path is empty", NameOf(path))
            End If
            If Not File.Exists(path) Then
                Throw New FileNotFoundException($"CCD resource file not found: '{path}'", path)
            End If

            Dim format As CcdFileFormat = ResolveFormat(path)
            Dim blocks As Dictionary(Of String, Dictionary(Of String, String()))
            Select Case format
                Case CcdFileFormat.Msgpack
                    blocks = LoadMsgpackBlocks(path)
                Case Else
                    blocks = LoadCifBlocks(path)
            End Select

            Dim residues As Dictionary(Of String, CcdResidueEntry) = BuildStandardResidues(blocks)
            Return New StandardProteinCcd(residues)
        End Function

        Private Function ResolveFormat(path As String) As CcdFileFormat
            Dim ext As String = System.IO.Path.GetExtension(path).ToLowerInvariant()
            If ext = ".msgpack" OrElse ext = ".mpk" OrElse ext = ".msg" Then Return CcdFileFormat.Msgpack
            If ext = ".cif" OrElse ext = ".mmcif" Then Return CcdFileFormat.Cif
            If ext = ".json" Then
                Throw New NotSupportedException(
                    $"external JSON CCD resources are not supported ('{path}'); use AF3 ccd.msgpack or components.cif")
            End If

            ' Fallback content sniffing: ASCII text starting with data_ is a CIF document.
            Dim probe(63) As Byte
            Using stream As Stream = File.OpenRead(path)
                Dim n As Integer = stream.Read(probe, 0, probe.Length)
                Dim head As String = System.Text.Encoding.ASCII.GetString(probe, 0, n).TrimStart()
                If head.StartsWith("data_", StringComparison.OrdinalIgnoreCase) OrElse
                   head.IndexOf(vbLf & "data_", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Return CcdFileFormat.Cif
                End If
            End Using
            Return CcdFileFormat.Msgpack
        End Function

        Private Function LoadMsgpackBlocks(path As String) As Dictionary(Of String, Dictionary(Of String, String()))
            Dim bytes As Byte() = File.ReadAllBytes(path)
            Dim raw As Dictionary(Of String, Dictionary(Of String, String())) =
                MsgPackSerializer.Deserialize(Of Dictionary(Of String, Dictionary(Of String, String())))(bytes)
            If raw Is Nothing Then
                Throw New InvalidDataException($"CCD msgpack file '{path}' contains no blocks")
            End If

            Dim blocks As New Dictionary(Of String, Dictionary(Of String, String()))(StringComparer.OrdinalIgnoreCase)
            For Each kvp In raw
                If kvp.Value Is Nothing Then Continue For
                Dim fields As New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)
                For Each field In kvp.Value
                    fields(field.Key) = field.Value
                Next
                blocks(kvp.Key) = fields
            Next
            Return blocks
        End Function

        Private Function LoadCifBlocks(path As String) As Dictionary(Of String, Dictionary(Of String, String()))
            Dim document As CifDataFile = CifDataFile.Load(path)
            Dim blocks As New Dictionary(Of String, Dictionary(Of String, String()))(StringComparer.OrdinalIgnoreCase)
            For Each block As CifDataBlock In document.Blocks.Values
                Dim fields As New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)
                For Each field In block.Fields
                    fields(field.Key) = field.Value
                Next
                blocks(block.Name) = fields
            Next
            Return blocks
        End Function

        Private Function BuildStandardResidues(blocks As Dictionary(Of String, Dictionary(Of String, String()))) As Dictionary(Of String, CcdResidueEntry)
            If blocks Is Nothing OrElse blocks.Count = 0 Then
                Throw New InvalidDataException("CCD resource contains no data blocks")
            End If

            Dim residues As New Dictionary(Of String, CcdResidueEntry)(StringComparer.OrdinalIgnoreCase)
            Dim missing As New List(Of String)()

            For idx As Integer = 0 To StandardResidues.Length - 1
                Dim code As String = StandardResidues(idx)
                Dim block As Dictionary(Of String, String()) = FindBlock(blocks, code)
                If block Is Nothing Then
                    Call missing.Add(code)
                    Continue For
                End If

                Dim atomIds As String() = GetRequiredValues(block, "_chem_comp_atom.atom_id", code)
                Dim symbols As String() = GetRequiredValues(block, "_chem_comp_atom.type_symbol", code)
                If symbols.Length <> atomIds.Length Then
                    Throw New InvalidDataException($"CCD residue {code}: type_symbol count {symbols.Length} != atom_id count {atomIds.Length}")
                End If

                Dim charges As String() = GetOptionalValues(block, "_chem_comp_atom.charge", atomIds.Length)
                Dim xIdeal As String() = GetOptionalValues(block, "_chem_comp_atom.pdbx_model_Cartn_x_ideal", atomIds.Length)
                Dim yIdeal As String() = GetOptionalValues(block, "_chem_comp_atom.pdbx_model_Cartn_y_ideal", atomIds.Length)
                Dim zIdeal As String() = GetOptionalValues(block, "_chem_comp_atom.pdbx_model_Cartn_z_ideal", atomIds.Length)
                Dim xModel As String() = GetOptionalValues(block, "_chem_comp_atom.model_Cartn_x", atomIds.Length)
                Dim yModel As String() = GetOptionalValues(block, "_chem_comp_atom.model_Cartn_y", atomIds.Length)
                Dim zModel As String() = GetOptionalValues(block, "_chem_comp_atom.model_Cartn_z", atomIds.Length)
                Dim leaving As String() = GetOptionalValues(block, "_chem_comp_atom.pdbx_leaving_atom_flag", atomIds.Length)

                Dim atoms(atomIds.Length - 1) As CcdAtomEntry
                For i As Integer = 0 To atomIds.Length - 1
                    Dim element As String = symbols(i).Trim()
                    Dim atomicNumber As Integer = 0
                    Call AtomicNumbers.TryGetValue(element, atomicNumber)

                    Dim x As Double = ParseCoordinate(xIdeal, xModel, i)
                    Dim y As Double = ParseCoordinate(yIdeal, yModel, i)
                    Dim z As Double = ParseCoordinate(zIdeal, zModel, i)

                    atoms(i) = New CcdAtomEntry With {
                        .Name = atomIds(i).Trim(),
                        .Element = element,
                        .AtomicNumber = atomicNumber,
                        .Charge = ParseInteger(charges(i)),
                        .X = x,
                        .Y = y,
                        .Z = z,
                        .Leaving = String.Equals(If(i < leaving.Length, leaving(i), "").Trim(), "Y", StringComparison.OrdinalIgnoreCase)
                    }
                Next

                Dim bonds As String()() = BuildBonds(block)
                residues(code) = New CcdResidueEntry With {
                    .OneLetter = StandardOneLetter(idx),
                    .Aatype = idx,
                    .Atoms = atoms,
                    .Bonds = bonds
                }
            Next

            If missing.Count > 0 Then
                Throw New InvalidDataException(
                    $"CCD resource is missing required standard amino acid definitions: {String.Join(", ", missing)}")
            End If

            Return residues
        End Function

        Private Function FindBlock(blocks As Dictionary(Of String, Dictionary(Of String, String())),
                                   code As String) As Dictionary(Of String, String())
            Dim block As Dictionary(Of String, String()) = Nothing
            If blocks.TryGetValue(code, block) Then Return block
            For Each kvp In blocks
                If String.Equals(kvp.Key, code, StringComparison.OrdinalIgnoreCase) Then Return kvp.Value
            Next
            Return Nothing
        End Function

        Private Function GetRequiredValues(block As Dictionary(Of String, String()), tag As String, residue As String) As String()
            Dim values As String() = Nothing
            If Not block.TryGetValue(tag, values) OrElse values Is Nothing Then
                Throw New InvalidDataException($"CCD residue {residue} is missing required tag '{tag}'")
            End If
            Return values
        End Function

        Private Function GetOptionalValues(block As Dictionary(Of String, String()), tag As String, expectedCount As Integer) As String()
            Dim values As String() = Nothing
            If block.TryGetValue(tag, values) AndAlso values IsNot Nothing Then
                Return values
            End If
            Return Enumerable.Repeat("?", expectedCount).ToArray()
        End Function

        Private Function BuildBonds(block As Dictionary(Of String, String())) As String()()
            Dim a1 As String() = Nothing
            Dim a2 As String() = Nothing
            If Not block.TryGetValue("_chem_comp_bond.atom_id_1", a1) OrElse a1 Is Nothing Then
                Return Array.Empty(Of String())()
            End If
            If Not block.TryGetValue("_chem_comp_bond.atom_id_2", a2) OrElse a2 Is Nothing Then
                Return Array.Empty(Of String())()
            End If

            Dim order As String() = GetOptionalValues(block, "_chem_comp_bond.value_order", a1.Length)
            Dim count As Integer = Math.Min(a1.Length, a2.Length)
            Dim bonds(count - 1)() As String
            For i As Integer = 0 To count - 1
                bonds(i) = {a1(i).Trim(), a2(i).Trim(), If(i < order.Length, order(i).Trim(), "?")}
            Next
            Return bonds
        End Function

        Private Function ParseCoordinate(ideal As String(), model As String(), index As Integer) As Double
            Dim value As Double
            If TryParseNumber(If(index < ideal.Length, ideal(index), "?"), value) Then Return value
            If TryParseNumber(If(index < model.Length, model(index), "?"), value) Then Return value
            Return 0.0
        End Function

        Private Function ParseInteger(text As String) As Integer
            Dim value As Double
            If Not TryParseNumber(text, value) Then Return 0
            Return CInt(Math.Round(value))
        End Function

        Private Function TryParseNumber(text As String, ByRef value As Double) As Boolean
            If String.IsNullOrWhiteSpace(text) Then Return False
            Dim trimmed As String = text.Trim()
            If trimmed = "?" OrElse trimmed = "." Then Return False
            Return Double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, value)
        End Function

    End Module

End Namespace
