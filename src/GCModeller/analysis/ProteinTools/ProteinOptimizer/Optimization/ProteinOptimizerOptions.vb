' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\ProteinOptimizerOptions.vb
' /********************************************************************************/

Namespace Optimization

    ''' <summary>
    ''' The runtime parameters of the protein sequence optimizer.
    ''' </summary>
    Public Class ProteinOptimizerOptions

        ''' <summary>
        ''' Population size (6 to 16 is recommended); defaults to 8.
        ''' </summary>
        Public Property PopulationSize As Integer = 8

        ''' <summary>
        ''' Maximum number of evolution generations; defaults to 5.
        ''' </summary>
        public Property Generations As Integer = 5

        ''' <summary>
        ''' Maximum number of unique CataPro evaluations before stopping; defaults to 200.
        ''' </summary>
        Public Property MaxEvaluations As Integer = 200

        ''' <summary>
        ''' Number of consecutive generations without Pareto front change before stopping; defaults to 3.
        ''' </summary>
        Public Property StagnationGenerations As Integer = 3

        ''' <summary>
        ''' Random seed used for reproducible optimization; defaults to 42.
        ''' </summary>
        Public Property Seed As Integer = 42

        ''' <summary>
        ''' Capacity of the objective vector cache; a value 1.5 to 2 times the expected number of unique evaluations is recommended.
        ''' </summary>
        Public Property CacheSize As Integer = 50000

        ''' <summary>
        ''' Minimum number of mutations per mutated sequence; defaults to 1.
        ''' </summary>
        Public Property MinMutations As Integer = 1
        ''' <summary>
        ''' Maximum number of mutations per mutated sequence; defaults to 3.
        ''' </summary>
        Public Property MaxMutations As Integer = 3

        ''' <summary>
        ''' BLOSUM62 temperature; smaller values produce more conservative substitutions; defaults to 1.0.
        ''' </summary>
        Public Property MutationTemperature As Double = 1.0

        ''' <summary>
        ''' Validates that all optimizer option values are within supported ranges.
        ''' </summary>
        ''' <exception cref="ArgumentException">Thrown when any option value is invalid.</exception>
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
