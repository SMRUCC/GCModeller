Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps
Imports Microsoft.VisualBasic.Data.Framework.Extensions
Imports SMRUCC.genomics.SequenceModel.FASTA

Namespace Kcat

    ''' <summary>
    ''' 酶催化反应样本表格的读写工具：支持从真实数据表（CSV/TSV）构造训练样本，
    ''' 以及通过 fasta 文件为样本补齐酶序列。
    ''' </summary>
    ''' <remarks>
    ''' 表格列的规范化名称由 <see cref="KcatSample"/> 上的 <see cref="ColumnAttribute"/> 定义，
    ''' 即 <c>id, protein_id, sequence, smiles, product_smiles, direction, ec_number, kcat, vmax, km</c>。
    ''' 为了兼容使用属性名作为表头的旧表，读取时会先检查表头并自动选择映射模式；
    ''' 产物 SMILES、方向与 EC 号都是可选列，缺失时不会导致读取失败。
    ''' </remarks>
    Public Module KcatDatasetIO

        ''' <summary>用于判断表头是否为「规范化列名风格」的关键字。</summary>
        Private ReadOnly ColumnStyleKeys As String() = New String() {
            "protein_id", "sequence", "smiles", "product_smiles", "ec_number", "direction"
        }

        ''' <summary>
        ''' 从 CSV/TSV 文件读取酶催化样本。
        ''' </summary>
        ''' <param name="path">表格文件路径。</param>
        ''' <param name="tsv">是否使用制表符作为分隔符。</param>
        ''' <returns>样本列表；文件不存在时返回空列表。</returns>
        Public Function LoadSamples(path As String, Optional tsv As Boolean = False) As List(Of KcatSample)
            If Not File.Exists(path) Then
                Return New List(Of KcatSample)
            End If

            Dim header As String = Nothing

            Using reader As New StreamReader(path)
                header = reader.ReadLine()
            End Using

            If String.IsNullOrWhiteSpace(header) Then
                Return New List(Of KcatSample)
            End If

            Dim normalized As String = header.ToLowerInvariant()
            Dim useColumnNames As Boolean = ColumnStyleKeys.Any(Function(key) normalized.Contains(key))

            Dim rows As List(Of KcatSample) = readWith(path, useColumnNames, tsv)

            ' 表头风格判断失败时回退到另一种映射模式
            If rows.Count = 0 OrElse rows.All(Function(r) String.IsNullOrWhiteSpace(r.Sequence)) Then
                rows = readWith(path, Not useColumnNames, tsv)
            End If

            Return rows
        End Function

        Private Function readWith(path As String, explicit As Boolean, tsv As Boolean) As List(Of KcatSample)
            Dim rows As List(Of KcatSample) = Nothing

            Try
                rows = path.LoadCsv(Of KcatSample)(explicit:=explicit, tsv:=tsv, mute:=True)
            Catch ex As Exception
                rows = New List(Of KcatSample)
            End Try

            Return If(rows, New List(Of KcatSample))
        End Function

        ''' <summary>
        ''' 把样本集合写出为 CSV/TSV 表格。
        ''' </summary>
        ''' <param name="samples">样本集合。</param>
        ''' <param name="path">输出文件路径。</param>
        ''' <param name="tsv">是否使用制表符作为分隔符。</param>
        Public Sub SaveSamples(samples As IEnumerable(Of KcatSample), path As String, Optional tsv As Boolean = False)
            If samples Is Nothing Then
                Throw New ArgumentNullException(NameOf(samples))
            End If

            Dim list As List(Of KcatSample) = samples.ToList()

            If list.Count = 0 Then
                Call File.WriteAllText(path, "")
                Return
            End If

            Call writeTable(list, path, tsv)
        End Sub

        ''' <summary>
        ''' 读取 fasta 文件，返回「序列标识 → 氨基酸序列」的字典。
        ''' </summary>
        ''' <param name="path">fasta 文件路径。</param>
        ''' <returns>以 <c>Title</c> 与 <c>locus_tag</c> 为键的字典。</returns>
        Public Function ReadFasta(path As String) As Dictionary(Of String, String)
            Dim result As New Dictionary(Of String, String)(StringComparer.Ordinal)

            If Not File.Exists(path) Then
                Return result
            End If

            Dim fasta As FastaFile = FastaFile.Read(path, strict:=False)

            For Each seq As FastaSeq In fasta
                If String.IsNullOrWhiteSpace(seq.SequenceData) Then Continue For

                If Not String.IsNullOrWhiteSpace(seq.Title) Then
                    result(seq.Title) = seq.SequenceData
                End If

                Dim tag As String = seq.locus_tag

                If Not String.IsNullOrWhiteSpace(tag) AndAlso Not result.ContainsKey(tag) Then
                    result(tag) = seq.SequenceData
                End If
            Next

            Return result
        End Function

        ''' <summary>
        ''' 为缺少序列的样本从 fasta 字典中补齐蛋白质序列。
        ''' </summary>
        ''' <param name="samples">待补齐的样本集合。</param>
        ''' <param name="fasta">由 <see cref="ReadFasta"/> 得到的序列字典。</param>
        ''' <returns>成功补齐的样本数量。</returns>
        Public Function AttachSequences(samples As IEnumerable(Of KcatSample), fasta As Dictionary(Of String, String)) As Integer
            If fasta Is Nothing OrElse fasta.Count = 0 Then Return 0

            Dim fixedCount As Integer = 0

            For Each sample As KcatSample In samples
                If Not String.IsNullOrWhiteSpace(sample.Sequence) Then Continue For
                If String.IsNullOrWhiteSpace(sample.ProteinId) Then Continue For

                Dim sequence As String = Nothing
                Dim key As String = sample.ProteinId.TrimStart(">"c)

                If fasta.TryGetValue(key, sequence) Then
                    sample.Sequence = sequence
                    fixedCount += 1
                    Continue For
                End If

                Dim firstToken As String = key.Split({" "c, "|"c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()

                If Not String.IsNullOrWhiteSpace(firstToken) AndAlso fasta.TryGetValue(firstToken, sequence) Then
                    sample.Sequence = sequence
                    fixedCount += 1
                End If
            Next

            Return fixedCount
        End Function

        ''' <summary>
        ''' 把预测结果写出为 CSV/TSV 表格。
        ''' </summary>
        ''' <param name="predictions">预测结果集合。</param>
        ''' <param name="path">输出文件路径。</param>
        ''' <param name="tsv">是否使用制表符作为分隔符。</param>
        Public Sub SavePredictions(predictions As IEnumerable(Of KcatPrediction), path As String, Optional tsv As Boolean = False)
            Dim rows As KcatPredictionRow() = predictions _
                .Select(Function(p) New KcatPredictionRow With {
                    .ProteinId = p.ProteinId,
                    .Smiles = p.Smiles,
                    .ProductSmiles = p.ProductSmiles,
                    .Kcat = p.Kcat,
                    .Vmax = p.Vmax,
                    .Km = p.Km,
                    .Direction = p.Direction,
                    .EcNumber = p.EcNumber,
                    .EcOneHot = formatOneHot(p.EcOneHot)
                }) _
                .ToArray()

            If rows.Length = 0 Then
                Call File.WriteAllText(path, "")
                Return
            End If

            Call writeTable(rows, path, tsv)
        End Sub

        ''' <summary>
        ''' 写出对照表：样本标识、观测值与预测值并排，便于人工核查。
        ''' </summary>
        ''' <param name="samples">观测样本。</param>
        ''' <param name="predictions">与样本顺序一致的预测结果。</param>
        ''' <param name="path">输出文件路径。</param>
        Public Sub SaveComparison(samples As IEnumerable(Of KcatSample), predictions As IEnumerable(Of KcatPrediction), path As String)
            Dim actual As KcatSample() = samples.ToArray()
            Dim predicted As KcatPrediction() = predictions.ToArray()
            Dim rows As New List(Of KcatComparisonRow)(actual.Length)

            For i As Integer = 0 To Math.Min(actual.Length, predicted.Length) - 1
                Dim observedEc As Double() = actual(i).EcOneHotVector()

                Call rows.Add(New KcatComparisonRow With {
                    .ID = actual(i).ID,
                    .ProteinId = actual(i).ProteinId,
                    .Smiles = actual(i).Smiles,
                    .ProductSmiles = actual(i).ProductSmiles,
                    .KcatObserved = actual(i).Kcat,
                    .KcatPredicted = predicted(i).Kcat,
                    .VmaxObserved = actual(i).Vmax,
                    .VmaxPredicted = predicted(i).Vmax,
                    .KmObserved = actual(i).Km,
                    .KmPredicted = predicted(i).Km,
                    .DirectionObserved = actual(i).Direction,
                    .DirectionPredicted = predicted(i).Direction,
                    .EcObserved = If(actual(i).EcLevel1 > 0, CStr(actual(i).EcLevel1), ""),
                    .EcPredicted = predicted(i).EcNumber,
                    .EcOneHotObserved = formatOneHot(observedEc),
                    .EcOneHotPredicted = formatOneHot(predicted(i).EcOneHot)
                })
            Next

            If rows.Count = 0 Then
                Call File.WriteAllText(path, "")
                Return
            End If

            Call writeTable(rows, path, tsv:=False)
        End Sub

        ''' <summary>把 one-hot 向量格式化为分号分隔的文本，便于写入表格列。</summary>
        ''' <param name="values">one-hot 向量。</param>
        ''' <returns>例如 <c>0;0;1;0;0;0;0</c>；输入为空时返回空字符串。</returns>
        Private Function formatOneHot(values As Double()) As String
            If values Is Nothing OrElse values.Length = 0 Then Return ""

            Return String.Join(";", values.Select(Function(v) CInt(Math.Round(v)).ToString()))
        End Function

        ''' <summary>
        ''' 统一通过 <c>Write_csv</c> 模块写出对象集合为表格，避免扩展方法重载歧义。
        ''' </summary>
        ''' <typeparam name="T">行模型类型。</typeparam>
        ''' <param name="rows">表格行集合。</param>
        ''' <param name="path">输出文件路径。</param>
        ''' <param name="tsv">是否使用制表符作为分隔符。</param>
        ''' <remarks>
        ''' 固定使用 <c>strict:=True</c>：只写出带 <c>ColumnAttribute</c> 的属性，
        ''' 这样 <c>KcatSample</c> 上派生的只读属性（例如 <c>EcLevel1</c>）不会混进训练表的表头。
        ''' </remarks>
        Private Sub writeTable(Of T)(rows As IEnumerable(Of T), path As String, Optional tsv As Boolean = False)
            Call Microsoft.VisualBasic.Data.Framework.Write_csv.SaveTo(rows, path, strict:=True, tsv:=tsv, silent:=True)
        End Sub

    End Module

    ''' <summary>
    ''' 预测结果表格的行模型。
    ''' </summary>
    Public Class KcatPredictionRow

        ''' <summary>酶标识。</summary>
        <Column("protein_id")>
        Public Property ProteinId As String

        ''' <summary>底物 SMILES。</summary>
        <Column("smiles")>
        Public Property Smiles As String

        ''' <summary>产物 SMILES。</summary>
        <Column("product_smiles")>
        Public Property ProductSmiles As String

        ''' <summary>预测的 kcat。</summary>
        <Column("kcat")>
        Public Property Kcat As Double

        ''' <summary>预测的 Vmax。</summary>
        <Column("vmax")>
        Public Property Vmax As Double

        ''' <summary>预测的 Km。</summary>
        <Column("km")>
        Public Property Km As Double

        ''' <summary>预测的反应方向：0 可逆、1 不可逆。</summary>
        <Column("direction")>
        Public Property Direction As Integer

        ''' <summary>预测的 EC 一级分类号。</summary>
        <Column("ec_number")>
        Public Property EcNumber As String

        ''' <summary>预测的 EC 一级分类 7 维 one-hot（分号分隔）。</summary>
        <Column("ec_onehot")>
        Public Property EcOneHot As String

    End Class

    ''' <summary>
    ''' 观测值与预测值对照表的行模型。
    ''' </summary>
    Public Class KcatComparisonRow

        ''' <summary>样本标识。</summary>
        <Column("id")>
        Public Property ID As String

        ''' <summary>酶标识。</summary>
        <Column("protein_id")>
        Public Property ProteinId As String

        ''' <summary>底物 SMILES。</summary>
        <Column("smiles")>
        Public Property Smiles As String

        ''' <summary>产物 SMILES。</summary>
        <Column("product_smiles")>
        Public Property ProductSmiles As String

        ''' <summary>观测的 kcat。</summary>
        <Column("kcat_observed")>
        Public Property KcatObserved As Double

        ''' <summary>预测的 kcat。</summary>
        <Column("kcat_predicted")>
        Public Property KcatPredicted As Double

        ''' <summary>观测的 Vmax。</summary>
        <Column("vmax_observed")>
        Public Property VmaxObserved As Double

        ''' <summary>预测的 Vmax。</summary>
        <Column("vmax_predicted")>
        Public Property VmaxPredicted As Double

        ''' <summary>观测的 Km。</summary>
        <Column("km_observed")>
        Public Property KmObserved As Double

        ''' <summary>预测的 Km。</summary>
        <Column("km_predicted")>
        Public Property KmPredicted As Double

        ''' <summary>观测的反应方向。</summary>
        <Column("direction_observed")>
        Public Property DirectionObserved As Integer

        ''' <summary>预测的反应方向。</summary>
        <Column("direction_predicted")>
        Public Property DirectionPredicted As Integer

        ''' <summary>观测的 EC 一级分类号。</summary>
        <Column("ec_observed")>
        Public Property EcObserved As String

        ''' <summary>预测的 EC 一级分类号。</summary>
        <Column("ec_predicted")>
        Public Property EcPredicted As String

        ''' <summary>观测的 EC 一级分类 one-hot（分号分隔）。</summary>
        <Column("ec_onehot_observed")>
        Public Property EcOneHotObserved As String

        ''' <summary>预测的 EC 一级分类 one-hot（分号分隔）。</summary>
        <Column("ec_onehot_predicted")>
        Public Property EcOneHotPredicted As String

    End Class

End Namespace
