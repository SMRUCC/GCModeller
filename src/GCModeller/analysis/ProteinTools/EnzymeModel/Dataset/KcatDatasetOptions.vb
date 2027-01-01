Imports System.IO
Imports System.Linq

Namespace Kcat.Dataset

    ''' <summary>
    ''' kcat 训练数据集构建的全部可调参数。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 数据来源为三份本地/远程资源：BRENDA 的 JSON（测量值）、ChEBI 的 obo（化合物名称 → SMILES）、
    ''' UniProt 的 REST 接口（accession → 酶序列）。
    ''' </para>
    ''' <para>
    ''' 该类型只承载参数与校验，不做任何 IO；实际的解析与下载由
    ''' <see cref="ChebiCompoundIndex"/>、<see cref="UniProtSequenceProvider"/> 与
    ''' <see cref="KcatDatasetPipeline"/> 完成。
    ''' </para>
    ''' </remarks>
    Public Class KcatDatasetOptions

        ''' <summary>BRENDA 数据文件路径（JSON 或 TXT，按扩展名自动识别）。</summary>
        Public Property BrendaPath As String

        ''' <summary>
        ''' 只解析前多少个 EC 条目（小于等于 0 表示全量）；用于让脚本测试在可控时间内跑完。
        ''' </summary>
        Public Property BrendaTake As Integer = 0

        ''' <summary>ChEBI 的 obo 文件路径。</summary>
        Public Property ChebiOboPath As String

        ''' <summary>
        ''' ChEBI 名称索引的缓存文件路径；文件存在时直接加载，避免重复解析数百 MB 的 obo。
        ''' </summary>
        Public Property ChebiCachePath As String = "chebi-smiles.tsv"

        ''' <summary>是否强制重建 ChEBI 缓存。</summary>
        Public Property RebuildChebiCache As Boolean = False

        ''' <summary>UniProt 序列的本地缓存目录，每个 accession 一个 fasta 文件。</summary>
        Public Property UniProtCacheDir As String = "uniprot-cache"

        ''' <summary>UniProt 并发下载的线程上限。</summary>
        Public Property UniProtConcurrency As Integer = 8

        ''' <summary>单条序列下载失败之后的额外重试次数。</summary>
        Public Property UniProtRetry As Integer = 3

        ''' <summary>单条序列下载的超时时间（毫秒）。</summary>
        Public Property UniProtTimeoutMs As Integer = 15000

        ''' <summary>
        ''' 分层抽样后的样本上限；小于等于 0 表示使用全部候选样本（全量模式）。
        ''' </summary>
        Public Property SampleSize As Integer = 3000

        ''' <summary>训练集占比，剩余部分作为测试集。</summary>
        Public Property TrainRatio As Double = 0.75

        ''' <summary>抽样与划分所用的随机种子，固定之后结果可复现。</summary>
        Public Property Seed As Integer = 42

        ''' <summary>是否只保留带 UniProt 登录号的记录（激活序列补全的前提）。</summary>
        Public Property RequireAccession As Boolean = True

        ''' <summary>
        ''' 连续标签缺失时的处理策略。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' <c>KcatSample.Validate</c> 要求 kcat/Vmax/Km 三个连续标签都是有限数值，而 BRENDA 的
        ''' Vmax 只能由比活与分子量折算（覆盖率约两成），Km 也可能缺失。
        ''' </para>
        ''' <para>
        ''' 该开关为 <c>True</c> 时：Km 缺失先按同 EC 的中位数插补，仍缺失则剔除该样本；
        ''' Vmax 缺失直接剔除（不使用 kcat 冒充，避免引入系统性偏差）。
        ''' 为 <c>False</c> 时：任何连续标签缺失都直接剔除。
        ''' </para>
        ''' </remarks>
        Public Property ImputeKm As Boolean = True

        ''' <summary>
        ''' 辅因子名称黑名单：作为底物时丢弃该测量，作为产物时让位给真正的反应产物。
        ''' </summary>
        Public Property Cofactors As String() = DefaultCofactors()

        ''' <summary>模型输入网格的边长。</summary>
        Public Property GridSize As Integer = 24

        ''' <summary>三路 CNN 的训练轮数。</summary>
        Public Property Epochs As Integer = 25

        ''' <summary>训练融合层所用的随机种子。</summary>
        Public Property ModelSeed As Integer = 42

        ''' <summary>返回默认的辅因子名称黑名单。</summary>
        ''' <returns>常见辅因子与无机小分子的名称数组。</returns>
        Public Shared Function DefaultCofactors() As String()
            Return New String() {
                "NAD+", "NADH", "NADP+", "NADPH", "H+", "H2O", "O2", "CO2", "CoA",
                "ATP", "ADP", "AMP", "NH3", "FAD", "FADH2", "FMN", "FMNH2",
                "ubiquinone", "ubiquinol", "ferredoxin", "ferredoxin reduced",
                "oxidized electron acceptor", "reduced electron acceptor"
            }
        End Function

        ''' <summary>
        ''' 判断给定名称是否属于辅因子黑名单。
        ''' </summary>
        ''' <param name="name">化合物名称。</param>
        ''' <returns>是否为辅因子。</returns>
        Public Function IsCofactor(name As String) As Boolean
            If String.IsNullOrWhiteSpace(name) Then Return False
            If Cofactors Is Nothing OrElse Cofactors.Length = 0 Then Return False

            Dim probe As String = name.Trim()

            Return Cofactors.Any(Function(item) String.Equals(item, probe, StringComparison.OrdinalIgnoreCase))
        End Function

        ''' <summary>校验参数合法性与数据文件可用性。</summary>
        ''' <param name="error">校验失败时的原因说明。</param>
        ''' <returns>参数是否可用于构建数据集。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If String.IsNullOrWhiteSpace(BrendaPath) Then
                [error] = "BrendaPath 不能为空"
                Return False
            End If
            If Not File.Exists(BrendaPath) Then
                [error] = $"找不到 BRENDA 数据文件：{BrendaPath}"
                Return False
            End If
            If String.IsNullOrWhiteSpace(ChebiOboPath) Then
                [error] = "ChebiOboPath 不能为空"
                Return False
            End If
            If Not File.Exists(ChebiOboPath) Then
                [error] = $"找不到 ChEBI obo 文件：{ChebiOboPath}"
                Return False
            End If
            If UniProtConcurrency < 1 Then
                [error] = "UniProtConcurrency 必须大于 0"
                Return False
            End If
            If UniProtTimeoutMs < 1000 Then
                [error] = "UniProtTimeoutMs 不应小于 1000"
                Return False
            End If
            If TrainRatio <= 0 OrElse TrainRatio >= 1 Then
                [error] = "TrainRatio 应位于 (0, 1) 区间"
                Return False
            End If
            If SampleSize > 0 Then
                Dim trainCount As Integer = CInt(Math.Floor(SampleSize * TrainRatio))

                If trainCount < 32 Then
                    [error] = $"抽样之后训练集只有 {trainCount} 条，至少需要 32 条（SampleSize * TrainRatio）"
                    Return False
                End If
            End If
            If GridSize < 8 Then
                [error] = "GridSize 不应小于 8"
                Return False
            End If
            If Epochs < 1 Then
                [error] = "Epochs 必须大于 0"
                Return False
            End If
            Return True
        End Function

        ''' <summary>返回参数的摘要文本。</summary>
        ''' <returns>包含关键路径与规模的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"brenda={BrendaPath} chebi={ChebiOboPath} sample={SampleSize} ratio={TrainRatio} grid={GridSize} epochs={Epochs}"
        End Function

    End Class

End Namespace
