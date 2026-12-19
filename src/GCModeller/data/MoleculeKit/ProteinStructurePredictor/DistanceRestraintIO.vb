Imports System.Globalization
Imports System.Text

Namespace ProteinStructure

    ''' <summary>
    ''' Reading and writing external distance restraints. Each line is
    ''' "i j lower upper weight" using one based residue indices; text after '#'
    ''' is ignored.
    ''' </summary>
    Public Module DistanceRestraintIO

        Public Function Load(file As String) As DistanceRestraint()
            If Not System.IO.File.Exists(file) Then
                Throw New System.IO.FileNotFoundException("distance restraint file not found", file)
            End If

            Dim data As New List(Of DistanceRestraint)()

            For Each raw As String In System.IO.File.ReadAllLines(file)
                Dim line As String = raw.Trim()

                If line.Length = 0 OrElse line.StartsWith("#") Then
                    Continue For
                End If

                Dim comment As Integer = line.IndexOf("#"c)

                If comment >= 0 Then
                    line = line.Substring(0, comment).Trim()
                End If

                Dim tokens As String() = line.Split(New Char() {" "c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries)

                If tokens.Length < 5 Then
                    Continue For
                End If

                Dim i0 As Integer = Integer.Parse(tokens(0), CultureInfo.InvariantCulture) - 1
                Dim j0 As Integer = Integer.Parse(tokens(1), CultureInfo.InvariantCulture) - 1
                Dim lower As Double = Double.Parse(tokens(2), CultureInfo.InvariantCulture)
                Dim upper As Double = Double.Parse(tokens(3), CultureInfo.InvariantCulture)
                Dim weight As Double = Double.Parse(tokens(4), CultureInfo.InvariantCulture)
                Dim source As String = If(tokens.Length >= 6, tokens(5), "external")

                data.Add(New DistanceRestraint(i0, j0, lower, upper, weight, source))
            Next

            Return data.ToArray()
        End Function

        Public Sub Save(restraints As IEnumerable(Of DistanceRestraint), file As String)
            Dim sb As New StringBuilder()

            Call sb.AppendLine("# i j lower upper weight source  (one based residue indices)")

            For Each item As DistanceRestraint In restraints
                Call sb.AppendLine(item.ToString())
            Next

            Call System.IO.File.WriteAllText(file, sb.ToString())
        End Sub
    End Module
End Namespace