Imports System.Drawing
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Visualization

''' <summary>
''' Drawing parameters shared by all protein rendering modes.
''' </summary>
Public Class ProteinTheme

    Public Property BackgroundColor As String = "FFFFFF"
    Public Property TitleColor As String = "555555"
    Public Property TitleFontSize As Single = 15
    Public Property LegendFontSize As Single = 12
    Public Property Padding As Integer = 24

    Public Property WireframePenWidth As Single = 1.6
    Public Property WireframeAtomRadius As Single = 2.4
    Public Property CaTracePenWidth As Single = 5.0

    Public Property BallScale As Double = 0.42
    Public Property VdwScale As Double = 0.92
    Public Property BondRadius As Double = 0.13
    Public Property CylinderSegments As Integer = 8
    Public Property CylinderRails As Integer = 6
    Public Property SphereStacks As Integer = 8
    Public Property SphereSlices As Integer = 14

    Public Property CameraAngleX As Single = 12
    Public Property CameraAngleY As Single = -8
    Public Property CameraAngleZ As Single = 0
    Public Property FieldOfView As Single = 320
    Public Property AmbientStrength As Double = 0.35

    Public Property SurfaceColorMode As SurfaceColorMode = SurfaceColorMode.Element
    Public Property SurfaceThreshold As Single = 0.36

    ''' <summary>Helix colour of the secondary-structure legend.</summary>
    Public Property HelixColor As Color = Color.FromArgb(232, 88, 82)
    ''' <summary>Strand colour of the secondary-structure legend.</summary>
    Public Property StrandColor As Color = Color.FromArgb(242, 188, 66)
    ''' <summary>Coil colour of the secondary-structure legend.</summary>
    Public Property CoilColor As Color = Color.FromArgb(112, 156, 206)

    Public Shared ReadOnly Property [Default] As ProteinTheme
        Get
            Return defaultTheme
        End Get
    End Property

    Private Shared ReadOnly defaultTheme As New ProteinTheme()
End Class
