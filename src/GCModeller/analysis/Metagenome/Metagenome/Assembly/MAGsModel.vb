#Region "Microsoft.VisualBasic::f2a96c4b7d10583e9c46a7b0d381e5f4, analysis\Metagenome\Metagenome\Assembly\MAGsModel.vb"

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

    '     Class MAGsBin
    ' 
    '         Properties: BinID, Contigs, TotalLength, GCContent, N50
    ' 

    '     Class AssemblyResult
    ' 
    '         Properties: Contigs, Bins, ReadCount, Options, TotalLength, ContigN50
    ' 
    '         Function: GetBin
    ' 

    '     Module AssemblyStatistics
    ' 
    '         Function: N50, GCContent, GCContentOf
    ' 
    ' /********************************************************************************/

#End Region

Imports System
Imports System.Linq
Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace Assembly

    ''' <summary>
    ''' A candidate MAG bin produced by the composition based clustering of contigs.
    ''' </summary>
    Public Class MAGsBin

        ''' <summary>
        ''' Identifier of this bin, e.g. MAG_1.
        ''' </summary>
        Public Property BinID As String

        ''' <summary>
        ''' Contigs assigned to this bin.
        ''' </summary>
        Public Property Contigs As List(Of FastaSeq)

        ''' <summary>
        ''' Total assembled length of all contigs in this bin.
        ''' </summary>
        Public ReadOnly Property TotalLength As Integer
            Get
                If Contigs Is Nothing Then
                    Return 0
                End If

                Return Contigs.Sum(Function(contig) contig.SequenceData.Length)
            End Get
        End Property

        ''' <summary>
        ''' GC content over all unambiguous A/T/G/C bases in the bin.
        ''' </summary>
        Public ReadOnly Property GCContent As Double
            Get
                Return AssemblyStatistics.GCContentOf(Contigs)
            End Get
        End Property

        ''' <summary>
        ''' N50 length of the contigs in this bin.
        ''' </summary>
        Public ReadOnly Property N50 As Integer
            Get
                Return AssemblyStatistics.N50(Contigs.Select(Function(contig) contig.SequenceData.Length))
            End Get
        End Property

        ''' <summary>
        ''' Creates an empty bin.
        ''' </summary>
        Public Sub New()
            Me.Contigs = New List(Of FastaSeq)()
        End Sub

        ''' <summary>
        ''' Creates a bin with the given identifier and contigs.
        ''' </summary>
        Public Sub New(binID As String, contigs As IEnumerable(Of FastaSeq))
            Me.BinID = binID
            Me.Contigs = If(contigs Is Nothing, New List(Of FastaSeq)(), contigs.ToList())
        End Sub

        Public Overrides Function ToString() As String
            Return $"{BinID}: {Contigs.Count} contigs, {TotalLength} bp"
        End Function

    End Class

    ''' <summary>
    ''' Complete result of a metagenome assembly and binning run.
    ''' </summary>
    Public Class AssemblyResult

        ''' <summary>
        ''' Assembled contigs that passed the length filter.
        ''' </summary>
        Public Property Contigs As FastaSeq()

        ''' <summary>
        ''' MAG candidate bins.
        ''' </summary>
        Public Property Bins As MAGsBin()

        ''' <summary>
        ''' Number of clean reads consumed by the assembler.
        ''' </summary>
        Public Property ReadCount As Integer

        ''' <summary>
        ''' Parameters used for this run.
        ''' </summary>
        Public Property Options As AssemblyOptions

        ''' <summary>
        ''' Total length of all retained contigs.
        ''' </summary>
        Public ReadOnly Property TotalLength As Integer
            Get
                If Contigs Is Nothing Then
                    Return 0
                End If

                Return Contigs.Sum(Function(contig) contig.SequenceData.Length)
            End Get
        End Property

        ''' <summary>
        ''' N50 length of all retained contigs.
        ''' </summary>
        Public ReadOnly Property ContigN50 As Integer
            Get
                Return AssemblyStatistics.N50(Contigs.Select(Function(contig) contig.SequenceData.Length))
            End Get
        End Property

        ''' <summary>
        ''' Number of MAG candidate bins.
        ''' </summary>
        Public ReadOnly Property BinCount As Integer
            Get
                Return If(Bins Is Nothing, 0, Bins.Length)
            End Get
        End Property

        ''' <summary>
        ''' Looks up a bin by its identifier.
        ''' </summary>
        Public Function GetBin(binID As String) As MAGsBin
            Return Bins.FirstOrDefault(Function(b) String.Equals(b.BinID, binID, StringComparison.OrdinalIgnoreCase))
        End Function

        ''' <summary>
        ''' Creates an empty result object.
        ''' </summary>
        Public Sub New()
            Me.Contigs = New FastaSeq() {}
            Me.Bins = New MAGsBin() {}
        End Sub

        Public Overrides Function ToString() As String
            Return $"{Contigs.Length} contigs, {TotalLength} bp, {BinCount} MAG bins"
        End Function

    End Class

    ''' <summary>
    ''' Sequence statistics shared by the assembly result and MAG bins.
    ''' </summary>
    Public Module AssemblyStatistics

        ''' <summary>
        ''' Calculates the N50 of a set of sequence lengths.
        ''' </summary>
        Public Function N50(lengths As IEnumerable(Of Integer)) As Integer
            Dim ordered = lengths.Where(Function(len) len > 0).OrderByDescending(Function(len) len).ToArray()

            If ordered.Length = 0 Then
                Return 0
            End If

            Dim threshold As Long = CLng(ordered.Sum(Function(len) CLng(len))) \ 2
            Dim cumulative As Long = 0

            For Each len As Integer In ordered
                cumulative += len

                If cumulative >= threshold Then
                    Return len
                End If
            Next

            Return ordered(ordered.Length - 1)
        End Function

        ''' <summary>
        ''' Calculates GC fraction over unambiguous A/T/G/C characters.
        ''' </summary>
        Public Function GCContent(sequences As IEnumerable(Of String)) As Double
            Dim gc As Long = 0
            Dim at As Long = 0

            For Each sequence As String In sequences
                If sequence Is Nothing Then
                    Continue For
                End If

                For Each baseChar As Char In sequence
                    Select Case Char.ToUpperInvariant(baseChar)
                        Case "G"c, "C"c
                            gc += 1
                        Case "A"c, "T"c
                            at += 1
                    End Select
                Next
            Next

            Dim denominator As Long = gc + at

            Return If(denominator = 0, 0.0, gc / denominator)
        End Function

        ''' <summary>
        ''' Calculates GC fraction of a set of FASTA contigs.
        ''' </summary>
        Public Function GCContentOf(contigs As IEnumerable(Of FastaSeq)) As Double
            If contigs Is Nothing Then
                Return 0.0
            End If

            Return GCContent(contigs.Select(Function(contig) contig.SequenceData))
        End Function

    End Module
End Namespace
