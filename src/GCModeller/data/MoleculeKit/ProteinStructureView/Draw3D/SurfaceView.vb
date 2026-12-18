Imports Microsoft.VisualBasic.Imaging
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Visualization

Namespace Draw3D

    ''' <summary>
    ''' Gaussian molecular surface with property-based colouring.
    ''' </summary>
    Public Module SurfaceView

        ''' <summary>
        ''' Render the molecular surface into a GDI+ bitmap.
        ''' </summary>
        Public Function RenderBitmap(scene As ProteinScene, theme As ProteinTheme,
                                     width As Integer, height As Integer) As Bitmap
            Return GaussianSurfaceRenderer.RenderColored(
                scene.Atoms, scene.Atoms, width, height,
                theme.SurfaceColorMode, theme.SurfaceThreshold).Bitmap
        End Function
    End Module
End Namespace
