#Region "Microsoft.VisualBasic::c7f3a1d9b8e64f2a9d05c81e7b46a320, analysis\Metagenome\Metagenome\Assembly\AssemblyOptions.vb"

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

    '     Class AssemblyOptions
    ' 
    '         Properties: K, MinKmerCount, MinContigLength, FeatureK, BinCount,
    '                     MaxIterations, EnableGzip
    ' 
    '         Function: Clone, Validate, Create
    ' 
    ' /********************************************************************************/

#End Region

Imports System

Namespace Assembly

    ''' <summary>
    ''' Parameter set for the metagenome reads assembly and MAGs binning workflow.
    ''' </summary>
    Public Class AssemblyOptions

        ''' <summary>
        ''' k-mer size used by the De Bruijn graph assembler. Default is 31.
        ''' </summary>
        Public Property K As Integer = 31

        ''' <summary>
        ''' Minimum occurrence count of a k-mer before it is used as a graph edge.
        ''' Low count k-mers are treated as sequencing errors.
        ''' </summary>
        Public Property MinKmerCount As Integer = 2

        ''' <summary>
        ''' Contigs shorter than this length (bp) are discarded before binning.
        ''' </summary>
        Public Property MinContigLength As Integer = 1000

        ''' <summary>
        ''' k-mer size of the composition feature vector. Four by default,
        ''' which gives the classic 256 dimensional tetranucleotide profile.
        ''' </summary>
        Public Property FeatureK As Integer = 4

        ''' <summary>
        ''' Expected number of MAG candidate bins. Automatically reduced to the
        ''' number of available contigs when necessary.
        ''' </summary>
        Public Property BinCount As Integer = 5

        ''' <summary>
        ''' Maximum number of iterations of the PAM/K-Medoids clustering.
        ''' </summary>
        Public Property MaxIterations As Integer = 1000

        ''' <summary>
        ''' Whether a FastQ file with a .gz suffix is decompressed on the fly.
        ''' </summary>
        Public Property EnableGzip As Boolean = True

        ''' <summary>
        ''' Creates an independent copy of these options.
        ''' </summary>
        Public Function Clone() As AssemblyOptions
            Return New AssemblyOptions With {
                .K = K,
                .MinKmerCount = MinKmerCount,
                .MinContigLength = MinContigLength,
                .FeatureK = FeatureK,
                .BinCount = BinCount,
                .MaxIterations = MaxIterations,
                .EnableGzip = EnableGzip
            }
        End Function

        ''' <summary>
        ''' Validates the numeric ranges and returns the same instance for chaining.
        ''' </summary>
        Public Function Validate() As AssemblyOptions
            If K < 2 Then
                Throw New ArgumentOutOfRangeException(NameOf(K), K, "k-mer size must be at least 2")
            End If
            If MinKmerCount < 1 Then
                Throw New ArgumentOutOfRangeException(NameOf(MinKmerCount), MinKmerCount, "minimum k-mer count must be at least 1")
            End If
            If MinContigLength < 0 Then
                Throw New ArgumentOutOfRangeException(NameOf(MinContigLength), MinContigLength, "minimum contig length cannot be negative")
            End If
            If FeatureK < 2 OrElse FeatureK > 5 Then
                Throw New ArgumentOutOfRangeException(NameOf(FeatureK), FeatureK, "composition k-mer size must be between 2 and 5")
            End If
            If BinCount < 1 Then
                Throw New ArgumentOutOfRangeException(NameOf(BinCount), BinCount, "bin count must be at least 1")
            End If
            If MaxIterations < 1 Then
                Throw New ArgumentOutOfRangeException(NameOf(MaxIterations), MaxIterations, "iteration count must be at least 1")
            End If

            Return Me
        End Function

        ''' <summary>
        ''' Creates a new options object with default values.
        ''' </summary>
        Public Shared Function Create() As AssemblyOptions
            Return New AssemblyOptions()
        End Function

    End Class
End Namespace
