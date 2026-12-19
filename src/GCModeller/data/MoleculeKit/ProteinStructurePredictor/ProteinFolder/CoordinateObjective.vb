Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Optimization.Core

Namespace ProteinStructure

    Friend NotInheritable Class CoordinateObjective : Implements IObjectiveFunction(Of CoordinateSolution)

        Private ReadOnly model As EnergyFunction

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub New(model As EnergyFunction)
            Me.model = model
        End Sub

        Public ReadOnly Property Objectives As Integer Implements IObjectiveFunction(Of CoordinateSolution).Objectives
            <MethodImpl(MethodImplOptions.AggressiveInlining)>
            Get
                Return 1
            End Get
        End Property

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Function Evaluate(solution As CoordinateSolution) As Double() Implements IObjectiveFunction(Of CoordinateSolution).Evaluate
            Return {model.Evaluate(solution.Coordinates)}
        End Function
    End Class

End Namespace