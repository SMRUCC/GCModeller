#Region "Microsoft.VisualBasic::91b4e7a3d50c6f8b21a9d0e47c36b518, analysis\Metagenome\Metagenome\Assembly\MetagenomeAssembly.vb"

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

    '     Module MetagenomeAssembly
    ' 
    '         Function: AssembleReads, ReadFastQ, ExportMAGs, AssembleFastQ
    ' 
    ' /********************************************************************************/

#End Region

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.Net.Http
Imports Microsoft.VisualBasic.Parallel.Linq
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.genomics.SequenceModel.FQ
Imports SMRUCC.genomics.SequenceModel.Graph

Namespace Assembly

    ''' <summary>
    ''' End-to-end metagenome assembly workflow: clean reads are assembled into
    ''' contigs with a De Bruijn graph, then binned into MAG candidates by
    ''' composition similarity.
    ''' </summary>
    Public Module MetagenomeAssembly

        ''' <summary>
        ''' Assembles already quality-controlled reads and bins the resulting contigs.
        ''' </summary>
        ''' <param name="reads">Clean FastQ reads.</param>
        ''' <param name="options">Assembly and binning parameters.</param>
        ''' <param name="readFilter">
        ''' Optional predicate for an extra read-level filter. By default no
        ''' additional quality control is applied because the input is expected
        ''' to be already cleaned.
        ''' </param>
        Public Function AssembleReads(reads As IEnumerable(Of FastQ),
                                      Optional options As AssemblyOptions = Nothing,
                                      Optional readFilter As Func(Of FastQ, Boolean) = Nothing) As AssemblyResult
            Dim opts As AssemblyOptions = If(options, New AssemblyOptions()).Validate()
            Dim source As IEnumerable(Of FastQ) = If(reads, Enumerable.Empty(Of FastQ)())

            If readFilter IsNot Nothing Then
                source = source.Where(readFilter)
            End If

            Dim readArray As FastQ() = source.ToArray()
            Dim result As New AssemblyResult With {
                .ReadCount = readArray.Length,
                .Options = opts
            }

            If readArray.Length = 0 Then
                Return result
            End If

            Dim assembler As New DeBruijnGraph(
                TqdmWrapper.Wrap(Of FastQ)(readArray, total:=readArray.Length),
                opts.K,
                opts.MinKmerCount
            )
            Dim uniqueSequences As New HashSet(Of String)()
            Dim contigs As New List(Of FastaSeq)()
            Dim contigIndex As Integer = 0

            For Each sequence As String In assembler.AssembleContigs()
                If String.IsNullOrEmpty(sequence) OrElse sequence.Length < opts.MinContigLength Then
                    Continue For
                End If
                If Not uniqueSequences.Add(sequence) Then
                    Continue For
                End If

                contigIndex += 1
                contigs.Add(New FastaSeq(sequence, $"contig_{contigIndex:D5}"))
            Next

            result.Contigs = contigs.ToArray()
            result.Bins = ContigBinning.BinContigs(result.Contigs, opts.BinCount, opts.FeatureK, opts.MaxIterations)

            Return result
        End Function

        ''' <summary>
        ''' Reads a FastQ file, transparently decompressing gzip input.
        ''' </summary>
        Public Iterator Function ReadFastQ(path As String, Optional enableGzip As Boolean = True) As IEnumerable(Of FastQ)
            If String.IsNullOrEmpty(path) OrElse Not File.Exists(path) Then
                Throw New FileNotFoundException("FastQ file not found", path)
            End If

            If enableGzip AndAlso path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) Then
                Using rawStream As System.IO.Stream = path.Open(FileMode.Open, readOnly:=True)
                    Using unzipped As MemoryStream = rawStream.UnGzipStream()
                        For Each lines As String() In TaskPartitions.SplitIterator(
                            unzipped.IterateAllLines(verbose:=False, tqdm_wrap:=False),
                            4,
                            echo:=False
                        )
                            If lines.Length < 4 Then
                                Throw New InvalidDataException($"Truncated FastQ record in {path}")
                            End If

                            Yield FastQ.FastQParser(lines)
                        Next
                    End Using
                End Using
            Else
                For Each read As FastQ In FastQFile.LoadStream(path)
                    Yield read
                Next
            End If
        End Function

        ''' <summary>
        ''' Exports every MAG bin as an individual FASTA file and writes a TSV summary.
        ''' </summary>
        ''' <returns>Paths of the generated files, including the summary table.</returns>
        Public Function ExportMAGs(result As AssemblyResult, outputDir As String) As String()
            If result Is Nothing Then
                Throw New ArgumentNullException(NameOf(result))
            End If
            If String.IsNullOrEmpty(outputDir) Then
                Throw New ArgumentException("output directory cannot be empty", NameOf(outputDir))
            End If

            Directory.CreateDirectory(outputDir)

            Dim written As New List(Of String)()

            For Each bin As MAGsBin In If(result.Bins, New MAGsBin() {})
                Dim safeID As String = New String(bin.BinID.Where(Function(ch) Not Path.GetInvalidFileNameChars().Contains(ch)).ToArray())
                Dim fastaPath As String = Path.Combine(outputDir, $"{safeID}.fa")

                Call New FastaFile(bin.Contigs).Save(fastaPath)
                written.Add(fastaPath)
            Next

            Dim summaryPath As String = Path.Combine(outputDir, "MAGs_summary.tsv")
            Dim summary As New List(Of String) From {"bin_id	contig_count	total_length	gc_content	n50"}

            For Each bin As MAGsBin In If(result.Bins, New MAGsBin() {})
                summary.Add(String.Join(vbTab, {
                    bin.BinID,
                    bin.Contigs.Count.ToString(),
                    bin.TotalLength.ToString(),
                    bin.GCContent.ToString("F4"),
                    bin.N50.ToString()
                }))
            Next

            Call File.WriteAllLines(summaryPath, summary)
            written.Add(summaryPath)

            Return written.ToArray()
        End Function

        ''' <summary>
        ''' Convenience entry point: read a FastQ file, run the workflow and export MAGs.
        ''' </summary>
        Public Function AssembleFastQ(fastqPath As String,
                                      outputDir As String,
                                      Optional options As AssemblyOptions = Nothing) As AssemblyResult
            Dim opts As AssemblyOptions = If(options, New AssemblyOptions()).Validate()
            Dim result As AssemblyResult = AssembleReads(ReadFastQ(fastqPath, opts.EnableGzip), opts)

            Call ExportMAGs(result, outputDir)

            Return result
        End Function

    End Module
End Namespace
