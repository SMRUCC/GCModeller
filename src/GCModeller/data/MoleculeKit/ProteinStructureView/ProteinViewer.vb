Imports System.Drawing
Imports Microsoft.VisualBasic.Imaging
Imports Microsoft.VisualBasic.Imaging.Drawing3D
Imports Microsoft.VisualBasic.Imaging.Driver
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Draw3D
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Visualization

''' <summary>
''' One-stop facade: PDB document to seven GDI+ PNG representations.
''' </summary>
Public Class ProteinViewer

    Public Property Scene As ProteinScene
    Public Property Theme As ProteinTheme

    Public Sub New(scene As ProteinScene, Optional theme As ProteinTheme = Nothing)
        If scene Is Nothing Then Throw New ArgumentNullException(NameOf(scene))
        Me.Scene = scene
        Me.Theme = If(theme, ProteinTheme.Default)
    End Sub

    Public Shared Function FromFile(path As String, Optional theme As ProteinTheme = Nothing) As ProteinViewer
        Return New ProteinViewer(ProteinScene.FromFile(path), theme)
    End Function

    Public Shared Function FromPdb(pdb As PDB, Optional theme As ProteinTheme = Nothing) As ProteinViewer
        Return New ProteinViewer(ProteinScene.Compile(pdb), theme)
    End Function

    Public Shared Function FromText(text As String, Optional theme As ProteinTheme = Nothing) As ProteinViewer
        Return New ProteinViewer(ProteinScene.FromText(text), theme)
    End Function

    ''' <summary>
    ''' Render the structure into a PNG image.
    ''' </summary>
    Public Function SavePng(path As String, mode As RenderMode, Optional size As Size = Nothing) As Boolean
        If size = Nothing Then size = New Size(900, 700)

        Call ensureDirectory(path)

        If mode = RenderMode.Ribbon OrElse mode = RenderMode.Cartoon OrElse mode = RenderMode.Surface Then
            Return saveRaster(path, mode, size)
        End If

        Return saveVectorCanvas(path, mode, size)
    End Function

    Private Function saveVectorCanvas(path As String, mode As RenderMode, size As Size) As Boolean
        Using canvas As IGraphics = DriverLoad.CreateDefaultRasterGraphics(
            size, fill_color:=parseColor(Theme.BackgroundColor, Color.White))

            Dim camera As Camera = ProteinScene.CreateCamera(Scene, size, Theme)

            Select Case mode
                Case RenderMode.Wireframe
                    Call AtomisticRenderers.DrawWireframe(canvas, Scene, camera, Theme)
                Case RenderMode.BallAndStick
                    Call AtomisticRenderers.DrawBallAndStick(canvas, Scene, camera, Theme)
                Case RenderMode.CPK
                    Call AtomisticRenderers.DrawCPK(canvas, Scene, camera, Theme)
                Case RenderMode.CaTrace
                    Call TraceRenderers.DrawCaTrace(canvas, Scene, camera, Theme)
            End Select

            Call drawCaption(canvas, mode)

            Dim raster As GdiRasterGraphics = TryCast(canvas, GdiRasterGraphics)

            If raster Is Nothing Then Return False
            Call raster.ImageResource.SaveAs(path)
        End Using

        Return True
    End Function

    Private Function saveRaster(path As String, mode As RenderMode, size As Size) As Boolean
        Using canvas As IGraphics = DriverLoad.CreateDefaultRasterGraphics(
            size, fill_color:=parseColor(Theme.BackgroundColor, Color.White))

            Select Case mode
                Case RenderMode.Ribbon
                    Call CartoonRenderer.DrawOnCanvas(canvas, Scene.Atoms, Scene.Atoms, size.Width, size.Height, "", True)
                Case RenderMode.Cartoon
                    Call CartoonRenderer.DrawOnCanvas(canvas, Scene.Atoms, Scene.Atoms, size.Width, size.Height, "", False)
                Case RenderMode.Surface
                    Dim surfScene As GaussianSurfaceScene = SurfaceView.RenderScene(Scene, Theme, size.Width, size.Height)
                    Call canvas.DrawImage(surfScene.Bitmap, 0, 0, size.Width, size.Height)
            End Select

            Dim font As New Font("Arial", Theme.TitleFontSize)
            Dim brush As New SolidBrush(parseColor(Theme.TitleColor, Color.Gray))
            Dim text As String = caption(mode)

            canvas.DrawString(text, font, brush, CSng(Theme.Padding), CSng(Theme.Padding))
            brush.Dispose()
            font.Dispose()

            Dim raster As GdiRasterGraphics = TryCast(canvas, GdiRasterGraphics)

            If raster Is Nothing Then Return False

            Call raster.ImageResource.SaveAs(path)
        End Using

        Return True
    End Function

    Private Sub drawCaption(canvas As IGraphics, mode As RenderMode)
        Dim font As New Font("Arial", Theme.TitleFontSize)
        Dim brush As New SolidBrush(parseColor(Theme.TitleColor, Color.Gray))

        Call canvas.DrawString(caption(mode), font, brush, CSng(Theme.Padding), CSng(Theme.Padding))
    End Sub

    Private Function caption(mode As RenderMode) As String
        Return $"{Scene.Name}  |  {RenderModes.FileToken(mode)}  |  {Scene.Atoms.Count} atoms, {Scene.Residues.Count} residues, {Scene.Bonds.Count} bonds"
    End Function

    Private Shared Function parseColor(hex As String, fallback As Color) As Color
        If String.IsNullOrWhiteSpace(hex) Then Return fallback

        Dim text As String = hex.Trim()

        If text.StartsWith("#"c) Then text = text.Substring(1)
        If text.Length <> 6 Then Return fallback

        Dim value As Integer = 0

        If Not Integer.TryParse(text, Globalization.NumberStyles.HexNumber, Nothing, value) Then Return fallback

        Return Color.FromArgb(255, (value >> 16) And &HFF, (value >> 8) And &HFF, value And &HFF)
    End Function

    Private Shared Sub ensureDirectory(path As String)
        Dim folder As String = IO.Path.GetDirectoryName(IO.Path.GetFullPath(path))

        If Not String.IsNullOrEmpty(folder) AndAlso Not IO.Directory.Exists(folder) Then
            Call IO.Directory.CreateDirectory(folder)
        End If
    End Sub
End Class
