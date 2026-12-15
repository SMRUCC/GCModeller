Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Data

    ''' <summary>
    ''' One row of the original CataPro data table, containing the enzyme sequence, substrate SMILES, kinetic parameters, and clustering fold number.
    ''' </summary>
    ''' <remarks>
    ''' The column names match the headers of the <c>datasets/*.csv</c> files in the Python version of CataPro so that rows can be loaded via <c>LoadCsv</c> reflection.
    ''' </remarks>
    Public Class CataProSample

        ''' <summary>
        ''' Enzyme Commission (EC) number of the enzyme.
        ''' </summary>
        <Column("EC")>
        Public Property EC As String

        ''' <summary>
        ''' Enzyme type label, such as wild-type or mutant.
        ''' </summary>
        <Column("EnzymeType")>
        Public Property EnzymeType As String

        ''' <summary>
        ''' Source organism of the enzyme.
        ''' </summary>
        <Column("Organism")>
        Public Property Organism As String

        ''' <summary>
        ''' Amino acid sequence of the enzyme.
        ''' </summary>
        <Column("Sequence")>
        Public Property Sequence As String

        ''' <summary>
        ''' Name of the substrate.
        ''' </summary>
        <Column("Substrate")>
        Public Property Substrate As String

        ''' <summary>
        ''' SMILES string representing the substrate molecule.
        ''' </summary>
        <Column("Smiles")>
        Public Property Smiles As String

        ''' <summary>
        ''' UniProt accession identifier of the enzyme.
        ''' </summary>
        <Column("UniProtID")>
        Public Property UniProtID As String

        ''' <summary>
        ''' Turnover number (kcat) value in units of s^-1.
        ''' </summary>
        <Column("kcat(s^-1)")>
        Public Property Kcat As Double

        ''' <summary>
        ''' Michaelis constant (Km) value in units of M.
        ''' </summary>
        <Column("Km(M)")>
        Public Property Km As Double

        ''' <summary>
        ''' Cross-validation fold assignment (0 to 9).
        ''' </summary>
        <Column("fold")>
        Public Property Fold As Double

        ''' <summary>
        ''' Gets the sample identifier in the same format as <c>predict.py</c>: <c>UniProtID_EnzymeType</c>.
        ''' </summary>
        Public ReadOnly Property SampleId As String
            Get
                Return UniProtID & "_" & EnzymeType
            End Get
        End Property

        ''' <summary>
        ''' Gets log10(kcat / s^-1), or NaN when <see cref="Kcat"/> is not positive.
        ''' </summary>
        Public ReadOnly Property LogKcat As Double
            Get
                If Kcat <= 0 Then Return Double.NaN
                Return Math.Log10(Kcat)
            End Get
        End Property

        ''' <summary>
        ''' Gets log10(Km / mM). The raw Km value in the source table is in M, so it is converted to mM before taking the logarithm.
        ''' </summary>
        Public ReadOnly Property LogKm As Double
            Get
                If Km <= 0 Then Return Double.NaN
                Return Math.Log10(Km * 1000.0)
            End Get
        End Property

        ''' <summary>
        ''' Gets log10(kcat/Km), which equals log10(kcat) - log10(Km) as in the Python implementation, or NaN when either component is NaN.
        ''' </summary>
        Public ReadOnly Property LogActivity As Double
            Get
                Dim a As Double = LogKcat
                Dim b As Double = LogKm

                If Double.IsNaN(a) OrElse Double.IsNaN(b) Then Return Double.NaN
                Return a - b
            End Get
        End Property

        ''' <summary>
        ''' Gets the fold assignment rounded to an integer index (0 to 9).
        ''' </summary>
        Public ReadOnly Property FoldIndex As Integer
            Get
                Return CInt(Math.Round(Fold))
            End Get
        End Property

    End Class

End Namespace
