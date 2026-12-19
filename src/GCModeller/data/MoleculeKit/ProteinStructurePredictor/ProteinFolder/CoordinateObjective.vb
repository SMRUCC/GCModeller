Imports Microsoft.VisualBasic.Optimization.Core

Namespace ProteinStructure

    Friend NotInheritable Class CoordinateObjective : Implements IObjectiveFunction(Of CoordinateSolution)

        Private ReadOnly model As EnergyFunction

        Public Sub New(model As EnergyFunction)
            Me.model = model
        End Sub

        Public ReadOnly Property Objectives As Integer Implements IObjectiveFunction(Of CoordinateSolution).Objectives
            Get
                Return 1
            End Get
        End Property

        Public Function Evaluate(solution As CoordinateSolution) As Double() Implements IObjectiveFunction(Of CoordinateSolution).Evaluate
            Return {model.Evaluate(solution.Coordinates)}
        End Function
    End Class

End Namespace