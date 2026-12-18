Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Linq
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures

Namespace Visualization

    ''' <summary>
    ''' Property used to colour the molecular surface.
    ''' </summary>
    Public Enum SurfaceColorMode
        Uniform
        Element
        BFactor
        Charge
        Chain
        Hydrophobicity
    End Enum

    ''' <summary>Camera/view transform shared by the surface rasterizer and overlay drawing.</summary>
    Public Class GaussianView
        Public Property FullWidth As Integer
        Public Property FullHeight As Integer
        Public Property InternalWidth As Integer
        Public Property InternalHeight As Integer
        Public Property Scale As Double
        Public Property MidX As Double
        Public Property MidY As Double
        Public Property CenterX As Double
        Public Property CenterY As Double
        Public Property CenterZ As Double
        Public Property R As Double()()

        Public Function Project(x As Double, y As Double, z As Double) As PointF
            Dim dx As Double = x - CenterX, dy As Double = y - CenterY, dz As Double = z - CenterZ
            Dim vx As Double = R(0)(0) * dx + R(0)(1) * dy + R(0)(2) * dz
            Dim vy As Double = R(1)(0) * dx + R(1)(1) * dy + R(1)(2) * dz
            Dim sx As Double = InternalWidth / 2.0 + (vx - MidX) * Scale
            Dim sy As Double = InternalHeight / 2.0 - (vy - MidY) * Scale
            Dim kx As Double = FullWidth / CDbl(InternalWidth)
            Dim ky As Double = FullHeight / CDbl(InternalHeight)
            Return New PointF(CSng(sx * kx), CSng(sy * ky))
        End Function

        Public Function ProjectDepth(x As Double, y As Double, z As Double) As Double
            Dim dx As Double = x - CenterX, dy As Double = y - CenterY, dz As Double = z - CenterZ
            Return R(2)(0) * dx + R(2)(1) * dy + R(2)(2) * dz
        End Function
    End Class

    Public Class GaussianSurfaceScene
        Public Property Bitmap As Bitmap
        Public Property View As GaussianView
    End Class

    ''' <summary>
    ''' CPU 3D Gaussian molecular-surface renderer. Atom centers contribute exp(-d²/2σ²)
    ''' densities into a bounded voxel grid; an isosurface is ray-marched and Phong-shaded.
    ''' </summary>
    Public Module GaussianSurfaceRenderer

        Private Structure V3
            Public X, Y, Z As Double
        End Structure

        ''' <summary>
        ''' Render a uniformly coloured Gaussian molecular surface.
        ''' </summary>
        Public Function Render(surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                               width As Integer, height As Integer,
                               Optional baseColor As Color = Nothing,
                               Optional threshold As Single = 0.36F,
                               Optional title As String = Nothing) As GaussianSurfaceScene
            Return renderCore(surfaceAtoms, boundsAtoms, width, height, baseColor, threshold,
                              SurfaceColorMode.Uniform, title)
        End Function

        ''' <summary>
        ''' Render a Gaussian molecular surface coloured by an atom/residue property.
        ''' </summary>
        Public Function RenderColored(surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                                      width As Integer, height As Integer,
                                      Optional mode As SurfaceColorMode = SurfaceColorMode.Element,
                                      Optional threshold As Single = 0.36F,
                                      Optional title As String = Nothing) As GaussianSurfaceScene
            Return renderCore(surfaceAtoms, boundsAtoms, width, height, Nothing, threshold, mode, title)
        End Function

        Private Function renderCore(surfaceAtoms As IEnumerable(Of Atom), boundsAtoms As IEnumerable(Of Atom),
                                    width As Integer, height As Integer, baseColor As Color,
                                    threshold As Single, colorMode As SurfaceColorMode,
                                    title As String) As GaussianSurfaceScene
            Dim atoms As List(Of Atom) = surfaceAtoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If atoms.Count = 0 Then Throw New InvalidOperationException("没有可用于高斯表面渲染的蛋白重原子")

            Dim bounds As List(Of Atom) = boundsAtoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).ToList()
            If bounds.Count = 0 Then bounds = atoms

            If baseColor.IsEmpty Then baseColor = Color.FromArgb(128, 166, 212)

            Dim sigma As Double = 1.85
            ' grid bounds from surface atoms expanded by margin
            Dim minX As Double = atoms.Min(Function(a) a.X) - sigma * 3.0
            Dim maxX As Double = atoms.Max(Function(a) a.X) + sigma * 3.0
            Dim minY As Double = atoms.Min(Function(a) a.Y) - sigma * 3.0
            Dim maxY As Double = atoms.Max(Function(a) a.Y) + sigma * 3.0
            Dim minZ As Double = atoms.Min(Function(a) a.Z) - sigma * 3.0
            Dim maxZ As Double = atoms.Max(Function(a) a.Z) + sigma * 3.0

            Dim spanX As Double = Math.Max(0.1, maxX - minX)
            Dim spanY As Double = Math.Max(0.1, maxY - minY)
            Dim spanZ As Double = Math.Max(0.1, maxZ - minZ)
            Dim spacing As Double = Math.Max(spanX, Math.Max(spanY, spanZ)) / 68.0
            If spacing < 0.55 Then spacing = 0.55
            Dim gx As Integer = Math.Min(110, Math.Max(8, CInt(Math.Ceiling(spanX / spacing)) + 1))
            Dim gy As Integer = Math.Min(110, Math.Max(8, CInt(Math.Ceiling(spanY / spacing)) + 1))
            Dim gz As Integer = Math.Min(110, Math.Max(8, CInt(Math.Ceiling(spanZ / spacing)) + 1))

            Dim density((gx * gy * gz) - 1) As Single
            Dim nearest((gx * gy * gz) - 1) As Integer
            Dim bestContribution((gx * gy * gz) - 1) As Single
            Dim cutoff As Double = sigma * 3.0
            Dim inv2s2 As Double = 1.0 / (2.0 * sigma * sigma)
            Dim radiusCells As Integer = Math.Max(1, CInt(Math.Ceiling(cutoff / spacing)))

            For atomIndex As Integer = 0 To atoms.Count - 1
                Dim a As Atom = atoms(atomIndex)
                Dim gcx As Integer = CInt(Math.Round((a.X - minX) / spacing))
                Dim gcy As Integer = CInt(Math.Round((a.Y - minY) / spacing))
                Dim gcz As Integer = CInt(Math.Round((a.Z - minZ) / spacing))
                Dim x0 As Integer = Math.Max(0, gcx - radiusCells)
                Dim x1 As Integer = Math.Min(gx - 1, gcx + radiusCells)
                Dim y0 As Integer = Math.Max(0, gcy - radiusCells)
                Dim y1 As Integer = Math.Min(gy - 1, gcy + radiusCells)
                Dim z0 As Integer = Math.Max(0, gcz - radiusCells)
                Dim z1 As Integer = Math.Min(gz - 1, gcz + radiusCells)

                For ix As Integer = x0 To x1
                    Dim wx As Double = minX + ix * spacing - a.X
                    Dim dx2 As Double = wx * wx

                    For iy As Integer = y0 To y1
                        Dim wy As Double = minY + iy * spacing - a.Y
                        Dim dy2 As Double = wy * wy

                        If dx2 + dy2 > cutoff * cutoff Then Continue For

                        Dim rowOffset As Integer = (ix * gy + iy) * gz

                        For iz As Integer = z0 To z1
                            Dim wz As Double = minZ + iz * spacing - a.Z
                            Dim r2 As Double = dx2 + dy2 + wz * wz

                            If r2 > cutoff * cutoff Then Continue For

                            Dim contribution As Single = CSng(Math.Exp(-r2 * inv2s2))
                            Dim cell As Integer = rowOffset + iz

                            density(cell) += contribution

                            If contribution > bestContribution(cell) Then
                                bestContribution(cell) = contribution
                                nearest(cell) = atomIndex
                            End If
                        Next
                    Next
                Next
            Next

            ' camera basis: yaw/pitch rotation matrix
            Dim yaw As Double = 0.55, pitch As Double = -0.35
            Dim cy As Double = Math.Cos(yaw), sy As Double = Math.Sin(yaw)
            Dim cp As Double = Math.Cos(pitch), sp As Double = Math.Sin(pitch)
            Dim r As Double()() = {New Double(2) {}, New Double(2) {}, New Double(2) {}}
            r(0)(0) = cy : r(0)(1) = -sy : r(0)(2) = 0
            r(1)(0) = sy * cp : r(1)(1) = cy * cp : r(1)(2) = -sp
            r(2)(0) = sy * sp : r(2)(1) = cy * sp : r(2)(2) = cp

            Dim centerX As Double = (minX + maxX) / 2.0
            Dim centerY As Double = (minY + maxY) / 2.0
            Dim centerZ As Double = (minZ + maxZ) / 2.0

            ' view bounds from bounds atoms (includes ligand when present)
            Dim viewMinX As Double = Double.MaxValue, viewMaxX As Double = Double.MinValue
            Dim viewMinY As Double = Double.MaxValue, viewMaxY As Double = Double.MinValue
            Dim viewMinZ As Double = Double.MaxValue, viewMaxZ As Double = Double.MinValue

            For Each a As Atom In bounds
                Dim dx As Double = a.X - centerX, dy As Double = a.Y - centerY, dz As Double = a.Z - centerZ
                Dim vx As Double = r(0)(0) * dx + r(0)(1) * dy + r(0)(2) * dz
                Dim vy As Double = r(1)(0) * dx + r(1)(1) * dy + r(1)(2) * dz
                Dim vz As Double = r(2)(0) * dx + r(2)(1) * dy + r(2)(2) * dz
                viewMinX = Math.Min(viewMinX, vx) : viewMaxX = Math.Max(viewMaxX, vx)
                viewMinY = Math.Min(viewMinY, vy) : viewMaxY = Math.Max(viewMaxY, vy)
                viewMinZ = Math.Min(viewMinZ, vz) : viewMaxZ = Math.Max(viewMaxZ, vz)
            Next

            Dim midX As Double = (viewMinX + viewMaxX) / 2.0
            Dim midY As Double = (viewMinY + viewMaxY) / 2.0
            Dim viewSpanX As Double = Math.Max(0.1, viewMaxX - viewMinX)
            Dim viewSpanY As Double = Math.Max(0.1, viewMaxY - viewMinY)
            Dim pad As Double = 1.16
            Dim internalW As Integer = Math.Min(width, 640)
            Dim internalH As Integer = Math.Max(1, CInt(Math.Round(internalW * height / CDbl(width))))
            If internalH > 640 Then
                internalH = 640
                internalW = Math.Max(1, CInt(Math.Round(internalH * width / CDbl(height))))
            End If

            Dim scale As Double = Math.Min(internalW / (viewSpanX * pad), internalH / (viewSpanY * pad))
            Dim view As New GaussianView With {
                .FullWidth = width, .FullHeight = height,
                .InternalWidth = internalW, .InternalHeight = internalH,
                .Scale = scale, .MidX = midX, .MidY = midY,
                .CenterX = centerX, .CenterY = centerY, .CenterZ = centerZ,
                .R = r
            }

            ' light direction in world coordinates: from upper-left-front in view space
            Dim lvx As Double = -0.38, lvy As Double = 0.55, lvz As Double = -0.74
            Dim lnorm As Double = Math.Sqrt(lvx * lvx + lvy * lvy + lvz * lvz)
            lvx /= lnorm : lvy /= lnorm : lvz /= lnorm
            Dim lwx As Double = r(0)(0) * lvx + r(1)(0) * lvy + r(2)(0) * lvz
            Dim lwy As Double = r(0)(1) * lvx + r(1)(1) * lvy + r(2)(1) * lvz
            Dim lwz As Double = r(0)(2) * lvx + r(1)(2) * lvy + r(2)(2) * lvz

            Dim stepZ As Double = Math.Max(0.3, spacing * 0.45)
            ' world step corresponding to +1 unit view z = R^T * (0,0,1)
            Dim wdx As Double = r(2)(0), wdy As Double = r(2)(1), wdz As Double = r(2)(2)
            ' pixel origin world for view (vx, vy, viewMinZ):
            ' world = center + R^T * [vx, vy, viewMinZ]

            Dim bmp As New Bitmap(internalW, internalH, PixelFormat.Format24bppRgb)

            Using g As Graphics = Graphics.FromImage(bmp)
                Using bg As New LinearGradientBrush(New Rectangle(0, 0, internalW, internalH),
                                                   Color.FromArgb(250, 252, 255), Color.FromArgb(235, 240, 248), 90.0F)
                    g.FillRectangle(bg, 0, 0, internalW, internalH)
                End Using
            End Using

            Dim bits As System.Drawing.Imaging.BitmapData = bmp.LockBits(New Rectangle(0, 0, internalW, internalH),
                                                                         ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb)
            Try
                Dim stride As Integer = bits.Stride
                Dim buffer(bits.Stride * internalH - 1) As Byte
                System.Runtime.InteropServices.Marshal.Copy(bits.Scan0, buffer, 0, buffer.Length)
                Dim minB As Double = If(atoms.Count > 0, atoms.Min(Function(a) a.TempFactor), 0)
                Dim maxB As Double = If(atoms.Count > 0, atoms.Max(Function(a) a.TempFactor), 1)

                If maxB - minB < 0.0001 Then maxB = minB + 1

                For py As Integer = 0 To internalH - 1
                    Dim vy As Double = midY - (py - internalH / 2.0) / scale
                    Dim rowOffset As Integer = py * stride

                    For px As Integer = 0 To internalW - 1
                        Dim vx As Double = midX + (px - internalW / 2.0) / scale
                        ' world origin at view z = viewMinZ - step
                        Dim wz0 As Double = viewMinZ - stepZ
                        Dim wx As Double = centerX + r(0)(0) * vx + r(1)(0) * vy + r(2)(0) * wz0
                        Dim wy As Double = centerY + r(0)(1) * vx + r(1)(1) * vy + r(2)(1) * wz0
                        Dim wz As Double = centerZ + r(0)(2) * vx + r(1)(2) * vy + r(2)(2) * wz0

                        Dim prevDensity As Single = 0
                        Dim hit As Boolean = False
                        Dim hx As Double = 0, hy As Double = 0, hz As Double = 0

                        Dim zSteps As Integer = CInt(Math.Ceiling((viewMaxZ - viewMinZ + stepZ * 2) / stepZ))

                        For s As Integer = 0 To zSteps
                            Dim fx As Double = (wx - minX) / spacing
                            Dim fy As Double = (wy - minY) / spacing
                            Dim fz As Double = (wz - minZ) / spacing
                            Dim d As Single = SampleDensity(density, gx, gy, gz, fx, fy, fz)

                            If d >= threshold Then
                                Dim t As Double = 0.5
                                If d > prevDensity Then t = (threshold - prevDensity) / (d - prevDensity)
                                If t < 0 Then t = 0
                                If t > 1 Then t = 1
                                ' previous step point + t * step
                                hx = wx - wdx * stepZ * (1 - t)
                                hy = wy - wdy * stepZ * (1 - t)
                                hz = wz - wdz * stepZ * (1 - t)
                                hit = True
                                Exit For
                            End If

                            prevDensity = d
                            wx += wdx * stepZ
                            wy += wdy * stepZ
                            wz += wdz * stepZ
                        Next

                        If Not hit Then Continue For

                        ' density gradient at hit (central differences with trilinear sampling)
                        Dim fhx As Double = (hx - minX) / spacing
                        Dim fhy As Double = (hy - minY) / spacing
                        Dim fhz As Double = (hz - minZ) / spacing

                        Dim br As Integer, bgc As Integer, bb As Integer

                        If colorMode = SurfaceColorMode.Uniform Then
                            br = baseColor.R : bgc = baseColor.G : bb = baseColor.B
                        Else
                            Dim atomId As Integer = SampleNearest(nearest, gx, gy, gz, fhx, fhy, fhz)
                            Dim surfaceColor As Color = PropertyColor(atoms(atomId), colorMode, minB, maxB)

                            br = surfaceColor.R : bgc = surfaceColor.G : bb = surfaceColor.B
                        End If

                        Dim gxv As Double = SampleDensity(density, gx, gy, gz, fhx + 1, fhy, fhz) - SampleDensity(density, gx, gy, gz, fhx - 1, fhy, fhz)
                        Dim gyv As Double = SampleDensity(density, gx, gy, gz, fhx, fhy + 1, fhz) - SampleDensity(density, gx, gy, gz, fhx, fhy - 1, fhz)
                        Dim gzv As Double = SampleDensity(density, gx, gy, gz, fhx, fhy, fhz + 1) - SampleDensity(density, gx, gy, gz, fhx, fhy, fhz - 1)
                        ' outward normal = -gradient
                        Dim nx As Double = -gxv, ny As Double = -gyv, nz As Double = -gzv
                        Dim nlen As Double = Math.Sqrt(nx * nx + ny * ny + nz * nz)
                        If nlen < 0.000001 Then
                            nx = 0 : ny = 0 : nz = 1
                        Else
                            nx /= nlen : ny /= nlen : nz /= nlen
                        End If

                        Dim diff As Double = Math.Max(0.0, nx * lwx + ny * lwy + nz * lwz)
                        ' half vector: view direction in world is -R^T(0,0,1); light direction is L
                        Dim evx As Double = 0, evy As Double = 0, evz As Double = 1
                        Dim hxw As Double = lwx - r(2)(0), hyw As Double = lwy - r(2)(1), hzw As Double = lwz - r(2)(2)
                        Dim hlen As Double = Math.Sqrt(hxw * hxw + hyw * hyw + hzw * hzw)
                        If hlen > 0.000001 Then
                            hxw /= hlen : hyw /= hlen : hzw /= hlen
                        End If
                        Dim spec As Double = Math.Max(0.0, nx * hxw + ny * hyw + nz * hzw)
                        spec = 0.38 * Math.Pow(spec, 28.0)
                        Dim depth As Double = r(2)(0) * (hx - centerX) + r(2)(1) * (hy - centerY) + r(2)(2) * (hz - centerZ)
                        Dim depthFrac As Double = Math.Max(0, Math.Min(1, (depth - viewMinZ) / Math.Max(0.01, viewMaxZ - viewMinZ)))
                        Dim shade As Double = (0.34 + 0.72 * diff) * (1.04 - 0.16 * depthFrac)

                        Dim cr As Integer = ClampInt(br * shade + 255 * spec)
                        Dim cg As Integer = ClampInt(bgc * shade + 255 * spec)
                        Dim cb As Integer = ClampInt(bb * shade + 255 * spec)

                        Dim p As Integer = rowOffset + px * 3
                        buffer(p) = CByte(cb)
                        buffer(p + 1) = CByte(cg)
                        buffer(p + 2) = CByte(cr)
                    Next
                Next

                System.Runtime.InteropServices.Marshal.Copy(buffer, 0, bits.Scan0, buffer.Length)
            Finally
                bmp.UnlockBits(bits)
            End Try

            ' upscale surface raster to requested full resolution
            Dim full As New Bitmap(width, height, PixelFormat.Format24bppRgb)
            Using g As Graphics = Graphics.FromImage(full)
                g.InterpolationMode = InterpolationMode.HighQualityBicubic
                g.PixelOffsetMode = PixelOffsetMode.HighQuality
                g.DrawImage(bmp, New Rectangle(0, 0, width, height))
            End Using
            bmp.Dispose()

            Return New GaussianSurfaceScene With {.Bitmap = full, .View = view}
        End Function

        Private Function SampleDensity(density As Single(), gx As Integer, gy As Integer, gz As Integer,
                                       fx As Double, fy As Double, fz As Double) As Single
            If fx < 0 OrElse fy < 0 OrElse fz < 0 OrElse fx > gx - 1 OrElse fy > gy - 1 OrElse fz > gz - 1 Then Return 0

            Dim x0 As Integer = CInt(Math.Floor(fx))
            Dim y0 As Integer = CInt(Math.Floor(fy))
            Dim z0 As Integer = CInt(Math.Floor(fz))
            Dim x1 As Integer = Math.Min(gx - 1, x0 + 1)
            Dim y1 As Integer = Math.Min(gy - 1, y0 + 1)
            Dim z1 As Integer = Math.Min(gz - 1, z0 + 1)
            Dim tx As Double = fx - x0, ty As Double = fy - y0, tz As Double = fz - z0

            Dim c000 As Double = density((x0 * gy + y0) * gz + z0)
            Dim c100 As Double = density((x1 * gy + y0) * gz + z0)
            Dim c010 As Double = density((x0 * gy + y1) * gz + z0)
            Dim c110 As Double = density((x1 * gy + y1) * gz + z0)
            Dim c001 As Double = density((x0 * gy + y0) * gz + z1)
            Dim c101 As Double = density((x1 * gy + y0) * gz + z1)
            Dim c011 As Double = density((x0 * gy + y1) * gz + z1)
            Dim c111 As Double = density((x1 * gy + y1) * gz + z1)

            Dim c00 As Double = c000 * (1 - tx) + c100 * tx
            Dim c10 As Double = c010 * (1 - tx) + c110 * tx
            Dim c01 As Double = c001 * (1 - tx) + c101 * tx
            Dim c11 As Double = c011 * (1 - tx) + c111 * tx
            Dim c0 As Double = c00 * (1 - ty) + c10 * ty
            Dim c1 As Double = c01 * (1 - ty) + c11 * ty
            Return CSng(c0 * (1 - tz) + c1 * tz)
        End Function

        Private Function SampleNearest(nearest As Integer(), gx As Integer, gy As Integer, gz As Integer,
                                       fx As Double, fy As Double, fz As Double) As Integer
            If fx < 0 OrElse fy < 0 OrElse fz < 0 OrElse fx > gx - 1 OrElse fy > gy - 1 OrElse fz > gz - 1 Then Return 0

            Dim x0 As Integer = Math.Min(gx - 1, Math.Max(0, CInt(Math.Round(fx))))
            Dim y0 As Integer = Math.Min(gy - 1, Math.Max(0, CInt(Math.Round(fy))))
            Dim z0 As Integer = Math.Min(gz - 1, Math.Max(0, CInt(Math.Round(fz))))
            Return nearest((x0 * gy + y0) * gz + z0)
        End Function

        Private Function ParseHex(hex As String, fallback As Color) As Color
            If String.IsNullOrWhiteSpace(hex) Then Return fallback

            Dim text As String = hex.Trim()

            If text.StartsWith("#"c) Then text = text.Substring(1)
            If text.Length <> 6 Then Return fallback

            Dim value As Integer = 0

            If Not Integer.TryParse(text, Globalization.NumberStyles.HexNumber, Nothing, value) Then Return fallback

            Return Color.FromArgb(255, (value >> 16) And &HFF, (value >> 8) And &HFF, value And &HFF)
        End Function

        Private Function Diverging(value As Double) As Color
            Dim t As Double = Math.Max(0.0, Math.Min(1.0, value))

            If t < 0.5 Then
                Dim k As Double = t * 2
                Return Color.FromArgb(
                    ClampInt(70 + 175 * k), ClampInt(120 + 125 * k), ClampInt(220 + 25 * k))
            Else
                Dim k As Double = (t - 0.5) * 2
                Return Color.FromArgb(
                    ClampInt(245 - 20 * k), ClampInt(245 - 165 * k), ClampInt(245 - 175 * k))
            End If
        End Function

        Private Function PropertyColor(atom As Atom, mode As SurfaceColorMode,
                                       minB As Double, maxB As Double) As Color
            Select Case mode
                Case SurfaceColorMode.Element
                    Return ParseHex(ElementTable.CpkColor(atom.Element), Color.Gray)

                Case SurfaceColorMode.BFactor
                    Return Diverging((atom.TempFactor - minB) / (maxB - minB))

                Case SurfaceColorMode.Charge
                    Return Diverging((atom.Charge + 1.0) / 2.0)

                Case SurfaceColorMode.Chain
                    Dim palette As Color() = {
                        Color.FromArgb(88, 152, 219), Color.FromArgb(228, 104, 86),
                        Color.FromArgb(112, 186, 128), Color.FromArgb(188, 132, 208),
                        Color.FromArgb(224, 178, 88), Color.FromArgb(110, 190, 190)
                    }
                    Dim text As String = If(atom.ChainID, " ").Trim()
                    Dim code As Integer = If(String.IsNullOrEmpty(text), 0, AscW(text(0)))
                    Return palette(Math.Abs(code) Mod palette.Length)

                Case SurfaceColorMode.Hydrophobicity
                    Dim name As String = If(atom.ResName, "").Trim().ToUpperInvariant()
                    Dim hydrophobic As Boolean = {"ALA", "VAL", "LEU", "ILE", "PHE", "TRP", "MET", "PRO", "GLY"}.Contains(name)
                    Return If(hydrophobic, Color.FromArgb(242, 166, 92), Color.FromArgb(126, 178, 226))

                Case Else
                    Return Color.FromArgb(128, 166, 212)
            End Select
        End Function

        Private Function ClampInt(v As Double) As Integer
            If v < 0 Then Return 0
            If v > 255 Then Return 255
            Return CInt(v)
        End Function

    End Module

End Namespace
