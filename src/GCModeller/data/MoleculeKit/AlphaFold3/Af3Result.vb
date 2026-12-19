Imports System.IO
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures

''' <summary>
''' One diffusion sample converted into a full-atom structure.
''' </summary>
Public NotInheritable Class Af3Sample

    Public Property Sequence As Af3Sequence
    Public Property Model As Molecule(Of Atom)
    Public Property Pdb As PDB

    ''' <summary>
    ''' Padded atom coordinates [num_tokens, 24, 3] before flattening to output atoms.
    ''' </summary>
    Public Property TokenAtomCoordinates As Single()

    ''' <summary>
    ''' Per-token pLDDT values [num_tokens, 24] in 0..100 scale, or Nothing when unavailable.
    ''' </summary>
    Public Property PredictedLddt As Single()

    Public Property ElapsedSeconds As Double
    Public Property UsedGpu As Boolean

    ''' <summary>
    ''' Serialize this sample to a PDB file using the RCSB-PDB document writer.
    ''' </summary>
    Public Function SavePdb(path As String, Optional title As String = Nothing) As String
        If Model Is Nothing Then Throw New InvalidOperationException("sample has no molecular model")
        Dim outTitle As String = If(String.IsNullOrEmpty(title),
            If(String.IsNullOrEmpty(Sequence?.Title), "AlphaFold3 prediction", Sequence.Title), title)
        Return PdbDocumentWriter.Save(Model, path, outTitle, "AlphaFold3 inference (VB.NET port)")
    End Function

End Class

''' <summary>
''' Result of one AlphaFold3 inference call.
''' </summary>
Public NotInheritable Class Af3Result

    Public Property Sequence As Af3Sequence
    Public Property Options As Af3Options
    Public Property Samples As Af3Sample()
    Public Property ElapsedSeconds As Double
    Public Property UsedGpu As Boolean
    Public Property GpuError As String

    ''' <summary>
    ''' First diffusion sample, kept as the default structure for callers expecting one prediction.
    ''' </summary>
    Public ReadOnly Property Primary As Af3Sample
        Get
            Return If(Samples Is Nothing OrElse Samples.Length = 0, Nothing, Samples(0))
        End Get
    End Property

    ''' <summary>
    ''' Convenience helper writing the primary sample to a PDB file.
    ''' </summary>
    Public Function SavePdb(path As String, Optional title As String = Nothing) As String
        Dim s As Af3Sample = Primary
        If s Is Nothing Then Throw New InvalidOperationException("inference produced no structures")
        Return s.SavePdb(path, title)
    End Function

End Class
