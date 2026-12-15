' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Algorithms\ProteinAlgorithmOptimizer.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Algorithms

    ''' <summary>
    ''' Creates protein optimizer instances and parses algorithm names.
    ''' </summary>
    Public Module ProteinOptimizerFactory

        ''' <summary>
        ''' Parses an algorithm name or alias into a <see cref="ProteinOptimizerAlgorithm"/> value.
        ''' </summary>
        ''' <param name="text">The algorithm name or alias, case-insensitive; empty or whitespace input defaults to NSGA-II.</param>
        ''' <returns>The parsed algorithm value.</returns>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="text"/> is not a recognized algorithm name or alias.</exception>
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

        ''' <summary>
        ''' Creates an <see cref="IProteinOptimizer"/> for the specified algorithm.
        ''' </summary>
        ''' <param name="wildType">The wild-type protein sequence to optimize.</param>
        ''' <param name="options">The optimizer configuration options.</param>
        ''' <param name="scorer">The CataPro scorer used to evaluate candidate sequences.</param>
        ''' <param name="algorithm">The optimization algorithm to use.</param>
        ''' <param name="uniprotXml">Optional UniProt XML file used to exclude annotated functional sites from mutation.</param>
        ''' <param name="userMask">Optional Boolean residue mask aligned with the wild-type sequence; <c>True</c> marks a mutable position.</param>
        ''' <returns>An optimizer implementation for the requested algorithm; NSGA-II uses the dedicated engine adapter.</returns>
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
