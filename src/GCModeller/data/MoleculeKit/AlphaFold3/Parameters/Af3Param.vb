Imports System.IO
Imports System.Text

Namespace Parameters

    ''' <summary>
    ''' Parameter element type as stored in the AF3 parameter records.
    ''' </summary>
    Public Enum Af3DType
        Float32 = 0
        BFloat16 = 1
        UInt8 = 2
    End Enum

    ''' <summary>
    ''' One decoded AF3/Haiku parameter record.
    ''' </summary>
    Public NotInheritable Class Af3Param

        Public Property Scope As String
        Public Property Name As String
        Public Property DType As Af3DType
        Public Property Shape As Integer()

        ''' <summary>
        ''' Floating point data for Float32/BFloat16 parameters, in C-contiguous row-major order.
        ''' BFloat16 values are widened to Single exactly.
        ''' </summary>
        Public Property Data As Single()

        ''' <summary>
        ''' Raw bytes for UInt8 parameters (for example <c>__meta__:__identifier__</c>).
        ''' </summary>
        Public Property RawBytes As Byte()

        Public ReadOnly Property ElementCount As Integer
            Get
                If Shape Is Nothing OrElse Shape.Length = 0 Then Return 1
                Dim total As Long = 1
                For Each d As Integer In Shape
                    total *= d
                Next
                Return CInt(total)
            End Get
        End Property

        Public ReadOnly Property QualifiedName As String
            Get
                Return $"{Scope}:{Name}"
            End Get
        End Property

        ''' <summary>
        ''' Number of elements in one slice after fixing the leading dimensions.
        ''' </summary>
        Public Function SliceElementCount(leadingCount As Integer) As Integer
            Dim total As Long = 1
            For i As Integer = leadingCount To Shape.Length - 1
                total *= Shape(i)
            Next
            Return CInt(total)
        End Function

        ''' <summary>
        ''' Returns a copied contiguous slice for fixed leading indices (used for Haiku layer stacks).
        ''' </summary>
        Public Function SliceSingle(ParamArray leading As Integer()) As Single()
            If DType = Af3DType.UInt8 Then
                Throw New InvalidOperationException($"parameter {QualifiedName} is uint8, not floating point")
            End If
            If leading.Length >= Shape.Length Then
                Throw New ArgumentException("leading index count must be less than the parameter rank", NameOf(leading))
            End If

            Dim stride As Long = 1
            For i As Integer = 0 To leading.Length - 1
                If leading(i) < 0 OrElse leading(i) >= Shape(i) Then
                    Throw New ArgumentOutOfRangeException(NameOf(leading), $"index {leading(i)} out of range for shape({i})={Shape(i)}")
                End If
                Dim dimSize As Long = 1
                For j As Integer = i + 1 To Shape.Length - 1
                    dimSize *= Shape(j)
                Next
                stride += leading(i) * dimSize
            Next

            Dim count As Integer = SliceElementCount(leading.Length)
            Dim result(count - 1) As Single
            Array.Copy(Data, stride, result, 0, count)
            Return result
        End Function

        Public Function SliceShape(leadingCount As Integer) As Integer()
            Dim rank As Integer = Shape.Length - leadingCount
            If rank <= 0 Then Return New Integer() {}
            Dim result(rank - 1) As Integer
            Array.Copy(Shape, leadingCount, result, 0, rank)
            Return result
        End Function

    End Class

End Namespace
