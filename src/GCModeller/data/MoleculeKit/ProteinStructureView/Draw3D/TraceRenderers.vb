Imports System.Drawing
Imports Microsoft.VisualBasic.Imaging
Imports Microsoft.VisualBasic.Imaging.Drawing3D
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Visualization
Imports Pen = Microsoft.VisualBasic.Imaging.Pen

Namespace Draw3D

    ''' <summary>
    ''' Trace-based representations: C-alpha line, flat ribbon and cartoon.
    ''' </summary>
    Public Module TraceRenderers

        Public Sub DrawCaTrace(canvas As IGraphics, scene As ProteinScene, camera As Camera, theme As ProteinTheme)
            Dim trace As Residue() = scene.CATrace

            If trace.Length = 0 Then Return

            Dim points(trace.Length - 1) As PointF

            For i As Integer = 0 To trace.Length - 1
                Dim atom As SMRUCC.genomics.Data.RCSB.PDB.Structures.Atom = trace(i).CA
                Dim relative As New Point3D(atom.X - scene.Centroid.X, atom.Y - scene.Centroid.Y, atom.Z - scene.Centroid.Z)
                points(i) = camera.Project(camera.Rotate(relative)).ToPointF()
            Next

            Dim start As Integer = 0

            For i As Integer = 1 To trace.Length
                If i = trace.Length OrElse trace(i).ChainID <> trace(start).ChainID OrElse
                   trace(i).ResSeq - trace(start).ResSeq > 1 Then
                    If i - start >= 2 Then
                        Dim segment(i - start - 1) As PointF
                        Array.Copy(points, start, segment, 0, segment.Length)

                        Using pen As New Pen(chainColor(trace(start).ChainID), theme.CaTracePenWidth)
                            pen.StartCap = System.Drawing.Drawing2D.LineCap.Round
                            pen.EndCap = System.Drawing.Drawing2D.LineCap.Round
                            canvas.DrawLines(pen, segment)
                        End Using
                    End If

                    start = i
                End If
            Next
        End Sub

        ''' <summary>
        ''' Render a curved ribbon or cartoon into a GDI+ bitmap.
        ''' </summary>
        Public Function RenderBitmap(scene As ProteinScene, ribbon As Boolean,
                                     width As Integer, height As Integer) As System.Drawing.Bitmap
            If ribbon Then
                Return CartoonRenderer.RenderRibbon(scene.Atoms, scene.Atoms, width, height).Bitmap
            Else
                Return CartoonRenderer.Render(scene.Atoms, scene.Atoms, width, height).Bitmap
            End If
        End Function

        Private Function chainColor(chain As String) As System.Drawing.Color
            Dim palette As System.Drawing.Color() = {
                System.Drawing.Color.FromArgb(88, 152, 219), System.Drawing.Color.FromArgb(228, 104, 86),
                System.Drawing.Color.FromArgb(112, 186, 128), System.Drawing.Color.FromArgb(188, 132, 208),
                System.Drawing.Color.FromArgb(224, 178, 88), System.Drawing.Color.FromArgb(110, 190, 190)
            }
            Dim text As String = If(chain, " ").Trim()
            Dim code As Integer = If(String.IsNullOrEmpty(text), 0, AscW(text(0)))
            Return palette(Math.Abs(code) Mod palette.Length)
        End Function
    End Module
End Namespace
