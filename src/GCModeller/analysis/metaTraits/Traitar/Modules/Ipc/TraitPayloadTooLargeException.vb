' ============================================================================
' TraitPayloadTooLargeException.vb
'
' 单表型的跨进程载荷超过 IPC 框架可承受的体积上限时抛出。
'
' 之所以要单独的异常类型：
'   IPC 框架最终把载荷读成单个 Byte()，长度上限受 int.MaxValue（2 GB）约束，
'   超出时 MemoryStream 只会抛一个含义模糊的 IOException: Stream was too long。
'   而「载荷过大」是**数据规模**问题（样本数 × 维度数），不是「IPC 环境不可用」，
'   上层不应该把它当成环境故障去回退到内存多线程（那样只会 OOM）。
' ============================================================================

Namespace Traitar.Modules.Ipc

    ''' <summary>
    ''' IPC 载荷体积超过框架上限（数据规模问题，不是环境不可用）
    ''' </summary>
    Public Class TraitPayloadTooLargeException
        Inherits Exception

        Public Sub New(message As String)
            MyBase.New(message)
        End Sub

        Public Sub New(message As String, inner As Exception)
            MyBase.New(message, inner)
        End Sub

        ''' <summary>
        ''' 用载荷的实测规模组织一条可执行的错误信息
        ''' </summary>
        ''' <param name="traitName">表型名</param>
        ''' <param name="samples">样本数</param>
        ''' <param name="dims">特征维度数</param>
        ''' <param name="estimated">估算的载荷字节数</param>
        ''' <param name="limit">允许的上限字节数</param>
        Public Shared Function Create(traitName As String,
                                      samples As Integer,
                                      dims As Integer,
                                      estimated As Long,
                                      limit As Long) As TraitPayloadTooLargeException

            Dim hint As String =
                "reduce the feature dimension by raising the vocabulary pruning threshold " &
                $"(``minGenomes``, currently the vocabulary has {dims} Pfam terms), " &
                "or reduce the number of training samples, " &
                "or lower the ipc concurrency (``threads``)."

            Return New TraitPayloadTooLargeException(
                $"the ipc payload of the trait '{traitName}' is too large to transfer: " &
                $"samples={samples}, dims={dims}, estimated={humanSize(estimated)} " &
                $"(the ipc stream limit is {humanSize(limit)}). {hint}")
        End Function

        ''' <summary>把字节数格式化成可读的体积文本</summary>
        Public Shared Function humanSize(bytes As Long) As String
            If bytes >= 1024L * 1024 * 1024 Then
                Return $"{bytes / (1024.0R * 1024 * 1024):F2} GB"
            ElseIf bytes >= 1024L * 1024 Then
                Return $"{bytes / (1024.0R * 1024):F1} MB"
            ElseIf bytes >= 1024 Then
                Return $"{bytes / 1024.0R:F1} KB"
            Else
                Return $"{bytes} B"
            End If
        End Function

    End Class

End Namespace
