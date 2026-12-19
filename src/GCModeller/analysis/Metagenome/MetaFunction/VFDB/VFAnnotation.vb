Imports SMRUCC.genomics.Interops.NCBI.Extensions.Pipeline

Namespace VFDB

    Public Class VFAnnotation

        Public Property query_id As String
        Public Property vf_id As String
        Public Property vf_cluster As String
        Public Property category As String
        Public Property score As Double
        Public Property supports As String()
        Public Property top As String

        Public Shared Function Create(blastp As RankTerm, Optional vfinfo As Dictionary(Of String, VFDBInfo) = Nothing) As VFAnnotation
            Dim vfid As String = blastp.term
            Dim vf As VFDBInfo = vfinfo.TryGetValue(vfid)
            Dim anno As New VFAnnotation With {
                .query_id = blastp.queryName,
                .category = vf?.VFcategory,
                .score = blastp.score,
                .supports = blastp.source,
                .top = blastp.topHit,
                .vf_cluster = vf?.VFCID,
                .vf_id = vfid
            }

            Return anno
        End Function

    End Class
End Namespace