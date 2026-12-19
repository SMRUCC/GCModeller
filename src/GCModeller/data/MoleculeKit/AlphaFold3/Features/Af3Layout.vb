Namespace Features

    ''' <summary>
    ''' Port of AF3 <c>atom_layout.GatherInfo</c>: gather indices/mask to convert between flat atom layouts.
    ''' Arrays are flattened row-major with <see cref="Shape"/> describing the layout axes.
    ''' </summary>
    Public NotInheritable Class GatherInfo

        Public Property GatherIdxs As Integer()
        Public Property GatherMask As Boolean()
        Public Property Shape As Integer()
        Public Property InputShape As Integer()

        Public ReadOnly Property Length As Integer
            Get
                Return If(GatherIdxs Is Nothing, 0, GatherIdxs.Length)
            End Get
        End Property

        Public Function CloneShape() As Integer()
            Return If(Shape, Nothing)?.ToArray()
        End Function

    End Class

    ''' <summary>
    ''' Minimal flat atom layout used while computing feature gather indices.
    ''' The six fields mirror AF3 <c>AtomLayout</c> (atom_name, atom_element, res_name, res_id, chain_id, chain_type).
    ''' </summary>
    Friend NotInheritable Class AtomLayoutFields

        Public Property Shape As Integer()
        Public Property AtomName As String()
        Public Property AtomElement As String()
        Public Property ResName As String()
        Public Property ResId As Integer()
        Public Property ChainId As String()
        Public Property ChainType As String()

        Public ReadOnly Property Length As Integer
            Get
                Return AtomName.Length
            End Get
        End Property

        Private Shared Function TotalSize(shape As Integer()) As Integer
            Dim n As Long = 1
            For Each d As Integer In shape
                n *= d
            Next
            Return CInt(n)
        End Function

        Public Shared Function Create(shape As Integer()) As AtomLayoutFields
            If shape Is Nothing OrElse shape.Length = 0 Then Throw New ArgumentException("layout shape is empty", NameOf(shape))
            Dim n As Integer = TotalSize(shape)
            Return New AtomLayoutFields With {
                .Shape = shape.ToArray(),
                .AtomName = Enumerable.Repeat("", n).ToArray(),
                .AtomElement = Enumerable.Repeat("", n).ToArray(),
                .ResName = Enumerable.Repeat("", n).ToArray(),
                .ResId = New Integer(n - 1) {},
                .ChainId = Enumerable.Repeat("", n).ToArray(),
                .ChainType = Enumerable.Repeat("", n).ToArray()
            }
        End Function

        Public Sub CopyFrom(source As AtomLayoutFields, sourceIndex As Integer, targetIndex As Integer)
            AtomName(targetIndex) = source.AtomName(sourceIndex)
            AtomElement(targetIndex) = source.AtomElement(sourceIndex)
            ResName(targetIndex) = source.ResName(sourceIndex)
            ResId(targetIndex) = source.ResId(sourceIndex)
            ChainId(targetIndex) = source.ChainId(sourceIndex)
            ChainType(targetIndex) = source.ChainType(sourceIndex)
        End Sub

    End Class

    Friend Module Af3LayoutOps

        Public Function MakeUid(chainId As String, resId As Integer, atomName As String) As String
            Return If(chainId, "") & ChrW(1) & resId.ToString() & ChrW(1) & If(atomName, "")
        End Function

        ''' <summary>Port of AF3 <c>atom_layout.compute_gather_idxs</c>.</summary>
        Public Function ComputeGatherIdxs(source As AtomLayoutFields, target As AtomLayoutFields,
                                          Optional fillValue As Integer = 0) As GatherInfo
            Dim sourceMap As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To source.Length - 1
                Dim uid As String = MakeUid(source.ChainId(i), source.ResId(i), source.AtomName(i))
                sourceMap(uid) = i
            Next

            Dim count As Integer = target.Length
            Dim idxs(count - 1) As Integer
            Dim mask(count - 1) As Boolean

            For i As Integer = 0 To count - 1
                Dim uid As String = MakeUid(target.ChainId(i), target.ResId(i), target.AtomName(i))
                Dim fi As Integer
                If sourceMap.TryGetValue(uid, fi) Then
                    idxs(i) = fi
                    mask(i) = True
                Else
                    idxs(i) = fillValue
                    mask(i) = False
                End If
            Next

            Return New GatherInfo With {
                .GatherIdxs = idxs,
                .GatherMask = mask,
                .Shape = target.Shape.ToArray(),
                .InputShape = source.Shape.ToArray()
            }
        End Function

        ''' <summary>Apply a gather along flattened layout axes to an integer array and mask values.</summary>
        Public Function ConvertInts(gather As GatherInfo, source As Integer()) As Integer()
            Dim dst(gather.Length - 1) As Integer
            For i As Integer = 0 To gather.Length - 1
                If gather.GatherMask(i) Then
                    Dim idx As Integer = gather.GatherIdxs(i)
                    dst(i) = If(idx >= 0 AndAlso idx < source.Length, source(idx), 0)
                Else
                    dst(i) = 0
                End If
            Next
            Return dst
        End Function

        ''' <summary>Apply a gather along flattened layout axes to a boolean array and mask values.</summary>
        Public Function ConvertBools(gather As GatherInfo, source As Boolean()) As Boolean()
            Dim dst(gather.Length - 1) As Boolean
            For i As Integer = 0 To gather.Length - 1
                If gather.GatherMask(i) Then
                    Dim idx As Integer = gather.GatherIdxs(i)
                    dst(i) = idx >= 0 AndAlso idx < source.Length AndAlso source(idx)
                Else
                    dst(i) = False
                End If
            Next
            Return dst
        End Function

        ''' <summary>
        ''' Port of AF3 <c>atom_layout.convert</c> for a float tensor whose layout axes are contiguous and
        ''' start at <paramref name="layoutAxesBegin"/>; trailing feature dimensions are preserved.
        ''' </summary>
        Public Function ConvertFloat(gather As GatherInfo, source As Single(), sourceShape As Integer(),
                                     layoutAxesBegin As Integer, layoutAxesCount As Integer) As Single()
            Dim batchDims As New List(Of Integer)()
            For i As Integer = 0 To layoutAxesBegin - 1
                Call batchDims.Add(sourceShape(i))
            Next
            Dim featureDims As New List(Of Integer)()
            Dim layoutEnd As Integer = layoutAxesBegin + layoutAxesCount
            For i As Integer = layoutEnd To sourceShape.Length - 1
                Call featureDims.Add(sourceShape(i))
            Next

            Dim batchSize As Integer = Product(batchDims)
            Dim layoutSize As Integer = Product(sourceShape.Skip(layoutAxesBegin).Take(layoutAxesCount))
            Dim featureSize As Integer = Product(featureDims)
            Dim outLayoutSize As Integer = gather.Length
            Dim dst(batchSize * outLayoutSize * featureSize - 1) As Single

            For b As Integer = 0 To batchSize - 1
                For q As Integer = 0 To outLayoutSize - 1
                    Dim gIdx As Integer = If(gather.GatherMask(q), gather.GatherIdxs(q), -1)
                    For f As Integer = 0 To featureSize - 1
                        Dim outPos As Integer = (b * outLayoutSize + q) * featureSize + f
                        If gIdx >= 0 AndAlso gIdx < layoutSize Then
                            Dim srcPos As Integer = (b * layoutSize + gIdx) * featureSize + f
                            dst(outPos) = source(srcPos)
                        Else
                            dst(outPos) = 0.0F
                        End If
                    Next
                Next
            Next

            Return dst
        End Function

        Public Function ConvertGatherShape(sourceShape As Integer(), layoutAxesBegin As Integer,
                                           layoutAxesCount As Integer) As Integer()
            Dim shape As New List(Of Integer)()
            For i As Integer = 0 To layoutAxesBegin - 1
                Call shape.Add(sourceShape(i))
            Next
            ' callers append gather shape then feature dims; this helper is only for simple cases
            Return shape.ToArray()
        End Function

        Public Function Product(dims As IEnumerable(Of Integer)) As Integer
            Dim total As Long = 1
            For Each d As Integer In dims
                total *= d
            Next
            Return CInt(total)
        End Function

    End Module

End Namespace
