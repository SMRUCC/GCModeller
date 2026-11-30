Imports System.Collections.Concurrent
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports SMRUCC.genomics.Assembly.Uniprot.Web
Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace Kcat.Dataset

    ''' <summary>
    ''' 按 UniProt 登录号获取酶序列：本地缓存优先，未命中时在线下载。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' <see cref="WebServices.DownloadProtein"/> 内部是同步 HTTP 调用，且**没有**超时、重试与并发参数，
    ''' 因此这里在外层补齐：缓存命中直接返回；未命中时按并发上限下发任务，
    ''' 每个任务用 <see cref="Task.Wait(Integer)"/> 施加超时，失败按指数退避重试。
    ''' </para>
    ''' <para>
    ''' 每个 accession 的 fasta 单独落盘（<c>&lt;cache&gt;\&lt;accession&gt;.fasta</c>），
    ''' 写入采用「先写临时文件再替换」的原子方式，因此中断之后可以断点续跑，
    ''' 也不会把半截内容当成有效缓存。
    ''' </para>
    ''' <para>
    ''' 任何单条失败都不会中断整体流程，只会记入 <see cref="Failed"/>，
    ''' 由上层把对应样本标记为「缺序列」。
    ''' </para>
    ''' </remarks>
    Public Class UniProtSequenceProvider

        ''' <summary>序列缓存目录。</summary>
        Public Property CacheDir As String

        ''' <summary>并发下载的线程上限。</summary>
        Public Property Concurrency As Integer = 8

        ''' <summary>失败之后的额外重试次数。</summary>
        Public Property Retry As Integer = 3

        ''' <summary>单条下载的超时时间（毫秒）。</summary>
        Public Property TimeoutMs As Integer = 15000

        ''' <summary>每处理多少个 accession 输出一次进度。</summary>
        Public Property ProgressInterval As Integer = 200

        Private ReadOnly m_failed As New List(Of String)
        Private m_downloaded As Integer
        Private m_cacheHits As Integer

        ''' <summary>最终下载失败的登录号。</summary>
        Public ReadOnly Property Failed As String()
            Get
                SyncLock m_failed
                    Return m_failed.ToArray()
                End SyncLock
            End Get
        End Property

        ''' <summary>本次运行真正从网络下载的条数。</summary>
        Public ReadOnly Property Downloaded As Integer
            Get
                Return m_downloaded
            End Get
        End Property

        ''' <summary>本次运行命中本地缓存的条数。</summary>
        Public ReadOnly Property CacheHits As Integer
            Get
                Return m_cacheHits
            End Get
        End Property

        ''' <summary>创建序列提供器。</summary>
        ''' <param name="cacheDir">缓存目录；为空时使用当前目录下的 <c>uniprot-cache</c>。</param>
        Public Sub New(Optional cacheDir As String = "uniprot-cache")
            Me.CacheDir = If(String.IsNullOrWhiteSpace(cacheDir), "uniprot-cache", cacheDir)
            Call Directory.CreateDirectory(Me.CacheDir)
        End Sub

        ''' <summary>
        ''' 批量获取序列。
        ''' </summary>
        ''' <param name="accessions">UniProt 登录号集合。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>登录号到序列的映射；失败的不在结果中。</returns>
        Public Function Fetch(accessions As IEnumerable(Of String), Optional log As Action(Of String) = Nothing) As Dictionary(Of String, String)
            Dim targets As String() = accessions _
                .Where(Function(item) Not String.IsNullOrWhiteSpace(item)) _
                .Select(Function(item) item.Trim()) _
                .Distinct(StringComparer.OrdinalIgnoreCase) _
                .ToArray()

            Dim result As New ConcurrentDictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            Dim pending As New List(Of String)

            Call log?.Invoke($"uniprot: resolving {targets.Length} accessions (cache={CacheDir})")

            ' 第一轮：只读本地缓存，避免任何网络开销
            For Each accession As String In targets
                Dim sequence As String = readCache(accession)

                If Not String.IsNullOrEmpty(sequence) Then
                    result(accession) = sequence
                    Interlocked.Increment(m_cacheHits)
                Else
                    Call pending.Add(accession)
                End If
            Next

            Call log?.Invoke($"uniprot: cache hit {result.Count}, need to download {pending.Count}")

            If pending.Count > 0 Then
                downloadBatch(pending, result, log)
            End If

            Call log?.Invoke($"uniprot: resolved {result.Count}/{targets.Length} sequences " &
                             $"(downloaded {m_downloaded}, failed {Failed.Length})")

            Return New Dictionary(Of String, String)(result, StringComparer.OrdinalIgnoreCase)
        End Function

        ''' <summary>并发下载缺失的序列。</summary>
        Private Sub downloadBatch(pending As List(Of String), result As ConcurrentDictionary(Of String, String),
                                  log As Action(Of String))
            Dim processed As Integer = 0
            Dim total As Integer = pending.Count

            Dim options As New ParallelOptions With {
                .MaxDegreeOfParallelism = Math.Max(1, Concurrency)
            }

            Call Parallel.ForEach(pending, options,
                Sub(accession)
                    Dim sequence As String = downloadOne(accession)

                    If String.IsNullOrEmpty(sequence) Then
                        SyncLock m_failed
                            Call m_failed.Add(accession)
                        End SyncLock
                    Else
                        result(accession) = sequence
                        Interlocked.Increment(m_downloaded)

                        Try
                            writeCache(accession, sequence)
                        Catch ex As Exception
                            Call log?.Invoke($"uniprot: failed to cache {accession}: {ex.Message}")
                        End Try
                    End If

                    Dim current As Integer = Interlocked.Increment(processed)

                    If ProgressInterval > 0 AndAlso current Mod ProgressInterval = 0 Then
                        Call log?.Invoke($"uniprot: {current}/{total} processed")
                    End If
                End Sub)
        End Sub

        ''' <summary>下载单条序列，带超时与重试。</summary>
        Private Function downloadOne(accession As String) As String
            Dim attempts As Integer = Math.Max(1, Retry)

            For attempt As Integer = 1 To attempts
                Dim task As Task(Of String) = Task.Run(Function() downloadFastaText(accession))

                Try
                    If task.Wait(TimeoutMs) Then
                        Dim text As String = task.Result

                        If Not String.IsNullOrWhiteSpace(text) Then
                            Return extractSequence(text)
                        End If
                    End If
                Catch ex As AggregateException
                    ' 下载失败继续重试
                Catch ex As Exception
                    ' 网络或解析异常继续重试
                End Try

                If attempt < attempts Then
                    Call Thread.Sleep(200 * attempt)
                End If
            Next

            Return Nothing
        End Function

        Private Function downloadFastaText(accession As String) As String
            Dim seq As FastaSeq = WebServices.DownloadProtein(accession)

            If seq Is Nothing OrElse String.IsNullOrWhiteSpace(seq.SequenceData) Then Return Nothing

            Return seq.SequenceData
        End Function

        ''' <summary>从 fasta 文本中取出纯序列（去掉以 &gt; 开头的标题行）。</summary>
        Private Shared Function extractSequence(text As String) As String
            If String.IsNullOrWhiteSpace(text) Then Return Nothing

            Dim sb As New StringBuilder()

            For Each line As String In text.Split({ControlChars.CrLf, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
                If line.StartsWith(">"c) Then Continue For
                If line.IndexOf("html", StringComparison.OrdinalIgnoreCase) >= 0 Then Return Nothing

                Call sb.Append(line.Trim())
            Next

            Dim sequence As String = sb.ToString()

            If sequence.Length = 0 Then Return Nothing

            Return sequence
        End Function

        Private Function cachePathOf(accession As String) As String
            Return Path.Combine(CacheDir, accession & ".fasta")
        End Function

        Private Function readCache(accession As String) As String
            Dim fastaPath As String = cachePathOf(accession)

            If Not File.Exists(fastaPath) Then Return Nothing

            Try
                Return extractSequence(File.ReadAllText(fastaPath, Encoding.UTF8))
            Catch ex As Exception
                Return Nothing
            End Try
        End Function

        ''' <summary>原子写缓存：先写 .tmp，再替换目标文件。</summary>
        Private Sub writeCache(accession As String, sequence As String)
            Dim fastaPath As String = cachePathOf(accession)
            Dim tempPath As String = fastaPath & ".tmp"

            Call File.WriteAllText(tempPath, ">" & accession & ControlChars.Lf & sequence & ControlChars.Lf, Encoding.UTF8)
            Call File.Move(tempPath, fastaPath, overwrite:=True)
        End Sub

        ''' <summary>返回提供器的可读摘要。</summary>
        ''' <returns>包含缓存目录与并发设置的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"uniprot provider cache={CacheDir} concurrency={Concurrency} timeout={TimeoutMs}ms"
        End Function

    End Class

End Namespace
