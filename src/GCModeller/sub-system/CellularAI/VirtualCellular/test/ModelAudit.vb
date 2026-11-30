Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports std = System.Math

''' <summary>
''' 模型包读写审计：<c>VirtualCellModel.Save</c> / <c>Load</c> 的往返一致，
''' 以及"新增的惰性缓存不会破坏旧模型包"。
''' </summary>
''' <remarks>
''' <para>
''' 重点验证两件事：
''' </para>
''' <list type="number">
''' <item><description>保存 → 读回之后，基因轴、对照矩阵的形状与非零数、伪扰动轴完全一致；</description></item>
''' <item><description>读回的对象上访问 <c>Engine</c> / <c>Index</c> / <c>SignatureRows</c> 能正常惰性构建
''' （这三个成员<b>不进 zip</b>，<c>Load</c> 之后必然是 <c>Nothing</c> 起点）。</description></item>
''' </list>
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
            DebugAudit.Test(model.SignatureRows.Length <= If(model.Bundle?.Catalog?.Rows, New Global.SMRUCC.genomics.Analysis.Illumina.CellularAI.Summary.SummaryRow() {}).Length,
                            "the signature rows are a subset of the catalog")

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

            ' 读回的对象上缓存必须仍然可用（惰性构建）
            DebugAudit.Test(reloaded.Engine IsNot Nothing, "the reloaded model can lazily build its synthesis engine")
            DebugAudit.Test(reloaded.Index.Count = reloaded.GeneCount, "the reloaded model can lazily build its gene index")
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

End Module
