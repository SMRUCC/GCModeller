Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.MoleculeKit.TrRosetta.Protein

Namespace ProteinFolder

    ''' <summary>Result of a complete folding run.</summary>
    Public NotInheritable Class FoldingResult

        Public Property Sequence As ProteinSequence
        Public Property Coordinates As Double()
        Public Property Energy As Double
        Public Property Breakdown As Double()
        Public Property Restraints As DistanceRestraint()
        Public Property Model As Molecule(Of Atom)
        Public Property SaEvaluations As Long
        Public Property ElapsedSeconds As Double
        Public Property GpuAvailable As Boolean
        Public Property Distogram As Distogram
        Public Property ProbabilityCutoff As Double
        Public Property Stage As Integer
        Public Property TrRosettaConstraints As Integer
        Public Property TrRosettaEnergy As Double

        Public Function SavePdb(path As String, Optional title As String = Nothing) As String
            Return StructureBuilder.SavePdb(Model, path, If(title, Sequence.Title))
        End Function

        Public Overrides Function ToString() As String
            Return $"[{Sequence}] E={Energy:F3}, CA={Coordinates.Length \ 3}, t={ElapsedSeconds:F2}s"
        End Function
    End Class

End Namespace