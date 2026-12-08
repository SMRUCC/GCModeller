Imports System.IO
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps
Imports Microsoft.VisualBasic.Data.Framework.Extensions

Namespace T5

    ''' <summary>CataPro 原始数据表的行模型，只保留 T5 语料需要的两列。</summary>
    Public Class CorpusRow

        <Column("Sequence")>
        Public Property Sequence As String

        <Column("Smiles")>
        Public Property Smiles As String

    End Class

    ''' <summary>从 CataPro 数据构建蛋白/SMILES 训练语料与词表。</summary>
    Public Class TrainingCorpus

        Public Property Sequences As New List(Of String)
        Public Property Smiles As New List(Of String)
        Public Property ProteinVocabulary As T5Vocabulary
        Public Property SmilesVocabulary As T5Vocabulary

    End Class

    Public Module CorpusBuilder

        Public Function Load(dataRoot As String,
                            Optional maxSequences As Integer = 0,
                            Optional maxSmiles As Integer = 0) As TrainingCorpus
            Dim datasetDir As String = Path.Combine(dataRoot, "datasets")
            Dim files As String() = {
                Path.Combine(datasetDir, "kcat-data_0.4simi-10fold.csv"),
                Path.Combine(datasetDir, "Km-data_0.4simi-10fold.csv"),
                Path.Combine(datasetDir, "kcat-over-Km-data_0.4simi-10fold.csv")
            }
            Dim seenSequences As New HashSet(Of String)(StringComparer.Ordinal)
            Dim seenSmiles As New HashSet(Of String)(StringComparer.Ordinal)
            Dim sequences As New List(Of String)
            Dim smiles As New List(Of String)

            For Each path As String In files
                If Not File.Exists(path) Then Continue For

                Dim rows As List(Of CorpusRow) = path.LoadCsv(Of CorpusRow)(explicit:=True, mute:=True)

                For Each row As CorpusRow In rows
                    If Not String.IsNullOrWhiteSpace(row.Sequence) AndAlso
                       seenSequences.Add(row.Sequence.Trim().ToUpperInvariant()) Then
                        sequences.Add(row.Sequence.Trim().ToUpperInvariant())
                    End If

                    If Not String.IsNullOrWhiteSpace(row.Smiles) AndAlso seenSmiles.Add(row.Smiles.Trim()) Then
                        smiles.Add(row.Smiles.Trim())
                    End If

                    If maxSequences > 0 AndAlso sequences.Count >= maxSequences AndAlso
                       maxSmiles > 0 AndAlso smiles.Count >= maxSmiles Then
                        Exit For
                    End If
                Next

                If maxSequences > 0 AndAlso sequences.Count >= maxSequences AndAlso
                   maxSmiles > 0 AndAlso smiles.Count >= maxSmiles Then
                    Exit For
                End If
            Next

            If maxSequences > 0 AndAlso sequences.Count > maxSequences Then
                sequences = sequences.Take(maxSequences).ToList()
            End If
            If maxSmiles > 0 AndAlso smiles.Count > maxSmiles Then
                smiles = smiles.Take(maxSmiles).ToList()
            End If

            Return New TrainingCorpus With {
                .Sequences = sequences,
                .Smiles = smiles,
                .ProteinVocabulary = T5Vocabulary.CreateProtein(),
                .SmilesVocabulary = T5Vocabulary.CreateSmiles(smiles)
            }
        End Function

    End Module

End Namespace
