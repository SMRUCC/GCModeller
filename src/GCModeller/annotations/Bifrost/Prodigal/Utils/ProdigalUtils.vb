#Region "Microsoft.VisualBasic::8ec5a2250b2456415bfb8652e0e03b82, annotations\Bifrost\Prodigal\Utils\ProdigalUtils.vb"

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


    ' Code Statistics:

    '   Total Lines: 171
    '    Code Lines: 113 (66.08%)
    ' Comment Lines: 40 (23.39%)
    '    - Xml Docs: 87.50%
    ' 
    '   Blank Lines: 18 (10.53%)
    '     File Size: 6.54 KB


    ' Class SequenceUtils
    ' 
    '     Function: ComputeGcContent, GetCodon, GetUpstreamSequence, HexamerToIndex, IndexToHexamer
    '               InitCodonTable, IsStartCodon, IsStopCodon, ReverseComplement, Translate
    ' 
    ' 
    ' /********************************************************************************/

#End Region

' ============================================================================
' ProdigalUtils.vb - Prodigal VB.NET 基因预测程序 工具类
' 包含：FASTA读取、DNA序列操作、密码子表、模型序列化
' ============================================================================

Imports System.Runtime.CompilerServices
Imports System.Text

''' <summary>
''' DNA序列操作工具类
''' </summary>
Public Class SequenceUtils

    ''' <summary>互补碱基映射表（大小写兼容，输出大写）</summary>
    Private Shared ReadOnly ComplementTable As Char() = InitComplementTable()

    ''' <summary>碱基编码表：A=0, C=1, G=2, T=3，其它=-1（大小写兼容）</summary>
    Private Shared ReadOnly BaseCodeTable As Integer() = InitBaseCodeTable()

    ''' <summary>标准遗传密码表</summary>
    Private Shared ReadOnly CodonTable As Dictionary(Of String, String) = InitCodonTable()

    ''' <summary>按 BaseIndex 编码索引的密码子翻译表（64项）</summary>
    Private Shared ReadOnly CodonLookup As Char() = InitCodonLookup()

    ''' <summary>起始密码子集合</summary>
    Public Shared ReadOnly StartCodons As New HashSet(Of String) From {"ATG", "GTG", "TTG"}

    ''' <summary>终止密码子集合</summary>
    Public Shared ReadOnly StopCodons As New HashSet(Of String) From {"TAA", "TAG", "TGA"}

    Private Shared Function InitComplementTable() As Char()
        Dim map(255) As Char
        For i As Integer = 0 To 255
            map(i) = "N"c
        Next

        Dim pairs As String() = {"AT", "TA", "CG", "GC", "RY", "YR", "MK", "KM", "SS", "WW", "HD", "DH", "BV", "VB", "NN"}
        For Each pair As String In pairs
            map(AscW(pair(0))) = pair(1)
            map(AscW(Char.ToLower(pair(0)))) = pair(1)
        Next

        Return map
    End Function

    Private Shared Function InitBaseCodeTable() As Integer()
        Dim t(255) As Integer
        For i As Integer = 0 To 255
            t(i) = -1
        Next
        t(AscW("A"c)) = 0 : t(AscW("a"c)) = 0
        t(AscW("C"c)) = 1 : t(AscW("c"c)) = 1
        t(AscW("G"c)) = 2 : t(AscW("g"c)) = 2
        t(AscW("T"c)) = 3 : t(AscW("t"c)) = 3
        Return t
    End Function

    Private Shared Function InitCodonLookup() As Char()
        Dim lookup(63) As Char
        Dim bases As Char() = {"A"c, "C"c, "G"c, "T"c}

        For idx As Integer = 0 To 63
            Dim x = idx
            Dim b2 = bases(x Mod 4) : x \= 4
            Dim b1 = bases(x Mod 4) : x \= 4
            Dim b0 = bases(x Mod 4)
            Dim codon As String = New String({b0, b1, b2})
            Dim aa As String = Nothing

            If CodonTable.TryGetValue(codon, aa) AndAlso aa.Length > 0 Then
                lookup(idx) = aa(0)
            Else
                lookup(idx) = "X"c
            End If
        Next

        Return lookup
    End Function

    Private Shared Function InitCodonTable() As Dictionary(Of String, String)
        Dim table As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        ' 标准遗传密码表（细菌）
        Dim entries = {
            "TTT", "F", "TTC", "F", "TTA", "L", "TTG", "L",
            "CTT", "L", "CTC", "L", "CTA", "L", "CTG", "L",
            "ATT", "I", "ATC", "I", "ATA", "I", "ATG", "M",
            "GTT", "V", "GTC", "V", "GTA", "V", "GTG", "V",
            "TCT", "S", "TCC", "S", "TCA", "S", "TCG", "S",
            "CCT", "P", "CCC", "P", "CCA", "P", "CCG", "P",
            "ACT", "T", "ACC", "T", "ACA", "T", "ACG", "T",
            "GCT", "A", "GCC", "A", "GCA", "A", "GCG", "A",
            "TAT", "Y", "TAC", "Y", "TAA", "*", "TAG", "*",
            "CAT", "H", "CAC", "H", "CAA", "Q", "CAG", "Q",
            "AAT", "N", "AAC", "N", "AAA", "K", "AAG", "K",
            "GAT", "D", "GAC", "D", "GAA", "E", "GAG", "E",
            "TGT", "C", "TGC", "C", "TGA", "*", "TGG", "W",
            "CGT", "R", "CGC", "R", "CGA", "R", "CGG", "R",
            "AGT", "S", "AGC", "S", "AGA", "R", "AGG", "R",
            "GGT", "G", "GGC", "G", "GGA", "G", "GGG", "G"
        }
        For i As Integer = 0 To entries.Length - 2 Step 2
            table(entries(i)) = entries(i + 1)
        Next
        Return table
    End Function

    ''' <summary>
    ''' 将单个碱基字符转换为 BaseIndex 编码（A=0, C=1, G=2, T=3），非标准碱基返回 -1
    ''' </summary>
    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Friend Shared Function BaseIndex(c As Char) As Integer
        Dim code As Integer = AscW(c)
        If code >= 0 AndAlso code <= 255 Then
            Return BaseCodeTable(code)
        Else
            Return -1
        End If
    End Function

    ''' <summary>
    ''' 计算反向互补链
    ''' </summary>
    Public Shared Function ReverseComplement(seq As String) As String
        If String.IsNullOrEmpty(seq) Then Return ""
        Dim n As Integer = seq.Length
        Dim rc(n - 1) As Char
        For i As Integer = 0 To n - 1
            Dim code As Integer = AscW(seq(n - 1 - i))
            If code >= 0 AndAlso code <= 255 Then
                rc(i) = ComplementTable(code)
            Else
                rc(i) = "N"c
            End If
        Next
        Return New String(rc)
    End Function

    ''' <summary>
    ''' 翻译核苷酸序列为氨基酸序列
    ''' </summary>
    Public Shared Function Translate(nucSeq As String) As String
        If String.IsNullOrEmpty(nucSeq) Then Return ""
        Dim n As Integer = nucSeq.Length \ 3
        If n <= 0 Then Return ""

        Dim aa(n - 1) As Char
        Dim pos As Integer = 0

        For k As Integer = 0 To n - 1
            Dim b0 As Integer = BaseIndex(nucSeq(pos))
            Dim b1 As Integer = BaseIndex(nucSeq(pos + 1))
            Dim b2 As Integer = BaseIndex(nucSeq(pos + 2))

            If b0 < 0 OrElse b1 < 0 OrElse b2 < 0 Then
                aa(k) = "X"c
            Else
                aa(k) = CodonLookup((b0 * 4 + b1) * 4 + b2)
            End If

            pos += 3
        Next

        Return New String(aa)
    End Function

    ''' <summary>
    ''' 判断是否为起始密码子
    ''' </summary>
    Public Shared Function IsStartCodon(codon As String) As Boolean
        If codon Is Nothing OrElse codon.Length <> 3 Then Return False
        Return StartCodons.Contains(codon.ToUpper())
    End Function

    ''' <summary>
    ''' 判断是否为终止密码子
    ''' </summary>
    Public Shared Function IsStopCodon(codon As String) As Boolean
        If codon Is Nothing OrElse codon.Length <> 3 Then Return False
        Return StopCodons.Contains(codon.ToUpper())
    End Function

    ''' <summary>
    ''' 计算GC含量
    ''' </summary>
    Public Shared Function ComputeGcContent(seq As String) As Double
        If String.IsNullOrEmpty(seq) Then Return 0.0
        Dim gc As Integer = 0
        For i As Integer = 0 To seq.Length - 1
            Dim b As Integer = BaseIndex(seq(i))
            If b = 1 OrElse b = 2 Then gc += 1
        Next
        Return gc / CDbl(seq.Length)
    End Function

    ''' <summary>
    ''' 将六聚体转换为0-4095的索引值
    ''' A=0, C=1, G=2, T=3
    ''' </summary>
    Public Shared Function HexamerToIndex(hexamer As String) As Integer
        If hexamer Is Nothing OrElse hexamer.Length <> 6 Then Return -1
        Dim index As Integer = 0
        For i As Integer = 0 To 5
            Dim b As Integer = BaseIndex(hexamer(i))
            If b < 0 Then Return -1
            index = index * 4 + b
        Next
        Return index
    End Function

    ''' <summary>
    ''' 直接按位置计算六聚体索引，避免创建 Substring 临时字符串
    ''' </summary>
    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Friend Shared Function HexamerIndexAt(seq As String, i As Integer) As Integer
        Dim b0 As Integer = BaseIndex(seq(i))
        Dim b1 As Integer = BaseIndex(seq(i + 1))
        Dim b2 As Integer = BaseIndex(seq(i + 2))
        Dim b3 As Integer = BaseIndex(seq(i + 3))
        Dim b4 As Integer = BaseIndex(seq(i + 4))
        Dim b5 As Integer = BaseIndex(seq(i + 5))

        If b0 < 0 OrElse b1 < 0 OrElse b2 < 0 OrElse b3 < 0 OrElse b4 < 0 OrElse b5 < 0 Then
            Return -1
        End If

        Return (((((b0 * 4 + b1) * 4 + b2) * 4 + b3) * 4 + b4) * 4 + b5)
    End Function

    ''' <summary>
    ''' 将索引值转换回六聚体字符串
    ''' </summary>
    Public Shared Function IndexToHexamer(index As Integer) As String
        Dim bases = {"A"c, "C"c, "G"c, "T"c}
        Dim chars(5) As Char
        For i As Integer = 5 To 0 Step -1
            chars(i) = bases(index Mod 4)
            index \= 4
        Next
        Return New String(chars)
    End Function

    ''' <summary>
    ''' 获取序列中指定位置的密码子
    ''' </summary>
    Public Shared Function GetCodon(seq As String, position As Integer) As String
        If position + 2 < seq.Length AndAlso position >= 0 Then
            Return seq.Substring(position, 3)
        End If
        Return ""
    End Function

    ''' <summary>
    ''' 获取指定位置上游的序列（用于RBS检测）
    ''' </summary>
    Public Shared Function GetUpstreamSequence(seq As String, startPos As Integer, upstreamLen As Integer) As String
        Dim start = Math.Max(0, startPos - upstreamLen)
        Dim len = startPos - start
        If len <= 0 Then Return ""
        Return seq.Substring(start, len)
    End Function

End Class


