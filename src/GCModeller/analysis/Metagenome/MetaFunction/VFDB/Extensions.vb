Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Interops.NCBI.Extensions.Pipeline

Namespace VFDB

    Public Module Extensions

        <Extension>
        Public Iterator Function MakeVFAnnotation(blastp As IEnumerable(Of RankTerm), Optional vfdb As Dictionary(Of String, VFDBInfo) = Nothing) As IEnumerable(Of VFAnnotation)
            For Each hit As RankTerm In blastp.SafeQuery
                Yield VFAnnotation.Create(hit, vfdb)
            Next
        End Function
    End Module
End Namespace