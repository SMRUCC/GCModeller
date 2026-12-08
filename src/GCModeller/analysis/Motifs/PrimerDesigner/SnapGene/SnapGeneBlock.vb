Imports System.IO

Namespace SnapGene

    ''' <summary>
    ''' SnapGene <c>.dna</c> 文件中的块类型。
    ''' 
    ''' SnapGene 的 <c>.dna</c> 文件是一个纯粹的块序列：每一个块的二进制布局为
    ''' <c>1 字节块类型 + 4 字节大端序的无符号长度 + 长度字节的数据负载</c>，
    ''' 全部块首尾相接直到文件结束，没有额外的文件头或者索引区。
    ''' </summary>
    Public Enum SnapGeneBlockType As Byte

        ''' <summary>
        ''' DNA 序列块：1 字节的拓扑标志 + ASCII 编码的碱基序列。
        ''' </summary>
        DNA = &H0

        ''' <summary>
        ''' 紧凑的酶切位点/特征索引块（二进制格式，本模块不解析，只做原样保留）。
        ''' </summary>
        CompactIndex = &H3

        ''' <summary>
        ''' 注释信息块，数据负载为 <c>&lt;Notes&gt;</c> 的 XML 文本。
        ''' </summary>
        Notes = &H6

        ''' <summary>
        ''' 文件标识块：固定为 <c>SnapGene</c> 字符串 + 版本字节。
        ''' </summary>
        Header = &H9

        ''' <summary>
        ''' 特征注释块，数据负载为 <c>&lt;Features&gt;</c> 的 XML 文本。
        ''' </summary>
        Features = &HA

    End Enum

    ''' <summary>
    ''' SnapGene <c>.dna</c> 文件中的一个数据块，由块类型与原始的数据负载构成。
    ''' </summary>
    Public Class SnapGeneBlock

        ''' <summary>
        ''' 块类型。
        ''' </summary>
        Public ReadOnly Property Type As SnapGeneBlockType

        ''' <summary>
        ''' 块的原始数据负载（不包含块头部的 5 个字节）。
        ''' </summary>
        Public ReadOnly Property Payload As Byte()

        ''' <summary>
        ''' 数据负载的字节数。
        ''' </summary>
        Public ReadOnly Property Length As Integer
            Get
                Return Payload.Length
            End Get
        End Property

        ''' <summary>
        ''' 块类型的可读名称，未定义的块类型会返回十六进制形式。
        ''' </summary>
        Public ReadOnly Property TypeName As String
            Get
                Return GetTypeName(Type)
            End Get
        End Property

        Public Sub New(type As SnapGeneBlockType, payload As Byte())
            Me.Type = type

            If payload Is Nothing Then
                Me.Payload = New Byte() {}
            Else
                Me.Payload = payload
            End If
        End Sub

        ''' <summary>
        ''' 返回块类型的可读名称。
        ''' </summary>
        Public Shared Function GetTypeName(type As SnapGeneBlockType) As String
            Select Case CByte(type)
                Case &H0
                    Return "DNA"
                Case &H3
                    Return "CompactIndex"
                Case &H6
                    Return "Notes"
                Case &H9
                    Return "Header"
                Case &HA
                    Return "Features"
                Case Else
                    Return $"0x{CByte(type):X2}"
            End Select
        End Function

        Public Overrides Function ToString() As String
            Return $"{TypeName} ({Length} bytes)"
        End Function

    End Class

    ''' <summary>
    ''' SnapGene <c>.dna</c> 文件的块级二进制读写工具：负责处理块头部的
    ''' 大端序长度字段，以及将块序列拼接为完整的文件字节流。
    ''' </summary>
    Public Module SnapGeneBlockIO

        ''' <summary>
        ''' 块头部的大小：1 字节类型 + 4 字节大端序长度。
        ''' </summary>
        Public Const BlockHeaderSize As Integer = 5

        ''' <summary>
        ''' 将整个文件的字节流解析为块列表，并校验块可以完整铺满整个文件。
        ''' </summary>
        ''' <param name="data">SnapGene <c>.dna</c> 文件的全部字节</param>
        ''' <exception cref="InvalidDataException">数据被截断或者长度字段非法的时候会抛出</exception>
        Public Function ReadBlocks(data As Byte()) As SnapGeneBlock()
            If data Is Nothing Then
                Throw New ArgumentNullException(NameOf(data))
            End If

            Dim blocks As New List(Of SnapGeneBlock)
            Dim offset As Integer = 0

            While offset < data.Length
                If offset + BlockHeaderSize > data.Length Then
                    Throw New InvalidDataException($"truncated block header at offset {offset}")
                End If

                Dim type As SnapGeneBlockType = CType(data(offset), SnapGeneBlockType)
                Dim length As Integer = ReadBigEndianInt32(data, offset + 1)

                If length < 0 OrElse offset + BlockHeaderSize + length > data.Length Then
                    Throw New InvalidDataException($"truncated block payload at offset {offset}")
                End If

                Dim payload As Byte() = New Byte(length - 1) {}
                Call Buffer.BlockCopy(data, offset + BlockHeaderSize, payload, 0, length)

                blocks.Add(New SnapGeneBlock(type, payload))
                offset += BlockHeaderSize + length
            End While

            Return blocks.ToArray
        End Function

        ''' <summary>
        ''' 将一个块序列化为具有完整块头部的字节数组。
        ''' </summary>
        Public Function WriteBlock(block As SnapGeneBlock) As Byte()
            Dim output As Byte() = New Byte(BlockHeaderSize + block.Length - 1) {}
            Dim payload As Byte() = block.Payload

            output(0) = CByte(block.Type)
            Call WriteBigEndianInt32(output, 1, payload.Length)

            If payload.Length > 0 Then
                Call Buffer.BlockCopy(payload, 0, output, BlockHeaderSize, payload.Length)
            End If

            Return output
        End Function

        ''' <summary>
        ''' 将块序列拼接为完整的 SnapGene <c>.dna</c> 文件字节流。
        ''' </summary>
        Public Function WriteBlocks(blocks As IEnumerable(Of SnapGeneBlock)) As Byte()
            Using stream As New MemoryStream
                For Each block As SnapGeneBlock In blocks
                    Dim data As Byte() = WriteBlock(block)
                    Call stream.Write(data, 0, data.Length)
                Next

                Return stream.ToArray
            End Using
        End Function

        ''' <summary>
        ''' 读取 4 字节大端序的有符号整数。
        ''' </summary>
        Friend Function ReadBigEndianInt32(data As Byte(), offset As Integer) As Integer
            Return (CInt(data(offset)) << 24) Or
                   (CInt(data(offset + 1)) << 16) Or
                   (CInt(data(offset + 2)) << 8) Or
                   CInt(data(offset + 3))
        End Function

        ''' <summary>
        ''' 写入 4 字节大端序的有符号整数。
        ''' </summary>
        Friend Sub WriteBigEndianInt32(buffer As Byte(), offset As Integer, value As Integer)
            buffer(offset) = CByte((value >> 24) And &HFF)
            buffer(offset + 1) = CByte((value >> 16) And &HFF)
            buffer(offset + 2) = CByte((value >> 8) And &HFF)
            buffer(offset + 3) = CByte(value And &HFF)
        End Sub

    End Module

End Namespace
