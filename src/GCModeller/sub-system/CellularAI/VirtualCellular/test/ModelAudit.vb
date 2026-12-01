Imports System
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary
Imports SMRUCC.genomics.Analysis.VirtualCellular.Data
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner
Imports std = System.Math

''' <summary>
''' 模型包读写审计（格式 v2）：往返一致、元数据全列往返、旧包必须报错。
''' </summary>
''' <remarks>
''' <para>重点验证四件事：</para>
''' <list type="number">
''' <item><description>保存 → 读回之后，基因轴、对照矩阵的形状与非零数、伪扰动轴完全一致；</description></item>
''' <item><description><b>元数据所有列</b>都能往返（v1 只回写五列，未知列会静默丢失）；</description></item>
''' <item><description>装配契约（分组列 / 参考选择器 / 主视图 / 应答视图 / 池化视图）都能恢复；</description></item>
''' <item><description>v1 包必须明确报错，而不是"看起来能打开"。</description></item>
''' </list>
''' <para>
''' <c>Engine</c> / <c>Index</c> / <c>ResponseRows</c> 这三个惰性成员<b>不进 zip</b>，
''' <c>Load</c> 之后必然从 <c>Nothing</c> 起点重新构建。
''' </para>
''' </remarks>
Public Module ModelAudit

    Public Function Run(Optional modelPath As String = Nothing) As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "virtualcellular-model-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 4096
        Call DebugAudit.Mark("virtualcellular model audit started")

        Try
            Dim model As VirtualCellModel

            If Not String.IsNullOrWhiteSpace(modelPath) AndAlso File.Exists(modelPath) Then
                Call Console.WriteLine($"   [audit] loading model package: {modelPath}")

                Using stream As Stream = File.OpenRead(modelPath)
                    model = VirtualCellModel.Load(stream)
                End Using
            Else
                model = PerturbAudit.SyntheticModel(2000, 120)
            End If

            Call DebugAudit.Mark("model.genes", model.GeneCount)
            Call DebugAudit.Mark("model.cells", model.Cells.Length)
            Call DebugAudit.Mark("model.controls_rows", model.Controls.RowDimension)
            Call DebugAudit.Mark("model.controls_columns", model.Controls.ColumnDimension)
            Call DebugAudit.Mark("model.nnz", model.Controls.NonZeros)

            ' ---- 惰性缓存 ----
            Dim clock As Diagnostics.Stopwatch = Diagnostics.Stopwatch.StartNew()
            Dim engine = model.Engine

            clock.Stop()
            Call DebugAudit.Mark("model.engine_ms", clock.ElapsedMilliseconds)

            clock.Restart()

            Dim spectrum As Single() = engine.Columns.SortedCpm(0)

            clock.Stop()
            Call DebugAudit.Mark("model.columns_ms", clock.ElapsedMilliseconds)

            DebugAudit.Test(spectrum.Length = model.Controls.RowDimension, "the control spectrum is as long as the control cell count")
            DebugAudit.Test(model.Index.Count = model.GeneCount, "the cached gene index covers every gene")
            DebugAudit.Test(model.ResponseRows.Length <= If(model.Bundle?.Catalog?.Rows, New SummaryRow() {}).Length,
                            "the response rows are a subset of the catalog")

            ' ---- 准备一份"带未知列"的元数据，用来验证全列往返 ----
            If model.Metadata Is Nothing OrElse model.Metadata.Count = 0 Then
                model.Metadata = SyntheticMetadata(model.Cells)
            End If
            If String.IsNullOrEmpty(model.Manifest.GroupField) Then
                model.Manifest.GroupField = "donor"
            End If
            If String.IsNullOrEmpty(model.Manifest.Reference) Then
                model.Manifest.Reference = "kind==normal"
            End If

            Call DebugAudit.Mark("model.group_field", model.Manifest.GroupField)
            Call DebugAudit.Mark("model.reference", model.Manifest.Reference)
            Call DebugAudit.Mark("model.views", String.Join(",", model.Options.Pooling.Views))

            ' ---- 保存 / 读回 ----
            Dim temp As String = Path.Combine(Path.GetTempPath(), $"vcell-model-audit-{Guid.NewGuid():N}.zip")

            clock.Restart()

            Using stream As Stream = File.Create(temp)
                model.Save(stream)
            End Using

            clock.Stop()
            Call DebugAudit.Mark("model.save_ms", clock.ElapsedMilliseconds)

            Dim reloaded As VirtualCellModel

            clock.Restart()

            Using stream As Stream = File.OpenRead(temp)
                reloaded = VirtualCellModel.Load(stream)
            End Using

            clock.Stop()
            Call DebugAudit.Mark("model.load_ms", clock.ElapsedMilliseconds)
            Call DebugAudit.Mark("model.package_mb", New FileInfo(temp).Length / 1024.0 / 1024.0)

            Call File.Delete(temp)

            Call DebugAudit.AreEqual(model.GeneCount, reloaded.GeneCount, "the reloaded model keeps the gene axis")
            Call DebugAudit.AreEqual(model.Controls.RowDimension, reloaded.Controls.RowDimension, "the reloaded model keeps the control rows")
            Call DebugAudit.AreEqual(model.Controls.ColumnDimension, reloaded.Controls.ColumnDimension, "the reloaded model keeps the control columns")
            Call DebugAudit.AreEqual(model.Controls.NonZeros, reloaded.Controls.NonZeros, "the reloaded model keeps the non-zero count")
            Call DebugAudit.AreEqual(String.Join(",", model.Perturbations), String.Join(",", reloaded.Perturbations),
                                     "the reloaded model keeps the perturbation axis")

            ' 读回的对象上缓存必须仍然可用（惰性构建）
            DebugAudit.Test(reloaded.Engine IsNot Nothing, "the reloaded model can lazily build its synthesis engine")
            DebugAudit.Test(reloaded.Index.Count = reloaded.GeneCount, "the reloaded model can lazily build its gene index")

            ' ---- 装配契约 ----
            Call DebugAudit.AreEqual(model.Manifest.GroupField, reloaded.Manifest.GroupField,
                                     "the group field survives the round trip")
            Call DebugAudit.AreEqual(model.Manifest.Reference, reloaded.Manifest.Reference,
                                     "the reference selection survives the round trip")
            Call DebugAudit.AreEqual(String.Join(" && ", model.Manifest.Filter),
                                     String.Join(" && ", reloaded.Manifest.Filter),
                                     "the cell filter survives the round trip")
            Call DebugAudit.AreEqual(model.Bundle.Catalog.PrimaryView, reloaded.Bundle.Catalog.PrimaryView,
                                     "the primary view survives the round trip")
            Call DebugAudit.AreEqual(model.ResponseView, reloaded.ResponseView,
                                     "the response view survives the round trip")
            Call DebugAudit.AreEqual(String.Join(",", model.Options.Pooling.Views),
                                     String.Join(",", reloaded.Options.Pooling.Views),
                                     "the pooling views follow the assembled views")

            ' ---- 元数据全列往返 ----
            Call CheckMetadataRoundTrip(model, reloaded)

            ' ---- 旧包必须报错 ----
            Call CheckLegacyRejected()
        Catch ex As Exception
            Call DebugAudit.Mark("model.crash", ex.ToString())
            DebugAudit.Test(False, $"the model audit should not throw: {ex.Message}")
        Finally
            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")
        End Try

        Return DebugAudit.FailureCount
    End Function

    ''' <summary>元数据列与取值必须逐条往返（v1 的"只写五列"就是在这里暴露的）。</summary>
    Private Sub CheckMetadataRoundTrip(model As VirtualCellModel, reloaded As VirtualCellModel)
        Dim columns As String() = model.Metadata.Columns
        Dim restored As String() = reloaded.Metadata.Columns

        Call DebugAudit.Mark("model.metadata_columns", String.Join(",", columns))
        Call DebugAudit.AreEqual(String.Join(",", columns), String.Join(",", restored),
                                 "every metadata column survives the round trip")

        Dim mismatched As Integer = 0

        For Each barcode As String In model.Cells
            For Each column As String In columns
                Dim left As String = If(CellMetadata.ValueOf(model.Metadata.Find(barcode), column), "")
                Dim right As String = If(CellMetadata.ValueOf(reloaded.Metadata.Find(barcode), column), "")

                If Not String.Equals(left, right, StringComparison.Ordinal) Then
                    mismatched += 1

                    If mismatched < 5 Then
                        Call DebugAudit.Mark($"model.metadata_mismatch[{barcode}.{column}]", $"{left} != {right}")
                    End If
                End If
            Next
        Next

        Call DebugAudit.AreEqual(0, mismatched, "every metadata value survives the round trip")

        ' 选择器在还原出来的元数据上必须给出同样的细胞集合
        Dim probe As Selection = Selection.Parse("donor==D1")

        Call DebugAudit.AreEqual(model.Metadata.BarcodesWhere(probe).Length,
                                 reloaded.Metadata.BarcodesWhere(probe).Length,
                                 "a selector selects the same cells on the reloaded metadata")
    End Sub

    ''' <summary>v1 包必须被明确拒绝（列出"重建模型"的提示）。</summary>
    Private Sub CheckLegacyRejected()
        Using buffer As New MemoryStream()
            Using zip As New ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen:=True)
                Dim entry As ZipArchiveEntry = zip.CreateEntry("manifest.tsv")

                Using writer As New StreamWriter(entry.Open(), Encoding.UTF8)
                    Call writer.WriteLine("version=1")
                    Call writer.WriteLine("normal=stage=NA")
                End Using
            End Using

            buffer.Position = 0

            Dim rejected As Boolean = False
            Dim hint As String = ""

            Try
                Dim ignored As VirtualCellModel = VirtualCellModel.Load(buffer)
            Catch ex As InvalidDataException
                rejected = True
                hint = ex.Message
            End Try

            DebugAudit.Test(rejected, "a v1 package is rejected instead of being silently misinterpreted")
            Call DebugAudit.Mark("model.v1_message", hint)
            DebugAudit.Test(hint.IndexOf("rebuild", StringComparison.OrdinalIgnoreCase) >= 0,
                            "the v1 rejection explains that the model must be rebuilt")
        End Using
    End Sub

    ''' <summary>为任意细胞轴造一份"列名中立、含未知列"的元数据。</summary>
    Private Function SyntheticMetadata(cells As String()) As CellMetadata
        Dim rows As New List(Of SampleInfo)

        For i As Integer = 0 To cells.Length - 1
            Call rows.Add(New SampleInfo With {
                .ID = cells(i),
                .sample_name = cells(i),
                .sample_info = "synthetic",
                .metadata = New Dictionary(Of String, String) From {
                    {"donor", If(i Mod 2 = 0, "D1", "D2")},
                    {"kind", If(i Mod 3 = 0, "normal", "treated")},
                    {"batch", CStr(1 + i Mod 4)},
                    {"note", If(i Mod 5 = 0, "kept, quoted", "")}
                }
            })
        Next

        Return New CellMetadata(rows)
    End Function

End Module
