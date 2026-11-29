#Region "Microsoft.VisualBasic::a5d81c0f4b2e6793cd84f01a6b95e327, analysis\Metagenome\Metagenome\Assembly\ContigBinning.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:

    '     Module ContigBinning
    ' 
    '         Function: BinContigs, CompositionVector, TryGetKmerIndex, BaseCode
    ' 
    ' /********************************************************************************/

#End Region

Imports System
Imports System.Linq
Imports Microsoft.VisualBasic.DataMining.ComponentModel.EntityModels
Imports Microsoft.VisualBasic.DataMining.KMeans
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.NucleotideModels
Imports SMRUCC.genomics.SequenceModel.Slicer

Namespace Assembly

    ''' <summary>
    ''' Composition based binning of assembled contigs into MAG candidates.
    ''' The De Bruijn graph assembler does not retain read coverage information,
    ''' so canonical k-mer frequencies are used as the clustering signal.
    ''' </summary>
    Public Module ContigBinning

        ''' <summary>
        ''' Clusters contigs into MAG candidate bins by PAM/K-Medoids.
        ''' </summary>
        ''' <param name="contigs">Assembled contigs that already passed length filtering.</param>
        ''' <param name="binCount">Expected number of bins; reduced to the contig count if needed.</param>
        ''' <param name="featureK">k-mer size of the composition vector, four by default.</param>
        ''' <param name="maxIterations">Maximum number of clustering iterations.</param>
        ''' <returns>One bin per non-empty cluster, ordered by cluster index.</returns>
        Public Function BinContigs(contigs As IEnumerable(Of FastaSeq),
                                   Optional binCount As Integer = 5,
                                   Optional featureK As Integer = 4,
                                   Optional maxIterations As Integer = 1000) As MAGsBin()
            Dim contigList As FastaSeq() = If(contigs Is Nothing, New FastaSeq() {}, contigs.Where(Function(c) c IsNot Nothing).ToArray())

            If contigList.Length = 0 Then
                Return New MAGsBin() {}
            End If

            Dim effectiveK As Integer = Math.Min(Math.Max(binCount, 1), contigList.Length)
            Dim dimension As Integer = CInt(Math.Pow(4, featureK)) + 1
            Dim entities As ClusterEntity() = contigList _
                .Select(Function(contig, index)
                             Return New ClusterEntity With {
                                 .uid = index.ToString("D6"),
                                 .entityVector = CompositionVector(contig.SequenceData, featureK, dimension)
                             }
                         End Function) _
                .ToArray()

            Dim clustered As ClusterEntity() = entities.DoKMedoids(effectiveK, maxIterations)
            Dim bins As MAGsBin() = clustered _
                .GroupBy(Function(entity) entity.cluster) _
                .OrderBy(Function(group) group.Key) _
                .Select(Function(group, index)
                             Dim members As IEnumerable(Of FastaSeq) = group _
                                 .Select(Function(entity) contigList(Integer.Parse(entity.uid)))

                             Return New MAGsBin($"MAG_{index + 1}", members)
                         End Function) _
                .ToArray()

            Return bins
        End Function

        ''' <summary>
        ''' Builds a canonical k-mer relative frequency vector with GC content
        ''' appended as an extra dimension.
        ''' </summary>
        Public Function CompositionVector(sequence As String, Optional featureK As Integer = 4) As Double()
            Dim dimension As Integer = CInt(Math.Pow(4, featureK)) + 1

            Return CompositionVector(sequence, featureK, dimension)
        End Function

        Private Function CompositionVector(sequence As String, featureK As Integer, dimension As Integer) As Double()
            Dim vector As Double() = New Double(dimension - 1) {}
            Dim counts As Integer() = New Integer(dimension - 2) {}

            If Not String.IsNullOrEmpty(sequence) Then
                Dim total As Integer = 0
                Dim upperSequence As String = sequence.ToUpperInvariant()

                For Each kmer As String In KSeq.KmerSpans(upperSequence, featureK)
                    Dim canonicalKmer As String = NucleicAcid.Canonical(kmer)
                    Dim kmerIndex As Integer = 0

                    If Not TryGetKmerIndex(canonicalKmer, featureK, kmerIndex) Then
                        Continue For
                    End If

                    counts(kmerIndex) += 1
                    total += 1
                Next

                If total > 0 Then
                    For i As Integer = 0 To counts.Length - 1
                        vector(i) = counts(i) / CDbl(total)
                    Next
                End If

                vector(dimension - 1) = AssemblyStatistics.GCContent({sequence})
            End If

            Return vector
        End Function

        Private Function TryGetKmerIndex(kmer As String, k As Integer, ByRef index As Integer) As Boolean
            If kmer Is Nothing OrElse kmer.Length <> k Then
                Return False
            End If

            Dim code As Integer = 0

            For Each baseChar As Char In kmer
                Dim baseCode As Integer = GetBaseCode(baseChar)

                If baseCode < 0 Then
                    Return False
                End If

                code = code * 4 + baseCode
            Next

            index = code

            Return True
        End Function

        Private Function GetBaseCode(baseChar As Char) As Integer
            Select Case baseChar
                Case "A"c
                    Return 0
                Case "C"c
                    Return 1
                Case "G"c
                    Return 2
                Case "T"c
                    Return 3
                Case Else
                    Return -1
            End Select
        End Function

    End Module
End Namespace
