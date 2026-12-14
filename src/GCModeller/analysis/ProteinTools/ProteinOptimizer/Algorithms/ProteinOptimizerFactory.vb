' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Algorithms\ProteinAlgorithmOptimizer.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Algorithms

    Public Module ProteinOptimizerFactory

        Public Function Parse(text As String) As ProteinOptimizerAlgorithm
            If String.IsNullOrWhiteSpace(text) Then Return ProteinOptimizerAlgorithm.NSGA2

            Select Case text.Trim().ToLowerInvariant()
                Case "nsga2", "nsga-ii", "ga" : Return ProteinOptimizerAlgorithm.NSGA2
                Case "moead", "moea/d" : Return ProteinOptimizerAlgorithm.MOEAD
                Case "spea2" : Return ProteinOptimizerAlgorithm.SPEA2
                Case "smsemoa", "sms-emoa" : Return ProteinOptimizerAlgorithm.SMSEMOA
                Case "eda" : Return ProteinOptimizerAlgorithm.EDA
                Case "parego" : Return ProteinOptimizerAlgorithm.PAREGO
                Case "qehvi" : Return ProteinOptimizerAlgorithm.QEHVI
                Case "active", "active_learning", "surrogate" : Return ProteinOptimizerAlgorithm.ACTIVE
                Case "sa", "annealing" : Return ProteinOptimizerAlgorithm.SA
                Case "tabu" : Return ProteinOptimizerAlgorithm.TABU
                Case "beam" : Return ProteinOptimizerAlgorithm.BEAM
                Case "ssm", "greedy" : Return ProteinOptimizerAlgorithm.SSM
                Case Else
                    Throw New ArgumentException($"Unknown protein optimizer algorithm: {text}", NameOf(text))
            End Select
        End Function

        Public Function Create(wildType As String, options As ProteinOptimizerOptions, scorer As CataProScorer,
                               algorithm As ProteinOptimizerAlgorithm,
                               Optional uniprotXml As String = Nothing,
                               Optional userMask As Boolean() = Nothing) As IProteinOptimizer
            If algorithm = ProteinOptimizerAlgorithm.NSGA2 Then
                Return New NSGA2OptimizerAdapter(New ProteinOptimizerEngine(wildType, options, scorer, uniprotXml, userMask))
            End If

            Return New ProteinAlgorithmOptimizer(wildType, options, scorer, algorithm, uniprotXml, userMask)
        End Function

    End Module

End Namespace
