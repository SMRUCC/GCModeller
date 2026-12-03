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
        ''' <remarks>
        ''' v1：稠密 <c>Double</c> 矩阵；
        ''' v2：头部之后多一个 layout 字节，主体可以是稀疏（索引 + float32 值）。
        ''' 读端仍然兼容 v1。
        ''' </remarks>
        Public Const VERSION As Integer = 2

        ''' <summary>稠密矩阵布局（v1 的默认布局）</summary>
        Public Const LAYOUT_DENSE As Byte = 0

        ''' <summary>稀疏布局：逐行 <c>nnz + Int32[nnz] 索引 + Single[nnz] 值</c></summary>
        Public Const LAYOUT_SPARSE As Byte = 1

        ''' <summary>
        ''' 单份 IPC 载荷允许的上限字节数。
        ''' </summary>
        ''' <remarks>
        ''' IPC 框架最终把载荷读成单个 <c>Byte()</c>，受 <c>int.MaxValue</c> 约束；
        ''' 这里留出安全余量（1.5 GB），在序列化**之前**就把超限的数据拦下来，
        ''' 避免出现含义模糊的 <c>IOException: Stream was too long</c>。
        ''' </remarks>
        Public Const MAX_PAYLOAD_BYTES As Long = 1500L * 1024 * 1024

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

                ' 特征矩阵：主进程侧一律走稀疏（稠密矩阵在上万样本 × 上万维度时
                ' 会超过 IPC 框架 2 GB 的流上限）；稠密布局仅用于兼容旧数据
                Dim sparse As SparseFeatureRow() = problem.Sparse
                Dim layout As Byte = If(sparse IsNot Nothing, LAYOUT_SPARSE, LAYOUT_DENSE)

                Call writer.Write(layout)

                If layout = LAYOUT_SPARSE Then
                    For i As Integer = 0 To samples - 1
                        Dim row As SparseFeatureRow = If(i < sparse.Length, sparse(i), SparseFeatureRow.Empty)
                        Dim nnz As Integer = row.Count

                        Call writer.Write(nnz)

                        If nnz > 0 Then
                            Dim indexBytes As Byte() = New Byte(nnz * 4 - 1) {}
                            Dim valueBytes As Byte() = New Byte(nnz * 4 - 1) {}

                            Call System.Buffer.BlockCopy(row.Indices, 0, indexBytes, 0, indexBytes.Length)
                            Call System.Buffer.BlockCopy(row.Values, 0, valueBytes, 0, valueBytes.Length)
                            Call writer.Write(indexBytes)
                            Call writer.Write(valueBytes)
                        End If
                    Next
                Else
                    ' 稠密布局：行优先连续块，避免逐个 Double 调用 BinaryWriter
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
                End If

                For i As Integer = 0 To samples - 1
                    Call writeString(writer, problem.Labels(i))
                Next
            End Using

            Return True
        End Function

        Public Function WriteBuffer(obj As Object) As Stream Implements IEmitStream.WriteBuffer
            Dim problem As TraitTrainingProblem = TryCast(obj, TraitTrainingProblem)

            If problem Is Nothing Then
                Throw New ArgumentException($"the target object is not a {NameOf(TraitTrainingProblem)}!", NameOf(obj))
            End If

            ' 在分配 MemoryStream 之前就把体积超限的载荷拦下来：框架侧最终会把
            ' 这条流读成单个 Byte()，超过 2 GB 只会得到一个看不懂的 IOException
            Call guardPayloadSize(problem)

            Dim memory As New MemoryStream()

            Call Me.WriteBuffer(problem, memory)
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

                ' v1（纯稠密）的旧载荷仍然要能读：版本 1 没有 layout 字节
                If version <> 1 AndAlso version <> VERSION Then
                    Throw New InvalidDataException($"unsupported {NameOf(TraitTrainingProblem)} buffer version: {version}, expected=1 or {VERSION}")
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

                Dim layout As Byte = If(version >= 2, reader.ReadByte(), LAYOUT_DENSE)

                If samples > 0 Then
                    Dim dims As Integer = Math.Max(0, problem.Dims)
                    Dim x As Double()() = New Double(samples - 1)() {}

                    If layout = LAYOUT_SPARSE Then
                        ' 稀疏布局：逐行读 nnz + 索引 + float32 值，并**直接展开成稠密行**，
                        ' 避免稀疏与稠密两份数据同时驻留
                        For i As Integer = 0 To samples - 1
                            Dim nnz As Integer = reader.ReadInt32()
                            Dim row As Double() = If(dims > 0, New Double(dims - 1) {}, New Double() {})

                            If nnz > 0 Then
                                Dim indexBytes As Byte() = reader.ReadBytes(nnz * 4)
                                Dim valueBytes As Byte() = reader.ReadBytes(nnz * 4)

                                If indexBytes.Length <> nnz * 4 OrElse valueBytes.Length <> nnz * 4 Then
                                    Throw New InvalidDataException(
                                        $"truncated {NameOf(TraitTrainingProblem)} sparse row {i}: expects {nnz * 8} bytes")
                                End If

                                Dim slots As Integer() = New Integer(nnz - 1) {}
                                Dim values As Single() = New Single(nnz - 1) {}

                                Call System.Buffer.BlockCopy(indexBytes, 0, slots, 0, indexBytes.Length)
                                Call System.Buffer.BlockCopy(valueBytes, 0, values, 0, valueBytes.Length)

                                For k As Integer = 0 To nnz - 1
                                    Dim column As Integer = slots(k)

                                    If column >= 0 AndAlso column < dims Then
                                        row(column) = values(k)
                                    End If
                                Next
                            End If

                            x(i) = row
                        Next
                    ElseIf dims > 0 Then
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
                    ' 子进程只需要稠密矩阵，稀疏副本读出来就丢掉
                    problem.Sparse = Nothing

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

        ''' <summary>
        ''' 估算一份载荷序列化之后的字节数（稀疏布局按每行 nnz 计算）。
        ''' </summary>
        ''' <remarks>
        ''' 纯算术，毫秒级完成；用于在分配 <see cref="MemoryStream"/> 之前做体积守卫。
        ''' </remarks>
        Public Shared Function EstimatePayloadBytes(problem As TraitTrainingProblem) As Long
            If problem Is Nothing Then
                Return 0
            End If

            Dim samples As Integer = problem.SampleCount
            Dim dims As Integer = Math.Max(0, problem.Dims)
            Dim bytes As Long = 512

            bytes += stringBytes(problem.Repository)
            bytes += stringBytes(problem.TraitName)
            bytes += stringBytes(problem.DataType)
            bytes += stringBytes(problem.Unit)
            bytes += stringBytes(problem.Group1)
            bytes += stringBytes(problem.Group2)
            bytes += If(problem.ManualWeights Is Nothing, 4L, 4L + problem.ManualWeights.Length * 8L)

            If problem.Sparse IsNot Nothing Then
                For i As Integer = 0 To samples - 1
                    Dim row As SparseFeatureRow = If(i < problem.Sparse.Length, problem.Sparse(i), SparseFeatureRow.Empty)

                    ' 4 字节 nnz + 每个非零元 4 字节列号 + 4 字节 float32 值
                    bytes += 4L + row.Count * 8L
                Next
            ElseIf problem.X IsNot Nothing Then
                bytes += CLng(samples) * dims * 8L
            End If

            For i As Integer = 0 To samples - 1
                Dim label As String = If(problem.Labels Is Nothing OrElse i >= problem.Labels.Length, Nothing, problem.Labels(i))

                bytes += stringBytes(label)
            Next

            Return bytes
        End Function

        ''' <summary>体积超限时抛出含义明确的 <see cref="TraitPayloadTooLargeException"/></summary>
        Private Shared Sub guardPayloadSize(problem As TraitTrainingProblem)
            Dim estimated As Long = EstimatePayloadBytes(problem)

            If estimated > MAX_PAYLOAD_BYTES Then
                Throw TraitPayloadTooLargeException.Create(
                    problem.TraitName, problem.SampleCount, problem.Dims, estimated, MAX_PAYLOAD_BYTES)
            End If
        End Sub

        ''' <summary>字符串在缓冲区里的字节数（Int32 长度前缀 + UTF8）</summary>
        Private Shared Function stringBytes(value As String) As Long
            If value Is Nothing Then
                Return 4
            End If

            Return 4L + Text.Encoding.UTF8.GetByteCount(value)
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
