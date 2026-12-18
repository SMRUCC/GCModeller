Imports System.Drawing
Imports Microsoft.VisualBasic.Imaging
Imports Microsoft.VisualBasic.Imaging.Drawing3D
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports MolDraw3D = SMRUCC.genomics.Molecule.SMILES.Draw3D
Imports Pen = Microsoft.VisualBasic.Imaging.Pen

Namespace Draw3D

    ''' <summary>
    ''' The three atom-based representations: wireframe, ball-and-stick and CPK.
    ''' </summary>
    Public Module AtomisticRenderers

        Public Sub DrawWireframe(canvas As IGraphics, scene As ProteinScene, camera As Camera, theme As ProteinTheme)
            If scene.Atoms.Count = 0 Then Return

            Dim centers(scene.Atoms.Count - 1) As Point3D

            For i As Integer = 0 To scene.Atoms.Count - 1
                centers(i) = relative(scene, scene.Atoms(i))
            Next

            Dim screen(scene.Atoms.Count - 1) As PointF
            Dim depth(scene.Atoms.Count - 1) As Double

            For i As Integer = 0 To centers.Length - 1
                Dim rotated As Point3D = camera.Rotate(centers(i))
                screen(i) = camera.Project(rotated).ToPointF()
                depth(i) = rotated.Z
            Next

            Dim bondOrder As New List(Of Tuple(Of Integer, Integer, Double))

            For Each bond As Bond In scene.Bonds
                If bond.A < 0 OrElse bond.B < 0 OrElse bond.A >= centers.Length OrElse bond.B >= centers.Length Then Continue For
                Call bondOrder.Add(New Tuple(Of Integer, Integer, Double)(
                                       bond.A, bond.B, (depth(bond.A) + depth(bond.B)) / 2.0))
            Next

            bondOrder.Sort(Function(x, y) y.Item3.CompareTo(x.Item3))

            For Each item In bondOrder
                Using pen As New Pen(colorOf(scene.Atoms(item.Item1).Element), theme.WireframePenWidth)
                    canvas.DrawLine(pen, screen(item.Item1), screen(item.Item2))
                End Using
            Next

            For i As Integer = 0 To screen.Length - 1
                Dim r As Single = theme.WireframeAtomRadius
                Using pen As New Pen(colorOf(scene.Atoms(i).Element), 2.0F)
                    canvas.DrawEllipse(pen, screen(i).X - r, screen(i).Y - r, r * 2, r * 2)
                End Using
            Next
        End Sub

        Public Sub DrawBallAndStick(canvas As IGraphics, scene As ProteinScene, camera As Camera, theme As ProteinTheme)
            Dim backbone As New HashSet(Of Integer)

            For Each residue In scene.Residues
                For Each atom In residue.BackboneAtoms
                    Call backbone.Add(atom.Serial)
                Next
            Next

            Dim selected As New List(Of SMRUCC.genomics.Data.RCSB.PDB.Structures.Atom)
            Dim indexMap As New Dictionary(Of Integer, Integer)

            For Each atom In scene.Atoms
                If backbone.Contains(atom.Serial) Then
                    indexMap(atom.Serial) = selected.Count
                    selected.Add(atom)
                End If
            Next

            If selected.Count = 0 Then Return

            Dim surfaces As New List(Of Surface)

            For Each bond As Bond In scene.Bonds
                Dim serialA As Integer = If(bond.A >= 0 AndAlso bond.A < scene.Atoms.Count, scene.Atoms(bond.A).Serial, -1)
                Dim serialB As Integer = If(bond.B >= 0 AndAlso bond.B < scene.Atoms.Count, scene.Atoms(bond.B).Serial, -1)

                If Not indexMap.ContainsKey(serialA) OrElse Not indexMap.ContainsKey(serialB) Then Continue For

                Dim ia As Integer = indexMap(serialA)
                Dim ib As Integer = indexMap(serialB)

                Call surfaces.AddRange(MolDraw3D.BondCylinderBuilder.Create(
                    relative(scene, selected(ia)), relative(scene, selected(ib)), theme.BondRadius,
                    colorOf(selected(ia).Element), colorOf(selected(ib).Element),
                    theme.CylinderSegments, theme.CylinderRails))
            Next

            For Each atom In selected
                Dim radius As Double = Math.Max(0.22, SMRUCC.genomics.Data.RCSB.PDB.CovalentRadii.SingleBondRadius(atom.Element) * theme.BallScale)
                Call surfaces.AddRange(MolDraw3D.SphereBuilder.Create(
                    relative(scene, atom), radius, colorOf(atom.Element),
                    theme.SphereStacks, theme.SphereSlices))
            Next

            Call paint(canvas, camera, surfaces)
        End Sub

        Public Sub DrawCPK(canvas As IGraphics, scene As ProteinScene, camera As Camera, theme As ProteinTheme)
            Dim surfaces As New List(Of Surface)

            For Each atom In scene.Atoms
                Dim radius As Double = ElementTable.VdwRadius(atom.Element) * theme.VdwScale

                Call surfaces.AddRange(MolDraw3D.SphereBuilder.Create(
                    relative(scene, atom), radius, colorOf(atom.Element),
                    theme.SphereStacks, theme.SphereSlices))
            Next

            Call paint(canvas, camera, surfaces)
        End Sub

        Private Sub paint(canvas As IGraphics, camera As Camera, surfaces As List(Of Surface))
            If surfaces.Count = 0 Then Return
            Dim rotated As IEnumerable(Of Surface) = camera.Rotate(surfaces)
            Call canvas.SurfacePainter(camera, rotated, drawPath:=False, illumination:=True)
        End Sub

        Private Function relative(scene As ProteinScene, atom As SMRUCC.genomics.Data.RCSB.PDB.Structures.Atom) As Point3D
            Return New Point3D(atom.X - scene.Centroid.X, atom.Y - scene.Centroid.Y, atom.Z - scene.Centroid.Z)
        End Function

        Private Function colorOf(element As String) As Color
            Return parseColor(ElementTable.CpkColor(element), Color.Gray)
        End Function

        Private Function parseColor(hex As String, fallback As Color) As Color
            If String.IsNullOrWhiteSpace(hex) Then Return fallback

            Dim text As String = hex.Trim()

            If text.StartsWith("#"c) Then text = text.Substring(1)
            If text.Length <> 6 Then Return fallback

            Dim value As Integer = 0

            If Not Integer.TryParse(text, Globalization.NumberStyles.HexNumber, Nothing, value) Then Return fallback

            Return Color.FromArgb(255, (value >> 16) And &HFF, (value >> 8) And &HFF, value And &HFF)
        End Function
    End Module
End Namespace
