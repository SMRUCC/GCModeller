
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel

Namespace Algorithms

    Public Enum ProteinOptimizerAlgorithm

        ''' <summary>
        ''' nsga-ii
        ''' </summary>
        <EnumNames("nsga2", "nsga-ii", "ga")> NSGA2
        <EnumNames("moead", "moea/d")> MOEAD
        <EnumNames("spea2")> SPEA2
        <EnumNames("smsemoa", "sms-emoa")> SMSEMOA
        <EnumNames("eda")> EDA
        <EnumNames("parego")> PAREGO
        <EnumNames("qehvi")> QEHVI
        <EnumNames("active", "active_learning", "surrogate")> ACTIVE
        <EnumNames("sa", "annealing")> SA
        <EnumNames("tabu")> TABU
        <EnumNames("beam")> BEAM
        <EnumNames("ssm", "greedy")> SSM
    End Enum
End Namespace