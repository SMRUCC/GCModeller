Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Report
Imports Microsoft.VisualBasic.MIME.Office.WordDocument
Imports SMRUCC.genomics.Analysis.DockingReporting.Workflow

Namespace Reporting

    ''' <summary>Build a Word report using the sciBASIC# Block/WordRender framework.</summary>
    Public Module DockingReportBuilder

        Public Function BuildReportBlocks(ctx As DockingReportContext) As Block()
            Dim blocks As New List(Of Block)

            Call blocks.Add(New Block With {
                .type = "heading",
                .level = 1,
                .content = If(String.IsNullOrWhiteSpace(ctx.Title), "Structure Prediction and Molecular Docking Report", ctx.Title)
            })
            Call blocks.Add(New Block With {
                .type = "paragraph",
                .content = "本报告汇总蛋白优化候选序列的三维结构预测、底物 3D 结构生成、MiniDock 分子对接以及可视化结果。所有结构/对接数值均为计算预测，需结合实验验证。"
            })

            ' run summary
            Call blocks.Add(heading("1. 运行概况", 2))
            Dim infoRows As New List(Of String())
            Call addRow(infoRows, "蛋白名称", ctx.ProteinName)
            Call addRow(infoRows, "突变体", ctx.Mutations)
            Call addRow(infoRows, "底物名称", ctx.SubstrateName)
            Call addRow(infoRows, "底物 SMILES", ctx.SubstrateSmiles)
            If Not Double.IsNaN(ctx.LogKcat) Then Call addRow(infoRows, "预测 log10 kcat", fmt(ctx.LogKcat))
            If Not Double.IsNaN(ctx.LogKm) Then Call addRow(infoRows, "预测 log10 Km", fmt(ctx.LogKm))
            If Not Double.IsNaN(ctx.LogActivity) Then Call addRow(infoRows, "预测 log10 activity", fmt(ctx.LogActivity))
            Call blocks.Add(tableBlock(New String() {"项目", "值"}, infoRows))

            ' structure
            Call blocks.Add(heading("2. 蛋白结构与底物 3D 结构", 2))
            Dim structRows As New List(Of String())
            Call addRow(structRows, "预测蛋白 PDB", ctx.ReceptorPdb)
            Call addRow(structRows, "序列长度", ctx.SequenceLength.ToString())
            Call addRow(structRows, "预测结构原子数", ctx.ProteinAtoms.ToString())
            Call addRow(structRows, "折叠能量（模型内部）", fmt(ctx.StructureEnergy))
            Call addRow(structRows, "折叠耗时（秒）", fmt(ctx.FoldingSeconds))
            Call addRow(structRows, "折叠迭代次数 / 种子", $"{ctx.FoldingIterations} / {ctx.FoldingSeed}")
            Call addRow(structRows, "底物配体 PDB", ctx.LigandPdb)
            Call blocks.Add(tableBlock(New String() {"项目", "值"}, structRows))
            Dim modeToken As String = If(ctx.StructureMode, "").Trim().ToLowerInvariant()
            Dim modeName As String
            Dim modeDetail As String

            Select Case modeToken
                Case "cartoon"
                    modeName = "三维卡通（Cartoon）带状模型"
                    modeDetail = "采用螺旋柱/折叠箭头/卷曲带的卡通 representation"
                Case "surface", "gaussian"
                    modeName = "三维高斯表面模型"
                    modeDetail = "基于 N/CA/C/O/CB 原子密度的三维高斯等值面渲染"
                Case "wireframe"
                    modeName = "三维线框（Wireframe）模型"
                    modeDetail = "按元素着色的原子键线框渲染"
                Case "ball_and_stick", "ball-and-stick"
                    modeName = "三维球棍（Ball & Stick）模型"
                    modeDetail = "主链重原子球棍渲染"
                Case "ca_trace"
                    modeName = "Cα 迹线（Ca trace）模型"
                    modeDetail = "各链 C-alpha 迹线渲染"
                Case "cpk"
                    modeName = "空间填充（CPK）模型"
                    modeDetail = "范德华半径球体空间填充渲染"
                Case Else
                    modeName = "三维带状（Ribbon）模型"
                    modeDetail = "沿 C-alpha 平滑曲线构建的 ribbon 模型（按螺旋/折叠/卷曲着色）"
            End Select

            Call blocks.Add(New Block With {
                .type = "paragraph",
                .content = $"说明：当前蛋白可视化采用{modeDetail}，ProteinStructurePredictor 输出为粗粒度主链重建模型，不含完整侧链、氢原子、水和辅因子，不代表实验解析结构。"
            })
            Call addImage(blocks, ctx.ProteinFigure, $"图 1 优化后蛋白结构的{modeName}图")
            Call addImage(blocks, ctx.Ligand2dFigure, "图 2 底物分子的 2D 结构式")
            Call addImage(blocks, ctx.Ligand3dFigure, "图 3 底物分子的 3D 构象示意图")

            ' docking
            Call blocks.Add(heading("3. 分子对接结果", 2))
            Dim dockRows As New List(Of String())
            Call addRow(dockRows, "受体 PDB", ctx.ReceptorPdb)
            Call addRow(dockRows, "配体 PDB（带 SMILES 拓扑）", ctx.LigandPdb)
            Call addRow(dockRows, "受体-配体复合物 PDB", ctx.ComplexPdb)
            Call addRow(dockRows, "搜索盒中心 / 半边长", $"{ctx.BoxCenter} / {fmt(ctx.BoxHalf)} Å")
            Call addRow(dockRows, "exhaustiveness / steps / modes", $"{ctx.DockingExhaustiveness} / {ctx.DockingSteps} / {ctx.DockingModes}")
            Call addRow(dockRows, "随机种子", ctx.DockingSeed.ToString())
            Call addRow(dockRows, "pose 数量", ctx.PoseCount.ToString())
            Call addRow(dockRows, "top pose Vina score (kcal/mol)", fmt(ctx.TopVinaScore))
            If ctx.Mmgbsa Then Call addRow(dockRows, "top pose MM-GBSA ΔG (kcal/mol)", fmt(ctx.TopDeltaG))
            Call blocks.Add(tableBlock(New String() {"项目", "值"}, dockRows))
            If ctx.PoseRows IsNot Nothing AndAlso ctx.PoseRows.Length > 0 Then
                Call blocks.Add(heading("3.1 对接构象表", 3))
                Call blocks.Add(tableBlock(New String() {"rank", "vina_score", "num_torsions", "mmgbsa_delta_g"}, ctx.PoseRows))
            Else
                Call blocks.Add(paragraph("对接 pose 表为空。"))
            End If
            Call addImage(blocks, ctx.ScoreFigure, "图 4 对接构象打分分布")
            Call addImage(blocks, ctx.ComplexFigure, $"图 5 受体-配体对接复合物{modeName}总览")
            Call addImage(blocks, ctx.PocketFigure, $"图 6 结合口袋局部{modeName}放大图")

            ' interactions
            Call blocks.Add(heading("4. 配体-残基接触与相互作用", 2))
            If ctx.ContactRows IsNot Nothing AndAlso ctx.ContactRows.Length > 0 Then
                Call blocks.Add(paragraph("按距离阈值计算得到的接触对（接触类型为基于元素/距离的简单分类，仅作示意）："))
                Call blocks.Add(tableBlock(New String() {"配体原子", "链", "残基", "受体原子", "距离(Å)", "作用类型"}, ctx.ContactRows))
            Else
                Call blocks.Add(paragraph("未检出阈值范围内的受体-配体接触。"))
            End If
            Call addImage(blocks, ctx.InteractionFigure, "图 7 配体-残基接触示意图")

            ' files and limitations
            Call blocks.Add(heading("5. 输出文件与方法限制", 2))
            Dim fileRows As New List(Of String())
            Call addRow(fileRows, "docking_poses.csv", ctx.PosesCsv)
            Call addRow(fileRows, "docking_report.json", ctx.DockingJson)
            Call addRow(fileRows, "pose_top.pdb", ctx.PosePdb)
            Call addRow(fileRows, "complex_top.pdb", ctx.ComplexPdb)
            Call addRow(fileRows, "contacts.csv", ctx.ContactsCsv)
            Call blocks.Add(tableBlock(New String() {"文件", "路径"}, fileRows))
            Call blocks.Add(New Block With {
                .type = "list",
                .ordered = True,
                .items = New String() {
                    "蛋白结构为基于单一序列的简化物理先验预测模型，仅含主链与 β 碳原子，缺少完整侧链和水环境，对接结果用于趋势参考。",
                    "MiniDock 使用刚性受体、柔性小分子扭转搜索和 Vina 风格经验打分；对接分值不是严格的结合自由能。",
                    "MM-GBSA 为简化单点重打分模型，不含熵项与分子动力学采样；预测受体不含界面水时 nwat 无法选出水分子。",
                    "所有预测、打分和可视化结果均需通过实验（突变体活性、结合实验或结构生物学）进一步验证。"
                }
            })
            If ctx.Warnings IsNot Nothing AndAlso ctx.Warnings.Count > 0 Then
                Call blocks.Add(heading("6. 告警", 2))
                Call blocks.Add(New Block With {.type = "list", .ordered = True, .items = ctx.Warnings.ToArray()})
            End If

            Return blocks.ToArray()
        End Function

        Public Sub WriteDocx(ctx As DockingReportContext, docxPath As String,
                             Optional title As String = Nothing, Optional author As String = "GCModeller",
                             Optional toc As Boolean = True)
            If String.IsNullOrWhiteSpace(docxPath) Then Throw New ArgumentException("DOCX output path is required")
            Dim dir As String = IO.Path.GetDirectoryName(IO.Path.GetFullPath(docxPath))
            If Not String.IsNullOrWhiteSpace(dir) AndAlso Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)

            Dim blocks As Block() = BuildReportBlocks(ctx)
            Dim theme As ReportTheme = ReportTheme.CreateDefault()
            theme.UseThreeLineTable = True

            Dim docTitle As String = If(String.IsNullOrWhiteSpace(title), ctx.Title, title)
            Dim writer As New WordRender() With {
                .CssTheme = theme,
                .DocumentTitle = docTitle,
                .TableOfContents = toc,
                .TocMaxLevel = 2,
                .Author = If(String.IsNullOrWhiteSpace(author), "GCModeller", author),
                .Title = docTitle,
                .Tags = New String() {"GCModeller", "MiniDock", "ProteinStructurePredictor", "LightKcat"}
            }

            Call writer.Render(blocks)
            Call writer.Save(IO.Path.GetFullPath(docxPath))
        End Sub

        Private Function heading(text As String, level As Integer) As Block
            Return New Block With {.type = "heading", .level = level, .content = text}
        End Function

        Private Function paragraph(text As String) As Block
            Return New Block With {.type = "paragraph", .content = text}
        End Function

        Private Function tableBlock(headers As String(), rows As IEnumerable(Of String())) As Block
            Return New Block With {
                .type = "table",
                .headers = headers,
                .alignments = headers.Select(Function(h, i) If(i = 0, "left", "right")).ToArray(),
                .rows = rows.ToArray()
            }
        End Function

        Private Sub addImage(blocks As List(Of Block), path As String, caption As String)
            If String.IsNullOrWhiteSpace(path) OrElse Not File.Exists(path) Then
                Call blocks.Add(paragraph($"[图缺失] {caption}"))
                Return
            End If

            Call blocks.Add(New Block With {
                .type = "image",
                .url = IO.Path.GetFullPath(path),
                .alt = caption
            })
        End Sub

        Private Sub addRow(rows As List(Of String()), key As String, value As String)
            Call rows.Add(New String() {If(key, ""), If(value, "")})
        End Sub

        Private Function fmt(value As Double) As String
            If Double.IsNaN(value) Then Return "NA"
            If Double.IsPositiveInfinity(value) Then Return "∞"
            If Double.IsNegativeInfinity(value) Then Return "-∞"
            Return value.ToString("G5", CultureInfo.InvariantCulture)
        End Function

    End Module

End Namespace
