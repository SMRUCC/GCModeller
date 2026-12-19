Imports Geometry = SMRUCC.genomics.MoleculeKit.AlphaFold3.Geometry

Namespace Runtime

    ''' <summary>
    ''' Deterministic seeded Gaussian/rotation helper. Implements the same distribution as AF3 random
    ''' rotation/augmentation, while using a .NET PRNG rather than JAX Threefry.
    ''' </summary>
    Public NotInheritable Class Af3Random

        Private ReadOnly m_rng As Random
        Private m_hasSpare As Boolean
        Private m_spare As Double

        Public Sub New(seed As Integer)
            m_rng = New Random(seed)
        End Sub

        Public Function NextGaussian() As Double
            If m_hasSpare Then
                m_hasSpare = False
                Return m_spare
            End If

            Dim u1 As Double = 1.0 - m_rng.NextDouble()
            Dim u2 As Double = m_rng.NextDouble()
            Dim radius As Double = Math.Sqrt(-2.0 * Math.Log(u1))
            Dim theta As Double = 2.0 * Math.PI * u2
            m_spare = radius * Math.Sin(theta)
            m_hasSpare = True
            Return radius * Math.Cos(theta)
        End Function

        Public Function NextGaussianVector3() As Geometry.Vec3
            Return New Geometry.Vec3(CSng(NextGaussian()), CSng(NextGaussian()), CSng(NextGaussian()))
        End Function

        Public Function NextGaussianArray(count As Integer) As Single()
            Dim result(count - 1) As Single
            For i As Integer = 0 To count - 1
                result(i) = CSng(NextGaussian())
            Next
            Return result
        End Function

        ''' <summary>Gram-Schmidt rotation matrix with rows e0, e1, e2.</summary>
        Public Function NextRotation() As Geometry.Rot3
            Dim e0 As Geometry.Vec3 = NextGaussianVector3().Normalized(1.0E-10)
            Dim v1 As Geometry.Vec3 = NextGaussianVector3()
            Dim d As Single = Geometry.Vec3.Dot(v1, e0)
            Dim e1 As Geometry.Vec3 = (v1 - d * e0).Normalized(1.0E-10)
            Dim e2 As Geometry.Vec3 = Geometry.Vec3.Cross(e0, e1)
            Return Geometry.Rot3.FromRows(e0, e1, e2)
        End Function

        ''' <summary>
        ''' Center, random rotation and random translation applied per residue reference coordinates.
        ''' </summary>
        Public Function AugmentPositions(positions As Single()) As Single()
            Dim count As Integer = positions.Length \ 3
            If count = 0 Then Return Array.Empty(Of Single)()

            Dim cx As Double = 0, cy As Double = 0, cz As Double = 0
            For i As Integer = 0 To count - 1
                cx += positions(i * 3)
                cy += positions(i * 3 + 1)
                cz += positions(i * 3 + 2)
            Next
            cx /= count
            cy /= count
            cz /= count

            Dim rot As Geometry.Rot3 = NextRotation()
            Dim t As Geometry.Vec3 = NextGaussianVector3()
            Dim result(positions.Length - 1) As Single

            For i As Integer = 0 To count - 1
                Dim p As New Geometry.Vec3(
                    CSng(positions(i * 3) - cx),
                    CSng(positions(i * 3 + 1) - cy),
                    CSng(positions(i * 3 + 2) - cz))
                Dim q As Geometry.Vec3 = rot.ApplyToPoint(p) + t
                result(i * 3) = q.X
                result(i * 3 + 1) = q.Y
                result(i * 3 + 2) = q.Z
            Next

            Return result
        End Function

    End Class

End Namespace
