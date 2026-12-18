''' <summary>
''' The simplified secondary-structure state assigned to a residue.
''' </summary>
Public Enum SSState
    Coil
    Helix
    Strand
    Turn
End Enum

Namespace Structures

    ''' <summary>
    ''' Query helper over the structured HELIX / SHEET / TURN records of a PDB document.
    ''' </summary>
    ''' <remarks>
    ''' The original parser only kept these records as private raw text. The records are now
    ''' parsed into <see cref="Keywords.HelixRecord"/>, <see cref="Keywords.SheetRecord"/> and
    ''' <see cref="Keywords.TurnRecord"/> collections, which are exposed through
    ''' <see cref="Global.SMRUCC.genomics.Data.RCSB.PDB.PDB.Helix"/>,
    ''' <see cref="Global.SMRUCC.genomics.Data.RCSB.PDB.PDB.Sheet"/> and
    ''' <see cref="Global.SMRUCC.genomics.Data.RCSB.PDB.PDB.Turn"/>.
    ''' </remarks>
    Public Module SecondaryStructure

        Private Function sameChain(a As Char, b As String) As Boolean
            Dim left As String = If(a = " "c, "", a.ToString().Trim())
            Dim right As String = If(b Is Nothing, "", b.Trim())
            Return String.Equals(left, right, StringComparison.OrdinalIgnoreCase)
        End Function

        Private Function sameCode(a As Char, b As String) As Boolean
            Dim left As String = If(a = " "c, "", a.ToString().Trim())
            Dim right As String = If(b Is Nothing, "", b.Trim())
            Return String.Equals(left, right, StringComparison.OrdinalIgnoreCase)
        End Function

        Private Function inRange(resSeq As Integer, start As Integer, [end] As Integer) As Boolean
            Return resSeq >= Math.Min(start, [end]) AndAlso resSeq <= Math.Max(start, [end])
        End Function

        ''' <summary>
        ''' Resolve the secondary-structure state of a residue.
        ''' </summary>
        ''' <param name="helix">HELIX section of the PDB document.</param>
        ''' <param name="sheet">SHEET section of the PDB document.</param>
        ''' <param name="turn">TURN section of the PDB document.</param>
        ''' <param name="chain">Chain identifier of the residue.</param>
        ''' <param name="resSeq">Residue sequence number.</param>
        ''' <param name="icode">Insertion code of the residue (empty or a single character).</param>
        Public Function GetState(helix As Keywords.Helix, sheet As Keywords.Sheet, turn As Keywords.Turn,
                                 chain As String, resSeq As Integer, Optional icode As String = " ") As SSState
            If Not helix Is Nothing Then
                For Each item As Keywords.HelixRecord In helix.Records
                    If sameChain(item.InitChain, chain) AndAlso sameCode(item.InitICode, icode) AndAlso
                       inRange(resSeq, item.InitResSeq, item.EndResSeq) Then
                        Return SSState.Helix
                    End If
                Next
            End If

            If Not sheet Is Nothing Then
                For Each item As Keywords.SheetRecord In sheet.Records
                    If sameChain(item.InitChain, chain) AndAlso sameCode(item.InitICode, icode) AndAlso
                       inRange(resSeq, item.InitResSeq, item.EndResSeq) Then
                        Return SSState.Strand
                    End If
                Next
            End If

            If Not turn Is Nothing Then
                For Each item As Keywords.TurnRecord In turn.Records
                    If sameChain(item.InitChain, chain) AndAlso sameCode(item.InitICode, icode) AndAlso
                       inRange(resSeq, item.InitResSeq, item.EndResSeq) Then
                        Return SSState.Turn
                    End If
                Next
            End If

            Return SSState.Coil
        End Function

        ''' <summary>
        ''' Resolve the secondary-structure state of a residue from a parsed PDB document.
        ''' </summary>
        Public Function GetState(pdb As Global.SMRUCC.genomics.Data.RCSB.PDB.PDB,
                                 chain As String, resSeq As Integer, Optional icode As String = " ") As SSState
            If pdb Is Nothing Then Return SSState.Coil
            Return GetState(pdb.Helix, pdb.Sheet, pdb.Turn, chain, resSeq, icode)
        End Function

        ''' <summary>
        ''' Whether the document contains at least one structured secondary-structure record.
        ''' </summary>
        Public Function HasRecords(pdb As Global.SMRUCC.genomics.Data.RCSB.PDB.PDB) As Boolean
            If pdb Is Nothing Then Return False
            Return (Not pdb.Helix Is Nothing AndAlso pdb.Helix.Records.Count > 0) OrElse
                   (Not pdb.Sheet Is Nothing AndAlso pdb.Sheet.Records.Count > 0) OrElse
                   (Not pdb.Turn Is Nothing AndAlso pdb.Turn.Records.Count > 0)
        End Function
    End Module
End Namespace
