Imports System.Drawing
Imports System.IO
Imports Microsoft.VisualBasic.Imaging
Imports Microsoft.VisualBasic.Imaging.Driver
Imports SMRUCC.genomics.Analysis.DockingReporting.Workflow
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.Molecule.VinaDock.Core
Imports SMRUCC.genomics.Molecule.VinaDock.Model
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Visualization

Namespace Visualization

    ''' <summary>PNG/SVG-like schematic plots for protein structures and docking results.</summary>
    Public Module DockingPlot

        Private Structure Pt3
            Public X, Y, Z As Double
        End Structure

        Private Structure Pt2
            Public X, Y As Single
            Public Depth As Double
        End Structure

        Public Function ReadPdbMolecule(path As String) As Molecule(Of Atom)
            Return StructureIO.ReadPdb(Of Atom, Molecule(Of Atom))(path)
        End Function

        Public Function ReadLigandPdb(path As String) As Molecule(Of Atom)
            Return StructureIO.ReadPdb(Of Atom, Molecule(Of Atom))(path)
        End Function

        Private _imageDriverReady As Boolean = False

        Private Sub ensureImageDriver()
            If _imageDriverReady Then Return
            _imageDriverReady = True
            Try
                Dim registerMethod = GetType(ImageDriver).GetMethods(System.Reflection.BindingFlags.Public Or System.Reflection.BindingFlags.Static).
                    FirstOrDefault(Function(m) m.Name = "Register" AndAlso m.GetParameters().Length = 0)
                registerMethod?.Invoke(Nothing, Nothing)
            Catch
            End Try
        End Sub

        ''' <summary>Render protein structure to PNG via ProteinStructureView (ribbon by default).</summary>
        Public Sub RenderProteinPdb(pdbPath As String, pngPath As String,
                                    Optional width As Integer = 1600, Optional height As Integer = 1200,
                                    Optional ligandPdb As String = Nothing, Optional title As String = Nothing,
                                    Optional mode As String = "ribbon")
            Call ensureImageDriver()
            Dim renderMode As RenderMode = parseProteinRenderMode(mode)
            Dim hasLigand As Boolean = Not String.IsNullOrWhiteSpace(ligandPdb) AndAlso File.Exists(ligandPdb)
            Dim supportsLigandOverlay As Boolean =
                renderMode = RenderMode.Ribbon OrElse renderMode = RenderMode.Cartoon OrElse renderMode = RenderMode.Surface

            Call ensureDir(pngPath)

            If Not hasLigand OrElse Not supportsLigandOverlay Then
                ' direct ProteinStructureView API rendering: supports all seven RenderMode representations
                Dim viewer As ProteinViewer = ProteinViewer.FromFile(pdbPath, ProteinTheme.Default)
                If Not viewer.SavePng(pngPath, renderMode, New Size(width, height)) Then
                    Throw New InvalidOperationException($"ProteinStructureView failed to save PNG: {pngPath}")
                End If
                Return
            End If

            Dim mol As Molecule(Of Atom) = ReadPdbMolecule(pdbPath)
            Dim surfaceAtoms As List(Of Atom) = mol.Atoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If surfaceAtoms.Count = 0 Then Throw New InvalidOperationException("PDB 中没有可用的重原子")

            Dim ligand As Molecule(Of Atom) = ReadLigandPdb(ligandPdb)
            Dim bounds As New List(Of Atom)(surfaceAtoms)
            For Each a As Atom In ligand.Atoms
                If Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase) Then Call bounds.Add(a)
            Next

            Using g As IGraphics = createRaster(width, height, Color.FromArgb(247, 250, 254))
                Dim view As GaussianView = renderSceneOnCanvas(g, surfaceAtoms, bounds, width, height, renderMode,
                                                               Color.FromArgb(118, 162, 210), 0.34F, title)
                Call drawLigandPdbGaussian(g, ligand, view, width)
                Call drawPlotTitle(g, width, height,
                                   If(String.IsNullOrWhiteSpace(title), $"Predicted protein {RenderModes.FileToken(renderMode)}", title),
                                   $"{surfaceAtoms.Count} heavy atoms | {RenderModes.FileToken(renderMode)}")
                Call saveRaster(g, pngPath)
            End Using
        End Sub

        ''' <summary>Render full receptor backbone plus docked ligand pose.</summary>
        Public Sub RenderComplexOverview(receptorPdb As String, result As LigandResult,
                                         ligand As VinaMolecule, pngPath As String,
                                         Optional rank As Integer = 1,
                                         Optional width As Integer = 1600, Optional height As Integer = 1200,
                                         Optional title As String = Nothing,
                                         Optional mode As String = "ribbon")
            Call ensureImageDriver()
            Dim mol As Molecule(Of Atom) = ReadPdbMolecule(receptorPdb)
            Dim surfaceAtoms As List(Of Atom) = mol.Atoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If surfaceAtoms.Count = 0 Then Throw New InvalidOperationException("受体 PDB 中没有可用的重原子")

            Dim pose As Pose = findPose(result, rank)
            If pose Is Nothing Then Throw New InvalidOperationException($"找不到 pose #{rank}")

            Dim bounds As New List(Of Atom)(surfaceAtoms)
            For Each pa As PoseAtom In pose.Atoms
                Call bounds.Add(New Atom With {.X = pa.X, .Y = pa.Y, .Z = pa.Z, .Element = pa.Element})
            Next

            Dim renderMode As RenderMode = parseProteinRenderMode(mode)

            Using g As IGraphics = createRaster(width, height, Color.FromArgb(247, 250, 254))
                Dim view As GaussianView = renderSceneOnCanvas(g, surfaceAtoms, bounds, width, height, renderMode,
                                                               Color.FromArgb(148, 176, 208), 0.34F, title)
                Call drawPoseLigandGaussian(g, pose, ligand, view, width, 9.0F)
                Call drawPlotTitle(g, width, height,
                                   title_or(title, "Receptor-Ligand Docking Complex"),
                                   $"pose #{pose.Rank} | Vina {pose.VinaScore:F2} kcal/mol | {RenderModes.FileToken(renderMode)}")
                Call saveRaster(g, pngPath)
            End Using
        End Sub

        Private Sub drawProteinPlot(pngPath As String, width As Integer, height As Integer,
                                    ca As List(Of Atom), ligandPdb As Molecule(Of Atom),
                                    pose As Pose, title As String, showLigand As Boolean,
                                    Optional ligandMol As VinaMolecule = Nothing)
            If String.IsNullOrWhiteSpace(pngPath) Then Return
            Call ensureDir(pngPath)

            Dim all As New List(Of Pt3)
            For Each a As Atom In ca
                Call all.Add(New Pt3 With {.X = a.X, .Y = a.Y, .Z = a.Z})
            Next

            Dim posePoints As New List(Of Pt3)

            If pose IsNot Nothing AndAlso showLigand Then
                For Each pa As PoseAtom In pose.Atoms
                    Dim p As New Pt3 With {.X = pa.X, .Y = pa.Y, .Z = pa.Z}
                    Call all.Add(p)
                    Call posePoints.Add(p)
                Next
            ElseIf ligandPdb IsNot Nothing AndAlso ligandPdb.Atoms.Count > 0 Then
                For Each a As Atom In ligandPdb.Atoms
                    Dim p As New Pt3 With {.X = a.X, .Y = a.Y, .Z = a.Z}
                    Call all.Add(p)
                    Call posePoints.Add(p)
                Next
            End If

            Dim proj As Func(Of Pt3, Pt2) = makeProjector(all, width, height, 70.0F)
            Dim bmp As New Bitmap(width, height, PixelFormat.Format24bppRgb)

            Using g As IGraphics = DriverLoad.CreateGraphicsDevice(bmp, driver:=Drivers.GDI)
                ' g.SmoothingMode = SmoothingMode.AntiAlias
                g.Clear(Color.White)
                Dim bgBrush As New SolidBrush(Color.FromArgb(246, 248, 251))
                g.FillRectangle(bgBrush, 0, 0, width, height)

                ' draw CA trace segments sorted by depth
                Dim segments As New List(Of Tuple(Of Pt2, Pt2, Double, Color))

                For i As Integer = 0 To ca.Count - 2
                    Dim p1 As Pt2 = proj(New Pt3 With {.X = ca(i).X, .Y = ca(i).Y, .Z = ca(i).Z})
                    Dim p2 As Pt2 = proj(New Pt3 With {.X = ca(i + 1).X, .Y = ca(i + 1).Y, .Z = ca(i + 1).Z})
                    Dim frac As Double = If(ca.Count > 1, i / CDbl(ca.Count - 1), 0)
                    Dim color As Color = Color.FromArgb(45, 90, 180)

                    If showLigand Then color = Color.FromArgb(190, 195, 205)

                    Call segments.Add(New Tuple(Of Pt2, Pt2, Double, Color)(p1, p2, (p1.Depth + p2.Depth) / 2, color))
                Next

                For Each seg In segments.OrderBy(Function(s) s.Item3)
                    Using pen As New Pen(If(showLigand, Color.FromArgb(210, 214, 222), Color.FromArgb(70, 110, 190)), If(showLigand, 2.0F, 2.4F))
                        g.DrawLine(pen, seg.Item1.X, seg.Item1.Y, seg.Item2.X, seg.Item2.Y)
                    End Using
                Next

                ' ligand ball-and-stick
                If pose IsNot Nothing AndAlso showLigand Then
                    Call drawPoseLigand(g, pose, ligandMol, proj)
                ElseIf ligandPdb IsNot Nothing Then
                    Call drawLigandPdb(g, ligandPdb, proj)
                End If

                Using font As New Font("Arial", Math.Max(12, width \ 55), FontStyle.Bold)
                    Using brush As New SolidBrush(Color.FromArgb(35, 45, 65))
                        g.DrawString(If(String.IsNullOrWhiteSpace(title), "Predicted protein structure", title), font, brush, 24, 18)
                    End Using
                End Using

                Using font2 As New Font("Arial", 10)
                    Using brush2 As New SolidBrush(Color.FromArgb(100, 110, 125))
                        Dim info As String = $"{ca.Count} C-alpha trace residues"
                        If pose IsNot Nothing AndAlso showLigand Then info &= $" | pose #{pose.Rank}: Vina {pose.VinaScore:F2} kcal/mol"
                        g.DrawString(info, font2, brush2, 24, height - 34)
                    End Using
                End Using
            End Using

            bmp.Save(pngPath, ImageFormats.Png)
            bmp.Dispose()
        End Sub

        Private Sub drawPoseLigand(g As IGraphics, pose As Pose, ligand As VinaMolecule, proj As Func(Of Pt3, Pt2))
            Dim pts As New List(Of Tuple(Of Pt2, PoseAtom))

            For Each pa As PoseAtom In pose.Atoms
                Dim p As Pt2 = proj(New Pt3 With {.X = pa.X, .Y = pa.Y, .Z = pa.Z})
                Call pts.Add(New Tuple(Of Pt2, PoseAtom)(p, pa))
            Next

            If ligand IsNot Nothing Then
                For Each b As Bond In ligand.Bonds
                    If b.A < 0 OrElse b.B < 0 OrElse b.A >= pts.Count OrElse b.B >= pts.Count Then Continue For
                    Using pen As New Pen(Color.FromArgb(90, 95, 105), 2.0F)
                        g.DrawLine(pen, pts(b.A).Item1.X, pts(b.A).Item1.Y, pts(b.B).Item1.X, pts(b.B).Item1.Y)
                    End Using
                Next
            End If

            For Each item In pts.OrderBy(Function(x) x.Item1.Depth)
                Dim r As Single = If(String.Equals(item.Item2.Element, "C", StringComparison.OrdinalIgnoreCase), 5.0F, 6.5F)
                Using brush As New SolidBrush(elementColor(item.Item2.Element))
                    g.FillEllipse(brush, item.Item1.X - r, item.Item1.Y - r, r * 2, r * 2)
                End Using
                Using pen As New Pen(Color.FromArgb(50, 50, 60), 1.0F)
                    g.DrawEllipse(pen, item.Item1.X - r, item.Item1.Y - r, r * 2, r * 2)
                End Using
            Next
        End Sub

        Private Sub drawLigandPdb(g As IGraphics, mol As Molecule(Of Atom), proj As Func(Of Pt3, Pt2))
            Dim pts As New List(Of Tuple(Of Pt2, Atom))

            For Each a As Atom In mol.Atoms
                Dim p As Pt2 = proj(New Pt3 With {.X = a.X, .Y = a.Y, .Z = a.Z})
                Call pts.Add(New Tuple(Of Pt2, Atom)(p, a))
            Next

            If mol.Bonds.Count > 0 Then
                For Each b As Bond In mol.Bonds
                    If b.A < 0 OrElse b.B < 0 OrElse b.A >= pts.Count OrElse b.B >= pts.Count Then Continue For
                    Using pen As New Pen(Color.FromArgb(80, 80, 90), 2.2F)
                        g.DrawLine(pen, pts(b.A).Item1.X, pts(b.A).Item1.Y, pts(b.B).Item1.X, pts(b.B).Item1.Y)
                    End Using
                Next
            End If

            For Each item In pts
                Using brush As New SolidBrush(elementColor(item.Item2.Element))
                    g.FillEllipse(brush, item.Item1.X - 6, item.Item1.Y - 6, 12, 12)
                End Using
            Next
        End Sub

        ''' <summary>Render a binding-pocket zoom around the ligand pose.</summary>
        Public Sub RenderBindingPocket(receptorPdb As String, result As LigandResult, ligand As VinaMolecule,
                                       pngPath As String, Optional rank As Integer = 1,
                                       Optional cutoff As Double = 5.0,
                                       Optional width As Integer = 1600, Optional height As Integer = 1200,
                                       Optional title As String = Nothing,
                                       Optional mode As String = "ribbon")
            Call ensureImageDriver()
            Dim receptor As Molecule(Of Atom) = ReadPdbMolecule(receptorPdb)
            Dim pose As Pose = findPose(result, rank)
            If pose Is Nothing Then Throw New InvalidOperationException($"找不到 pose #{rank}")

            Dim ligAtoms As New List(Of Pt3)
            For Each pa As PoseAtom In pose.Atoms
                Call ligAtoms.Add(New Pt3 With {.X = pa.X, .Y = pa.Y, .Z = pa.Z})
            Next

            Dim pocketAtoms As New List(Of Tuple(Of Atom, String))
            Dim surfaceAtoms As New List(Of Atom)

            For Each a As Atom In receptor.Atoms
                If a.Element = "H" Then Continue For
                Dim d As Double = minDistance(a, ligAtoms)
                If d <= cutoff + 1.5 Then
                    Dim key As String = $"{a.ChainID}:{a.ResName.Trim()}:{a.ResSeq}"
                    Call pocketAtoms.Add(New Tuple(Of Atom, String)(a, key))
                    Call surfaceAtoms.Add(a)
                End If
            Next

            If surfaceAtoms.Count = 0 Then
                ' no residue in cutoff range: always show nearest pocket atoms around ligand centroid
                Dim cx As Double = ligAtoms.Average(Function(p) p.X)
                Dim cy As Double = ligAtoms.Average(Function(p) p.Y)
                Dim cz As Double = ligAtoms.Average(Function(p) p.Z)
                Dim nearest = receptor.Atoms _
                    .Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)) _
                    .Select(Function(a) New With {
                        .Atom = a,
                        .Dist = Math.Sqrt((a.X - cx) ^ 2 + (a.Y - cy) ^ 2 + (a.Z - cz) ^ 2)
                    }) _
                    .OrderBy(Function(x) x.Dist) _
                    .Take(30) _
                    .ToList()

                For Each item In nearest
                    Dim a As Atom = item.Atom
                    Call surfaceAtoms.Add(a)
                    Call pocketAtoms.Add(New Tuple(Of Atom, String)(a, $"{a.ChainID}:{a.ResName.Trim()}:{a.ResSeq}"))
                Next
            End If

            Dim bounds As New List(Of Atom)(surfaceAtoms)
            For Each pa As PoseAtom In pose.Atoms
                Call bounds.Add(New Atom With {.X = pa.X, .Y = pa.Y, .Z = pa.Z, .Element = pa.Element})
            Next

            Dim renderMode As RenderMode = parseProteinRenderMode(mode)
            Dim useRibbonLike As Boolean =
                renderMode = RenderMode.Ribbon OrElse renderMode = RenderMode.Cartoon OrElse renderMode = RenderMode.Surface

            Using g As IGraphics = createRaster(width, height, Color.FromArgb(247, 250, 254))
                Dim view As GaussianView
                If useRibbonLike AndAlso renderMode <> RenderMode.Surface Then
                    Dim pocketResidues As New HashSet(Of String)(
                        pocketAtoms.Select(Function(t) $"{t.Item1.ChainID.Trim()}:{t.Item1.ResSeq}"))
                    Dim cartoonAtoms As New List(Of Atom)

                    For Each a As Atom In receptor.Atoms
                        If Not String.Equals(If(a.AtomName, "").Trim(), "CA", StringComparison.OrdinalIgnoreCase) Then Continue For
                        Dim chain As String = If(a.ChainID, "A").Trim()
                        For delta As Integer = -1 To 1
                            If pocketResidues.Contains($"{chain}:{a.ResSeq + delta}") Then
                                Call cartoonAtoms.Add(a)
                                Exit For
                            End If
                        Next
                    Next

                    If cartoonAtoms.Count < 2 Then
                        Dim ccx As Double = ligAtoms.Average(Function(p) p.X)
                        Dim ccy As Double = ligAtoms.Average(Function(p) p.Y)
                        Dim ccz As Double = ligAtoms.Average(Function(p) p.Z)
                        cartoonAtoms = receptor.Atoms _
                            .Where(Function(a) String.Equals(If(a.AtomName, "").Trim(), "CA", StringComparison.OrdinalIgnoreCase)) _
                            .OrderBy(Function(a) (a.X - ccx) ^ 2 + (a.Y - ccy) ^ 2 + (a.Z - ccz) ^ 2) _
                            .Take(16).ToList()
                    End If

                    view = renderSceneOnCanvas(g, cartoonAtoms, bounds, width, height, renderMode,
                                               Color.FromArgb(128, 186, 166), 0.32F, title)
                Else
                    view = renderSceneOnCanvas(g, surfaceAtoms, bounds, width, height, renderMode,
                                               Color.FromArgb(128, 186, 166), 0.32F, title)
                End If

                Dim labels As New Dictionary(Of String, List(Of PointF))()
                For Each item In pocketAtoms
                    Dim p As PointF = view.Project(item.Item1.X, item.Item1.Y, item.Item1.Z)
                    Dim lst As List(Of PointF) = Nothing
                    If Not labels.TryGetValue(item.Item2, lst) Then
                        lst = New List(Of PointF)()
                        labels(item.Item2) = lst
                    End If
                    Call lst.Add(p)
                Next

                Using font As New Font("Arial", Math.Max(9, width \ 110))
                    Using pen As New Pen(Color.FromArgb(110, 135, 125), 1.4F)
                        Using brush As New SolidBrush(Color.FromArgb(35, 55, 65))
                            For Each kv In labels
                                Dim mx As Single = CSng(kv.Value.Average(Function(p) p.X))
                                Dim my As Single = CSng(kv.Value.Average(Function(p) p.Y))
                                Dim parts As String() = kv.Key.Split(":"c)
                                Dim text As String = If(parts.Length >= 3, $"{parts(1)}{parts(2)}", kv.Key)
                                Dim sz As SizeF = g.MeasureString(text, font)
                                Using bg As New SolidBrush(Color.FromArgb(215, 240, 246, 240))
                                    g.FillRectangle(bg, mx - sz.Width / 2 - 4, my - sz.Height / 2 - 3, sz.Width + 8, sz.Height + 6)
                                End Using
                                g.DrawRectangle(pen, mx - sz.Width / 2 - 4, my - sz.Height / 2 - 3, sz.Width + 8, sz.Height + 6)
                                g.DrawString(text, font, brush, mx - sz.Width / 2, my - sz.Height / 2)
                            Next
                        End Using
                    End Using
                End Using

                Call drawPoseLigandGaussian(g, pose, ligand, view, width, 10.0F)
                Call drawPlotTitle(g, width, height,
                                   title_or(title, $"Binding pocket (pose #{pose.Rank})"),
                                   $"{labels.Count} contacting residues within {cutoff:F1} Å | {RenderModes.FileToken(renderMode)}")
                Call saveRaster(g, pngPath)
            End Using
        End Sub

        ''' <summary>Render pose rank vs Vina / MM-GBSA score bar chart.</summary>
        Public Sub RenderPoseScores(result As LigandResult, pngPath As String,
                                    Optional width As Integer = 1600, Optional height As Integer = 1000,
                                    Optional title As String = Nothing)
            Call ensureImageDriver()
            If result Is Nothing OrElse result.Poses Is Nothing OrElse result.Poses.Count = 0 Then
                Throw New InvalidOperationException("没有可绘制的对接 pose")
            End If

            Call ensureDir(pngPath)

            Using g As IGraphics = createRaster(width, height, Color.White)
                ' g.SmoothingMode = SmoothingMode.AntiAlias
                g.Clear(Color.White)

                Dim left As Integer = 110, right As Integer = width - 50
                Dim top As Integer = 90, bottom As Integer = height - 110
                Dim plotW As Double = right - left
                Dim plotH As Double = bottom - top
                Dim poses As List(Of Pose) = result.Poses
                Dim values As List(Of Double) = poses.Select(Function(p) p.VinaScore).Where(Function(v) Not Double.IsNaN(v)).ToList()
                Dim minV As Double = Math.Min(0, values.Min())
                Dim maxV As Double = Math.Max(0, values.Max())
                If Math.Abs(maxV - minV) < 0.001 Then maxV = minV + 1

                Using axisPen As New Pen(Color.FromArgb(60, 70, 90), 2.0F)
                    g.DrawLine(axisPen, left, top, left, bottom)
                    g.DrawLine(axisPen, left, bottom, right, bottom)
                End Using

                Using font As New Font("Arial", 11)
                    Using textBrush As New SolidBrush(Color.FromArgb(55, 65, 85))
                        Dim zeroY As Single = CSng(bottom - (0 - minV) / (maxV - minV) * plotH)
                        Dim barH As Single = Math.Max(8.0F, CSng(plotH / Math.Max(poses.Count * 1.6, 1)))
                        For i As Integer = 0 To poses.Count - 1
                            Dim pose As Pose = poses(i)
                            Dim y As Single = top + i * (plotH / poses.Count) + (plotH / poses.Count - barH) / 2
                            Dim val As Double = pose.VinaScore
                            Dim w As Single = CSng(Math.Abs(val) / Math.Max(Math.Abs(maxV), Math.Abs(minV)) * plotW * 0.75)
                            Dim x As Single = If(val >= 0, zeroY, zeroY - w)
                            Using b As New SolidBrush(If(pose.Rank = 1, Color.FromArgb(220, 90, 70), Color.FromArgb(80, 140, 200)))
                                g.FillRectangle(b, x, y, Math.Max(w, 2), barH)
                            End Using
                            Dim label As String = $"pose {pose.Rank}"
                            If pose.Mmgbsa IsNot Nothing AndAlso Not Double.IsNaN(pose.Mmgbsa.DeltaG) Then label &= $"  (ΔG {pose.Mmgbsa.DeltaG:F2})"
                            g.DrawString(label, font, textBrush, 18, y + barH / 2 - 8)
                            g.DrawString($"{val:F2}", font, textBrush, right - 70, y + barH / 2 - 8)
                        Next
                    End Using
                End Using

                Using font As New Font("Arial", Math.Max(13, width \ 55), FontStyle.Bold)
                    Using brush As New SolidBrush(Color.FromArgb(35, 45, 65))
                        g.DrawString(title_or(title, "Docking pose scores (kcal/mol)"), font, brush, 24, 18)
                    End Using
                End Using
                Call saveRaster(g, pngPath)
            End Using
        End Sub

        ''' <summary>Analyze receptor-ligand contacts within a distance cutoff.</summary>
        Public Function AnalyzeContacts(receptorPdb As String, result As LigandResult,
                                        Optional rank As Integer = 1, Optional cutoff As Double = 4.5,
                                        Optional ligand As VinaMolecule = Nothing) As List(Of DockingContact)
            Dim receptor As Molecule(Of Atom) = ReadPdbMolecule(receptorPdb)
            Dim pose As Pose = findPose(result, rank)
            Return AnalyzeContacts(receptor, pose, cutoff, ligand)
        End Function

        Public Function AnalyzeContacts(receptor As Molecule(Of Atom), pose As Pose,
                                        Optional cutoff As Double = 4.5,
                                        Optional ligand As VinaMolecule = Nothing) As List(Of DockingContact)
            Dim result As New List(Of DockingContact)
            If pose Is Nothing OrElse pose.Atoms Is Nothing Then Return result

            For Each pa As PoseAtom In pose.Atoms
                If String.Equals(pa.Element, "H", StringComparison.OrdinalIgnoreCase) Then Continue For

                For Each ra As Atom In receptor.Atoms
                    If String.Equals(ra.Element, "H", StringComparison.OrdinalIgnoreCase) Then Continue For
                    If String.Equals(ra.ResName.Trim(), "HOH", StringComparison.OrdinalIgnoreCase) OrElse ra.IsWater Then Continue For

                    Dim dx As Double = pa.X - ra.X, dy As Double = pa.Y - ra.Y, dz As Double = pa.Z - ra.Z
                    Dim d As Double = Math.Sqrt(dx * dx + dy * dy + dz * dz)

                    If d > cutoff Then Continue For

                    Dim el1 As String = If(pa.Element, "").ToUpperInvariant()
                    Dim el2 As String = If(ra.Element, "").ToUpperInvariant()
                    Dim kind As String = "close_contact"

                    If (el1 = "N" OrElse el1 = "O") AndAlso (el2 = "N" OrElse el2 = "O") AndAlso d <= 3.5 Then
                        kind = "hydrogen_bond_candidate"
                    ElseIf el1 = "C" AndAlso el2 = "C" Then
                        kind = "hydrophobic"
                    End If

                    Call result.Add(New DockingContact With {
                        .LigandAtom = pa.AtomName,
                        .LigandElement = pa.Element,
                        .Chain = ra.ChainID.Trim(),
                        .ResName = ra.ResName.Trim(),
                        .ResSeq = ra.ResSeq,
                        .ProteinAtom = ra.AtomName,
                        .Distance = d,
                        .InteractionType = kind
                    })
                Next
            Next

            Return result.OrderBy(Function(c) c.Distance).ToList()
        End Function

        ''' <summary>Render a 2D ligand-residue contact diagram.</summary>
        Public Sub RenderInteractionMap(contacts As IEnumerable(Of DockingContact), pose As Pose,
                                       ligand As VinaMolecule, pngPath As String,
                                       Optional width As Integer = 1600, Optional height As Integer = 1200,
                                       Optional title As String = Nothing)
            Call ensureImageDriver()
            Call ensureDir(pngPath)
            Dim list As List(Of DockingContact) = contacts.ToList()

            Using g As IGraphics = createRaster(width, height, Color.FromArgb(250, 251, 253))
                ' g.SmoothingMode = SmoothingMode.AntiAlias
                g.Clear(Color.White)
                Using bg As New SolidBrush(Color.FromArgb(250, 251, 253))
                    g.FillRectangle(bg, 0, 0, width, height)
                End Using

                Dim atoms As New List(Of Tuple(Of PoseAtom, Single, Single, Single))

                If pose IsNot Nothing AndAlso pose.Atoms.Count > 0 Then
                    Dim minX As Double = pose.Atoms.Min(Function(a) a.X)
                    Dim maxX As Double = pose.Atoms.Max(Function(a) a.X)
                    Dim minY As Double = pose.Atoms.Min(Function(a) a.Y)
                    Dim maxY As Double = pose.Atoms.Max(Function(a) a.Y)
                    Dim sx As Single = Math.Max(maxX - minX, 0.1)
                    Dim sy As Single = Math.Max(maxY - minY, 0.1)
                    Dim cw As Double = width * 0.28, ch As Double = height * 0.28
                    Dim cx As Double = width * 0.5, cy As Double = height * 0.5

                    For i As Integer = 0 To pose.Atoms.Count - 1
                        Dim pa As PoseAtom = pose.Atoms(i)
                        Dim px As Single = CSng(cx + (pa.X - (minX + maxX) / 2) / sx * cw)
                        Dim py As Single = CSng(cy - (pa.Y - (minY + maxY) / 2) / sy * ch)
                        Call atoms.Add(New Tuple(Of PoseAtom, Single, Single, Single)(pa, px, py, CSng(pa.Z)))
                    Next
                End If

                If ligand IsNot Nothing AndAlso atoms.Count > 0 Then
                    For Each b As Bond In ligand.Bonds
                        If b.A < 0 OrElse b.B < 0 OrElse b.A >= atoms.Count OrElse b.B >= atoms.Count Then Continue For
                        Using pen As New Pen(Color.FromArgb(60, 70, 80), 2.5F)
                            g.DrawLine(pen, atoms(b.A).Item2, atoms(b.A).Item3, atoms(b.B).Item2, atoms(b.B).Item3)
                        End Using
                    Next
                End If

                For Each item In atoms
                    Dim pa As PoseAtom = item.Item1
                    Using brush As New SolidBrush(elementColor(pa.Element))
                        g.FillEllipse(brush, item.Item2 - 10, item.Item3 - 10, 20, 20)
                    End Using
                Next

                ' group contacts by residue
                Dim groups = list.GroupBy(Function(c) $"{c.Chain}:{c.ResName}{c.ResSeq}").Take(24).ToList()
                Dim left As Integer = 0, right As Integer = 0
                Using font As New Font("Arial", 11)
                    For Each grp In groups
                        Dim isLeft As Boolean = (left <= right)
                        Dim x As Single = If(isLeft, 80, width - 260)
                        Dim y As Single = 130 + If(isLeft, left, right) * 38
                        If isLeft Then left += 1 Else right += 1
                        Dim rect As New RectangleF(x, y, 180, 28)
                        Using pen As New Pen(Color.FromArgb(150, 160, 175), 1.5F)
                            Using brush As New SolidBrush(Color.FromArgb(245, 248, 252))
                                g.FillRectangle(brush, rect)
                            End Using
                            g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height)
                        End Using
                        Using brush As New SolidBrush(Color.FromArgb(45, 55, 75))
                            g.DrawString(grp.Key, font, brush, x + 6, y + 5)
                        End Using

                        ' connect to first contact's ligand atom if possible
                        Dim c As DockingContact = grp.OrderBy(Function(d) d.Distance).First()
                        Dim idx As Integer = atoms.FindIndex(Function(a) a.Item1.AtomName = c.LigandAtom)
                        If idx >= 0 Then
                            Using dash As New Pen(Color.FromArgb(190, 120, 90), 1.2F)
                                dash.DashStyle = DashStyle.Dash
                                g.DrawLine(dash, rect.X + rect.Width, rect.Y + rect.Height / 2, atoms(idx).Item2, atoms(idx).Item3)
                            End Using
                        End If
                    Next
                End Using

                Using font As New Font("Arial", Math.Max(12, width \ 55), FontStyle.Bold)
                    Using brush As New SolidBrush(Color.FromArgb(35, 45, 65))
                        g.DrawString(title_or(title, "Ligand-residue contact map"), font, brush, 24, 18)
                    End Using
                End Using
                Call saveRaster(g, pngPath)
            End Using
        End Sub

        Private Sub drawPoseLigandGaussian(g As IGraphics, pose As Pose, ligand As VinaMolecule,
                                           view As GaussianView, fullWidth As Integer, radiusBase As Single)
            If pose Is Nothing OrElse pose.Atoms Is Nothing Then Return

            Dim scale As Single = Math.Max(0.6F, fullWidth / 1600.0F)
            Dim pts As New List(Of Tuple(Of PointF, PoseAtom, Double))

            For Each pa As PoseAtom In pose.Atoms
                Dim p As PointF = view.Project(pa.X, pa.Y, pa.Z)
                Dim dep As Double = view.ProjectDepth(pa.X, pa.Y, pa.Z)
                Call pts.Add(New Tuple(Of PointF, PoseAtom, Double)(p, pa, dep))
            Next

            If ligand IsNot Nothing Then
                For Each b As Bond In ligand.Bonds
                    If b.A < 0 OrElse b.B < 0 OrElse b.A >= pts.Count OrElse b.B >= pts.Count Then Continue For
                    Using pen As New Pen(Color.FromArgb(70, 75, 85), 2.2F * scale)
                        g.DrawLine(pen, pts(b.A).Item1, pts(b.B).Item1)
                    End Using
                Next
            End If

            For Each item In pts.OrderBy(Function(x) x.Item3)
                Dim r As Single = (If(String.Equals(item.Item2.Element, "C", StringComparison.OrdinalIgnoreCase), radiusBase * 0.85F, radiusBase)) * scale
                Dim p As PointF = item.Item1
                Using halo As New SolidBrush(Color.FromArgb(150, 255, 255, 255))
                    g.FillEllipse(halo, p.X - r - 3 * scale, p.Y - r - 3 * scale, (r + 3 * scale) * 2, (r + 3 * scale) * 2)
                End Using
                Using brush As New SolidBrush(elementColor(item.Item2.Element))
                    g.FillEllipse(brush, p.X - r, p.Y - r, r * 2, r * 2)
                End Using
                Using pen As New Pen(Color.FromArgb(35, 40, 50), 1.2F * scale)
                    g.DrawEllipse(pen, p.X - r, p.Y - r, r * 2, r * 2)
                End Using
            Next
        End Sub

        Private Sub drawLigandPdbGaussian(g As IGraphics, ligand As Molecule(Of Atom),
                                          view As GaussianView, fullWidth As Integer)
            Dim scale As Single = Math.Max(0.6F, fullWidth / 1600.0F)
            Dim atoms As List(Of Atom) = ligand.Atoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If atoms.Count = 0 Then Return

            Dim screen As New List(Of PointF)
            For Each a As Atom In atoms
                Call screen.Add(view.Project(a.X, a.Y, a.Z))
            Next

            If ligand.Bonds.Count > 0 Then
                For Each b As Bond In ligand.Bonds
                    If b.A < 0 OrElse b.B < 0 OrElse b.A >= screen.Count OrElse b.B >= screen.Count Then Continue For
                    Using pen As New Pen(Color.FromArgb(70, 75, 85), 2.4F * scale)
                        g.DrawLine(pen, screen(b.A), screen(b.B))
                    End Using
                Next
            End If

            For i As Integer = 0 To atoms.Count - 1
                Dim p As PointF = screen(i)
                Dim r As Single = If(String.Equals(atoms(i).Element, "C", StringComparison.OrdinalIgnoreCase), 6.5F, 8.0F) * scale
                Using halo As New SolidBrush(Color.FromArgb(150, 255, 255, 255))
                    g.FillEllipse(halo, p.X - r - 3 * scale, p.Y - r - 3 * scale, (r + 3 * scale) * 2, (r + 3 * scale) * 2)
                End Using
                Using brush As New SolidBrush(elementColor(atoms(i).Element))
                    g.FillEllipse(brush, p.X - r, p.Y - r, r * 2, r * 2)
                End Using
            Next
        End Sub

        Private Sub drawPlotTitle(g As IGraphics, width As Integer, height As Integer,
                                  title As String, subtitle As String)
            Using titleFont As New Font("Arial", Math.Max(12, width \ 55), FontStyle.Bold)
                Using shadow As New SolidBrush(Color.FromArgb(70, 255, 255, 255))
                    g.DrawString(title, titleFont, shadow, 26, 20)
                End Using
                Using brush As New SolidBrush(Color.FromArgb(35, 45, 65))
                    g.DrawString(title, titleFont, brush, 24, 18)
                End Using
            End Using
            Using subFont As New Font("Arial", Math.Max(10, width \ 100))
                Using brush2 As New SolidBrush(Color.FromArgb(85, 100, 120))
                    g.DrawString(subtitle, subFont, brush2, 24, height - Math.Max(34, height \ 36))
                End Using
            End Using
        End Sub

        Private Function createRaster(width As Integer, height As Integer, fill As Color) As IGraphics
            Return DriverLoad.CreateDefaultRasterGraphics(New Size(width, height), fill)
        End Function

        Private Sub saveRaster(canvas As IGraphics, pngPath As String)
            Call ensureDir(pngPath)
            Dim raster As GdiRasterGraphics = TryCast(canvas, GdiRasterGraphics)
            If raster Is Nothing Then Throw New InvalidOperationException("GDI raster graphics driver is not available")
            Call raster.ImageResource.SaveAs(pngPath)
        End Sub

        Private Function renderSceneOnCanvas(canvas As IGraphics, surfaceAtoms As List(Of Atom), bounds As List(Of Atom),
                                             width As Integer, height As Integer, renderMode As RenderMode,
                                             baseColor As Color, threshold As Single, title As String) As GaussianView
            Select Case renderMode
                Case RenderMode.Cartoon
                    Return CartoonRenderer.DrawOnCanvas(canvas, surfaceAtoms, bounds, width, height, title, False)
                Case RenderMode.Surface
                    Dim scene As GaussianSurfaceScene = GaussianSurfaceRenderer.RenderColored(
                        surfaceAtoms, bounds, width, height, SurfaceColorMode.Uniform, threshold, title)
                    Call canvas.DrawImage(scene.Bitmap, 0, 0, width, height)
                    Return scene.View
                Case Else
                    Return CartoonRenderer.DrawOnCanvas(canvas, surfaceAtoms, bounds, width, height, title, True)
            End Select
        End Function

        Private Function renderProteinScene(surfaceAtoms As List(Of Atom), bounds As List(Of Atom),
                                            width As Integer, height As Integer, renderMode As RenderMode,
                                            baseColor As Color, threshold As Single, title As String) As GaussianSurfaceScene
            Select Case renderMode
                Case RenderMode.Cartoon
                    Return CartoonRenderer.Render(surfaceAtoms, bounds, width, height, title)
                Case RenderMode.Surface
                    Return GaussianSurfaceRenderer.Render(surfaceAtoms, bounds, width, height, baseColor, threshold, title)
                Case Else
                    ' Ribbon (and fallback for modes not supporting docking overlays)
                    Return CartoonRenderer.RenderRibbon(surfaceAtoms, bounds, width, height, title)
            End Select
        End Function

        Private Function parseProteinRenderMode(mode As String) As RenderMode
            Dim token As String = If(mode, "").Trim().ToLowerInvariant()

            Select Case token
                Case "wire", "wireframe" : Return RenderMode.Wireframe
                Case "ball_and_stick", "ball-and-stick", "ball & stick", "ballstick" : Return RenderMode.BallAndStick
                Case "ca", "ca_trace", "ca-trace", "catrace" : Return RenderMode.CaTrace
                Case "cartoon" : Return RenderMode.Cartoon
                Case "surface", "gaussian" : Return RenderMode.Surface
                Case "cpk", "space_filling", "space-filling", "spacefilling" : Return RenderMode.CPK
                Case Else : Return RenderMode.Ribbon
            End Select
        End Function

        Private Function minDistance(a As Atom, pts As List(Of Pt3)) As Double
            Dim best As Double = Double.MaxValue
            For Each p As Pt3 In pts
                Dim dx As Double = a.X - p.X, dy As Double = a.Y - p.Y, dz As Double = a.Z - p.Z
                Dim d As Double = Math.Sqrt(dx * dx + dy * dy + dz * dz)
                If d < best Then best = d
            Next
            Return best
        End Function

        Private Function makeProjector(points As List(Of Pt3), width As Integer, height As Integer,
                                       padding As Single) As Func(Of Pt3, Pt2)
            Dim cx As Double = points.Average(Function(p) p.X)
            Dim cy As Double = points.Average(Function(p) p.Y)
            Dim cz As Double = points.Average(Function(p) p.Z)
            Dim yaw As Double = 0.55, pitch As Double = -0.35

            Dim rotated As New List(Of Pt3)
            For Each p As Pt3 In points
                Dim x As Double = p.X - cx, y As Double = p.Y - cy, z As Double = p.Z - cz
                Dim x1 As Double = x * Math.Cos(yaw) - y * Math.Sin(yaw)
                Dim y1 As Double = x * Math.Sin(yaw) + y * Math.Cos(yaw)
                Dim y2 As Double = y1 * Math.Cos(pitch) - z * Math.Sin(pitch)
                Dim z2 As Double = y1 * Math.Sin(pitch) + z * Math.Cos(pitch)
                Call rotated.Add(New Pt3 With {.X = x1, .Y = y2, .Z = z2})
            Next

            Dim minX As Double = rotated.Min(Function(p) p.X)
            Dim maxX As Double = rotated.Max(Function(p) p.X)
            Dim minY As Double = rotated.Min(Function(p) p.Y)
            Dim maxY As Double = rotated.Max(Function(p) p.Y)
            Dim spanX As Double = Math.Max(maxX - minX, 0.1)
            Dim spanY As Double = Math.Max(maxY - minY, 0.1)
            Dim scale As Double = Math.Min((width - padding * 2) / spanX, (height - padding * 2) / spanY)
            Dim midX As Double = (minX + maxX) / 2
            Dim midY As Double = (minY + maxY) / 2

            Return Function(p As Pt3) As Pt2
                       Dim x As Double = p.X - cx, y As Double = p.Y - cy, z As Double = p.Z - cz
                       Dim x1 As Double = x * Math.Cos(yaw) - y * Math.Sin(yaw)
                       Dim y1 As Double = x * Math.Sin(yaw) + y * Math.Cos(yaw)
                       Dim y2 As Double = y1 * Math.Cos(pitch) - z * Math.Sin(pitch)
                       Dim z2 As Double = y1 * Math.Sin(pitch) + z * Math.Cos(pitch)
                       Return New Pt2 With {
                           .X = CSng(width / 2 + (x1 - midX) * scale),
                           .Y = CSng(height / 2 - (y2 - midY) * scale),
                           .Depth = z2
                       }
                   End Function
        End Function

        Private Function findPose(result As LigandResult, rank As Integer) As Pose
            If result Is Nothing OrElse result.Poses Is Nothing Then Return Nothing
            For Each p As Pose In result.Poses
                If p.Rank = rank Then Return p
            Next
            Dim idx As Integer = Math.Max(0, Math.Min(rank - 1, result.Poses.Count - 1))
            Return result.Poses(idx)
        End Function

        Private Function elementColor(element As String) As Color
            Select Case If(element, "").ToUpperInvariant()
                Case "N" : Return Color.FromArgb(70, 110, 220)
                Case "O" : Return Color.FromArgb(220, 70, 70)
                Case "S" : Return Color.FromArgb(220, 190, 40)
                Case "P" : Return Color.FromArgb(230, 140, 40)
                Case "F", "CL", "BR", "I" : Return Color.FromArgb(60, 170, 90)
                Case "C" : Return Color.FromArgb(105, 105, 115)
                Case Else : Return Color.FromArgb(150, 90, 180)
            End Select
        End Function

        Private Function title_or(value As String, fallback As String) As String
            Return If(String.IsNullOrWhiteSpace(value), fallback, value)
        End Function

        Private Sub ensureDir(file As String)
            Dim dir As String = IO.Path.GetDirectoryName(IO.Path.GetFullPath(file))
            If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)
        End Sub

    End Module

End Namespace
