' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ProteinOptimizerOptions.vb
' /********************************************************************************/

Namespace Optimization

    ''' <summary>蛋白序列优化器的运行参数。</summary>
    Public Class ProteinOptimizerOptions

        ''' <summary>种群大小（建议 6–16）。</summary>
        Public Property PopulationSize As Integer = 8

        ''' <summary>最大进化代数。</summary>
        public Property Generations As Integer = 5

        ''' <summary>最大唯一 CataPro 评估次数（预算停止）。</summary>
        Public Property MaxEvaluations As Integer = 200

        ''' <summary>连续多少代 Pareto 前沿无变化后停止。</summary>
        Public Property StagnationGenerations As Integer = 3

        Public Property Seed As Integer = 42

        ''' <summary>目标向量缓存容量，建议大于预计唯一评估数的 1.5–2 倍。</summary>
        Public Property CacheSize As Integer = 50000

        Public Property MinMutations As Integer = 1
        Public Property MaxMutations As Integer = 3

        ''' <summary>BLOSUM62 温度；越小越保守。</summary>
        Public Property MutationTemperature As Double = 1.0

        Public Sub Validate()
            If PopulationSize < 2 Then Throw New ArgumentException("种群大小至少为 2", NameOf(PopulationSize))
            If Generations < 1 Then Throw New ArgumentException("进化代数至少为 1", NameOf(Generations))
            If MaxEvaluations < PopulationSize Then
                Throw New ArgumentException("评估预算不能小于初始种群大小", NameOf(MaxEvaluations))
            End If
            If MinMutations < 1 OrElse MaxMutations < MinMutations Then
                Throw New ArgumentException("突变数范围无效", NameOf(MaxMutations))
            End If
            If MutationTemperature <= 0 Then
                Throw New ArgumentException("BLOSUM 温度必须大于 0", NameOf(MutationTemperature))
            End If
            If CacheSize <= 0 Then
                Throw New ArgumentException("目标缓存容量必须大于 0", NameOf(CacheSize))
            End If
        End Sub

    End Class

End Namespace
