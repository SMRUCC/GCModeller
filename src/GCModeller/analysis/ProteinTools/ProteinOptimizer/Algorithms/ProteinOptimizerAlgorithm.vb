
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel

Namespace Algorithms

    ''' <summary>
    ''' The optimization algorithms supported by the protein sequence optimizer.
    ''' </summary>
    Public Enum ProteinOptimizerAlgorithm

        ''' <summary>
        ''' NSGA-II multi-objective genetic algorithm.
        ''' </summary>
        <EnumNames("nsga2", "nsga-ii", "ga")> NSGA2
        ''' <summary>
        ''' MOEA/D decomposition-based multi-objective evolutionary algorithm.
        ''' </summary>
        <EnumNames("moead", "moea/d")> MOEAD
        ''' <summary>
        ''' SPEA2 strength Pareto evolutionary algorithm.
        ''' </summary>
        <EnumNames("spea2")> SPEA2
        ''' <summary>
        ''' SMS-EMOA hypervolume-based multi-objective evolutionary algorithm.
        ''' </summary>
        <EnumNames("smsemoa", "sms-emoa")> SMSEMOA
        ''' <summary>
        ''' Estimation of distribution algorithm.
        ''' </summary>
        <EnumNames("eda")> EDA
        ''' <summary>
        ''' ParEGO Bayesian multi-objective optimization.
        ''' </summary>
        <EnumNames("parego")> PAREGO
        ''' <summary>
        ''' Expected hypervolume improvement Bayesian optimization.
        ''' </summary>
        <EnumNames("qehvi")> QEHVI
        ''' <summary>
        ''' Bayesian active learning optimization.
        ''' </summary>
        <EnumNames("active", "active_learning", "surrogate")> ACTIVE
        ''' <summary>
        ''' Simulated annealing.
        ''' </summary>
        <EnumNames("sa", "annealing")> SA
        ''' <summary>
        ''' Tabu search.
        ''' </summary>
        <EnumNames("tabu")> TABU
        ''' <summary>
        ''' Beam search.
        ''' </summary>
        <EnumNames("beam")> BEAM
        ''' <summary>
        ''' Greedy stepwise search.
        ''' </summary>
        <EnumNames("ssm", "greedy")> SSM
    End Enum
End Namespace
