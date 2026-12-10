Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.MachineLearning.Features
Imports SMRUCC.genomics.Analysis.CataPro.Features
Imports SMRUCC.genomics.Analysis.CataPro.Models.Official
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms

Namespace ProteinOptimizer.Test

    Module Program

        Private Const Models As String = "C:\Users\Administrator\Downloads\CataPro-master\models"
        Private Const WildType As String = "MTESPTTHHGAAPPDSVATPV"

        Public Sub Main(args As String())
            Environment.ExitCode = run(args)
        End Sub

        Private Function run(args As String()) As Integer
            Call DebugAudit.Reset()
            Call DebugAudit.Mark("ProteinOptimizer test started")

            Call testChromosome()
            Call testWhitelist()
            Call testEndToEnd()
            Call testGenericAlgorithms()
            Call testStepwise()

            Dim report As String = Path.Combine(AppContext.BaseDirectory, "report")
            Call Directory.CreateDirectory(report)
            Call DebugAudit.SaveReport(Path.Combine(report, "debug-audit.json"))

            Call Console.WriteLine($"DebugAudit failures={DebugAudit.FailureCount}")

            Return DebugAudit.FailureCount
        End Function

        Private Sub testChromosome()
            Dim policy As New MutationPolicy(MutationSiteWhitelist.All(WildType.Length), 1, 3, 1.0)
            Dim wild As New ProteinChromosome(WildType, WildType, policy, 0.15)
            Dim rnd As New Random(42)
            Dim children As New List(Of ProteinChromosome)

            For i As Integer = 1 To 30
                Dim child As ProteinChromosome = wild.Mutate(policy, rnd)

                Call DebugAudit.Test(child.Sequence.Length = wild.Sequence.Length, "突变体长度保持不变")
                Call DebugAudit.Test(child.Identity = child.Sequence, "Identity 等于子代序列")
                Call DebugAudit.Test(child.Mutations.Length >= 1 AndAlso child.Mutations.Length <= 3,
                                     "突变数位于 [1,3]")
                Call DebugAudit.Test(child.Mutations.All(Function(m) m.Position >= 1 AndAlso m.Position <= WildType.Length),
                                     "突变位点位于序列范围")
                Call children.Add(child)
            Next

            Call DebugAudit.Test(wild.Sequence = WildType, "父代序列不可变")

            If children.Count >= 2 Then
                Dim crossed As ProteinChromosome() = children(0) _
                    .Crossover(children(1), policy, rnd) _
                    .ToArray()

                Call DebugAudit.Test(crossed.Length = 2, "等长交叉返回两个子代")

                For Each child As ProteinChromosome In crossed
                    Call DebugAudit.Test(child.Sequence.Length = WildType.Length, "交叉子代长度保持不变")
                    Call DebugAudit.Test(child.Identity = child.Sequence, "交叉子代 Identity 正确")
                Next
            End If
        End Sub

        Private Sub testWhitelist()
            Dim mask(WildType.Length - 1) As Boolean
            mask(5) = True

            Dim restricted As MutationSiteWhitelist = MutationSiteWhitelist.Build(WildType.Length, Nothing, mask)
            Dim policy As New MutationPolicy(restricted, 1, 3, 1.0)
            Dim wild As New ProteinChromosome(WildType, WildType, policy, 0.15)
            Dim rnd As New Random(7)

            For i As Integer = 1 To 10
                Dim child As ProteinChromosome = wild.Mutate(policy, rnd)

                Call DebugAudit.Test(child.Mutations.All(Function(m) m.Position = 6), "用户掩码限制突变位点")
            Next

            Dim longMask As MutationSiteWhitelist = MutationSiteWhitelist.Build(1200)

            Call DebugAudit.Test(longMask.IsAllowed(100), ">1000 时前 500 位允许")
            Call DebugAudit.Test(longMask.IsAllowed(1100), ">1000 时后 500 位允许")
            Call DebugAudit.Test(Not longMask.IsAllowed(600), ">1000 时中间窗口禁止")
        End Sub

        Private Sub testEndToEnd()
            Dim enzyme As New ProteinGridEnzymeProvider()
            Dim substrate As New HashedSmilesSubstrateProvider()
            Dim official As OfficialModelSet = OfficialModelSet.Load(Models)
            Dim scorer As New CataProScorer(enzyme, substrate, official, "CCO")

            Dim options As New ProteinOptimizerOptions With {
                .PopulationSize = 4,
                .Generations = 3,
                .MaxEvaluations = 30,
                .StagnationGenerations = 3,
                .CacheSize = 1000,
                .MinMutations = 1,
                .MaxMutations = 2,
                .Seed = 42
            }

            Dim engine As New ProteinOptimizerEngine(WildType, options, scorer)
            Dim result As ProteinOptimizationResult = engine.Run()

            Call Console.WriteLine($"front={result.ParetoFront.Count}, generations={result.Generations}, " &
                                  $"unique={result.UniqueEvaluations}, total={result.TotalEvaluations}, " &
                                  $"cache_hits={result.CacheHits}, elapsed={result.Elapsed:F2}s")

            Call DebugAudit.Test(result.ParetoFront.Count > 0, "Pareto 前沿非空")
            Call DebugAudit.Test(result.History.Count > 0, "进化历史非空")
            Call DebugAudit.Test(result.BestByActivity IsNot Nothing, "存在 kcat/Km 最优方案")
            Call DebugAudit.Test(result.CacheHits > 0, "目标缓存命中")
            Call DebugAudit.Test(result.ParetoFront.All(Function(v) v.MutationCount <= 2),
                                 "前沿方案突变数不超过上限")

            If result.BestByActivity IsNot Nothing Then
                Dim delta As Double = Math.Abs(result.BestByActivity.LogKcat -
                                               result.BestByActivity.LogKm -
                                               result.BestByActivity.LogActivity)

                Call DebugAudit.Test(delta < 1.0E-9, "logActivity = logKcat - logKm")
            End If

            Call DebugAudit.Test(result.ParetoFront.Any(Function(v) v.LogKcat >= result.WildTypeScore.LogKcat - 1.0E-9),
                                 "前沿中存在 kcat 不劣于野生型的方案")
            Call DebugAudit.Test(result.ParetoFront.Any(Function(v) v.LogKm <= result.WildTypeScore.LogKm + 1.0E-9),
                                 "前沿中存在 Km 不劣于野生型的方案")
        End Sub

        Private Sub testStepwise()
            Dim enzyme As New ProteinGridEnzymeProvider()
            Dim substrate As New HashedSmilesSubstrateProvider()
            Dim official As OfficialModelSet = OfficialModelSet.Load(Models)
            Dim scorer As New CataProScorer(enzyme, substrate, official, "CCO")
            Dim options As New ProteinOptimizerOptions With {
                .PopulationSize = 4,
                .Generations = 4,
                .MaxEvaluations = 20,
                .MaxMutations = 2,
                .Seed = 42
            }
            Dim optimizer As IProteinOptimizer = ProteinOptimizerFactory.Create(
                WildType, options, scorer, ProteinOptimizerFactory.Parse("sa"))

            Dim first As OptimizerHistory = optimizer.Advance(1)
            Dim second As OptimizerHistory = optimizer.Advance(1)

            Call Console.WriteLine($"stepwise: {first.Generation} -> {second.Generation}")

            Call DebugAudit.Test(first IsNot Nothing, "stepwise: first advance")
            Call DebugAudit.Test(second IsNot Nothing, "stepwise: second advance")
            Call DebugAudit.Test(second.Generation > first.Generation, "stepwise: generation increments")
        End Sub

        Private Sub testGenericAlgorithms()
            Dim enzyme As New ProteinGridEnzymeProvider()
            Dim substrate As New HashedSmilesSubstrateProvider()
            Dim official As OfficialModelSet = OfficialModelSet.Load(Models)
            Dim algorithms As String() = {
                "moead", "spea2", "smsemoa", "eda", "parego", "qehvi",
                "active", "sa", "tabu", "beam", "ssm"
            }

            For Each name As String In algorithms
                Dim scorer As New CataProScorer(enzyme, substrate, official, "CCO")
                Dim options As New ProteinOptimizerOptions With {
                    .PopulationSize = 4,
                    .Generations = 1,
                    .MaxEvaluations = 20,
                    .StagnationGenerations = 2,
                    .MaxMutations = 2,
                    .Seed = 42
                }
                Dim optimizer As IProteinOptimizer = ProteinOptimizerFactory.Create(
                    WildType, options, scorer, ProteinOptimizerFactory.Parse(name))
                Dim result As ProteinOptimizationResult = optimizer.Run()

                Call Console.WriteLine($"{name}: front={result.ParetoFront.Count}, " &
                                      $"unique={result.UniqueEvaluations}, cache={result.CacheHits}")
                Call DebugAudit.Test(result.ParetoFront.Count > 0, $"{name}: front not empty")
                Call DebugAudit.Test(result.ParetoFront.All(Function(v) v.MutationCount <= 2),
                                     $"{name}: mutation limit")
            Next
        End Sub

    End Module

End Namespace
