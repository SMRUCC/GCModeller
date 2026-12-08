Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Data

    ''' <summary>
    ''' CataPro 原始数据表格中的一行：酶序列、底物 SMILES、动力学参数与聚类折号。
    ''' </summary>
    ''' <remarks>
    ''' 列名与 Python 版 CataPro 的 datasets/*.csv 表头保持一致，便于通过 LoadCsv 反射加载。
    ''' </remarks>
    Public Class CataProSample

        <Column("EC")>
        Public Property EC As String

        <Column("EnzymeType")>
        Public Property EnzymeType As String

        <Column("Organism")>
        Public Property Organism As String

        <Column("Sequence")>
        Public Property Sequence As String

        <Column("Substrate")>
        Public Property Substrate As String

        <Column("Smiles")>
        Public Property Smiles As String

        <Column("UniProtID")>
        Public Property UniProtID As String

        <Column("kcat(s^-1)")>
        Public Property Kcat As Double

        <Column("Km(M)")>
        Public Property Km As Double

        <Column("fold")>
        Public Property Fold As Double

        ''' <summary>与 predict.py 一致的样本标识：UniProtID_EnzymeType。</summary>
        Public ReadOnly Property SampleId As String
            Get
                Return UniProtID & "_" & EnzymeType
            End Get
        End Property

        ''' <summary>log10(kcat / s^-1)。</summary>
        Public ReadOnly Property LogKcat As Double
            Get
                If Kcat <= 0 Then Return Double.NaN
                Return Math.Log10(Kcat)
            End Get
        End Property

        ''' <summary>log10(Km / mM)，原始表格的 Km 单位是 M。</summary>
        Public ReadOnly Property LogKm As Double
            Get
                If Km <= 0 Then Return Double.NaN
                Return Math.Log10(Km * 1000.0)
            End Get
        End Property

        ''' <summary>log10(kcat/Km)，在 Python 版中等于 log10(kcat) - log10(Km)。</summary>
        Public ReadOnly Property LogActivity As Double
            Get
                Dim a As Double = LogKcat
                Dim b As Double = LogKm

                If Double.IsNaN(a) OrElse Double.IsNaN(b) Then Return Double.NaN
                Return a - b
            End Get
        End Property

        ''' <summary>CSV 的 fold 列取值（0-9）。</summary>
        Public ReadOnly Property FoldIndex As Integer
            Get
                Return CInt(Math.Round(Fold))
            End Get
        End Property

    End Class

End Namespace
