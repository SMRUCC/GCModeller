
Imports Microsoft.VisualBasic.Optimization.Core
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization

Namespace Algorithms

    ''' <summary>
    ''' Adapts <see cref="CataProObjective"/> to the generic optimization library objective interface.
    ''' </summary>
    Public Class ProteinObjectiveAdapter : Implements IObjectiveFunction(Of ProteinChromosome)

        ''' <summary>
        ''' The adapted CataPro multi-objective function.
        ''' </summary>
        Private ReadOnly _inner As CataProObjective

        ''' <summary>
        ''' Initializes a new adapter around a CataPro multi-objective function.
        ''' </summary>
        ''' <param name="inner">The CataPro objective to adapt.</param>
        Public Sub New(inner As CataProObjective)
            _inner = inner
        End Sub

        ''' <summary>
        ''' Gets the number of optimization objectives (3).
        ''' </summary>
        Public ReadOnly Property Objectives As Integer Implements IObjectiveFunction(Of ProteinChromosome).Objectives
            Get
                Return _inner.Objectives
            End Get
        End Property

        ''' <summary>
        ''' Evaluates the objective values of a protein chromosome.
        ''' </summary>
        ''' <param name="solution">The protein chromosome to evaluate.</param>
        ''' <returns>The objective value vector for the chromosome.</returns>
        Public Function Evaluate(solution As ProteinChromosome) As Double() Implements IObjectiveFunction(Of ProteinChromosome).Evaluate
            Return _inner.Evaluate(solution, False)
        End Function

    End Class
End Namespace
