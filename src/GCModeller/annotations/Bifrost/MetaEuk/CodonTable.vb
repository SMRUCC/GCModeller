' ========================================================================
' MODULE 2: CODON TABLE & SIX-FRAME TRANSLATION
' ========================================================================

Imports System.Text

Public Class CodonTable

    Private Shared ReadOnly AminoAcids As String = "ARNDCQEGHILKMFPSTWYV"

    ''' <summary>
    ''' base code table: A=0, C=1, G=2, T/U=3, others=-1
    ''' </summary>
    Private Shared ReadOnly BaseCodes As Integer() = BuildBaseCodes()
    Private Shared ReadOnly CompChars As Char() = BuildCompChars()
    Private Shared ReadOnly StandardTable As Char() = BuildStandardTable()
    Private Shared ReadOnly YeastTable As Char() = BuildYeastTable()

    Private Shared Function BuildBaseCodes() As Integer()
        Dim codes(255) As Integer
        For i As Integer = 0 To codes.Length - 1
            codes(i) = -1
        Next
        codes(AscW("A"c)) = 0 : codes(AscW("a"c)) = 0
        codes(AscW("C"c)) = 1 : codes(AscW("c"c)) = 1
        codes(AscW("G"c)) = 2 : codes(AscW("g"c)) = 2
        codes(AscW("T"c)) = 3 : codes(AscW("t"c)) = 3
        codes(AscW("U"c)) = 3 : codes(AscW("u"c)) = 3
        Return codes
    End Function

    Private Shared Function BuildCompChars() As Char()
        Dim map(255) As Char
        For i As Integer = 0 To 255
            map(i) = "N"c
        Next
        map(AscW("A"c)) = "T"c : map(AscW("a"c)) = "T"c
        map(AscW("T"c)) = "A"c : map(AscW("t"c)) = "A"c
        map(AscW("U"c)) = "A"c : map(AscW("u"c)) = "A"c
        map(AscW("G"c)) = "C"c : map(AscW("g"c)) = "C"c
        map(AscW("C"c)) = "G"c : map(AscW("c"c)) = "G"c
        map(AscW("N"c)) = "N"c : map(AscW("n"c)) = "N"c
        map(AscW("R"c)) = "Y"c : map(AscW("r"c)) = "Y"c
        map(AscW("Y"c)) = "R"c : map(AscW("y"c)) = "R"c
        map(AscW("M"c)) = "K"c : map(AscW("m"c)) = "K"c
        map(AscW("K"c)) = "M"c : map(AscW("k"c)) = "M"c
        map(AscW("S"c)) = "S"c : map(AscW("s"c)) = "S"c
        map(AscW("W"c)) = "W"c : map(AscW("w"c)) = "W"c
        map(AscW("H"c)) = "D"c : map(AscW("h"c)) = "D"c
        map(AscW("D"c)) = "H"c : map(AscW("d"c)) = "H"c
        map(AscW("B"c)) = "V"c : map(AscW("b"c)) = "V"c
        map(AscW("V"c)) = "B"c : map(AscW("v"c)) = "B"c
        Return map
    End Function

    Private Shared Function BuildStandardTable() As Char()
        Dim table(63) As Char

        ' index = codon base0*16 + base1*4 + base2, with A=0, C=1, G=2, T=3
        Const T As String = "TTT" : Const TTC As String = "TTC"
        Dim raw As String =
            "TTT:F,TTC:F,TTA:L,TTG:L," &
            "TCT:S,TCC:S,TCA:S,TCG:S," &
            "TAT:Y,TAC:Y,TAA:*,TAG:*," &
            "TGT:C,TGC:C,TGA:*,TGG:W," &
            "CTT:L,CTC:L,CTA:L,CTG:L," &
            "CCT:P,CCC:P,CCA:P,CCG:P," &
            "CAT:H,CAC:H,CAA:Q,CAG:Q," &
            "CGT:R,CGC:R,CGA:R,CGG:R," &
            "ATT:I,ATC:I,ATA:I,ATG:M," &
            "ACT:T,ACC:T,ACA:T,ACG:T," &
            "AAT:N,AAC:N,AAA:K,AAG:K," &
            "AGT:S,AGC:S,AGA:R,AGG:R," &
            "GTT:V,GTC:V,GTA:V,GTG:V," &
            "GCT:A,GCC:A,GCA:A,GCG:A," &
            "GAT:D,GAC:D,GAA:E,GAG:E," &
            "GGT:G,GGC:G,GGA:G,GGG:G"

        Dim items = raw.Split(","c)
        For Each item As String In items
            Dim parts = item.Split(":"c)
            Dim codon = parts(0)
            Dim idx = BaseCodes(AscW(codon(0))) * 16 + BaseCodes(AscW(codon(1))) * 4 + BaseCodes(AscW(codon(2)))
            table(idx) = parts(1)(0)
        Next

        Return table
    End Function

    Private Shared Function BuildYeastTable() As Char()
        Dim table = CType(BuildStandardTable().Clone, Char())
        ' NCBI translation table 12 (Alternative Yeast Nuclear): CTG = Ser
        Dim idx = BaseCodes(AscW("C"c)) * 16 + BaseCodes(AscW("T"c)) * 4 + BaseCodes(AscW("G"c))
        table(idx) = "S"c
        Return table
    End Function

    Private Shared Function GetTable(geneticCode As Integer) As Char()
        If geneticCode = 12 Then Return YeastTable
        Return StandardTable
    End Function

    ''' <summary>Translate a single codon to amino acid; 'X' for unknown</summary>
    Public Shared Function TranslateCodon(codon As String, Optional geneticCode As Integer = 1) As Char
        If codon.Length <> 3 Then Return "X"c
        Dim b0 = BaseCodes(AscW(codon(0)))
        Dim b1 = BaseCodes(AscW(codon(1)))
        Dim b2 = BaseCodes(AscW(codon(2)))
        If b0 < 0 OrElse b1 < 0 OrElse b2 < 0 Then Return "X"c
        Return GetTable(geneticCode)(b0 * 16 + b1 * 4 + b2)
    End Function

    ''' <summary>Translate a DNA sequence in one reading frame</summary>
    Public Shared Function Translate(dna As String, frameOffset As Integer, Optional geneticCode As Integer = 1) As String
        Dim table = GetTable(geneticCode)
        If frameOffset >= dna.Length Then Return String.Empty

        Dim aaCount = (dna.Length - frameOffset) \ 3
        If aaCount <= 0 Then Return String.Empty

        Dim buffer(aaCount - 1) As Char
        Dim p As Integer = 0
        Dim i As Integer = frameOffset

        While i + 2 < dna.Length
            Dim b0 = BaseCodes(AscW(dna(i)))
            Dim b1 = BaseCodes(AscW(dna(i + 1)))
            Dim b2 = BaseCodes(AscW(dna(i + 2)))
            If b0 < 0 OrElse b1 < 0 OrElse b2 < 0 Then
                buffer(p) = "X"c
            Else
                buffer(p) = table(b0 * 16 + b1 * 4 + b2)
            End If
            p += 1
            i += 3
        End While

        Return New String(buffer, 0, p)
    End Function

    ''' <summary>Get reverse complement of a DNA sequence</summary>
    Public Shared Function ReverseComplement(dna As String) As String
        Dim len = dna.Length
        Dim buffer(len - 1) As Char
        For i As Integer = 0 To len - 1
            buffer(i) = CompChars(AscW(dna(len - 1 - i)))
        Next
        Return New String(buffer)
    End Function

End Class
