' ============================================================================
' TraitTrainingProblemFile.vb
'
' TraitTrainingProblem 的紧凑二进制编解码器（IEmitStream 实现）。
'
' 使用自定义二进制而不是 BSON/JSON 的原因：
'   单表型的特征矩阵通常是「数百样本 x 数千维度」的 Double 矩阵，
'   BSON 逐个数字序列化既慢又膨胀数倍；这里的格式是定长小端二进制的
'   连续块，主进程写一次、子进程读一次，几乎就是一次内存拷贝。
'
' 文件布局（全部小端序）：
'   Int32   magic       = 0x4D545042 ("MTPB")
'   Int32   version     = 1
'   string  Repository
'   string  TraitName / DataType / Unit / Group1 / Group2
'   Int32   Index / Dims / Samples
'   Int32   Folds / Seed / MinSamples / InnerDegree
'   Byte    AutoWeight / Compact / Verbose
'   Int32   weightCount (-1 表示 Nothing) + Double[weightCount]
'   Double[samples * dims]                        行优先连续存储
'   string[samples]                               Labels
'
' 其中 string 编码为 Int32 字节长度（-1 表示 Nothing）+ UTF8 字节。
' ============================================================================

Imports System.IO
Imports Darwinism.HPC.Parallel
Imports Darwinism.HPC.Parallel.IpcStream

Namespace Traitar.Modules.Ipc

    ''' <summary>
    ''' <see cref="TraitTrainingProblem"/> 的二进制编解码器
    ''' </summary>
    Public Class TraitTrainingProblemFile
        Implements IEmitStream

        ''' <summary>文件魔数 "MTPB"</summary>
        Public Const MAGIC As Integer = &H4D545042

        ''' <summary>当前格式版本</summary>
        Public Const VERSION As Integer = 1

        Public Function BufferInMemory(obj As Object) As Boolean Implements IEmitStream.BufferInMemory
            ' 载荷通常有几十 MB，走 SocketRef 的临时文件通道比整块驻留内存更省
            Return False
        End Function

        Public Function WriteBuffer(obj As Object, file As Stream) As Boolean Implements IEmitStream.WriteBuffer
            Dim problem As TraitTrainingProblem = TryCast(obj, TraitTrainingProblem)

            If problem Is Nothing Then
                Throw New ArgumentException($"the target object is not a {NameOf(TraitTrainingProblem)}!", NameOf(obj))
            End If
            If file Is Nothing Then
                Throw New ArgumentNullException(NameOf(file))
            End If

            Using writer As New BinaryWriter(file, Text.Encoding.UTF8, leaveOpen:=True)
                Call writer.Write(MAGIC)
                Call writer.Write(VERSION)

                Call writeString(writer, problem.Repository)
                Call writeString(writer, problem.TraitName)
                Call writeString(writer, problem.DataType)
                Call writeString(writer, problem.Unit)
                Call writeString(writer, problem.Group1)
                Call writeString(writer, problem.Group2)

                Dim samples As Integer = problem.SampleCount
                Dim dims As Integer = Math.Max(0, problem.Dims)

                Call writer.Write(problem.Index)
                Call writer.Write(dims)
                Call writer.Write(samples)
                Call writer.Write(problem.Folds)
                Call writer.Write(problem.Seed)
                Call writer.Write(problem.MinSamples)
                Call writer.Write(problem.InnerDegree)
                Call writer.Write(CByte(If(problem.AutoWeight, 1, 0)))
                Call writer.Write(CByte(If(problem.Compact, 1, 0)))
                Call writer.Write(CByte(If(problem.Verbose, 1, 0)))

                Dim weights As Double() = problem.ManualWeights

                If weights Is Nothing Then
                    Call writer.Write(-1)
                Else
                    Call writer.Write(weights.Length)
                    For Each w As Double In weights
                        Call writer.Write(w)
                    Next
                End If

                ' 特征矩阵：行优先连续块，避免逐个 Double 调用 BinaryWriter
                If samples > 0 AndAlso dims > 0 Then
                    Dim rowBytes As Byte() = New Byte(dims * 8 - 1) {}

                    For i As Integer = 0 To samples - 1
                        Dim row As Double() = If(problem.X Is Nothing, Nothing, problem.X(i))
                        Dim width As Integer = If(row Is Nothing, 0, Math.Min(dims, row.Length))

                        If width = dims Then
                            Call System.Buffer.BlockCopy(row, 0, rowBytes, 0, rowBytes.Length)
                        Else
                            ' 缺失的维度补 0（与 EnsembleFeatureMatrix 的补零语义一致）
                            Array.Clear(rowBytes, 0, rowBytes.Length)
                            If width > 0 Then
                                Call System.Buffer.BlockCopy(row, 0, rowBytes, 0, width * 8)
                            End If
                        End If

                        Call writer.Write(rowBytes)
                    Next
                End If

                For i As Integer = 0 To samples - 1
                    Call writeString(writer, problem.Labels(i))
                Next
            End Using

            Return True
        End Function

        Public Function WriteBuffer(obj As Object) As Stream Implements IEmitStream.WriteBuffer
            Dim memory As New MemoryStream()

            Call Me.WriteBuffer(obj, memory)
            Call memory.Seek(0, SeekOrigin.Begin)

            Return memory
        End Function

        Public Function ReadBuffer(file As Stream) As Object Implements IEmitStream.ReadBuffer
            If file Is Nothing Then
                Throw New ArgumentNullException(NameOf(file))
            End If

            Using reader As New BinaryReader(file, Text.Encoding.UTF8, leaveOpen:=True)
                Dim magic As Integer = reader.ReadInt32()

                If magic <> MAGIC Then
                    Throw New InvalidDataException($"invalid {NameOf(TraitTrainingProblem)} buffer: magic=0x{magic.ToString("X8")}, expected=0x{MAGIC.ToString("X8")}")
                End If

                Dim version As Integer = reader.ReadInt32()

                If version <> VERSION Then
                    Throw New InvalidDataException($"unsupported {NameOf(TraitTrainingProblem)} buffer version: {version}, expected={VERSION}")
                End If

                Dim problem As New TraitTrainingProblem With {
                    .Repository = readString(reader),
                    .TraitName = readString(reader),
                    .DataType = readString(reader),
                    .Unit = readString(reader),
                    .Group1 = readString(reader),
                    .Group2 = readString(reader)
                }

                problem.Index = reader.ReadInt32()
                problem.Dims = reader.ReadInt32()

                Dim samples As Integer = reader.ReadInt32()

                problem.Folds = reader.ReadInt32()
                problem.Seed = reader.ReadInt32()
                problem.MinSamples = reader.ReadInt32()
                problem.InnerDegree = reader.ReadInt32()
                problem.AutoWeight = reader.ReadByte() <> 0
                problem.Compact = reader.ReadByte() <> 0
                problem.Verbose = reader.ReadByte() <> 0

                Dim weightCount As Integer = reader.ReadInt32()

                If weightCount >= 0 Then
                    Dim weights As Double() = New Double(weightCount - 1) {}

                    For i As Integer = 0 To weightCount - 1
                        weights(i) = reader.ReadDouble()
                    Next

                    problem.ManualWeights = weights
                End If

                If samples > 0 Then
                    Dim dims As Integer = Math.Max(0, problem.Dims)
                    Dim x As Double()() = New Double(samples - 1)() {}

                    If dims > 0 Then
                        Dim rowBytes As Byte() = New Byte(dims * 8 - 1) {}

                        For i As Integer = 0 To samples - 1
                            Dim chunk As Byte() = reader.ReadBytes(rowBytes.Length)

                            If chunk.Length <> rowBytes.Length Then
                                Throw New InvalidDataException($"truncated {NameOf(TraitTrainingProblem)} buffer: matrix row {i} expects {rowBytes.Length} bytes but got {chunk.Length}")
                            End If

                            Dim row As Double() = New Double(dims - 1) {}

                            Call System.Buffer.BlockCopy(chunk, 0, row, 0, rowBytes.Length)
                            x(i) = row
                        Next
                    Else
                        For i As Integer = 0 To samples - 1
                            x(i) = New Double() {}
                        Next
                    End If

                    problem.X = x

                    Dim labels As String() = New String(samples - 1) {}

                    For i As Integer = 0 To samples - 1
                        labels(i) = readString(reader)
                    Next

                    problem.Labels = labels
                Else
                    problem.X = New Double()() {}
                    problem.Labels = New String() {}
                End If

                Return problem
            End Using
        End Function

        Private Shared Sub writeString(writer As BinaryWriter, value As String)
            If value Is Nothing Then
                Call writer.Write(-1)
                Return
            End If

            Dim bytes As Byte() = Text.Encoding.UTF8.GetBytes(value)

            Call writer.Write(bytes.Length)
            Call writer.Write(bytes)
        End Sub

        Private Shared Function readString(reader As BinaryReader) As String
            Dim length As Integer = reader.ReadInt32()

            If length < 0 Then
                Return Nothing
            End If
            If length = 0 Then
                Return ""
            End If

            Dim bytes As Byte() = reader.ReadBytes(length)

            If bytes.Length <> length Then
                Throw New InvalidDataException($"truncated string field: expects {length} bytes but got {bytes.Length}")
            End If

            Return Text.Encoding.UTF8.GetString(bytes)
        End Function

    End Class

End Namespace
