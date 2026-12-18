Namespace Structures

    ''' <summary>
    ''' A residue-level view over the unified atom model.
    ''' </summary>
    Public Class Residue

        Public Property ChainID As String = " "
        Public Property ResSeq As Integer
        Public Property InsertionCode As String = " "
        Public Property ResName As String = ""
        Public Property Atoms As New List(Of Atom)

        ''' <summary>
        ''' A stable key combining chain, residue number and insertion code.
        ''' </summary>
        Public ReadOnly Property Key As String
            Get
                Return $"{If(ChainID, " ").Trim()}:{ResSeq}{If(InsertionCode, " ").Trim()}"
            End Get
        End Property

        ''' <summary>
        ''' The alpha carbon of this residue, or Nothing when absent.
        ''' </summary>
        Public ReadOnly Property CA As Atom
            Get
                Return (From atom In Atoms
                        Where String.Equals(If(atom.AtomName, "").Trim(), "CA", StringComparison.OrdinalIgnoreCase)
                        Select atom).FirstOrDefault()
            End Get
        End Property

        ''' <summary>
        ''' Backbone heavy atoms (N, CA, C, O) of this residue.
        ''' </summary>
        Public ReadOnly Property BackboneAtoms As Atom()
            Get
                Return (From atom In Atoms
                        Where isBackbone(atom)
                        Select atom).ToArray()
            End Get
        End Property

        Private Shared Function isBackbone(atom As Atom) As Boolean
            Dim name As String = If(atom.AtomName, "").Trim().ToUpperInvariant()
            Return name = "N" OrElse name = "CA" OrElse name = "C" OrElse name = "O"
        End Function

        Public Overrides Function ToString() As String
            Return $"{Key} {ResName} ({Atoms.Count} atoms)"
        End Function
    End Class

    ''' <summary>
    ''' Helpers for building residue-level views from flat atom lists.
    ''' </summary>
    Public Module ResidueModel

        ''' <summary>
        ''' Group atoms into residues by chain, residue sequence number and insertion code.
        ''' Alternate locations other than the primary conformation are ignored.
        ''' </summary>
        Public Function GroupResidues(Of T As Atom)(atoms As IEnumerable(Of T)) As List(Of Residue)
            Dim result As New List(Of Residue)

            If atoms Is Nothing Then Return result

            Dim accepted = (From atom As T In atoms
                            Where Not atom.IsWater
                            Where PdbLineParser.AcceptAltLoc(atom.AltLoc)
                            Select atom).ToArray

            Dim groups = From atom As T In accepted
                         Group atom By
                             keyChain = If(atom.ChainID, " ").Trim(),
                             keySeq = atom.ResSeq,
                             keyCode = If(atom.InsertionCode, " ").Trim()
                         Into Group

            For Each item In groups
                Dim members As T() = item.Group.ToArray()

                Call result.Add(New Residue With {
                    .ChainID = item.keyChain,
                    .ResSeq = item.keySeq,
                    .InsertionCode = item.keyCode,
                    .ResName = members(0).ResName,
                    .Atoms = (From a As T In members Select DirectCast(a, Atom)).ToList()
                })
            Next

            Return result.OrderBy(Function(r) r.ChainID) _
                         .ThenBy(Function(r) r.ResSeq) _
                         .ThenBy(Function(r) r.InsertionCode) _
                         .ToList()
        End Function

        ''' <summary>
        ''' Extract a C-alpha trace ordered by chain and residue number.
        ''' </summary>
        Public Function CATrace(Of T As Atom)(atoms As IEnumerable(Of T)) As Residue()
            Return (From residue In GroupResidues(atoms)
                    Where Not residue.CA Is Nothing
                    Select residue).ToArray()
        End Function
    End Module
End Namespace
