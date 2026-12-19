
''' <summary>
''' Structure comparison metrics between a reference PDB and an AlphaFold3 predicted PDB.
''' </summary>
Public NotInheritable Class Af3StructureComparison

    Public Property ReferencePdb As String
    Public Property PredictedPdb As String
    Public Property ChainId As String
    Public Property ReferenceSequence As String
    Public Property PredictedSequence As String
    Public Property SequenceIdentity As Double
    Public Property ReferenceResidueCount As Integer
    Public Property PredictedResidueCount As Integer
    Public Property ReferenceAtomCount As Integer
    Public Property PredictedAtomCount As Integer
    Public Property CaRmsd As Double
    Public Property ReferenceMeanPlddt As Double
    Public Property PredictedMeanPlddt As Double
    Public Property MeanPlddtAbsDiff As Double

    Public Overrides Function ToString() As String
        Return $"CA RMSD={CaRmsd:F3} A, identity={SequenceIdentity:P1}, residues={PredictedResidueCount}/{ReferenceResidueCount}, atoms={PredictedAtomCount}/{ReferenceAtomCount}"
    End Function

End Class
