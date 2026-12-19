Imports System.Runtime.CompilerServices
Imports SMRUCC.genomics.Interops.NCBI.Extensions.Pipeline

Namespace VFDB

    Public Module Extensions

        <Extension>
        Public Iterator Function MakeVFAnnotation(blastp As IEnumerable(Of RankTerm), Optional vfdb As Dictionary(Of String, VFDBInfo) = Nothing) As IEnumerable(Of VFAnnotation)

        End Function
    End Module
End Namespace