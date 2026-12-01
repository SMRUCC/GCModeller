Imports System
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Synthesis
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data

Namespace Model

    ''' <summary>模型包的构建清单。</summary>
    ''' <remarks>
    ''' <para>
    ''' 清单记录的是<b>装配契约</b>：按哪一列分组、参考组是谁、细胞经过哪些筛选、
    ''' 有哪些视图、主视图与应答视图是哪个。这些字段全部是"调用方声明"的原文，
    ''' 因此任何时候都能回答"这个模型是按什么规则训练出来的"。
    ''' </para>
    ''' <para>
    ''' 清单里没有任何"分期"、"患者"、"组织类型"之类的<b>语义</b>字段——只有列名与选择器文本。
    ''' </para>
    ''' </remarks>
    Public Class ModelManifest

        ''' <summary>包格式版本；加载时严格比对（v1 包不再支持，需重建模型）。</summary>
        Public Property FormatVersion As Integer = 2

        Public Property CreatedAt As String
        Public Property GeneCount As Integer
        Public Property CellCount As Integer
        Public Property NonZeros As Long
        Public Property Seed As Integer

        ''' <summary>把细胞归入训练记录的列名。</summary>
        Public Property GroupField As String

        ''' <summary>参考对照组的选择器原文。</summary>
        Public Property Reference As String

        ''' <summary>训练记录名的集合（去重、有序）。</summary>
        Public Property Groups As String() = {}

        ''' <summary>细胞筛选的选择器原文（未筛选时为空数组）。</summary>
        Public Property Filter As String() = {}

        ''' <summary>参与装配的 view 名。</summary>
        Public Property Views As String() = {}

        ''' <summary>主视图名（基因并集 / 相似度 / 对照剖面都取自它）。</summary>
        Public Property PrimaryView As String

        ''' <summary>应答分层视图名（承载"高表达签名"面板）。</summary>
        Public Property ResponseView As String

        ''' <summary>全部伪扰动名（并集）。</summary>
        Public Property Perturbations As String() = {}

        ''' <summary>基因轴指纹（SHA256 前 16 字节的十六进制）。</summary>
        Public Property GeneAxisHash As String

        ''' <summary>按基因轴算指纹。</summary>
        Public Shared Function HashOf(genes As String()) As String
            Using sha As SHA256 = SHA256.Create()
                Dim payload As String = String.Join(vbLf, If(genes, New String() {}))
                Dim digest As Byte() = sha.ComputeHash(Encoding.UTF8.GetBytes(payload))
                Dim builder As New StringBuilder()

                For i As Integer = 0 To 15
                    Call builder.Append(digest(i).ToString("x2"))
                Next

                Return builder.ToString()
            End Using
        End Function

    End Class

    ''' <summary>
    ''' 可持久化的虚拟细胞模型：参数 + 三个 view 的摘要 + 对照矩阵 + 细胞元数据。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 保存的是"装配结果"，不是原始 CSV：加载之后可以直接跑
    ''' <c>ContextPipeline.Predict</c>，无需再解析数 GB 表达矩阵。
    ''' </para>
    ''' <para>
    ''' 版本与基因轴指纹在加载时严格校验：换了一套基因轴却复用旧模型，会让面板与矩阵错位，
    ''' 这种错误在数值上表现为"结果看起来还行但完全不对"，必须在入口处拒绝。
    ''' </para>
    ''' </remarks>
    Public Class VirtualCellModel

        ''' <summary>CellularAI 参数。</summary>
        Public Property Options As CellularAiModel

        ''' <summary>训练摘要（三个 view）。</summary>
        Public Property Bundle As SummaryBundle

        ''' <summary>对照矩阵（细胞 × 基因）。</summary>
        Public Property Controls As CsrMatrix

        ''' <summary>基因轴。</summary>
        Public Property Genes As String()

        ''' <summary>细胞轴（barcode）。</summary>
        Public Property Cells As String()

        ''' <summary>细胞元数据。</summary>
        Public Property Metadata As CellMetadata

        ''' <summary>构建清单。</summary>
        Public Property Manifest As ModelManifest

        ''' <summary>全部伪扰动名（各 view 的并集，保持首次出现顺序）。</summary>
        Public ReadOnly Property Perturbations As String()
            Get
                Dim names As New List(Of String)
                Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
                Dim rows As SummaryRow() = If(Bundle?.Catalog?.Rows, New SummaryRow() {})

                For Each row As SummaryRow In rows
                    For Each name As String In If(row.EffectPerts, New String() {})
                        If seen.Add(name) Then
                            Call names.Add(name)
                        End If
                    Next
                Next

                Return names.ToArray
            End Get
        End Property

        ''' <summary>某个 view 下的扰动名。</summary>
        Public Function PerturbationsOf(view As String) As String()
            Dim names As New List(Of String)
            Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
            Dim rows As SummaryRow() = If(Bundle?.Catalog?.Rows, New SummaryRow() {})

            For Each row As SummaryRow In rows
                If Not String.Equals(row.View, view, StringComparison.Ordinal) Then
                    Continue For
                End If

                For Each name As String In If(row.EffectPerts, New String() {})
                    If seen.Add(name) Then
                        Call names.Add(name)
                    End If
                Next
            Next

            Return names.ToArray
        End Function

        Private m_engine As SynthesisEngine
        Private m_engineGate As New Object
        Private m_index As Dictionary(Of String, Integer)
        Private m_indexGate As New Object
        Private m_response As SummaryRow()

        ''' <summary>
        ''' 与扰动无关的合成引擎（惰性构建并缓存）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 引擎内含"对照列结构 + 逐基因比例/均值/可调用标记"，<b>只依赖对照矩阵</b>，
        ''' 与具体扰动无关。之前每次 <c>Run</c> 都重建一次（列扫描、列和、逐基因 CPM 均值都要重算），
        ''' 三个扰动就是三份重复工作，因此在模型上缓存。
        ''' </para>
        ''' <para>
        ''' 缓存<b>不进 zip 序列化</b>（<c>ModelStorage.Read</c> 用对象初始化器构造，
        ''' 未列出的成员保持 <c>Nothing</c>），因此旧模型包仍然可以直接打开。
        ''' </para>
        ''' </remarks>
        Public ReadOnly Property Engine As SynthesisEngine
            Get
                If m_engine Is Nothing Then
                    SyncLock m_engineGate
                        If m_engine Is Nothing Then
                            m_engine = SynthesisEngine.Create(Controls, Options)
                        End If
                    End SyncLock
                End If

                Return m_engine
            End Get
        End Property

        ''' <summary>基因名 → 列下标（惰性构建并缓存，大小写不敏感）。</summary>
        Public ReadOnly Property Index As Dictionary(Of String, Integer)
            Get
                If m_index Is Nothing Then
                    SyncLock m_indexGate
                        If m_index Is Nothing Then
                            m_index = GeneIndex()
                        End If
                    End SyncLock
                End If

                Return m_index
            End Get
        End Property

        ''' <summary>
        ''' 应答分层视图名：取清单里记录的 <see cref="ModelManifest.ResponseView"/>，
        ''' 缺失时退回 <see cref="SummaryAssembly.DefaultViewResponse"/>。
        ''' </summary>
        Public ReadOnly Property ResponseView As String
            Get
                Dim view As String = If(Manifest?.ResponseView, "")

                If String.IsNullOrWhiteSpace(view) Then
                    Return SummaryAssembly.DefaultViewResponse
                End If

                Return view
            End Get
        End Property

        ''' <summary>应答分层面板的摘要行（<c>view = ResponseView</c>，惰性筛选并缓存）。</summary>
        Public ReadOnly Property ResponseRows As SummaryRow()
            Get
                If m_response Is Nothing Then
                    Dim rows As SummaryRow() = If(Bundle?.Catalog?.Rows, New SummaryRow() {})
                    Dim selected As New List(Of SummaryRow)
                    Dim view As String = ResponseView

                    For Each row As SummaryRow In rows
                        If String.Equals(row.View, view, StringComparison.Ordinal) Then
                            Call selected.Add(row)
                        End If
                    Next

                    m_response = selected.ToArray
                End If

                Return m_response
            End Get
        End Property

        ''' <summary>基因名 → 列下标。</summary>
        Public Function GeneIndex() As Dictionary(Of String, Integer)
            Dim map As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)

            For i As Integer = 0 To If(Genes, New String() {}).Length - 1
                map(Genes(i)) = i
            Next

            Return map
        End Function

        ''' <summary>保存到 ZIP 包。</summary>
        Public Sub Save(stream As Stream)
            Call ModelStorage.Write(stream, Me)
        End Sub

        ''' <summary>从 ZIP 包加载。</summary>
        Public Shared Function Load(stream As Stream) As VirtualCellModel
            Return ModelStorage.Read(stream)
        End Function

        Public Overrides Function ToString() As String
            Return $"{GeneCount} gene x {CellCount} cell, {Perturbations.Length} pseudo-perturbation(s)"
        End Function

        Public ReadOnly Property GeneCount As Integer
            Get
                Return If(Genes, New String() {}).Length
            End Get
        End Property

        Public ReadOnly Property CellCount As Integer
            Get
                Return If(Cells, New String() {}).Length
            End Get
        End Property

    End Class
End Namespace
