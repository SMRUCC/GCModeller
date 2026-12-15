Imports System.Collections.Concurrent
Imports System.IO
Imports System.Linq
Imports System.Net.Http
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

        ''' <summary>共享的 HTTP 客户端；UniProt REST 对并发请求友好，单例即可。</summary>
        Private Shared ReadOnly httpClient As HttpClient = createHttpClient()

        Private ReadOnly m_failed As New List(Of String)
        Private m_downloaded As Integer
        Private m_cacheHits As Integer

        Private Shared Function createHttpClient() As HttpClient
            Dim client As New HttpClient()

            client.Timeout = TimeSpan.FromSeconds(60)
            Call client.DefaultRequestHeaders.UserAgent.ParseAdd("GCModeller-kcat/1.0")

            Return client
        End Function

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
                Dim permanent As Boolean = False
                Dim task As Task(Of String) = System.Threading.Tasks.Task.Run(Function() downloadFastaText(accession, permanent))

                Try
                    If task.Wait(TimeoutMs) Then
                        Dim text As String = task.Result

                        If Not String.IsNullOrWhiteSpace(text) Then
                            Return extractSequence(text)
                        End If
                        If permanent Then Return Nothing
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

        ''' <summary>
        ''' 下载单条 fasta 文本：优先走 REST 接口，失败时回退到 UniProt Web API 模块。
        ''' </summary>
        ''' <remarks>
        ''' <c>WebServices.DownloadProtein</c> 使用的是 <c>http://www.uniprot.org/uniprot/{acc}.fasta</c>
        ''' 这个 legacy 地址，实测返回的内容无法被 <c>FastaSeq.TryParse</c> 解析（返回 null），
        ''' 因此默认走 <c>rest.uniprot.org</c>；模块调用作为兜底，保证在 REST 不可达时仍有退路。
        ''' </remarks>
        Private Function downloadFastaText(accession As String, ByRef permanent As Boolean) As String
            Dim text As String = downloadRestFasta(accession, permanent)

            If Not String.IsNullOrWhiteSpace(text) Then Return text

            ' 404 表示该登录号已经在 UniProt 中退休/合并，重试与回退都没有意义
            If permanent Then Return Nothing

            Try
                Dim seq As FastaSeq = WebServices.DownloadProtein(accession)

                If seq IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(seq.SequenceData) Then
                    Return seq.SequenceData
                End If
            Catch ex As Exception
                Return Nothing
            End Try

            Return Nothing
        End Function

        ''' <summary>通过 UniProt REST 接口下载 fasta 文本。</summary>
        ''' <param name="accession">UniProt 登录号。</param>
        ''' <param name="permanent">是否为「永久缺失」（HTTP 404），调用方据此跳过重试。</param>
        Private Function downloadRestFasta(accession As String, ByRef permanent As Boolean) As String
            permanent = False

            Try
                Return httpClient.GetStringAsync($"https://rest.uniprot.org/uniprotkb/{accession}.fasta") _
                    .GetAwaiter() _
                    .GetResult()
            Catch ex As HttpRequestException
                If ex.StatusCode = Net.HttpStatusCode.NotFound Then
                    permanent = True
                End If

                Return Nothing
            Catch ex As Exception
                Return Nothing
            End Try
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
