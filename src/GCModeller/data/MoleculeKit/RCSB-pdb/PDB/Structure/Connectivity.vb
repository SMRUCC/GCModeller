Imports System.IO

Namespace Structures

    ''' <summary>
    ''' Utilities for converting PDB CONECT serial numbers into atom-index bonds.
    ''' </summary>
    ''' <remarks>
    ''' CONECT records use PDB atom serial numbers (columns 7-11), while
    ''' <see cref="Bond.A"/> / <see cref="Bond.B"/> are zero-based atom indices.
    ''' </remarks>
    Public Module Connectivity

        ''' <summary>
        ''' Build a serial-to-index map for a flat atom list.
        ''' </summary>
        Public Function SerialIndexMap(Of T As Atom)(atoms As IList(Of T)) As Dictionary(Of Integer, Integer)
            Dim map As New Dictionary(Of Integer, Integer)()

            If atoms Is Nothing Then Return map

            For i As Integer = 0 To atoms.Count - 1
                Dim serial As Integer = atoms(i).Serial

                If serial > 0 AndAlso Not map.ContainsKey(serial) Then
                    Call map.Add(serial, i)
                End If
            Next

            Return map
        End Function

        ''' <summary>
        ''' Convert the parsed CONECT section of a PDB document into atom-index bonds.
        ''' </summary>
        Public Function ConectBonds(Of T As Atom)(atoms As IList(Of T), conect As Keywords.CONECT) As List(Of Bond)
            Dim result As New List(Of Bond)

            If conect Is Nothing OrElse atoms Is Nothing Then Return result

            Dim map As Dictionary(Of Integer, Integer) = SerialIndexMap(atoms)
            Dim seen As New HashSet(Of String)
            Dim iterator = conect.GenericEnumerator()

            While iterator.MoveNext()
                Dim link = iterator.Current
                Dim fromSerial As Integer = 0

                If Not Integer.TryParse(If(link.name, "").Trim(), fromSerial) Then Continue While
                If Not map.ContainsKey(fromSerial) Then Continue While

                For Each toSerial As Integer In link.value
                    If Not map.ContainsKey(toSerial) Then Continue For

                    Dim a As Integer = map(fromSerial)
                    Dim b As Integer = map(toSerial)

                    If a = b Then Continue For

                    Dim key As String = If(a < b, $"{a}:{b}", $"{b}:{a}")

                    If seen.Add(key) Then result.Add(New Bond(a, b, 1.0))
                Next
            End While

            Return result
        End Function

        ''' <summary>
        ''' Read CONECT records directly from a PDB file without parsing the whole document.
        ''' </summary>
        Public Function ReadConect(path As String) As Keywords.CONECT
            Dim conect As Keywords.CONECT = Nothing

            For Each line As String In File.ReadLines(path)
                If line.Length < 6 Then Continue For
                If Not String.Equals(line.Substring(0, 6).Trim(), "CONECT", StringComparison.Ordinal) Then Continue For
                conect = Keywords.CONECT.Append(conect, line.Substring(6))
            Next

            Return conect
        End Function

        ''' <summary>
        ''' Read a PDB file with connectivity: CONECT bonds are used when present,
        ''' otherwise bonds are perceived from covalent radii.
        ''' </summary>
        Public Function ReadPdbWithBonds(Of T As {Atom, New})(path As String) As Molecule(Of T)
            Dim mol As Molecule(Of T) = StructureIO.ReadPdb(Of T)(path)
            Dim bonds As List(Of Bond) = ConectBonds(Of T)(mol.Atoms, ReadConect(path))

            mol.Bonds.Clear()

            If bonds.Count > 0 Then
                Call mol.Bonds.AddRange(bonds)
            Else
                Call StructureIO.PerceiveBonds(mol)
            End If

            Return mol
        End Function
    End Module
End Namespace
