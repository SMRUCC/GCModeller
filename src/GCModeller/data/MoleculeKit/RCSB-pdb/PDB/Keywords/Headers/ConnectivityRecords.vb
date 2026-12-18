' Structured models for the PDB SSBOND and LINK records, which describe
' disulphide bridges and non-standard covalent links. Column offsets are
' zero based and refer to the complete PDB record line.
Namespace Keywords

    Public Class SSBondRecord
        Public Property Serial As Integer
        Public Property ResName1 As String = ""
        Public Property Chain1 As Char = " "c
        Public Property ResSeq1 As Integer
        Public Property ICode1 As Char = " "c
        Public Property ResName2 As String = ""
        Public Property Chain2 As Char = " "c
        Public Property ResSeq2 As Integer
        Public Property ICode2 As Char = " "c
        Public Property Distance As Double

        Public Overrides Function ToString() As String
            Return $"SSBOND {Chain1}{ResSeq1}{ICode1} - {Chain2}{ResSeq2}{ICode2} ({Distance:F2})"
        End Function
    End Class

    Public Class LinkRecord
        Public Property AtomName1 As String = ""
        Public Property AltLoc1 As Char = " "c
        Public Property ResName1 As String = ""
        Public Property Chain1 As Char = " "c
        Public Property ResSeq1 As Integer
        Public Property ICode1 As Char = " "c
        Public Property AtomName2 As String = ""
        Public Property AltLoc2 As Char = " "c
        Public Property ResName2 As String = ""
        Public Property Chain2 As Char = " "c
        Public Property ResSeq2 As Integer
        Public Property ICode2 As Char = " "c
        Public Property Distance As Double

        Public Overrides Function ToString() As String
            Return $"LINK {ResName1} {Chain1}{ResSeq1} - {ResName2} {Chain2}{ResSeq2}"
        End Function
    End Class

    Friend Module ConnectivityRecordParser

        Private Function field(line As String, start As Integer, length As Integer) As String
            If line Is Nothing OrElse line.Length <= start Then Return ""
            If line.Length <= start + length Then Return line.Substring(start)
            Return line.Substring(start, length)
        End Function

        Private Function integerField(line As String, start As Integer, length As Integer) As Integer
            Dim value As Integer = 0
            Integer.TryParse(field(line, start, length).Trim(), value)
            Return value
        End Function

        Private Function doubleField(line As String, start As Integer, length As Integer) As Double
            Dim value As Double = 0
            Double.TryParse(field(line, start, length).Trim(), value)
            Return value
        End Function

        Private Function charField(line As String, start As Integer) As Char
            Dim text As String = field(line, start, 1)
            Return If(String.IsNullOrEmpty(text), " "c, text(0))
        End Function

        Friend Function ParseSSBond(line As String) As SSBondRecord
            If String.IsNullOrEmpty(line) Then Return Nothing

            Return New SSBondRecord With {
                .Serial = integerField(line, 7, 3),
                .ResName1 = field(line, 14, 3).Trim(),
                .Chain1 = charField(line, 19),
                .ResSeq1 = integerField(line, 21, 4),
                .ICode1 = charField(line, 26),
                .ResName2 = field(line, 29, 3).Trim(),
                .Chain2 = charField(line, 34),
                .ResSeq2 = integerField(line, 36, 4),
                .ICode2 = charField(line, 41),
                .Distance = doubleField(line, 50, 6)
            }
        End Function

        Friend Function ParseLink(line As String) As LinkRecord
            If String.IsNullOrEmpty(line) Then Return Nothing

            Return New LinkRecord With {
                .AtomName1 = field(line, 12, 4).Trim(),
                .AltLoc1 = charField(line, 17),
                .ResName1 = field(line, 18, 3).Trim(),
                .Chain1 = charField(line, 21),
                .ResSeq1 = integerField(line, 22, 4),
                .ICode1 = charField(line, 26),
                .AtomName2 = field(line, 29, 4).Trim(),
                .AltLoc2 = charField(line, 33),
                .ResName2 = field(line, 34, 3).Trim(),
                .Chain2 = charField(line, 37),
                .ResSeq2 = integerField(line, 38, 4),
                .ICode2 = charField(line, 42),
                .Distance = doubleField(line, 50, 6)
            }
        End Function
    End Module
End Namespace
