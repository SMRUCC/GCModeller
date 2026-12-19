Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Linq

Public Class GPRScoreTable

    Public Property geneId As String
    Public Property reactionId As String
    Public Property unmapped_ecnumber As String()
    Public Property gene_mean As Double
    Public Property gene_median As Double
    Public Property gpr_score As Double
    Public Property unmapped As Boolean
    Public Property confidence_level As String
    Public Property evidences As String()
    Public Property evidence_scores As Double()

    Public ReadOnly Property evidence_size As Integer
        Get
            Return evidences.TryCount
        End Get
    End Property

    Public Shared Iterator Function ExtractTable(asso As GeneAssociation) As IEnumerable(Of GPRScoreTable)
        Dim mean As Double = asso.MeanScore
        Dim median As Double = asso.MedianScore

        For Each rxn As KeyValuePair(Of String, ScoredReaction) In asso.Reactions.SafeQuery
            Dim link_reaction = rxn.Value
            Dim evidenceGroup = link_reaction.Evidences _
                .SafeQuery _
                .GroupBy(Function(a) a.Kind) _
                .ToArray

            Yield New GPRScoreTable With {
                .confidence_level = link_reaction.ConfidenceLevel,
                .evidences = evidenceGroup _
                    .Select(Function(e)
                                Return $"{e.Key.ToString}:{(Aggregate i As AssociationEvidence In e Into Sum(i.RawScore)):F2}"
                            End Function) _
                    .ToArray,
                .evidence_scores = evidenceGroup _
                    .Select(Function(e)
                                Return Math.Round((Aggregate i As AssociationEvidence In e Into Average(i.Contribution)), 2)
                            End Function) _
                    .ToArray,
                .geneId = asso.GeneId,
                .gene_mean = mean,
                .gene_median = median,
                .gpr_score = link_reaction.Score,
                .reactionId = link_reaction.Id,
                .unmapped = link_reaction.Unmapped,
                .unmapped_ecnumber = asso.UnmappedECNumbers
            }
        Next
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Public Shared Function ExtractTable(result As IEnumerable(Of GeneAssociation)) As IEnumerable(Of GPRScoreTable)
        Return result.SafeQuery.Select(Function(a) ExtractTable(a)).IteratesALL
    End Function

End Class
