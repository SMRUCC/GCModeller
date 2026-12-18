''' <summary>
''' A protein structure selected for end-to-end rendering tests.
''' </summary>
Public Class ProteinCase

    Public Property Name As String = ""
    Public Property Source As String = "RCSB"
    Public Property Accession As String = ""
    Public Property Note As String = ""

    Public Overrides Function ToString() As String
        Return $"{Name} ({Source}:{Accession}) - {Note}"
    End Function
End Class

Public Module TestCases

    ''' <summary>
    ''' Structures of different lengths, from a 46-residue crambin to a ~570-residue haemoglobin.
    ''' </summary>
    Public Function All() As List(Of ProteinCase)
        Return New List(Of ProteinCase) From {
            New ProteinCase With {.Name = "1CRN", .Source = "RCSB", .Accession = "1CRN", .Note = "~46 residues, crambin"},
            New ProteinCase With {.Name = "1UBQ", .Source = "RCSB", .Accession = "1UBQ", .Note = "~76 residues, ubiquitin"},
            New ProteinCase With {.Name = "2RN2", .Source = "RCSB", .Accession = "2RN2", .Note = "~155 residues, ribonuclease H"},
            New ProteinCase With {.Name = "4HHB", .Source = "RCSB", .Accession = "4HHB", .Note = "~570 residues, haemoglobin"},
            New ProteinCase With {.Name = "AF-Q5VSL9", .Source = "AlphaFold", .Accession = "Q5VSL9", .Note = "AlphaFold predicted structure"}
        }
    End Function
End Module
