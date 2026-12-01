Imports System
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix.Compressed
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Model
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner

Namespace Model

    ''' <summary>
    ''' 模型包的读写：ZIP + 定长二进制面板 + 文本清单。
    ''' </summary>
    ''' <remarks>
    ''' <para>条目：</para>
    ''' <list type="bullet">
    ''' <item><description><c>manifest.tsv</c>：键值文本（版本、轴长、nnz、指纹、分组列、参考选择器、
    ''' 视图、扰动名、种子）；</description></item>
    ''' <item><description><c>genes.txt</c>：基因轴（一行一个）；</description></item>
    ''' <item><description><c>cells.csv</c>：细胞元数据，<b>列集动态</b>（取自 <see cref="SampleMetadata.Columns"/>），
    ''' 因此未知列不会在往返中丢失；</description></item>
    ''' <item><description><c>controls.bin</c>：<c>rows, cols, nnz</c> + <c>indptr/indices/values</c>；</description></item>
    ''' <item><description><c>panel.&lt;view&gt;.bin</c>：该 view 下每条记录的 <c>effect/probability/offset</c>。</description></item>
    ''' </list>
    ''' <para>
    ''' 全部小端、定长、行主序：<c>BinaryWriter</c> 在 .NET 上就是小端，
    ''' 不引入任何第三方序列化，跨平台可读。
    ''' </para>
    ''' <para>
    ''' <b>格式版本 v2</b>：清单改用通用字段（分组列 / 参考选择器 / 主视图 / 应答视图），
    ''' <c>cells.csv</c> 全列回写。v1 包不再兼容——旧包里的"正常对照判定"是按某个数据集
    ''' 的语境推断出来的，无法无损映射到通用契约，因此明确报错要求重建。
    ''' </para>
    ''' </remarks>
    Public Module ModelStorage

        Private Const EntryManifest As String = "manifest.tsv"
        Private Const EntryGenes As String = "genes.txt"
        Private Const EntryCells As String = "cells.csv"
        Private Const EntryControls As String = "controls.bin"

        ''' <summary>当前包格式版本。</summary>
        Public Const FormatVersion As Integer = 2

        ''' <summary>清单里多值字段的分隔符（选择器与分组名里不会出现）。</summary>
        Private Const ListSeparator As String = " || "

        ''' <summary>写入模型包。</summary>
        Public Sub Write(stream As Stream, model As VirtualCellModel)
            If stream Is Nothing Then
                Throw New ArgumentNullException(NameOf(stream))
            End If
            If model?.Bundle?.Catalog Is Nothing Then
                Throw New ArgumentException("the model has no summary catalog", NameOf(model))
            End If

            Dim manifest As ModelManifest = If(model.Manifest, New ModelManifest())

            manifest.FormatVersion = FormatVersion
            manifest.CreatedAt = If(manifest.CreatedAt, DateTime.Now.ToString("o"))
            manifest.GeneCount = model.GeneCount
            manifest.CellCount = model.CellCount
            manifest.NonZeros = If(model.Controls, Nothing)?.NonZeros
            manifest.GeneAxisHash = ModelManifest.HashOf(model.Genes)
            manifest.Perturbations = model.Perturbations
            manifest.Views = SummaryAssembly.TrainingViews(model.Bundle)
            manifest.PrimaryView = If(model.Bundle.Catalog.PrimaryView, "")
            manifest.Groups = If(manifest.Groups, model.Bundle.Catalog.CellLines())
            manifest.Filter = If(manifest.Filter, New String() {})

            Using zip As New ZipArchive(stream, ZipArchiveMode.Create, leaveOpen:=True)
                Call WriteText(zip, EntryManifest, ManifestText(manifest))
                Call WriteText(zip, EntryGenes, String.Join(vbLf, If(model.Genes, New String() {})))
                Call WriteCells(zip, EntryCells, model)

                If model.Controls IsNot Nothing Then
                    Call WriteControls(zip, EntryControls, model.Controls)
                End If

                For Each view As String In manifest.Views
                    Call WritePanel(zip, $"panel.{view}.bin", model, view)
                Next
            End Using
        End Sub

        ''' <summary>读取模型包。</summary>
        ''' <exception cref="InvalidDataException">包格式版本不是 v2</exception>
        Public Function Read(stream As Stream) As VirtualCellModel
            If stream Is Nothing Then
                Throw New ArgumentNullException(NameOf(stream))
            End If

            Using zip As New ZipArchive(stream, ZipArchiveMode.Read, leaveOpen:=True)
                Dim manifest As ModelManifest = ParseManifest(ReadText(zip, EntryManifest))

                If manifest.FormatVersion <> FormatVersion Then
                    Throw New InvalidDataException(
                        $"model format v{manifest.FormatVersion} is not supported (expected v{FormatVersion}); " &
                        "rebuild the model with the current assembly contract")
                End If

                Dim genes As String() = ReadText(zip, EntryGenes).Split(ControlChars.Lf)
                Dim cellsCsv As String() = ReadCells(zip, EntryCells)
                Dim controls As CsrMatrix = ReadControls(zip, EntryControls)
                Dim rows As New List(Of SummaryRow)

                For Each view As String In manifest.Views
                    Call ReadPanel(zip, $"panel.{view}.bin", genes, rows)
                Next

                Dim metadata As SampleMetadata = ReadMetadata(zip, EntryCells)

                If Not String.IsNullOrEmpty(manifest.GeneAxisHash) Then
                    Dim actual As String = ModelManifest.HashOf(genes)

                    If Not String.Equals(actual, manifest.GeneAxisHash, StringComparison.Ordinal) Then
                        Throw New InvalidDataException(
                            $"gene axis mismatch: manifest {manifest.GeneAxisHash}, payload {actual}")
                    End If
                End If

                Return New VirtualCellModel With {
                    .Options = CellularAIViewOptions(manifest),
                    .Bundle = New SummaryBundle With {
                        .Catalog = New SummaryCatalog With {
                            .PrimaryView = If(Not String.IsNullOrEmpty(manifest.PrimaryView),
                                              manifest.PrimaryView,
                                              SummaryAssembly.DefaultViewContrast),
                            .Rows = rows.ToArray
                        }
                    },
                    .Controls = controls,
                    .Genes = genes,
                    .Cells = cellsCsv,
                    .Metadata = metadata,
                    .Manifest = manifest
                }
            End Using
        End Function

#Region "options"

        ''' <summary>
        ''' 读回模型时把 <c>Pooling.Views</c> 对齐到清单里实际存在的视图。
        ''' </summary>
        ''' <remarks>
        ''' 否则 <c>Pooling.Views</c> 停留在默认的 <c>view_0/view_1</c>，
        ''' <c>SummaryBundle.TrainingRows</c> 会一行都取不到，池化静默为空。
        ''' </remarks>
        Private Function CellularAIViewOptions(manifest As ModelManifest) As CellularAiModel
            Dim model As CellularAiModel = CellularAiModel.Default()

            If manifest.Views IsNot Nothing AndAlso manifest.Views.Length > 0 Then
                model.Pooling.Views = DirectCast(manifest.Views.Clone(), String())
            End If

            Return model
        End Function

#End Region

#Region "entries"

        Private Sub WriteText(zip As ZipArchive, name As String, text As String)
            Dim entry As ZipArchiveEntry = zip.CreateEntry(name, CompressionLevel.Optimal)

            Using writer As New StreamWriter(entry.Open(), Encoding.UTF8)
                Call writer.Write(text)
            End Using
        End Sub

        Private Function ReadText(zip As ZipArchive, name As String) As String
            Dim entry As ZipArchiveEntry = zip.GetEntry(name)

            If entry Is Nothing Then
                Throw New InvalidDataException($"the model package has no '{name}' entry")
            End If

            Using reader As New StreamReader(entry.Open(), Encoding.UTF8)
                Return reader.ReadToEnd()
            End Using
        End Function

        Private Sub WriteControls(zip As ZipArchive, name As String, controls As CsrMatrix)
            Dim entry As ZipArchiveEntry = zip.CreateEntry(name, CompressionLevel.Optimal)

            Using writer As New BinaryWriter(entry.Open(), Encoding.UTF8)
                Call writer.Write(controls.RowDimension)
                Call writer.Write(controls.ColumnDimension)
                Call writer.Write(CInt(controls.NonZeros))

                For i As Integer = 0 To controls.Indptr.Length - 1
                    Call writer.Write(controls.Indptr(i))
                Next
                For i As Integer = 0 To controls.Indices.Length - 1
                    Call writer.Write(controls.Indices(i))
                Next
                For i As Integer = 0 To controls.Values.Length - 1
                    Call writer.Write(controls.Values(i))
                Next
            End Using
        End Sub

        Private Function ReadControls(zip As ZipArchive, name As String) As CsrMatrix
            Dim entry As ZipArchiveEntry = zip.GetEntry(name)

            If entry Is Nothing Then
                Return Nothing
            End If

            Using reader As New BinaryReader(entry.Open(), Encoding.UTF8)
                Dim rows As Integer = reader.ReadInt32()
                Dim columns As Integer = reader.ReadInt32()
                Dim nnz As Integer = reader.ReadInt32()
                Dim indptr(rows) As Integer
                Dim indices(If(nnz = 0, -1, nnz - 1)) As Integer
                Dim values(If(nnz = 0, -1, nnz - 1)) As Double

                For i As Integer = 0 To rows
                    indptr(i) = reader.ReadInt32()
                Next
                For i As Integer = 0 To nnz - 1
                    indices(i) = reader.ReadInt32()
                Next
                For i As Integer = 0 To nnz - 1
                    values(i) = reader.ReadDouble()
                Next

                Return New CsrMatrix(rows, columns, indptr, indices, values)
            End Using
        End Function

        Private Sub WritePanel(zip As ZipArchive, name As String, model As VirtualCellModel, view As String)
            Dim rows As SummaryRow() = model.Bundle.Catalog.Rows.
                Where(Function(r) String.Equals(r.View, view, StringComparison.Ordinal)).ToArray
            Dim entry As ZipArchiveEntry = zip.CreateEntry(name, CompressionLevel.Optimal)

            Using writer As New BinaryWriter(entry.Open(), Encoding.UTF8)
                Call writer.Write(rows.Length)

                For Each row As SummaryRow In rows
                    Dim perms As String() = If(row.EffectPerts, New String() {})

                    Call writer.Write(If(row.CellLine, ""))
                    Call writer.Write(perms.Length)

                    For Each pert As String In perms
                        Call writer.Write(pert)
                    Next

                    For g As Integer = 0 To model.GeneCount - 1
                        For p As Integer = 0 To perms.Length - 1
                            Call writer.Write(row.Effect(g)(p))
                            Call writer.Write(row.Probability(g)(p))
                        Next
                    Next

                    For g As Integer = 0 To model.GeneCount - 1
                        Call writer.Write(If(row.Offset?.EffectCenter, New Double(model.GeneCount - 1) {})(g))
                        Call writer.Write(If(row.Offset?.EffectCount, New Double(model.GeneCount - 1) {})(g))
                        Call writer.Write(If(row.Offset?.ResponseVariance, New Double(model.GeneCount - 1) {})(g))
                    Next
                Next
            End Using
        End Sub

        Private Sub ReadPanel(zip As ZipArchive, name As String, genes As String(), rows As List(Of SummaryRow))
            Dim entry As ZipArchiveEntry = zip.GetEntry(name)

            If entry Is Nothing Then
                Return
            End If

            Dim view As String = name.Substring("panel.".Length)
            view = view.Substring(0, view.Length - ".bin".Length)

            Using reader As New BinaryReader(entry.Open(), Encoding.UTF8)
                Dim count As Integer = reader.ReadInt32()

                For i As Integer = 0 To count - 1
                    Dim cellLine As String = reader.ReadString()
                    Dim nPerts As Integer = reader.ReadInt32()
                    Dim perms As String() = New String(nPerts - 1) {}

                    For p As Integer = 0 To nPerts - 1
                        perms(p) = reader.ReadString()
                    Next

                    Dim effect(genes.Length - 1)() As Double
                    Dim probability(genes.Length - 1)() As Double

                    For g As Integer = 0 To genes.Length - 1
                        effect(g) = New Double(nPerts - 1) {}
                        probability(g) = New Double(nPerts - 1) {}

                        For p As Integer = 0 To nPerts - 1
                            effect(g)(p) = reader.ReadDouble()
                            probability(g)(p) = reader.ReadDouble()
                        Next
                    Next

                    Dim center(genes.Length - 1) As Double
                    Dim measured(genes.Length - 1) As Double
                    Dim variance(genes.Length - 1) As Double

                    For g As Integer = 0 To genes.Length - 1
                        center(g) = reader.ReadDouble()
                        measured(g) = reader.ReadDouble()
                        variance(g) = reader.ReadDouble()
                    Next

                    Call rows.Add(New SummaryRow With {
                        .CellLine = cellLine,
                        .View = view,
                        .EffectGenes = genes,
                        .EffectPerts = perms,
                        .Effect = effect,
                        .Probability = probability,
                        .Control = New ControlProfile With {.Genes = genes, .Counts = New Double(genes.Length - 1) {}},
                        .Offset = New OffsetTable With {
                            .CellLine = cellLine,
                            .View = view,
                            .Genes = genes,
                            .EffectCenter = center,
                            .EffectCount = measured,
                            .SignedScoreCenter = New Double(genes.Length - 1) {},
                            .ResponseVariance = variance
                        }
                    })
                Next
            End Using
        End Sub

#End Region

#Region "cells & manifest"

        ''' <summary>
        ''' 写出细胞元数据：表头取自 <see cref="SampleMetadata.Columns"/>（动态全列），
        ''' 单遍流式写出，逐行顺序与细胞轴一致。
        ''' </summary>
        Private Sub WriteCells(zip As ZipArchive, name As String, model As VirtualCellModel)
            Dim columns As String()

            If model.Metadata Is Nothing Then
                columns = {"ID", "sample_name"}
            Else
                columns = model.Metadata.Columns
            End If

            Dim entry As ZipArchiveEntry = zip.CreateEntry(name, CompressionLevel.Optimal)

            Using writer As New StreamWriter(entry.Open(), Encoding.UTF8)
                Call writer.WriteLine(String.Join(",", columns.Select(AddressOf Quote)))

                For Each barcode As String In If(model.Cells, New String() {})
                    Dim parts(columns.Length - 1) As String
                    Dim info As SampleInfo = model.Metadata?.Find(barcode)

                    For k As Integer = 0 To columns.Length - 1
                        parts(k) = If(info Is Nothing, If(k = 0 OrElse k = 1, barcode, ""),
                                            SampleMetadata.ValueOf(info, columns(k)))
                    Next

                    Call writer.WriteLine(String.Join(",", parts.Select(AddressOf Quote)))
                Next
            End Using
        End Sub

        ''' <summary>CSV 字段转义（只在必要时加引号）。</summary>
        Private Function Quote(value As String) As String
            Dim text As String = If(value, "")

            If text.IndexOf(","c) >= 0 OrElse text.IndexOf(""""c) >= 0 OrElse
                text.IndexOf(ControlChars.Lf) >= 0 OrElse text.IndexOf(ControlChars.Cr) >= 0 Then

                Return """" & text.Replace("""", """""") & """"
            End If

            Return text
        End Function

        Private Function ReadCells(zip As ZipArchive, name As String) As String()
            Dim text As String = ReadText(zip, name)
            Dim lines As String() = text.Split(ControlChars.Lf)
            Dim cells As New List(Of String)

            For i As Integer = 1 To lines.Length - 1
                Dim line As String = lines(i).Trim()

                If line.Length = 0 Then
                    Continue For
                End If

                Call cells.Add(FirstField(line))
            Next

            Return cells.ToArray
        End Function

        ''' <summary>取一行 CSV 的第一个字段（barcode），尊重引号包裹。</summary>
        Private Function FirstField(line As String) As String
            If line.StartsWith("""") Then
                Dim builder As New StringBuilder()
                Dim i As Integer = 1

                While i < line.Length
                    If line(i) = """"c Then
                        If i + 1 < line.Length AndAlso line(i + 1) = """"c Then
                            Call builder.Append(""""c)
                            i += 2
                            Continue While
                        End If

                        Exit While
                    End If

                    Call builder.Append(line(i))
                    i += 1
                End While

                Return builder.ToString()
            End If

            Dim at As Integer = line.IndexOf(","c)

            Return If(at < 0, line, line.Substring(0, at)).Trim()
        End Function

        ''' <summary>从包内的 <c>cells.csv</c> 条目还原元数据（不落临时文件）。</summary>
        Private Function ReadMetadata(zip As ZipArchive, name As String) As SampleMetadata
            Return SampleMetadata.Parse(ReadText(zip, name))
        End Function

        Private Function ManifestText(manifest As ModelManifest) As String
            Dim builder As New StringBuilder()

            Call builder.AppendLine($"version={manifest.FormatVersion}")
            Call builder.AppendLine($"created={manifest.CreatedAt}")
            Call builder.AppendLine($"genes={manifest.GeneCount}")
            Call builder.AppendLine($"cells={manifest.CellCount}")
            Call builder.AppendLine($"nnz={manifest.NonZeros}")
            Call builder.AppendLine($"seed={manifest.Seed}")
            Call builder.AppendLine($"hash={manifest.GeneAxisHash}")
            Call builder.AppendLine($"group_field={manifest.GroupField}")
            Call builder.AppendLine($"reference={manifest.Reference}")
            Call builder.AppendLine($"filter={Join(manifest.Filter)}")
            Call builder.AppendLine($"groups={Join(manifest.Groups)}")
            Call builder.AppendLine($"primary_view={manifest.PrimaryView}")
            Call builder.AppendLine($"response_view={manifest.ResponseView}")
            Call builder.AppendLine($"views={String.Join(",", If(manifest.Views, New String() {}))}")
            Call builder.AppendLine($"perts={String.Join(",", If(manifest.Perturbations, New String() {}))}")

            Return builder.ToString()
        End Function

        Private Function ParseManifest(text As String) As ModelManifest
            Dim manifest As New ModelManifest()
            Dim table As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

            For Each line As String In text.Split(ControlChars.Lf)
                Dim at As Integer = line.IndexOf("="c)

                If at <= 0 Then
                    Continue For
                End If

                table(line.Substring(0, at).Trim()) = line.Substring(at + 1).Trim()
            Next

            manifest.FormatVersion = CInt(ValueOf(table, "version", "0"))
            manifest.CreatedAt = ValueOf(table, "created", "")
            manifest.GeneCount = CInt(ValueOf(table, "genes", "0"))
            manifest.CellCount = CInt(ValueOf(table, "cells", "0"))
            manifest.NonZeros = CLng(ValueOf(table, "nnz", "0"))
            manifest.Seed = CInt(ValueOf(table, "seed", "0"))
            manifest.GeneAxisHash = ValueOf(table, "hash", "")
            manifest.GroupField = ValueOf(table, "group_field", "")
            manifest.Reference = ValueOf(table, "reference", "")
            manifest.Filter = SplitList(ValueOf(table, "filter", ""))
            manifest.Groups = SplitList(ValueOf(table, "groups", ""))
            manifest.PrimaryView = ValueOf(table, "primary_view", "")
            manifest.ResponseView = ValueOf(table, "response_view", "")
            manifest.Views = Split(ValueOf(table, "views", ""))
            manifest.Perturbations = Split(ValueOf(table, "perts", ""))

            Return manifest
        End Function

        Private Function ValueOf(table As Dictionary(Of String, String), key As String, fallback As String) As String
            Dim value As String = Nothing

            If table.TryGetValue(key, value) AndAlso Not String.IsNullOrEmpty(value) Then
                Return value
            End If

            Return If(String.IsNullOrEmpty(fallback), "", fallback)
        End Function

        Private Function Split(text As String) As String()
            If String.IsNullOrWhiteSpace(text) Then
                Return New String() {}
            End If

            Return text.Split(","c).Select(Function(s) s.Trim()).Where(Function(s) s.Length > 0).ToArray
        End Function

        ''' <summary>多值字段（选择器 / 分组名）序列化。</summary>
        Private Function Join(values As String()) As String
            Return String.Join(ListSeparator, If(values, New String() {}))
        End Function

        ''' <summary>多值字段反序列化（保持顺序，丢弃空项）。</summary>
        Private Function SplitList(text As String) As String()
            If String.IsNullOrWhiteSpace(text) Then
                Return New String() {}
            End If

            Return text.Split(New String() {ListSeparator}, StringSplitOptions.None).
                Select(Function(s) s.Trim()).
                Where(Function(s) s.Length > 0).
                ToArray
        End Function

#End Region

    End Module
End Namespace
