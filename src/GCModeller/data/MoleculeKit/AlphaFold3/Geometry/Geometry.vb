Namespace Geometry

    ''' <summary>Simple 3D float vector with AF3 geometry operations.</summary>
    Public Structure Vec3
        Public X As Single
        Public Y As Single
        Public Z As Single

        Public Sub New(x As Single, y As Single, z As Single)
            Me.X = x
            Me.Y = y
            Me.Z = z
        End Sub

        Public Shared Operator +(a As Vec3, b As Vec3) As Vec3
            Return New Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z)
        End Operator

        Public Shared Operator -(a As Vec3, b As Vec3) As Vec3
            Return New Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z)
        End Operator

        Public Shared Operator -(a As Vec3) As Vec3
            Return New Vec3(-a.X, -a.Y, -a.Z)
        End Operator

        Public Shared Operator *(a As Vec3, s As Single) As Vec3
            Return New Vec3(a.X * s, a.Y * s, a.Z * s)
        End Operator

        Public Shared Operator *(s As Single, a As Vec3) As Vec3
            Return New Vec3(a.X * s, a.Y * s, a.Z * s)
        End Operator

        Public Shared Operator /(a As Vec3, s As Single) As Vec3
            Return New Vec3(a.X / s, a.Y / s, a.Z / s)
        End Operator

        Public Shared Function Dot(a As Vec3, b As Vec3) As Single
            Return a.X * b.X + a.Y * b.Y + a.Z * b.Z
        End Function

        Public Shared Function Cross(a As Vec3, b As Vec3) As Vec3
            Return New Vec3(a.Y * b.Z - a.Z * b.Y,
                            a.Z * b.X - a.X * b.Z,
                            a.X * b.Y - a.Y * b.X)
        End Function

        Public ReadOnly Property NormSquared As Single
            Get
                Return X * X + Y * Y + Z * Z
            End Get
        End Property

        Public ReadOnly Property Norm As Single
            Get
                Return CSng(Math.Sqrt(CDbl(NormSquared)))
            End Get
        End Property

        Public Function Normalized(Optional eps As Double = 1.0E-8) As Vec3
            Dim d As Double = Math.Sqrt(Math.Max(CDbl(NormSquared), eps * eps))
            Return New Vec3(CSng(X / d), CSng(Y / d), CSng(Z / d))
        End Function

        Public Shared Function Sum(values As IEnumerable(Of Vec3)) As Vec3
            Dim x As Double = 0, y As Double = 0, z As Double = 0
            Dim n As Integer = 0
            For Each v As Vec3 In values
                x += v.X
                y += v.Y
                z += v.Z
                n += 1
            Next
            If n = 0 Then Return New Vec3(0, 0, 0)
            Return New Vec3(CSng(x / n), CSng(y / n), CSng(z / n))
        End Function

        Public Overrides Function ToString() As String
            Return $"({X:F4}, {Y:F4}, {Z:F4})"
        End Function
    End Structure

    ''' <summary>3x3 rotation matrix stored row-major. Transforms a vector as y = R * x.</summary>
    Public Structure Rot3

        Public M00 As Single, M01 As Single, M02 As Single
        Public M10 As Single, M11 As Single, M12 As Single
        Public M20 As Single, M21 As Single, M22 As Single

        Public Shared ReadOnly Identity As New Rot3 With {
            .M00 = 1, .M11 = 1, .M22 = 1
        }

        Public Function ApplyToPoint(v As Vec3) As Vec3
            Return New Vec3(
                M00 * v.X + M01 * v.Y + M02 * v.Z,
                M10 * v.X + M11 * v.Y + M12 * v.Z,
                M20 * v.X + M21 * v.Y + M22 * v.Z)
        End Function

        Public Function Inverse() As Rot3
            Return New Rot3 With {
                .M00 = M00, .M01 = M10, .M02 = M20,
                .M10 = M01, .M11 = M11, .M12 = M21,
                .M20 = M02, .M21 = M12, .M22 = M22
            }
        End Function

        ''' <summary>
        ''' AF3 <c>Rot3Array.from_two_vectors(e0, e1)</c>: e0 maps to +x, e1 lies in the xy plane with positive y.
        ''' </summary>
        Public Shared Function FromTwoVectors(e0 As Vec3, e1 As Vec3) As Rot3
            Dim u0 As Vec3 = e0.Normalized()
            Dim c As Single = Vec3.Dot(e1, u0)
            Dim u1 As Vec3 = (e1 - c * u0).Normalized()
            Dim u2 As Vec3 = Vec3.Cross(u0, u1)
            ' Columns are u0, u1, u2 in AF3: cls(e0.x, e1.x, e2.x, e0.y, e1.y, e2.y, e0.z, e1.z, e2.z)
            Return New Rot3 With {
                .M00 = u0.X, .M01 = u1.X, .M02 = u2.X,
                .M10 = u0.Y, .M11 = u1.Y, .M12 = u2.Y,
                .M20 = u0.Z, .M21 = u1.Z, .M22 = u2.Z
            }
        End Function

        ''' <summary>
        ''' Matrix whose rows are e0, e1, e2 (AF3 <c>random_rotation</c> stack).
        ''' </summary>
        Public Shared Function FromRows(e0 As Vec3, e1 As Vec3, e2 As Vec3) As Rot3
            Return New Rot3 With {
                .M00 = e0.X, .M01 = e0.Y, .M02 = e0.Z,
                .M10 = e1.X, .M11 = e1.Y, .M12 = e1.Z,
                .M20 = e2.X, .M21 = e2.Y, .M22 = e2.Z
            }
        End Function

        Public Function ToArray() As Single()
            Return {
                M00, M01, M02,
                M10, M11, M12,
                M20, M21, M22
            }
        End Function

    End Structure

    ''' <summary>Rigid transformation y = R * x + t.</summary>
    Public Structure Rigid3

        Public Rotation As Rot3
        Public Translation As Vec3

        Public Sub New(rotation As Rot3, translation As Vec3)
            Me.Rotation = rotation
            Me.Translation = translation
        End Sub

        Public Function ApplyToPoint(p As Vec3) As Vec3
            Return Rotation.ApplyToPoint(p) + Translation
        End Function

        Public Function Inverse() As Rigid3
            Dim invRot As Rot3 = Rotation.Inverse()
            Dim invTrans As Vec3 = invRot.ApplyToPoint(-Translation)
            Return New Rigid3(invRot, invTrans)
        End Function

    End Structure

End Namespace
