''' <summary>Algorithm parameters controllable via command-line</summary>
Public Class MetaEukConfig

    ' --- Fragment Generation ---
    Public Property MinFragmentLength As Integer = 15        ' minimum amino acids per candidate fragment
    Public Property MaxFragmentLength As Integer = 5000      ' maximum amino acids per candidate fragment

    ' --- Homology Search ---
    Public Property EvalueThreshold As Double = 0.001        ' E-value cutoff for the combined optimal exon set
    Public Property MinIdentity As Double = 0.2              ' minimum sequence identity fraction
    Public Property AlignmentBandWidth As Integer = 32       ' band width for banded Smith-Waterman

    ' --- Dynamic Programming ---
    Public Property GapPenaltyLambda As Double = 0.5         ' gap penalty coefficient per missed target AA between exons
    Public Property MaxIntronLength As Integer = 50000       ' maximum intron length in bp
    Public Property MinIntronLength As Integer = 15          ' minimum intron length in bp
    Public Property MinExonScore As Double = 20.0            ' minimum bitscore for an exon to be considered
    Public Property MinExonAaLength As Integer = 11          ' minimum exon length in amino acids
    Public Property MaxAaOverlap As Integer = 10             ' maximum allowed target overlap between consecutive exons
    Public Property MinTargetCoverage As Double = 0.5        ' minimum fraction of the target protein covered by the exon chain

    ' --- Redundancy Removal ---
    Public Property MinExonOverlapFraction As Double = 0.3   ' fraction overlap to consider exons shared

    ' --- Conflict Resolution ---
    Public Property OverlapBpThreshold As Integer = 10       ' bp overlap to trigger conflict resolution

    ' --- Translation ---
    Public Property TranslationTable As Integer = 1          ' NCBI genetic code (1=standard, 12=alternative yeast nuclear)

    ' --- Performance ---
    Public Property Verbose As Boolean = False
    Public Property NumThreads As Integer = 4

End Class
