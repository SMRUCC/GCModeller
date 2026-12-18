Imports System.Drawing
Imports Microsoft.VisualBasic.Imaging
Imports Microsoft.VisualBasic.Imaging.Driver
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures

Namespace Visualization

    ''' <summary>
    ''' Lightweight 3D cartoon/ribbon renderer for predicted protein structures.
    ''' C-alpha trace is converted to a ribbon mesh with heuristic secondary-structure
    ''' colouring (helix red, strand gold, coil blue), depth-sorted and Phong shaded.
    ''' </summary>
    Public Module CartoonRenderer

        Private Enum SecStruct
            Coil
            Helix
            Strand
        End Enum

        Private Class CaNode
            Public Property Chain As String
            Public Property ResSeq As Integer
            Public Property Name As String
            Public Property X As Double
            Public Property Y As Double
            Public Property Z As Double
            Public Property SS As SecStruct = SecStruct.Coil
        End Class

        Private Structure V3
            Public X, Y, Z As Double
        End Structure

        Private Class Quad
            Public Property Pts As PointF()
            Public Property Depth As Double
            Public Property Color As Color
            Public Property Outline As Boolean = True
        End Class

        ''' <summary>
        ''' Render the protein in cartoon representation (helix cylinders, strand arrows, coil ribbon).
        ''' </summary>
        Public Function Render(surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                               width As Integer, height As Integer,
                               Optional title As String = Nothing) As GaussianSurfaceScene
            Return renderScene(surfaceAtoms, boundsAtoms, width, height, title, ribbonOnly:=False)
        End Function

        ''' <summary>
        ''' Render a smoothly curved ribbon following the interpolated C-alpha spline.
        ''' </summary>
        Public Function RenderRibbon(surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                                     width As Integer, height As Integer,
                                     Optional title As String = Nothing) As GaussianSurfaceScene
            Return renderScene(surfaceAtoms, boundsAtoms, width, height, title, ribbonOnly:=True)
        End Function

        Private Function renderScene(surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                                     width As Integer, height As Integer, title As String,
                                     ribbonOnly As Boolean) As GaussianSurfaceScene
            Using canvas As IGraphics = DriverLoad.CreateDefaultRasterGraphics(
                New Size(width, height), Color.FromArgb(247, 250, 254))

                Dim view As GaussianView = DrawOnCanvas(canvas, surfaceAtoms, boundsAtoms, width, height, title, ribbonOnly)
                Dim raster As GdiRasterGraphics = TryCast(canvas, GdiRasterGraphics)

                If raster Is Nothing Then Throw New InvalidOperationException("GDI raster graphics driver is not available")

                Dim copy As New Bitmap(raster.ImageResource)
                Return New GaussianSurfaceScene With {.Bitmap = copy, .View = view}
            End Using
        End Function

        ''' <summary>
        ''' Draw the cartoon/ribbon representation directly onto an existing IGraphics canvas.
        ''' </summary>
        Public Function DrawOnCanvas(canvas As IGraphics, surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                                     width As Integer, height As Integer, title As String,
                                     ribbonOnly As Boolean) As GaussianView
            Dim atoms As List(Of Atom) = surfaceAtoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If atoms.Count = 0 Then Throw New InvalidOperationException("没有可用于 cartoon 渲染的蛋白重原子")

            Dim nodes As List(Of CaNode) = buildCaTrace(atoms)
            If nodes.Count < 2 Then Throw New InvalidOperationException("蛋白 cartoon 渲染需要至少两个 C-alpha 残基")

            Dim segments As List(Of List(Of CaNode)) = splitSegments(nodes)

            For Each seg In segments
                Call assignSecondaryStructure(seg)
            Next

            Dim bounds As List(Of Atom) = boundsAtoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If bounds.Count = 0 Then bounds = atoms

            Dim view As GaussianView = buildView(bounds, width, height)

            ' camera direction in world space (view z axis)
            Dim lightView As New V3 With {.X = -0.42, .Y = 0.58, .Z = -0.7
            }
            Dim ln As Double = Math.Sqrt(lightView.X ^ 2 + lightView.Y ^ 2 + lightView.Z ^ 2)
            lightView.X /= ln : lightView.Y /= ln : lightView.Z /= ln
            Dim light As New V3 With {
                .X = view.R(0)(0) * lightView.X + view.R(1)(0) * lightView.Y + view.R(2)(0) * lightView.Z,
                .Y = view.R(0)(1) * lightView.X + view.R(1)(1) * lightView.Y + view.R(2)(1) * lightView.Z,
                .Z = view.R(0)(2) * lightView.X + view.R(1)(2) * lightView.Y + view.R(2)(2) * lightView.Z
            }

            Dim quads As New List(Of Quad)
            Dim depthMin As Double = Double.MaxValue, depthMax As Double = Double.MinValue

            For Each seg In segments
                If ribbonOnly Then
                    Call buildCurvedRibbonQuads(seg, view, light, quads, depthMin, depthMax)
                Else
                    Dim frames = buildFrames(seg, ribbonOnly)

                    For i As Integer = 0 To seg.Count - 2
                        Dim n0 As CaNode = seg(i)
                        Dim n1 As CaNode = seg(i + 1)
                        Dim minHalf As Double = 2.8 / Math.Max(0.000001, view.Scale)
                        Dim w0 As Double = Math.Max(halfWidth(n0.SS, ribbonOnly), minHalf)
                        Dim w1 As Double = Math.Max(halfWidth(n1.SS, ribbonOnly), minHalf)
                        Dim side0 As V3 = frames.Item2(i)
                        Dim side1 As V3 = frames.Item2(i + 1)
                        Dim a As V3 = New V3 With {.X = n0.X - side0.X * w0, .Y = n0.Y - side0.Y * w0, .Z = n0.Z - side0.Z * w0}
                        Dim b As V3 = New V3 With {.X = n0.X + side0.X * w0, .Y = n0.Y + side0.Y * w0, .Z = n0.Z + side0.Z * w0}
                        Dim c As V3 = New V3 With {.X = n1.X + side1.X * w1, .Y = n1.Y + side1.Y * w1, .Z = n1.Z + side1.Z * w1}
                        Dim d As V3 = New V3 With {.X = n1.X - side1.X * w1, .Y = n1.Y - side1.Y * w1, .Z = n1.Z - side1.Z * w1}

                        Dim normal As V3 = normalize(cross(vsub(b, a), vsub(d, a)))
                        Dim diffuse As Double = Math.Abs(normal.X * light.X + normal.Y * light.Y + normal.Z * light.Z)
                        Dim baseColor As Color = ssColor(If(n0.SS = SecStruct.Coil AndAlso n1.SS <> SecStruct.Coil, n1.SS, n0.SS))
                        Dim shade As Double = 0.38 + 0.72 * diffuse
                        Dim color As Color = Color.FromArgb(
                            ClampColor(baseColor.R * shade + 55 * Math.Pow(diffuse, 8)),
                            ClampColor(baseColor.G * shade + 55 * Math.Pow(diffuse, 8)),
                            ClampColor(baseColor.B * shade + 55 * Math.Pow(diffuse, 8)))

                        Dim pa As PointF = view.Project(a.X, a.Y, a.Z)
                        Dim pb As PointF = view.Project(b.X, b.Y, b.Z)
                        Dim pc As PointF = view.Project(c.X, c.Y, c.Z)
                        Dim pd As PointF = view.Project(d.X, d.Y, d.Z)
                        Dim depth As Double = (view.ProjectDepth(a.X, a.Y, a.Z) + view.ProjectDepth(b.X, b.Y, b.Z) +
                                               view.ProjectDepth(c.X, c.Y, c.Z) + view.ProjectDepth(d.X, d.Y, d.Z)) / 4.0
                        depthMin = Math.Min(depthMin, depth)
                        depthMax = Math.Max(depthMax, depth)

                        Call quads.Add(New Quad With {
                            .Pts = New PointF() {pa, pb, pc, pd},
                            .Depth = depth,
                            .Color = color
                        })
                    Next
                End If
            Next

            Call canvas.Clear(Color.FromArgb(247, 250, 254))

            ' far to near painter order
            For Each q In quads.OrderByDescending(Function(x) x.Depth)
                Using brush As New SolidBrush(q.Color)
                    canvas.FillPolygon(brush, q.Pts)
                End Using
                Dim edgeColor As Color = If(q.Outline, Color.FromArgb(80, 40, 45, 55), q.Color)
                Using pen As New Pen(edgeColor, 1.0F)
                    canvas.DrawPolygon(pen, q.Pts)
                End Using
            Next

            Return view
        End Function

        Private Function buildCaTrace(atoms As List(Of Atom)) As List(Of CaNode)
            Dim result As New List(Of CaNode)
            Dim groups = atoms.GroupBy(Function(a) $"{a.ChainID.Trim()}:{a.ResSeq}:{a.ResName.Trim()}")

            For Each grp In groups
                Dim list As List(Of Atom) = grp.ToList()
                Dim ca As Atom = list.FirstOrDefault(Function(a) String.Equals(If(a.AtomName, "").Trim(), "CA", StringComparison.OrdinalIgnoreCase))
                Dim x As Double, y As Double, z As Double
                Dim sample As Atom = If(ca, list(0))

                If ca IsNot Nothing Then
                    x = ca.X : y = ca.Y : z = ca.Z
                Else
                    x = list.Average(Function(a) a.X)
                    y = list.Average(Function(a) a.Y)
                    z = list.Average(Function(a) a.Z)
                End If

                Call result.Add(New CaNode With {
                    .Chain = If(sample.ChainID, "A").Trim(),
                    .ResSeq = sample.ResSeq,
                    .Name = sample.ResName.Trim(),
                    .X = x, .Y = y, .Z = z
                })
            Next

            Return result.OrderBy(Function(n) n.Chain).ThenBy(Function(n) n.ResSeq).ToList()
        End Function

        Private Function splitSegments(nodes As List(Of CaNode)) As List(Of List(Of CaNode))
            Dim segments As New List(Of List(Of CaNode))
            Dim current As New List(Of CaNode)

            For i As Integer = 0 To nodes.Count - 1
                Dim n As CaNode = nodes(i)

                If current.Count > 0 Then
                    Dim prev As CaNode = current(current.Count - 1)
                    Dim d As Double = dist(prev, n)

                    If Not String.Equals(prev.Chain, n.Chain) OrElse n.ResSeq - prev.ResSeq > 1 OrElse d > 5.2 Then
                        If current.Count >= 2 Then Call segments.Add(current)
                        current = New List(Of CaNode)
                    End If
                End If

                Call current.Add(n)
            Next

            If current.Count >= 2 Then Call segments.Add(current)
            If segments.Count = 0 Then segments.Add(nodes)
            Return segments
        End Function

        Private Sub assignSecondaryStructure(seg As List(Of CaNode))
            Dim n As Integer = seg.Count
            Dim hVotes(n - 1) As Integer
            Dim eVotes(n - 1) As Integer

            For i As Integer = 0 To n - 1
                If i + 3 < n Then
                    Dim d3 As Double = dist(seg(i), seg(i + 3))
                    If d3 >= 4.5 AndAlso d3 <= 6.4 Then
                        For k As Integer = i To i + 3
                            hVotes(k) += 1
                        Next
                    End If
                End If

                If i + 2 < n Then
                    Dim d2 As Double = dist(seg(i), seg(i + 2))
                    If d2 >= 6.1 AndAlso d2 <= 8.6 Then
                        eVotes(i) += 1
                        eVotes(i + 1) += 1
                    End If
                End If
            Next

            For i As Integer = 0 To n - 1
                If hVotes(i) >= 1 AndAlso hVotes(i) >= eVotes(i) Then
                    seg(i).SS = SecStruct.Helix
                ElseIf eVotes(i) >= 1 AndAlso hVotes(i) = 0 Then
                    seg(i).SS = SecStruct.Strand
                Else
                    seg(i).SS = SecStruct.Coil
                End If
            Next

            ' suppress isolated secondary-structure states
            Dim ss(n - 1) As SecStruct
            For i As Integer = 0 To n - 1
                ss(i) = seg(i).SS
            Next

            Dim start As Integer = 0
            While start < n
                Dim [end] As Integer = start
                While [end] + 1 < n AndAlso ss([end] + 1) = ss(start)
                    [end] += 1
                End While

                If ss(start) = SecStruct.Helix AndAlso ([end] - start + 1) < 3 Then
                    For k As Integer = start To [end]
                        seg(k).SS = SecStruct.Coil
                    Next
                ElseIf ss(start) = SecStruct.Strand AndAlso ([end] - start + 1) < 2 Then
                    For k As Integer = start To [end]
                        seg(k).SS = SecStruct.Coil
                    Next
                End If

                start = [end] + 1
            End While
        End Sub

        Private Structure RibbonSample
            Public Property Center As V3
            Public Property Tangent As V3
            Public Property Side As V3
            Public Property Normal As V3
            Public Property HalfWidth As Double
            Public Property Color As Color
        End Structure

        ''' <summary>
        ''' Build a smoothly curved ribbon mesh along the interpolated C-alpha spline.
        ''' </summary>
        Private Sub buildCurvedRibbonQuads(seg As List(Of CaNode), view As GaussianView, light As V3,
                                           quads As List(Of Quad), ByRef depthMin As Double, ByRef depthMax As Double)
            Dim samples As List(Of RibbonSample) = sampleRibbon(seg)
            Dim minHalf As Double = 2.8 / Math.Max(0.000001, view.Scale)

            For i As Integer = 0 To samples.Count - 1
                Dim item As RibbonSample = samples(i)

                If item.HalfWidth < minHalf Then
                    item.HalfWidth = minHalf
                    samples(i) = item
                End If
            Next

            Dim crossSteps As Integer = 4
            Dim bowRatio As Double = 0.30

            For i As Integer = 0 To samples.Count - 2
                Dim s0 As RibbonSample = samples(i)
                Dim s1 As RibbonSample = samples(i + 1)
                Dim baseColor As Color = blendColor(s0.Color, s1.Color, 0.5)

                For k As Integer = 0 To crossSteps - 1
                    Dim u0 As Double = -1.0 + 2.0 * k / crossSteps
                    Dim u1 As Double = -1.0 + 2.0 * (k + 1) / crossSteps
                    Dim um As Double = (u0 + u1) / 2.0

                    Dim a As V3 = ribbonPoint(s0, u0, bowRatio)
                    Dim b As V3 = ribbonPoint(s1, u0, bowRatio)
                    Dim c As V3 = ribbonPoint(s1, u1, bowRatio)
                    Dim d As V3 = ribbonPoint(s0, u1, bowRatio)

                    Dim surfaceNormal As V3 = ribbonNormal(s0, um, bowRatio)
                    Dim diffuse As Double = Math.Abs(dot3(surfaceNormal, light))
                    Dim edgeShade As Double = 1.0 - 0.16 * um * um
                    Dim shade As Double = (0.40 + 0.68 * diffuse) * edgeShade
                    Dim color As Color = Color.FromArgb(
                        ClampColor(baseColor.R * shade + 42 * Math.Pow(diffuse, 10)),
                        ClampColor(baseColor.G * shade + 42 * Math.Pow(diffuse, 10)),
                        ClampColor(baseColor.B * shade + 42 * Math.Pow(diffuse, 10)))

                    Dim depth As Double = (view.ProjectDepth(a.X, a.Y, a.Z) + view.ProjectDepth(b.X, b.Y, b.Z) +
                                           view.ProjectDepth(c.X, c.Y, c.Z) + view.ProjectDepth(d.X, d.Y, d.Z)) / 4.0
                    depthMin = Math.Min(depthMin, depth)
                    depthMax = Math.Max(depthMax, depth)

                    Call quads.Add(New Quad With {
                        .Pts = New PointF() {
                            view.Project(a.X, a.Y, a.Z),
                            view.Project(b.X, b.Y, b.Z),
                            view.Project(c.X, c.Y, c.Z),
                            view.Project(d.X, d.Y, d.Z)
                        },
                        .Depth = depth,
                        .Color = color,
                        .Outline = False
                    })
                Next
            Next
        End Sub

        Private Function sampleRibbon(seg As List(Of CaNode)) As List(Of RibbonSample)
            Dim n As Integer = seg.Count
            Dim points(n - 1) As V3
            Dim halfWidthValue As Double = halfWidth(SecStruct.Coil, True)

            For i As Integer = 0 To n - 1
                points(i) = New V3 With {.X = seg(i).X, .Y = seg(i).Y, .Z = seg(i).Z}
            Next

            Dim subdivisions As Integer = If(n > 400, 3, If(n > 150, 4, 6))
            Dim samples As New List(Of RibbonSample)

            For i As Integer = 0 To n - 2
                Dim p0 As V3 = If(i > 0, points(i - 1), points(0))
                Dim p1 As V3 = points(i)
                Dim p2 As V3 = points(i + 1)
                Dim p3 As V3 = If(i + 2 < n, points(i + 2), points(n - 1))

                For k As Integer = 0 To subdivisions - 1
                    Dim t As Double = k / CDbl(subdivisions)

                    Call samples.Add(New RibbonSample With {
                        .Center = catmullRom(p0, p1, p2, p3, t),
                        .Color = blendColor(ssColor(seg(i).SS), ssColor(seg(i + 1).SS), t)
                    })
                Next
            Next

            Call samples.Add(New RibbonSample With {
                .Center = points(n - 1),
                .Color = ssColor(seg(n - 1).SS)
            })

            Dim tangents(samples.Count - 1) As V3

            For i As Integer = 0 To samples.Count - 1
                Dim earlier As V3 = If(i > 0, samples(i - 1).Center, samples(0).Center)
                Dim later As V3 = If(i < samples.Count - 1, samples(i + 1).Center, samples(samples.Count - 1).Center)
                tangents(i) = normalize(vsub(later, earlier))
            Next

            Dim previousSide As V3 = Nothing
            Dim hasSide As Boolean = False

            For i As Integer = 0 To samples.Count - 1
                Dim tangent As V3 = tangents(i)
                Dim side As V3

                If Not hasSide Then
                    Dim axis As New V3 With {.X = 0, .Y = 0, .Z = 1}
                    If Math.Abs(tangent.Z) > 0.9 Then axis = New V3 With {.X = 1, .Y = 0, .Z = 0}
                    side = normalize(cross(tangent, axis))
                Else
                    Dim projection As Double = dot3(previousSide, tangent)
                    side = New V3 With {
                        .X = previousSide.X - tangent.X * projection,
                        .Y = previousSide.Y - tangent.Y * projection,
                        .Z = previousSide.Z - tangent.Z * projection
                    }

                    If Math.Sqrt(side.X ^ 2 + side.Y ^ 2 + side.Z ^ 2) < 0.0001 Then
                        Dim axis As New V3 With {.X = 0, .Y = 0, .Z = 1}
                        If Math.Abs(tangent.Z) > 0.9 Then axis = New V3 With {.X = 1, .Y = 0, .Z = 0}
                        side = normalize(cross(tangent, axis))
                    Else
                        side = normalize(side)
                    End If
                End If

                Dim sample As RibbonSample = samples(i)
                sample.Tangent = tangent
                sample.Side = side
                sample.Normal = normalize(cross(tangent, side))
                sample.HalfWidth = halfWidthValue
                samples(i) = sample
                previousSide = side
                hasSide = True
            Next

            Return samples
        End Function

        Private Function catmullRom(p0 As V3, p1 As V3, p2 As V3, p3 As V3, t As Double) As V3
            Dim t2 As Double = t * t
            Dim t3 As Double = t2 * t

            Return New V3 With {
                .X = 0.5 * ((2 * p1.X) + (-p0.X + p2.X) * t +
                            (2 * p0.X - 5 * p1.X + 4 * p2.X - p3.X) * t2 +
                            (-p0.X + 3 * p1.X - 3 * p2.X + p3.X) * t3),
                .Y = 0.5 * ((2 * p1.Y) + (-p0.Y + p2.Y) * t +
                            (2 * p0.Y - 5 * p1.Y + 4 * p2.Y - p3.Y) * t2 +
                            (-p0.Y + 3 * p1.Y - 3 * p2.Y + p3.Y) * t3),
                .Z = 0.5 * ((2 * p1.Z) + (-p0.Z + p2.Z) * t +
                            (2 * p0.Z - 5 * p1.Z + 4 * p2.Z - p3.Z) * t2 +
                            (-p0.Z + 3 * p1.Z - 3 * p2.Z + p3.Z) * t3)
            }
        End Function

        Private Function ribbonPoint(sample As RibbonSample, u As Double, bowRatio As Double) As V3
            Dim bow As Double = bowRatio * sample.HalfWidth * (1.0 - u * u)
            Return vadd(vadd(sample.Center, vmul(sample.Side, sample.HalfWidth * u)), vmul(sample.Normal, bow))
        End Function

        Private Function ribbonNormal(sample As RibbonSample, u As Double, bowRatio As Double) As V3
            Dim slope As Double = -2.0 * bowRatio * sample.HalfWidth * u
            Dim across As V3 = vadd(vmul(sample.Side, sample.HalfWidth), vmul(sample.Normal, slope))
            Return normalize(cross(sample.Tangent, across))
        End Function

        Private Function blendColor(a As Color, b As Color, t As Double) As Color
            Dim r As Double = CDbl(a.R) + (CDbl(b.R) - CDbl(a.R)) * t
            Dim g As Double = CDbl(a.G) + (CDbl(b.G) - CDbl(a.G)) * t
            Dim bl As Double = CDbl(a.B) + (CDbl(b.B) - CDbl(a.B)) * t
            Return Color.FromArgb(ClampColor(r), ClampColor(g), ClampColor(bl))
        End Function

        Private Function vadd(a As V3, b As V3) As V3
            Return New V3 With {.X = a.X + b.X, .Y = a.Y + b.Y, .Z = a.Z + b.Z}
        End Function

        Private Function vmul(v As V3, scale As Double) As V3
            Return New V3 With {.X = v.X * scale, .Y = v.Y * scale, .Z = v.Z * scale}
        End Function

        Private Function dot3(a As V3, b As V3) As Double
            Return a.X * b.X + a.Y * b.Y + a.Z * b.Z
        End Function

        Private Function buildFrames(seg As List(Of CaNode), ribbonOnly As Boolean) As Tuple(Of List(Of V3), List(Of V3))
            Dim n As Integer = seg.Count
            Dim tangents(n - 1) As V3

            For i As Integer = 0 To n - 1
                Dim a As Integer = Math.Max(0, i - 1)
                Dim b As Integer = Math.Min(n - 1, i + 1)
                tangents(i) = normalize(New V3 With {
                    .X = seg(b).X - seg(a).X,
                    .Y = seg(b).Y - seg(a).Y,
                    .Z = seg(b).Z - seg(a).Z
                })
            Next

            Dim sides(n - 1) As V3
            Dim axis As New V3 With {.X = 0, .Y = 0, .Z = 1}
            If Math.Abs(tangents(0).Z) > 0.9 Then axis = New V3 With {.X = 1, .Y = 0, .Z = 0}
            sides(0) = normalize(cross(tangents(0), axis))

            Dim twist As Double = 0

            For i As Integer = 1 To n - 1
                Dim t As V3 = tangents(i)
                Dim s As V3 = sides(i - 1)
                Dim dot As Double = s.X * t.X + s.Y * t.Y + s.Z * t.Z
                s = New V3 With {.X = s.X - t.X * dot, .Y = s.Y - t.Y * dot, .Z = s.Z - t.Z * dot}

                If Math.Sqrt(s.X ^ 2 + s.Y ^ 2 + s.Z ^ 2) < 0.0001 Then
                    s = cross(t, axis)
                End If

                s = normalize(s)

                If seg(i).SS = SecStruct.Helix AndAlso Not ribbonOnly Then
                    twist += 1.55 ' ~90 degrees per residue gives a helical ribbon appearance
                    s = rotateAroundAxis(s, t, twist)
                End If

                sides(i) = s
            Next

            Return New Tuple(Of List(Of V3), List(Of V3))(tangents.ToList(), sides.ToList())
        End Function

        Private Function rotateAroundAxis(v As V3, axis As V3, angle As Double) As V3
            Dim cosA As Double = Math.Cos(angle), sinA As Double = Math.Sin(angle)
            Dim dot As Double = v.X * axis.X + v.Y * axis.Y + v.Z * axis.Z
            Dim crossV As V3 = cross(axis, v)
            Return New V3 With {
                .X = v.X * cosA + crossV.X * sinA + axis.X * dot * (1 - cosA),
                .Y = v.Y * cosA + crossV.Y * sinA + axis.Y * dot * (1 - cosA),
                .Z = v.Z * cosA + crossV.Z * sinA + axis.Z * dot * (1 - cosA)
            }
        End Function

        Private Function halfWidth(ss As SecStruct, ribbonOnly As Boolean) As Double
            If ribbonOnly Then Return 0.85

            Select Case ss
                Case SecStruct.Helix : Return 1.45
                Case SecStruct.Strand : Return 1.15
                Case Else : Return 0.68
            End Select
        End Function

        Private Function ssColor(ss As SecStruct) As Color
            Select Case ss
                Case SecStruct.Helix : Return Color.FromArgb(232, 88, 82)
                Case SecStruct.Strand : Return Color.FromArgb(242, 188, 66)
                Case Else : Return Color.FromArgb(112, 156, 206)
            End Select
        End Function

        Private Function buildView(bounds As List(Of Atom), width As Integer, height As Integer) As GaussianView
            Dim yaw As Double = 0.55, pitch As Double = -0.35
            Dim cy As Double = Math.Cos(yaw), sy As Double = Math.Sin(yaw)
            Dim cp As Double = Math.Cos(pitch), sp As Double = Math.Sin(pitch)
            Dim r As Double()() = {New Double(2) {}, New Double(2) {}, New Double(2) {}}
            r(0)(0) = cy : r(0)(1) = -sy : r(0)(2) = 0
            r(1)(0) = sy * cp : r(1)(1) = cy * cp : r(1)(2) = -sp
            r(2)(0) = sy * sp : r(2)(1) = cy * sp : r(2)(2) = cp

            Dim minX As Double = bounds.Min(Function(a) a.X), maxX As Double = bounds.Max(Function(a) a.X)
            Dim minY As Double = bounds.Min(Function(a) a.Y), maxY As Double = bounds.Max(Function(a) a.Y)
            Dim minZ As Double = bounds.Min(Function(a) a.Z), maxZ As Double = bounds.Max(Function(a) a.Z)
            Dim cx As Double = (minX + maxX) / 2, cyy As Double = (minY + maxY) / 2, cz As Double = (minZ + maxZ) / 2

            Dim vminX As Double = Double.MaxValue, vmaxX As Double = Double.MinValue
            Dim vminY As Double = Double.MaxValue, vmaxY As Double = Double.MinValue
            For Each a As Atom In bounds
                Dim dx As Double = a.X - cx, dy As Double = a.Y - cyy, dz As Double = a.Z - cz
                Dim vx As Double = r(0)(0) * dx + r(0)(1) * dy + r(0)(2) * dz
                Dim vy As Double = r(1)(0) * dx + r(1)(1) * dy + r(1)(2) * dz
                vminX = Math.Min(vminX, vx) : vmaxX = Math.Max(vmaxX, vx)
                vminY = Math.Min(vminY, vy) : vmaxY = Math.Max(vmaxY, vy)
            Next

            Dim midX As Double = (vminX + vmaxX) / 2, midY As Double = (vminY + vmaxY) / 2
            Dim spanX As Double = Math.Max(0.1, vmaxX - vminX), spanY As Double = Math.Max(0.1, vmaxY - vminY)
            Dim pad As Double = 1.18
            Dim scale As Double = Math.Min(width / (spanX * pad), height / (spanY * pad))

            Return New GaussianView With {
                .FullWidth = width, .FullHeight = height,
                .InternalWidth = width, .InternalHeight = height,
                .Scale = scale, .MidX = midX, .MidY = midY,
                .CenterX = cx, .CenterY = cyy, .CenterZ = cz,
                .R = r
            }
        End Function

        Private Function dist(a As CaNode, b As CaNode) As Double
            Return Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2 + (a.Z - b.Z) ^ 2)
        End Function

        Private Function vsub(a As V3, b As V3) As V3
            Return New V3 With {.X = a.X - b.X, .Y = a.Y - b.Y, .Z = a.Z - b.Z}
        End Function

        Private Function cross(a As V3, b As V3) As V3
            Return New V3 With {
                .X = a.Y * b.Z - a.Z * b.Y,
                .Y = a.Z * b.X - a.X * b.Z,
                .Z = a.X * b.Y - a.Y * b.X
            }
        End Function

        Private Function normalize(v As V3) As V3
            Dim l As Double = Math.Sqrt(v.X ^ 2 + v.Y ^ 2 + v.Z ^ 2)
            If l < 0.000000001 Then Return New V3 With {.X = 0, .Y = 0, .Z = 1}
            Return New V3 With {.X = v.X / l, .Y = v.Y / l, .Z = v.Z / l}
        End Function

        Private Function ClampColor(v As Double) As Integer
            If Double.IsNaN(v) Then Return 0
            If Double.IsInfinity(v) Then Return If(v > 0, 255, 0)
            If v < 0 Then Return 0
            If v > 255 Then Return 255
            Return CInt(v)
        End Function

    End Module

End Namespace
