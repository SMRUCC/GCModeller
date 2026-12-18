Imports System.Globalization
Imports System.Linq
Imports SMRUCC.genomics.Molecule.SMILES
Imports SMRUCC.genomics.Molecule.SMILES.Graph

Namespace Kcat

    ''' <summary>
    ''' 把代谢物的 SMILES 结构式编码为固定尺寸的多通道二维「分子图像」矩阵。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 编码流程：解析 SMILES 得到分子图，生成 2D 平面布局坐标，把坐标归一化并居中之后栅格化到
    ''' <c>GridSize × GridSize</c> 的网格上，每个原子写入元素类别、形式电荷、芳香性、原子度、
    ''' 氢原子数与键级和等通道，每条化学键再用 Bresenham 直线写入键通道。
    ''' </para>
    ''' <para>
    ''' 当 2D 布局失败（分子过于刚性、坐标退化或解析异常）时，自动回退为「原子下标邻接矩阵」的
    ''' 栅格化形式，保证任何可解析的分子都能产出确定形状的矩阵。
    ''' </para>
    ''' </remarks>
    Public Class MoleculeGridEncoder

        ''' <summary>碳原子通道。</summary>
        Public Const ChCarbon As Integer = 0
        ''' <summary>氮原子通道。</summary>
        Public Const ChNitrogen As Integer = 1
        ''' <summary>氧原子通道。</summary>
        Public Const ChOxygen As Integer = 2
        ''' <summary>硫原子通道。</summary>
        Public Const ChSulfur As Integer = 3
        ''' <summary>磷原子通道。</summary>
        Public Const ChPhosphorus As Integer = 4
        ''' <summary>卤素通道（F/Cl/Br/I）。</summary>
        Public Const ChHalogen As Integer = 5
        ''' <summary>其它元素通道。</summary>
        Public Const ChOther As Integer = 6
        ''' <summary>形式电荷通道。</summary>
        Public Const ChCharge As Integer = 7
        ''' <summary>芳香性通道。</summary>
        Public Const ChAromatic As Integer = 8
        ''' <summary>原子度通道。</summary>
        Public Const ChDegree As Integer = 9
        ''' <summary>氢原子数通道。</summary>
        Public Const ChHydrogen As Integer = 10
        ''' <summary>键级和（价态）通道。</summary>
        Public Const ChValence As Integer = 11
        ''' <summary>化学键连线通道。</summary>
        Public Const ChBond As Integer = 12
        ''' <summary>通道总数。</summary>
        Public Const ChannelCount As Integer = 13

        ''' <summary>编码参数。</summary>
        Public ReadOnly Property Options As MoleculeMatrixOptions

        ''' <summary>输出矩阵的边长。</summary>
        Public ReadOnly Property GridSize As Integer
            Get
                Return Options.GridSize
            End Get
        End Property

        ''' <summary>输出的通道数量。</summary>
        Public ReadOnly Property ChannelCount_ As Integer
            Get
                Return ChannelCount
            End Get
        End Property

        ''' <summary>编码缓存允许的最大条目数，超过之后不再写入（只读命中）。</summary>
        Private Const MaxCacheEntries As Integer = 4096

        ''' <summary>
        ''' 跨实例共享的编码缓存。同一个 SMILES 常常同时作为底物与产物出现，
        ''' 共享之后第二次编码无需重新做 2D 布局。
        ''' </summary>
        Private Shared ReadOnly SharedCache As New Dictionary(Of String, Double())(StringComparer.Ordinal)

        ''' <summary>已知无法解析的 SMILES，避免重复尝试。</summary>
        Private Shared ReadOnly SharedMisses As New HashSet(Of String)(StringComparer.Ordinal)

        Private Shared ReadOnly CacheLock As New Object()

        ''' <summary>本实例的缓存键前缀；不同网格尺寸与布局参数的编码结果不可混用。</summary>
        Private ReadOnly cacheKeyPrefix As String

        ''' <summary>创建一个代谢物编码器。</summary>
        ''' <param name="options">编码参数；为空时使用默认参数。</param>
        Public Sub New(Optional options As MoleculeMatrixOptions = Nothing)
            Me.Options = If(options, New MoleculeMatrixOptions())
            Me.cacheKeyPrefix = $"{Options.GridSize}x{Options.LayoutSeed}x{Options.LayoutIterations}x" &
                                Options.Padding.ToString("R", CultureInfo.InvariantCulture)
        End Sub

        ''' <summary>返回全部通道的名称，顺序与矩阵的通道下标一致。</summary>
        ''' <returns>长度为 <see cref="ChannelCount"/> 的名称数组。</returns>
        Public Shared Function ChannelNames() As String()
            Return New String() {
                "carbon", "nitrogen", "oxygen", "sulfur", "phosphorus", "halogen", "other",
                "charge", "aromatic", "degree", "hydrogen", "valence", "bond"
            }
        End Function

        ''' <summary>
        ''' 把 SMILES 编码为扁平的分子图像张量，结果按「编码参数 + SMILES」缓存。
        ''' </summary>
        ''' <param name="smiles">代谢物的 SMILES 结构式。</param>
        ''' <returns>长度为 <c>GridSize * GridSize * ChannelCount</c> 的扁平数组。</returns>
        Public Function Encode(smiles As String) As Double()
            Dim parsed As Boolean
            Dim image As Double() = encodeCached(smiles, parsed)

            Return If(image Is Nothing, emptyImage(), image)
        End Function

        ''' <summary>
        ''' 把 SMILES 编码为扁平张量；空值或无法解析时返回全零图像，并通过
        ''' <paramref name="parsed"/> 报告是否真的解析成功。
        ''' </summary>
        ''' <param name="smiles">代谢物的 SMILES 结构式。</param>
        ''' <param name="parsed">是否成功解析并栅格化。</param>
        ''' <returns>长度为 <c>GridSize * GridSize * ChannelCount</c> 的扁平数组。</returns>
        Public Function EncodeOrZeros(smiles As String, ByRef parsed As Boolean) As Double()
            Dim image As Double() = encodeCached(smiles, parsed)

            Return If(image Is Nothing, emptyImage(), image)
        End Function

        ''' <summary>缓存命中的编码路径。</summary>
        Private Function encodeCached(smiles As String, ByRef parsed As Boolean) As Double()
            parsed = False

            If String.IsNullOrWhiteSpace(smiles) Then
                Return Nothing
            End If

            Dim key As String = cacheKeyPrefix & "|" & smiles.Trim()
            Dim image As Double() = Nothing

            SyncLock CacheLock
                If SharedCache.TryGetValue(key, image) Then
                    parsed = True
                    Return DirectCast(image.Clone(), Double())
                End If
                If SharedMisses.Contains(key) Then
                    Return Nothing
                End If
            End SyncLock

            Dim [error] As String = Nothing

            If Not TryEncode(smiles.Trim(), image, [error]) Then
                image = Nothing
            End If

            SyncLock CacheLock
                If image Is Nothing Then
                    If SharedMisses.Count < MaxCacheEntries Then Call SharedMisses.Add(key)
                ElseIf SharedCache.Count < MaxCacheEntries Then
                    SharedCache(key) = image
                End If
            End SyncLock

            parsed = image IsNot Nothing

            Return If(image Is Nothing, Nothing, DirectCast(image.Clone(), Double()))
        End Function

        ''' <summary>
        ''' 把 SMILES 编码为扁平张量，失败时返回 <c>False</c> 而不抛出异常。
        ''' </summary>
        ''' <param name="smiles">代谢物的 SMILES 结构式。</param>
        ''' <param name="image">编码成功时的扁平张量。</param>
        ''' <param name="error">失败原因。</param>
        ''' <returns>是否编码成功。</returns>
        Public Function TryEncode(smiles As String, ByRef image As Double(), ByRef [error] As String) As Boolean
            image = Nothing
            [error] = Nothing

            If String.IsNullOrWhiteSpace(smiles) Then
                [error] = "SMILES 为空"
                Return False
            End If

            Dim mol As MoleculeGraph

            Try
                mol = MoleculeIO.ParseSmiles(smiles)
            Catch ex As Exception
                [error] = "SMILES 解析失败：" & ex.Message
                Return False
            End Try

            If mol Is Nothing OrElse mol.AtomCount = 0 Then
                [error] = "SMILES 解析结果为空分子"
                Return False
            End If

            Dim work As MoleculeGraph = mol.Clone()

            If work.Atoms.Any(Function(a) String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)) Then
                Call work.RemoveHydrogens()
            End If

            If work.AtomCount = 0 Then
                [error] = "去除氢原子之后为空分子"
                Return False
            End If

            Dim img As Double(,,) = Nothing

            Try
                Call work.Layout2D(New Layout2DOptions With {
                    .RandomSeed = Options.LayoutSeed,
                    .Iterations = Options.LayoutIterations
                })

                img = rasterizeByCoordinates(work)
            Catch ex As Exception
                img = Nothing
            End Try

            If img Is Nothing Then
                img = rasterizeByIndex(work)
            End If

            image = flatten(img)

            Return True
        End Function

        ''' <summary>把 SMILES 编码为单个通道的二维矩阵，便于调试与可视化。</summary>
        ''' <param name="smiles">代谢物的 SMILES 结构式。</param>
        ''' <param name="channel">通道下标。</param>
        ''' <returns>形状为 [GridSize, GridSize] 的二维矩阵。</returns>
        Public Function EncodeMatrix(smiles As String, Optional channel As Integer = ChBond) As Double(,)
            Dim flat As Double() = Encode(smiles)
            Dim grid As Integer = GridSize
            Dim m As Double(,) = New Double(grid - 1, grid - 1) {}

            For row As Integer = 0 To grid - 1
                For col As Integer = 0 To grid - 1
                    m(row, col) = flat((grid * row + col) * ChannelCount + channel)
                Next
            Next

            Return m
        End Function

        ''' <summary>清空本实例编码参数对应的缓存条目。</summary>
        Public Sub ClearCache()
            Dim prefix As String = cacheKeyPrefix & "|"

            SyncLock CacheLock
                Dim stale As String() = SharedCache.Keys.Where(Function(k) k.StartsWith(prefix, StringComparison.Ordinal)).ToArray()

                For Each key As String In stale
                    Call SharedCache.Remove(key)
                Next

                For Each key As String In SharedMisses.Where(Function(k) k.StartsWith(prefix, StringComparison.Ordinal)).ToArray()
                    Call SharedMisses.Remove(key)
                Next
            End SyncLock
        End Sub

        ''' <summary>基于 2D 布局坐标的栅格化。</summary>
        Private Function rasterizeByCoordinates(mol As MoleculeGraph) As Double(,,)
            Dim grid As Integer = GridSize
            Dim minX As Double = Double.MaxValue
            Dim maxX As Double = Double.MinValue
            Dim minY As Double = Double.MaxValue
            Dim maxY As Double = Double.MinValue

            For Each atom As Atom In mol.Atoms
                If atom.X < minX Then minX = atom.X
                If atom.X > maxX Then maxX = atom.X
                If atom.Y < minY Then minY = atom.Y
                If atom.Y > maxY Then maxY = atom.Y
            Next

            Dim span As Double = Math.Max(maxX - minX, maxY - minY)

            If span <= 0.000000001 OrElse Double.IsNaN(span) OrElse Double.IsInfinity(span) Then
                Return Nothing
            End If

            Dim centerX As Double = (minX + maxX) / 2
            Dim centerY As Double = (minY + maxY) / 2
            Dim usable As Double = 1.0 - 2 * Options.Padding

            Dim img As Double(,,) = New Double(grid - 1, grid - 1, ChannelCount - 1) {}
            Dim points As Integer() = New Integer(mol.AtomCount - 1) {}

            For i As Integer = 0 To mol.AtomCount - 1
                Dim atom As Atom = mol.Atoms(i)
                Dim nx As Double = 0.5 + (atom.X - centerX) / span * usable
                Dim ny As Double = 0.5 + (atom.Y - centerY) / span * usable
                Dim gx As Integer = toGrid(nx, grid)
                Dim gy As Integer = toGrid(ny, grid)

                points(i) = gy * grid + gx
                Call writeAtom(img, mol, i, gx, gy)
            Next

            For Each bond As Bond In mol.Bonds
                Dim a As Integer = bond.a
                Dim b As Integer = bond.b

                If a < 0 OrElse a >= points.Length OrElse b < 0 OrElse b >= points.Length Then Continue For

                Dim x0 As Integer = points(a) Mod grid
                Dim y0 As Integer = points(a) \ grid
                Dim x1 As Integer = points(b) Mod grid
                Dim y1 As Integer = points(b) \ grid

                Call drawLine(img, x0, y0, x1, y1, ChBond, 1.0)
            Next

            Return img
        End Function

        ''' <summary>布局失败时，按原子下标顺序构造的邻接图像。</summary>
        Private Function rasterizeByIndex(mol As MoleculeGraph) As Double(,,)
            Dim grid As Integer = GridSize
            Dim img As Double(,,) = New Double(grid - 1, grid - 1, ChannelCount - 1) {}
            Dim n As Integer = mol.AtomCount
            Dim points As Integer() = New Integer(n - 1) {}

            For i As Integer = 0 To n - 1
                Dim gi As Integer = If(n <= 1, 0, CInt(Math.Floor(i * (grid - 1) / CDbl(n - 1))))
                Dim gx As Integer = Math.Min(grid - 1, gi)
                Dim gy As Integer = Math.Min(grid - 1, i Mod grid)

                points(i) = gy * grid + gx
                Call writeAtom(img, mol, i, gx, gy)
            Next

            For Each bond As Bond In mol.Bonds
                Dim a As Integer = bond.a
                Dim b As Integer = bond.b

                If a < 0 OrElse a >= n OrElse b < 0 OrElse b >= n Then Continue For

                Dim x0 As Integer = points(a) Mod grid
                Dim y0 As Integer = points(a) \ grid
                Dim x1 As Integer = points(b) Mod grid
                Dim y1 As Integer = points(b) \ grid
                Dim order As Double = clamp01(bond.order / 3.0)

                Call drawLine(img, x0, y0, x1, y1, ChBond, 1.0)
                Call drawLine(img, x0, y0, x1, y1, ChValence, order)
            Next

            Return img
        End Function

        ''' <summary>把一个原子的全部特征写入对应网格位置。</summary>
        Private Shared Sub writeAtom(img As Double(,,), mol As MoleculeGraph, index As Integer, gx As Integer, gy As Integer)
            Dim atom As Atom = mol.Atoms(index)
            Dim ch As Integer = elementChannel(atom.Element)

            bump(img, gy, gx, ch, 1.0)
            bump(img, gy, gx, ChCharge, clamp01((atom.Charge + 2.0) / 4.0))
            bump(img, gy, gx, ChAromatic, If(atom.IsAromatic, 1.0, 0.0))
            bump(img, gy, gx, ChDegree, Math.Min(8, mol.Degree(index)) / 8.0)
            bump(img, gy, gx, ChHydrogen, Math.Min(8, mol.TotalH(index)) / 8.0)
            bump(img, gy, gx, ChValence, clamp01(mol.Neighbors(index).Sum(Function(nb) nb.order) / 6.0))
        End Sub

        Private Shared Sub bump(img As Double(,,), row As Integer, col As Integer, channel As Integer, value As Double)
            If row < 0 OrElse col < 0 Then Return
            If row > img.GetLength(0) - 1 OrElse col > img.GetLength(1) - 1 Then Return

            Dim current As Double = img(row, col, channel)
            Dim updated As Double = Math.Max(current, value)

            img(row, col, channel) = clamp01(updated)
        End Sub

        ''' <summary>在图像上绘制一条直线（Bresenham 算法）。</summary>
        Private Shared Sub drawLine(img As Double(,,), x0 As Integer, y0 As Integer, x1 As Integer, y1 As Integer,
                                    channel As Integer, value As Double)
            Dim dx As Integer = Math.Abs(x1 - x0)
            Dim dy As Integer = -Math.Abs(y1 - y0)
            Dim sx As Integer = If(x0 < x1, 1, -1)
            Dim sy As Integer = If(y0 < y1, 1, -1)
            Dim err As Integer = dx + dy
            Dim x As Integer = x0
            Dim y As Integer = y0

            Do
                Call bump(img, y, x, channel, value)

                If x = x1 AndAlso y = y1 Then Exit Do

                Dim e2 As Integer = 2 * err

                If e2 >= dy Then
                    err += dy
                    x += sx
                End If
                If e2 <= dx Then
                    err += dx
                    y += sy
                End If
            Loop
        End Sub

        Private Shared Function elementChannel(element As String) As Integer
            Select Case If(element, "C").ToUpperInvariant()
                Case "C" : Return ChCarbon
                Case "N" : Return ChNitrogen
                Case "O" : Return ChOxygen
                Case "S" : Return ChSulfur
                Case "P" : Return ChPhosphorus
                Case "F", "CL", "BR", "I" : Return ChHalogen
                Case Else : Return ChOther
            End Select
        End Function

        Private Shared Function toGrid(normalized As Double, grid As Integer) As Integer
            Dim v As Integer = CInt(Math.Round(clamp01(normalized) * (grid - 1)))

            If v < 0 Then Return 0
            If v > grid - 1 Then Return grid - 1

            Return v
        End Function

        Private Function flatten(img As Double(,,)) As Double()
            Dim grid As Integer = GridSize
            Dim flat As Double() = New Double(grid * grid * ChannelCount - 1) {}

            For row As Integer = 0 To grid - 1
                For col As Integer = 0 To grid - 1
                    Dim ix As Integer = (grid * row + col) * ChannelCount

                    For ch As Integer = 0 To ChannelCount - 1
                        flat(ix + ch) = img(row, col, ch)
                    Next
                Next
            Next

            Return flat
        End Function

        Private Function emptyImage() As Double()
            Return New Double(GridSize * GridSize * ChannelCount - 1) {}
        End Function

        Private Shared Function clamp01(v As Double) As Double
            If Double.IsNaN(v) Then Return 0
            If v < 0 Then Return 0
            If v > 1 Then Return 1

            Return v
        End Function

    End Class

End Namespace
