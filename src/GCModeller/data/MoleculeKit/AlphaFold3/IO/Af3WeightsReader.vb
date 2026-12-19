Imports System.IO
Imports System.Linq
Imports System.Text
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Parameters

Namespace IO

    ''' <summary>
    ''' Reads AlphaFold3/Haiku parameter record streams.
    ''' Format (see <c>alphafold3/model/params.py</c>):
    ''' header = 5 little-endian int32 (scopeLen, nameLen, dtypeLen, shapeLen, bufferLen), followed by
    ''' UTF-8 scope, UTF-8 name, UTF-8 dtype, shape int32 array and raw array bytes.
    ''' </summary>
    Public Module Af3WeightsReader

        Private Const HeaderSize As Integer = 20

        Public Function Read(fileSet As Af3WeightFileSet, Optional onRecord As Action(Of Af3Param) = Nothing) As Af3ParamStore
            If fileSet Is Nothing Then Throw New ArgumentNullException(NameOf(fileSet))

            Using stream As Stream = fileSet.OpenRead()
                Return Read(stream, fileSet.ModelName, onRecord)
            End Using
        End Function

        Public Function Read(path As String, Optional modelName As String = Nothing,
                             Optional onRecord As Action(Of Af3Param) = Nothing) As Af3ParamStore
            Return Read(Af3WeightFileSet.Resolve(path, modelName), onRecord)
        End Function

        Public Function Read(stream As Stream, Optional modelName As String = Nothing,
                             Optional onRecord As Action(Of Af3Param) = Nothing) As Af3ParamStore
            If stream Is Nothing Then Throw New ArgumentNullException(NameOf(stream))

            Dim store As New Af3ParamStore With {.ModelName = modelName}
            Dim header(HeaderSize - 1) As Byte
            Dim recordCount As Integer = 0

            While True
                Dim headerRead As Integer = ReadFully(stream, header, 0, HeaderSize, allowEofAtStart:=True)
                If headerRead = 0 Then Exit While
                If headerRead < HeaderSize Then
                    Throw New InvalidDataException($"truncated AF3 parameter record header: {headerRead} < {HeaderSize} bytes")
                End If

                Dim scopeLen As Integer = ReadInt32LE(header, 0)
                Dim nameLen As Integer = ReadInt32LE(header, 4)
                Dim dtypeLen As Integer = ReadInt32LE(header, 8)
                Dim shapeLen As Integer = ReadInt32LE(header, 12)
                Dim bufferLen As Integer = ReadInt32LE(header, 16)

                If scopeLen < 0 OrElse nameLen < 0 OrElse dtypeLen < 0 OrElse shapeLen < 0 OrElse bufferLen < 0 Then
                    Throw New InvalidDataException("invalid negative length in AF3 parameter record header")
                End If

                Dim scopeBytes(scopeLen - 1) As Byte
                Dim nameBytes(nameLen - 1) As Byte
                Dim dtypeBytes(dtypeLen - 1) As Byte
                Dim shape(shapeLen - 1) As Integer
                Dim buffer(bufferLen - 1) As Byte

                If scopeLen > 0 Then ReadExact(stream, scopeBytes, "scope")
                If nameLen > 0 Then ReadExact(stream, nameBytes, "name")
                If dtypeLen > 0 Then ReadExact(stream, dtypeBytes, "dtype")

                If shapeLen > 0 Then
                    Dim shapeBytes(shapeLen * 4 - 1) As Byte
                    ReadExact(stream, shapeBytes, "shape")
                    For i As Integer = 0 To shapeLen - 1
                        shape(i) = ReadInt32LE(shapeBytes, i * 4)
                    Next
                End If

                If bufferLen > 0 Then ReadExact(stream, buffer, "data")

                Dim scope As String = Encoding.UTF8.GetString(scopeBytes)
                Dim name As String = Encoding.UTF8.GetString(nameBytes)
                Dim dtypeText As String = Encoding.UTF8.GetString(dtypeBytes)

                Dim param As Af3Param = DecodeParam(scope, name, dtypeText, shape, buffer)
                Call store.Add(param)
                Call onRecord?.Invoke(param)
                recordCount += 1
            End While

            If recordCount = 0 Then
                Throw New InvalidDataException("AF3 parameter stream contains no records")
            End If

            Return store
        End Function

        Private Function DecodeParam(scope As String, name As String, dtypeText As String,
                                     shape As Integer(), buffer As Byte()) As Af3Param
            Dim dtype As Af3DType
            Select Case dtypeText.Trim().ToLowerInvariant()
                Case "float32", "float"
                    dtype = Af3DType.Float32
                Case "bfloat16"
                    dtype = Af3DType.BFloat16
                Case "uint8"
                    dtype = Af3DType.UInt8
                Case Else
                    Throw New NotSupportedException($"unsupported AF3 parameter dtype '{dtypeText}' for {scope}:{name}")
            End Select

            Dim expectedElements As Long = 1
            For Each d As Integer In shape
                If d < 0 Then Throw New InvalidDataException($"negative dimension in shape of {scope}:{name}")
                expectedElements *= d
            Next

            Dim param As New Af3Param With {
                .Scope = scope,
                .Name = name,
                .DType = dtype,
                .Shape = shape
            }

            Select Case dtype
                Case Af3DType.Float32
                    If buffer.Length <> expectedElements * 4L Then
                        Throw New InvalidDataException($"float32 buffer size mismatch for {scope}:{name}: {buffer.Length} vs {expectedElements * 4L}")
                    End If
                    Dim data(CInt(expectedElements) - 1) As Single
                    System.Buffer.BlockCopy(buffer, 0, data, 0, buffer.Length)
                    param.Data = data
                Case Af3DType.BFloat16
                    If buffer.Length <> expectedElements * 2L Then
                        Throw New InvalidDataException($"bfloat16 buffer size mismatch for {scope}:{name}: {buffer.Length} vs {expectedElements * 2L}")
                    End If
                    Dim data(CInt(expectedElements) - 1) As Single
                    For i As Integer = 0 To data.Length - 1
                        Dim bits As Integer = buffer(i * 2) Or (CInt(buffer(i * 2 + 1)) << 8)
                        data(i) = BFloat16ToSingle(bits)
                    Next
                    param.Data = data
                Case Af3DType.UInt8
                    If buffer.Length <> expectedElements Then
                        Throw New InvalidDataException($"uint8 buffer size mismatch for {scope}:{name}: {buffer.Length} vs {expectedElements}")
                    End If
                    param.RawBytes = buffer
            End Select

            Return param
        End Function

        ''' <summary>
        ''' Exact bfloat16 (top 16 bits of IEEE-754 single) to Single conversion.
        ''' </summary>
        Public Function BFloat16ToSingle(bits As Integer) As Single
            Dim u As UInteger = CUInt(CLng(bits) << 16)
            Return BitConverter.ToSingle(BitConverter.GetBytes(u), 0)
        End Function

        ''' <summary>
        ''' Reads only record headers (skipping tensor payloads) for schema inspection and format validation.
        ''' </summary>
        Public Function Probe(path As String, Optional modelName As String = Nothing) As List(Of Af3RecordHeader)
            Dim fileSet As Af3WeightFileSet = Af3WeightFileSet.Resolve(path, modelName)
            Dim list As New List(Of Af3RecordHeader)()
            Dim header(HeaderSize - 1) As Byte
            Dim skipBuffer(65535) As Byte

            Using stream As Stream = fileSet.OpenRead()
                While True
                    Dim n As Integer = ReadFully(stream, header, 0, HeaderSize, allowEofAtStart:=True)
                    If n = 0 Then Exit While
                    If n < HeaderSize Then Throw New InvalidDataException("truncated AF3 parameter record header")
                    Dim scopeLen As Integer = ReadInt32LE(header, 0)
                    Dim nameLen As Integer = ReadInt32LE(header, 4)
                    Dim dtypeLen As Integer = ReadInt32LE(header, 8)
                    Dim shapeLen As Integer = ReadInt32LE(header, 12)
                    Dim bufferLen As Integer = ReadInt32LE(header, 16)
                    If scopeLen < 0 OrElse nameLen < 0 OrElse dtypeLen < 0 OrElse shapeLen < 0 OrElse bufferLen < 0 Then
                        Throw New InvalidDataException("invalid negative length in AF3 record header")
                    End If
                    Dim scopeBytes(scopeLen - 1) As Byte
                    Dim nameBytes(nameLen - 1) As Byte
                    Dim dtypeBytes(dtypeLen - 1) As Byte
                    Dim shape(shapeLen - 1) As Integer
                    If scopeLen > 0 Then ReadExact(stream, scopeBytes, "scope")
                    If nameLen > 0 Then ReadExact(stream, nameBytes, "name")
                    If dtypeLen > 0 Then ReadExact(stream, dtypeBytes, "dtype")
                    If shapeLen > 0 Then
                        Dim shapeBytes(shapeLen * 4 - 1) As Byte
                        ReadExact(stream, shapeBytes, "shape")
                        For i As Integer = 0 To shapeLen - 1
                            shape(i) = ReadInt32LE(shapeBytes, i * 4)
                        Next
                    End If
                    Dim remaining As Integer = bufferLen
                    While remaining > 0
                        Dim chunk As Integer = Math.Min(remaining, skipBuffer.Length)
                        ReadExact(stream, skipBuffer.Take(chunk).ToArray(), "payload")
                        remaining -= chunk
                    End While

                    Call list.Add(New Af3RecordHeader With {
                        .Scope = Encoding.UTF8.GetString(scopeBytes),
                        .Name = Encoding.UTF8.GetString(nameBytes),
                        .DType = Encoding.UTF8.GetString(dtypeBytes),
                        .Shape = shape,
                        .BufferLength = bufferLen
                    })
                End While
            End Using

            Return list
        End Function

        Private Function ReadInt32LE(bytes As Byte(), offset As Integer) As Integer
            Return bytes(offset) Or (CInt(bytes(offset + 1)) << 8) Or
                   (CInt(bytes(offset + 2)) << 16) Or (CInt(bytes(offset + 3)) << 24)
        End Function

        Private Sub ReadExact(stream As Stream, buffer As Byte(), field As String)
            Dim nread As Integer = ReadFully(stream, buffer, 0, buffer.Length, allowEofAtStart:=False)
            If nread <> buffer.Length Then
                Throw New InvalidDataException($"truncated AF3 parameter record {field}: expected {buffer.Length} bytes, got {nread}")
            End If
        End Sub

        Private Function ReadFully(stream As Stream, buffer As Byte(), offset As Integer, count As Integer,
                                   allowEofAtStart As Boolean) As Integer
            Dim total As Integer = 0
            While total < count
                Dim n As Integer = stream.Read(buffer, offset + total, count - total)
                If n <= 0 Then Exit While
                total += n
            End While

            If total = 0 AndAlso Not allowEofAtStart AndAlso count > 0 Then
                Throw New EndOfStreamException("unexpected end of AF3 parameter stream")
            End If
            Return total
        End Function

    End Module

    ''' <summary>Header metadata for one AF3 parameter record.</summary>
    Public NotInheritable Class Af3RecordHeader
        Public Property Scope As String
        Public Property Name As String
        Public Property DType As String
        Public Property Shape As Integer()
        Public Property BufferLength As Integer

        Public ReadOnly Property QualifiedName As String
            Get
                Return $"{Scope}:{Name}"
            End Get
        End Property
    End Class

End Namespace
