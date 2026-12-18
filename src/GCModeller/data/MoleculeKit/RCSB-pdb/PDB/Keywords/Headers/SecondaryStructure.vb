' Structured records for the PDB secondary-structure keywords (HELIX / SHEET / TURN).
' The original parser only cached these records as private raw text. These models expose
' the fixed-column fields needed by ribbon/cartoon rendering and by the 3D viewer.
' Column offsets are zero based and refer to the complete PDB record line.
Namespace Keywords

    Public Class HelixRecord

        Public Property Serial As Integer
        Public Property HelixId As String = ""
        Public Property InitResName As String = ""
        Public Property InitChain As Char = " "c
        Public Property InitResSeq As Integer
        Public Property InitICode As Char = " "c
        Public Property EndResName As String = ""
        Public Property EndChain As Char = " "c
        Public Property EndResSeq As Integer
        Public Property EndICode As Char = " "c
        Public Property HelixClass As Integer
        Public Property Length As Integer
        Public Property Comment As String = ""

        Public Overrides Function ToString() As String
            Return $"HELIX {HelixId}: {InitChain}{InitResSeq}{InitICode}-{EndChain}{EndResSeq}{EndICode} ({HelixClass}, {Length} aa)"
        End Function
    End Class

    Public Class SheetRecord
        Public Property Strand As Integer
        Public Property SheetId As String = ""
        Public Property NumStrands As Integer
        Public Property InitChain As Char = " "c
        Public Property InitResSeq As Integer
        Public Property InitICode As Char = " "c
        Public Property InitResName As String = ""
        Public Property EndChain As Char = " "c
        Public Property EndResSeq As Integer
        Public Property EndICode As Char = " "c
        Public Property EndResName As String = ""
        Public Property Sense As String = ""
        Public Property Registration As String = ""

        Public Overrides Function ToString() As String
            Return $"SHEET {SheetID}.{Strand}: {InitChain}{InitResSeq}{InitICode} - {EndChain}{EndResSeq}{EndICode} ({Sense})"
        End Function
    End Class

    Public Class TurnRecord
        Public Property Serial As Integer
        Public Property TurnId As String = ""
        Public Property InitResName As String = ""
        Public Property InitChain As Char = " "c
        Public Property InitResSeq As Integer
        Public Property InitICode As Char = " "c
        Public Property EndResName As String = ""
        Public Property EndChain As Char = " "c
        Public Property EndResSeq As Integer
        Public Property EndICode As Char = " "c
        Public Property TurnType As String = ""

        Public Overrides Function ToString() As String
            Return $"TURN {TurnId}: {InitChain}{InitResSeq}{InitICode} - {EndChain}{EndResSeq}{EndICode} ({TurnType})"
        End Function
    End Class

    ''' <summary>
    ''' Fixed-column parser for the secondary-structure records of a PDB file.
    ''' All offsets are zero based and are taken from the complete record line
    ''' (including the six-character record name).
    ''' </summary>
    Friend Module SecondaryStructureParser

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

        Private Function charField(line As String, start As Integer) As Char
            Dim text As String = field(line, start, 1)

            If String.IsNullOrEmpty(text) Then Return " "c
            Return text(0)
        End Function

        Friend Function ParseHelix(line As String) As HelixRecord
            If String.IsNullOrEmpty(line) Then Return Nothing

            Return New HelixRecord With {
                .Serial = integerField(line, 7, 3),
                .HelixId = field(line, 11, 3).Trim(),
                .InitResName = field(line, 15, 3).Trim(),
                .InitChain = charField(line, 19),
                .InitResSeq = integerField(line, 21, 4),
                .InitICode = charField(line, 26),
                .EndResName = field(line, 28, 3).Trim(),
                .EndChain = charField(line, 32),
                .EndResSeq = integerField(line, 34, 4),
                .EndICode = charField(line, 39),
                .HelixClass = integerField(line, 38, 1),
                .Length = integerField(line, 41, 4),
                .Comment = field(line, 55, 15).Trim()
            }
        End Function

        Friend Function ParseSheet(line As String) As SheetRecord
            If String.IsNullOrEmpty(line) Then Return Nothing

            Return New SheetRecord With {
                .Strand = integerField(line, 7, 3),
                .SheetID = field(line, 11, 3).Trim(),
                .Registration = field(line, 14, 6).Trim(),
                .InitChain = charField(line, 21),
                .InitResSeq = integerField(line, 22, 4),
                .InitICode = charField(line, 27),
                .InitResName = field(line, 29, 3).Trim(),
                .EndChain = charField(line, 33),
                .EndResSeq = integerField(line, 34, 4),
                .EndICode = charField(line, 39),
                .EndResName = field(line, 41, 3).Trim(),
                .Sense = field(line, 45, 3).Trim()
            }
        End Function

        Friend Function ParseTurn(line As String) As TurnRecord
            If String.IsNullOrEmpty(line) Then Return Nothing

            Return New TurnRecord With {
                .Serial = integerField(line, 7, 3),
                .TurnId = field(line, 11, 3).Trim(),
                .InitResName = field(line, 15, 3).Trim(),
                .InitChain = charField(line, 19),
                .InitResSeq = integerField(line, 21, 4),
                .InitICode = charField(line, 26),
                .EndResName = field(line, 28, 3).Trim(),
                .EndChain = charField(line, 32),
                .EndResSeq = integerField(line, 34, 4),
                .EndICode = charField(line, 39),
                .TurnType = field(line, 40, 2).Trim()
            }
        End Function
    End Module

    ''' <summary>
    ''' TURN records. The original parser threw <see cref="NotImplementedException"/>
    ''' on this record type; keeping a dedicated keyword makes such files loadable.
    ''' </summary>
    Public Class Turn : Inherits Keyword

        Private ReadOnly recordList As New List(Of TurnRecord)

        Public Overrides ReadOnly Property Keyword As String
            Get
                Return Keywords.KEYWORD_TURN
            End Get
        End Property

        Public ReadOnly Property Records As IReadOnlyList(Of TurnRecord)
            Get
                Return recordList
            End Get
        End Property

        Friend Shared Function Append(ByRef turn As Turn, line As String) As Turn
            If turn Is Nothing Then turn = New Turn
            Dim record As TurnRecord = SecondaryStructureParser.ParseTurn(line)

            If record IsNot Nothing Then turn.recordList.Add(record)
            Return turn
        End Function
    End Class

End Namespace
