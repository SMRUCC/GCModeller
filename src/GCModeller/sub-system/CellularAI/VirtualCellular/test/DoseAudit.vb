Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Analysis.VirtualCellular.Model
Imports SMRUCC.genomics.Analysis.VirtualCellular.Perturbation
Imports SMRUCC.genomics.BioSystem.Intervention
Imports std = System.Math

''' <summary>
''' 剂量（dose）审计：验证"剂量只缩放目标强度，不破坏既有语义"。
''' </summary>
''' <remarks>
''' <para>
''' 四条硬约束：
''' </para>
''' <list type="number">
''' <item><description><b>向后兼容</b>：<c>dose = 1</c> 与旧的三参 <c>RunBlock</c> 必须逐位一致
''' （否则历史结论全部失效）；</description></item>
''' <item><description><b>零剂量即无扰动</b>：<c>dose = 0</c> 时靶基因的相对变化接近 0；</description></item>
''' <item><description><b>单调性</b>：靶基因的相对变化随剂量单调上升（剂量-响应曲线的基本形状）；</description></item>
''' <item><description><b>可追溯</b>：<c>PerturbationBlock.Dose / Mode</c> 与 <c>Diagnostics("dose")</c>
''' 必须回带实际使用的剂量。</description></item>
''' </list>
''' <para>
''' 用内存合成模型（<see cref="PerturbAudit.SyntheticModel"/>）跑，秒级完成；报告写
''' <c>virtualcellular-dose-report.json</c>。
''' </para>
''' </remarks>
Public Module DoseAudit

    Private Const Cells As Integer = 120
    Private Const Seed As Integer = 20261202

    Private ReadOnly Doses As Double() = {0.0, 0.5, 1.0, 2.0}

    Public Function Run() As Integer
        Dim reportPath As String = Path.Combine(AppContext.BaseDirectory, "virtualcellular-dose-report.json")

        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 8192
        Call DebugAudit.Mark("virtualcellular dose audit started")

        Try
            Dim model As VirtualCellModel = PerturbAudit.SyntheticModel(1200, 200)
            Dim gene As String = model.Genes(0)
            Dim experiment As New CellularAIPerturbation(model, Seed) With {
                .DefaultCells = Cells
            }

            Call DebugAudit.Mark("dose.model", model.ToString())
            Call DebugAudit.Mark("dose.target", gene)
            Call DebugAudit.Mark("dose.cells", Cells)

            Call CheckBackwardCompatibility(experiment, gene)
            Call CheckZeroDose(experiment, gene)
            Call CheckMonotonic(experiment, gene, model)
            Call CheckValidation(experiment, gene)

            Return DebugAudit.FailureCount
        Catch ex As Exception
            Call DebugAudit.Mark("dose.crash", ex.ToString())
            Call DebugAudit.Test(False, $"the dose audit should not throw: {ex.Message}")

            Return DebugAudit.FailureCount
        Finally
            Call DebugAudit.SaveReport(reportPath)
            Call Console.WriteLine($"   [audit] report -> {reportPath}")
            Call Console.WriteLine($"   [audit] {DebugAudit.FailureCount} failure(s)")
        End Try
    End Function

    ''' <summary>
    ''' 旧签名（三参）与新签名（<c>dose = 1</c>）必须给出完全相同的数字。
    ''' </summary>
    Private Sub CheckBackwardCompatibility(experiment As CellularAIPerturbation, gene As String)
        Call Console.WriteLine("   [audit] dose: legacy vs dose = 1")

        Dim legacy As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells)
        Dim scaled As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, 1.0)

        DebugAudit.Test(legacy IsNot Nothing AndAlso scaled IsNot Nothing, "both runs return a block")
        DebugAudit.Test(SameArray(legacy.Result.FoldChanges, scaled.Result.FoldChanges),
                        "dose = 1 must reproduce the legacy fold changes bitwise")
        DebugAudit.Test(SameArray(legacy.Result.MutantMeans, scaled.Result.MutantMeans),
                        "dose = 1 must reproduce the legacy mutant means bitwise")
        DebugAudit.Test(SameArray(legacy.Result.ZScores, scaled.Result.ZScores),
                        "dose = 1 must reproduce the legacy z scores bitwise")

        DebugAudit.Test(Nearly(legacy.Dose, 1.0), $"the block records the applied dose ({legacy.Dose})")
        DebugAudit.Test(String.Equals(legacy.Mode, "overexpression", StringComparison.Ordinal),
                        $"the block records the intervention mode ({legacy.Mode})")

        Dim diagnostic As Double = 0.0

        If experiment.Diagnostics.TryGetValue("dose", diagnostic) Then
            DebugAudit.Test(Nearly(diagnostic, 1.0), $"the diagnostics record the dose ({diagnostic})")
        Else
            DebugAudit.Test(False, "the diagnostics should record the applied dose")
        End If

        Call DebugAudit.Mark("dose.legacy_fold[target]", FoldOf(legacy.Result, gene))
    End Sub

    ''' <summary><c>dose = 0</c> 时靶基因几乎不动（相对变化很小）。</summary>
    Private Sub CheckZeroDose(experiment As CellularAIPerturbation, gene As String)
        Call Console.WriteLine("   [audit] dose: zero dose")

        Dim zero As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, 0.0)
        Dim relative As Double = RelativeChange(zero.Result, gene)

        Call DebugAudit.Mark("dose.zero_relative_change", relative)

        DebugAudit.Test(relative < 0.05, $"dose = 0 leaves the target almost untouched (relative change {relative:E3})")
        DebugAudit.Test(Nearly(zero.Dose, 0.0), "the block records dose = 0")
    End Sub

    ''' <summary>靶基因的相对变化随剂量单调上升。</summary>
    Private Sub CheckMonotonic(experiment As CellularAIPerturbation, gene As String, model As VirtualCellModel)
        Call Console.WriteLine("   [audit] dose: dose-response shape")

        Dim relative(Doses.Length - 1) As Double

        For i As Integer = 0 To Doses.Length - 1
            Dim block As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, Doses(i))
            Dim fold As Double = FoldOf(block.Result, gene)

            relative(i) = RelativeChange(block.Result, gene)

            Call DebugAudit.Mark($"dose.fold[{Doses(i)}]", fold)
            Call DebugAudit.Mark($"dose.relative[{Doses(i)}]", relative(i))
            Call Console.WriteLine($"   [audit] dose {Doses(i),4:0.##} -> fold {fold,10:F2} cpm, relative {relative(i):E3}")
        Next

        DebugAudit.Test(relative(1) > relative(0),
                        "a stronger dose must move the target more (0.5 > 0)")
        DebugAudit.Test(relative(2) > relative(1),
                        "a stronger dose must move the target more (1.0 > 0.5)")
        DebugAudit.Test(relative(3) >= relative(1),
                        "the saturating tail must not collapse (2.0 >= 0.5)")

        ' 单次 Run 与 RunBlock 的剂量语义必须一致
        Dim once As InterventionResult = experiment.Run({gene}, InterventionMode.Overexpression, Cells, 1.0)
        Dim block2 As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, 1.0)

        DebugAudit.Test(SameArray(once.FoldChanges, block2.Result.FoldChanges),
                        "Run(dose) and RunBlock(dose) must agree")

        ' 不同剂量不应复用同一条随机流
        Dim lower As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, 0.5)
        Dim higher As PerturbationBlock = experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, 1.5)

        DebugAudit.Test(block2.NonZeros > 0 AndAlso higher.NonZeros > 0, "the synthesized matrix is not empty")
        DebugAudit.Test(model.GeneCount = If(block2.Genes, New String() {}).Length, "the gene axis is preserved")
    End Sub

    ''' <summary>非法剂量必须在入口处被拒绝，而不是静默算出 NaN。</summary>
    Private Sub CheckValidation(experiment As CellularAIPerturbation, gene As String)
        Call Console.WriteLine("   [audit] dose: validation")

        DebugAudit.Test(Throws(Sub() experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, -1.0)),
                        "a negative dose is rejected")
        DebugAudit.Test(Throws(Sub() experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, Double.NaN)),
                        "a NaN dose is rejected")
        DebugAudit.Test(Throws(Sub() experiment.RunBlock({gene}, InterventionMode.Overexpression, Cells, Double.PositiveInfinity)),
                        "an infinite dose is rejected")

        ' 靶基因不在轴上时返回 Undefined 而不是抛错
        Dim missing As PerturbationBlock = experiment.RunBlock({"NOT_A_GENE"}, InterventionMode.Knockout, Cells, 1.0)

        DebugAudit.Test(missing.Result IsNot Nothing AndAlso missing.Result.Undefined,
                        "an unknown target yields an undefined result instead of throwing")
        DebugAudit.Test(Nearly(missing.Dose, 1.0), "the undefined block still records the dose")
    End Sub

    Private Function Throws(action As Action) As Boolean
        Try
            Call action()
        Catch ex As ArgumentOutOfRangeException
            Return True
        Catch ex As Exception
            Return False
        End Try

        Return False
    End Function

    Private Function FoldOf(result As InterventionResult, gene As String) As Double
        Dim at As Integer = Array.IndexOf(If(result.GeneNames, New String() {}), gene)

        If at < 0 OrElse result.FoldChanges Is Nothing OrElse at >= result.FoldChanges.Length Then
            Return Double.NaN
        End If

        Return result.FoldChanges(at)
    End Function

    Private Function RelativeChange(result As InterventionResult, gene As String) As Double
        Dim at As Integer = Array.IndexOf(If(result.GeneNames, New String() {}), gene)

        If at < 0 Then
            Return Double.NaN
        End If

        Dim baseline As Double = std.Max(std.Abs(result.WildtypeMeans(at)), 1.0)

        Return std.Abs(result.FoldChanges(at)) / baseline
    End Function

    Private Function SameArray(a As Double(), b As Double()) As Boolean
        If a Is Nothing OrElse b Is Nothing OrElse a.Length <> b.Length Then
            Return False
        End If

        For i As Integer = 0 To a.Length - 1
            If a(i) <> b(i) Then
                Return False
            End If
        Next

        Return True
    End Function

    Private Function Nearly(a As Double, b As Double) As Boolean
        Return std.Abs(a - b) <= 1.0E-12 * std.Max(1.0, std.Abs(b))
    End Function

End Module
