Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.Math.Framework.Optimization.LBFGSB

Namespace ProteinStructure

    ''' <summary>
    ''' Adapter that exposes the energy function to the L-BFGS-B solver.
    ''' </summary>
    Public NotInheritable Class EnergyGradientFunction : Inherits IGradFunction

        Private ReadOnly energy As EnergyFunction

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub New(energy As EnergyFunction)
            Me.energy = energy
        End Sub

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Overrides Function evaluate(x As Double(), grad As Double()) As Double
            Return energy.Evaluate(x, grad)
        End Function

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Overrides Function in_place_gradient() As Boolean
            Return True
        End Function
    End Class
End Namespace