Imports System.ComponentModel
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel

''' <summary>
''' The seven supported protein structure representations.
''' </summary>
Public Enum RenderMode
    <Description("atoms and bonds, coloured by element")>
    <EnumNames("wire", "wireframe")> Wireframe
    <Description("backbone heavy atoms and bonds")>
    <EnumNames("ball_and_stick", "ball-and-stick", "ball & stick", "ballstick")> BallAndStick
    <Description("C-alpha trace of each chain")>
    <EnumNames("ca", "ca_trace", "ca-trace", "catrace")> CaTrace
    <Description("smooth curved ribbon coloured by secondary structure")>
    <EnumNames("ribbon")> Ribbon
    <Description("helix cylinders, strand arrows and coil")>
    <EnumNames("cartoon")> Cartoon
    <Description("space-filling spheres with van der Waals radii")>
    <EnumNames("cpk", "space_filling", "space-filling", "spacefilling")> CPK
    <Description("Gaussian molecular surface")>
    <EnumNames("surface", "gaussian")> Surface
End Enum

Public Module RenderModes

    ''' <summary>
    ''' Chinese display name of a representation mode.
    ''' </summary>
    Public Function Label(mode As RenderMode) As String
        Select Case mode
            Case RenderMode.Wireframe : Return "线框 (Wireframe)"
            Case RenderMode.BallAndStick : Return "球棍 (Ball & Stick)"
            Case RenderMode.CaTrace : Return "Cα 迹线 (Ca trace)"
            Case RenderMode.Ribbon : Return "带状 (Ribbon)"
            Case RenderMode.Cartoon : Return "卡通 (Cartoon)"
            Case RenderMode.CPK : Return "空间填充 (CPK)"
            Case RenderMode.Surface : Return "分子表面 (Surface)"
            Case Else : Return mode.ToString()
        End Select
    End Function

    Public Function FileToken(mode As RenderMode) As String
        Return mode.ToString()
    End Function
End Module
