Imports System
Imports System.IO
Imports System.Text
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports std = System.Math

Namespace IO

    ''' <summary>
    ''' 把一次伪时间轨迹落成"可直接画图 / 直接进单细胞工具链"的文件集合。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 写出三个东西（都在同一个目录下）：
    ''' </para>
    ''' <list type="bullet">
    ''' <item><description><c>trajectory.mean.csv</c>：焦点基因的逐步均值长表
    ''' <c>step / pseudo_time / gene / log2_z / mean_cpm / residual / is_target</c>，
    ''' 用 <c>ggplot2</c> 之类按 <c>gene</c> 分组画折线即可得到伪时间曲线；</description></item>
    ''' <item><description><c>trajectory.samples.csv</c>：逐步的单细胞长表
    ''' <c>step / pseudo_time / gene / cell / value</c>，用于每步的分布 / 小提琴图 / 单细胞打分；</description></item>
    ''' <item><description><c>terminal/</c>：末态单细胞计数矩阵（复用 <see cref="CellMatrixExporter"/> 的
    ''' mtx 三件套或稠密 CSV），这就是"真正合成出来的细胞"，与轨迹末步一致。</description></item>
    ''' </list>
    ''' <para>
    ''' <b>只写焦点基因</b>：<see cref="PerturbationTrajectory.Trajectory"/> 本来就只为
    ''' <see cref="PerturbationTrajectory.FocusGenes"/> 带样本向量，其余基因保持 <c>Nothing</c>。
    ''' 全基因的均值曲线仍在内存里（<see cref="PerturbationTrajectory.MeanZ"/>），需要时自行导出。
    ''' </para>
    ''' <para>
    ''' <b>样本长表会很大</b>：行数 = <c>(steps+1) × 焦点基因数 × 细胞数</c>
    ''' （20 步 / 100 基因 / 1200 细胞 ≈ 250 万行）。只要均值曲线时把
    ''' <c>samples</c> 设为 <c>FALSE</c>。
    ''' </para>
    ''' </remarks>
    Public Module TrajectoryExporter

        ''' <summary>均值长表的文件名。</summary>
        Public Const MeanFile As String = "trajectory.mean.csv"

        ''' <summary>样本长表的文件名。</summary>
        Public Const SamplesFile As String = "trajectory.samples.csv"

        ''' <summary>末态单细胞矩阵所在子目录名。</summary>
        Public Const TerminalFolder As String = "terminal"

        ''' <summary>
        ''' 导出轨迹，返回输出目录。
        ''' </summary>
        ''' <param name="trajectory">轨迹对象（<c>perturbation.trajectory</c> 的返回值）</param>
        ''' <param name="folder">输出目录（不存在会自动创建）</param>
        ''' <param name="format">末态矩阵格式：<c>"mtx"</c>（默认）或 <c>"csv"</c></param>
        ''' <param name="samples">
        ''' 是否写单细胞长表；<c>FALSE</c> 时只写均值表与末态矩阵（推荐在步数 / 细胞数很大时关掉）
        ''' </param>
        Public Function Write(trajectory As PerturbationTrajectory, folder As String,
                              Optional format As String = CellMatrixExporter.DefaultFormat,
                              Optional samples As Boolean = True) As String
            If trajectory Is Nothing Then
                Throw New ArgumentNullException(NameOf(trajectory))
            End If
            If String.IsNullOrWhiteSpace(folder) Then
                Throw New ArgumentException("an output folder is required", NameOf(folder))
            End If

            Call Directory.CreateDirectory(folder)
            Call WriteMean(trajectory, Path.Combine(folder, MeanFile))

            If samples Then
                Call WriteSamples(trajectory, Path.Combine(folder, SamplesFile))
            End If

            If trajectory.Terminal IsNot Nothing AndAlso trajectory.Terminal.Counts IsNot Nothing Then
                Call CellMatrixExporter.Write(trajectory.Terminal, Path.Combine(folder, TerminalFolder), format)
            End If

            Return folder
        End Function

        ''' <summary>写焦点基因的逐步均值长表。</summary>
        Private Sub WriteMean(trajectory As PerturbationTrajectory, path As String)
            Dim target As String = path & ".tmp"
            Dim focus As Integer() = If(trajectory.FocusGenes, New Integer() {})
            Dim genes As String() = If(trajectory.Genes, New String() {})
            Dim steps As Integer = trajectory.Steps
            Dim marks As New HashSet(Of String)(If(trajectory.Targets, New String() {}), StringComparer.OrdinalIgnoreCase)

            Using writer As New StreamWriter(target, append:=False, encoding:=New UTF8Encoding(False), bufferSize:=1 << 16)
                Call writer.WriteLine("step,pseudo_time,gene,log2_z,mean_cpm,residual,is_target")

                For t As Integer = 0 To steps
                    Dim residual As Double = 0.0

                    If trajectory.Residual IsNot Nothing AndAlso t < trajectory.Residual.Length Then
                        residual = trajectory.Residual(t)
                    End If

                    For Each at As Integer In focus
                        Call writer.WriteLine(String.Join(",",
                            t.ToString(),
                            trajectory.PseudoTime(t).ToString("0.######", Globalization.CultureInfo.InvariantCulture),
                            escape(If(at >= 0 AndAlso at < genes.Length, genes(at), "")),
                            trajectory.MeanZ(t, at).ToString("0.######", Globalization.CultureInfo.InvariantCulture),
                            trajectory.MeanCpm(t, at).ToString("0.######", Globalization.CultureInfo.InvariantCulture),
                            residual.ToString("0.######", Globalization.CultureInfo.InvariantCulture),
                            If(marks.Contains(If(at >= 0 AndAlso at < genes.Length, genes(at), "")), "TRUE", "FALSE")))
                    Next
                Next
            End Using

            Call Replace(target, path)
        End Sub

        ''' <summary>写焦点基因的逐步单细胞长表。</summary>
        Private Sub WriteSamples(trajectory As PerturbationTrajectory, path As String)
            Dim target As String = path & ".tmp"
            Dim samples As Double(,)() = trajectory.Trajectory
            Dim genes As String() = If(trajectory.Genes, New String() {})

            Using writer As New StreamWriter(target, append:=False, encoding:=New UTF8Encoding(False), bufferSize:=1 << 20)
                Call writer.WriteLine("step,pseudo_time,gene,cell,value")

                If samples IsNot Nothing Then
                    Dim steps As Integer = samples.GetLength(0)
                    Dim n As Integer = samples.GetLength(1)

                    For t As Integer = 0 To steps - 1
                        Dim pseudo As String = trajectory.PseudoTime(t).ToString("0.######", Globalization.CultureInfo.InvariantCulture)

                        For at As Integer = 0 To n - 1
                            Dim vector As Double() = samples(t, at)

                            If vector Is Nothing Then
                                Continue For
                            End If

                            Dim gene As String = escape(If(at < genes.Length, genes(at), ""))

                            For c As Integer = 0 To vector.Length - 1
                                Call writer.WriteLine(String.Join(",",
                                    t.ToString(),
                                    pseudo,
                                    gene,
                                    (c + 1).ToString(),
                                    vector(c).ToString("0.######", Globalization.CultureInfo.InvariantCulture)))
                            Next
                        Next

                        ' 每一步落盘一次：样本表可能上百万行，不能等关文件才刷缓冲
                        Call writer.Flush()
                    Next
                End If
            End Using

            Call Replace(target, path)
        End Sub

        ''' <summary>CSV 字段转义：只有含逗号 / 引号 / 换行时才加引号。</summary>
        Private Function escape(text As String) As String
            Dim value As String = If(text, "")

            If value.IndexOfAny(New Char() {","c, """"c, vbLf, vbCr}) < 0 Then
                Return value
            End If

            Return """" & value.Replace("""", """""") & """"
        End Function

        ''' <summary>原子替换（先写 <c>.tmp</c> 再改名，避免中断后留下半个文件）。</summary>
        Private Sub Replace(temp As String, target As String)
            If File.Exists(target) Then
                Call File.Delete(target)
            End If

            Call File.Move(temp, target)
        End Sub

    End Module

End Namespace
