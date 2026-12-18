''' <summary>
''' The seven supported protein structure representations.
''' </summary>
Public Enum RenderMode
    Wireframe
    BallAndStick
    CaTrace
    Ribbon
    Cartoon
    CPK
    Surface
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

    ''' <summary>
    ''' Short description used in the image caption.
    ''' </summary>
    Public Function Description(mode As RenderMode) As String
        Select Case mode
            Case RenderMode.Wireframe : Return "atoms and bonds, coloured by element"
            Case RenderMode.BallAndStick : Return "backbone heavy atoms and bonds"
            Case RenderMode.CaTrace : Return "C-alpha trace of each chain"
            Case RenderMode.Ribbon : Return "smooth curved ribbon coloured by secondary structure"
            Case RenderMode.Cartoon : Return "helix cylinders, strand arrows and coil"
            Case RenderMode.CPK : Return "space-filling spheres with van der Waals radii"
            Case RenderMode.Surface : Return "Gaussian molecular surface"
            Case Else : Return ""
        End Select
    End Function

    Public Function FileToken(mode As RenderMode) As String
        Return mode.ToString()
    End Function
End Module
