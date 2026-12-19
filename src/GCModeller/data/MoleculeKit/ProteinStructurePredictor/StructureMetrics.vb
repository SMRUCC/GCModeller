Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.SequenceModel.Polypeptides
Imports std = System.Math

Namespace ProteinStructure

    ''' <summary>
    ''' Structure comparison helpers. The Kabsch superposition uses Horn's
    ''' unit-quaternion method, so no external linear algebra dependency is needed.
    ''' </summary>
    Public Module StructureMetrics

        ''' <summary>
        ''' C-alpha RMSD after optimal rigid-body superposition.
        ''' </summary>
        Public Function SuperimposedRmsd(predicted As Double(), native As Double()) As Double
            Dim n As Integer = predicted.Length \ 3

            If native.Length <> predicted.Length OrElse n < 3 Then
                Return Double.NaN
            End If

            Dim pc(2) As Double
            Dim nc(2) As Double

            For i As Integer = 0 To n - 1
                pc(0) += predicted(i * 3)
                pc(1) += predicted(i * 3 + 1)
                pc(2) += predicted(i * 3 + 2)
                nc(0) += native(i * 3)
                nc(1) += native(i * 3 + 1)
                nc(2) += native(i * 3 + 2)
            Next

            For k As Integer = 0 To 2
                pc(k) /= n
                nc(k) /= n
            Next

            Dim matrix(3, 3) As Double

            For i As Integer = 0 To n - 1
                Dim px As Double = predicted(i * 3) - pc(0)
                Dim py As Double = predicted(i * 3 + 1) - pc(1)
                Dim pz As Double = predicted(i * 3 + 2) - pc(2)
                Dim nx As Double = native(i * 3) - nc(0)
                Dim ny As Double = native(i * 3 + 1) - nc(1)
                Dim nz As Double = native(i * 3 + 2) - nc(2)

                matrix(0, 0) += px * nx + py * ny + pz * nz
                matrix(0, 1) += py * nz - pz * ny
                matrix(0, 2) += pz * nx - px * nz
                matrix(0, 3) += px * ny - py * nx
                matrix(1, 1) += px * nx - py * ny - pz * nz
                matrix(1, 2) += py * nx + px * ny
                matrix(1, 3) += pz * nx + px * nz
                matrix(2, 2) += -px * nx + py * ny - pz * nz
                matrix(2, 3) += pz * ny + py * nz
                matrix(3, 3) += -px * nx - py * ny + pz * nz
            Next

            For row As Integer = 1 To 3
                For col As Integer = 0 To row - 1
                    matrix(row, col) = matrix(col, row)
                Next
            Next

            Dim q As Double() = MaxEigenVector(matrix, 4)
            Dim q0 As Double = q(0), q1 As Double = q(1), q2 As Double = q(2), q3 As Double = q(3)
            Dim sum As Double = 0.0

            For i As Integer = 0 To n - 1
                Dim px As Double = predicted(i * 3) - pc(0)
                Dim py As Double = predicted(i * 3 + 1) - pc(1)
                Dim pz As Double = predicted(i * 3 + 2) - pc(2)
                Dim rx As Double = (1.0 - 2.0 * (q2 * q2 + q3 * q3)) * px + 2.0 * (q1 * q2 - q0 * q3) * py + 2.0 * (q1 * q3 + q0 * q2) * pz
                Dim ry As Double = 2.0 * (q1 * q2 + q0 * q3) * px + (1.0 - 2.0 * (q1 * q1 + q3 * q3)) * py + 2.0 * (q2 * q3 - q0 * q1) * pz
                Dim rz As Double = 2.0 * (q1 * q3 - q0 * q2) * px + 2.0 * (q2 * q3 + q0 * q1) * py + (1.0 - 2.0 * (q1 * q1 + q2 * q2)) * pz
                Dim dx As Double = rx - native(i * 3) + nc(0)
                Dim dy As Double = ry - native(i * 3 + 1) + nc(1)
                Dim dz As Double = rz - native(i * 3 + 2) + nc(2)
                sum += dx * dx + dy * dy + dz * dz
            Next

            Return std.Sqrt(sum / n)
        End Function

        ''' <summary>
        ''' Rotation and translation invariant RMSD between two C-alpha distance matrices.
        ''' The distance matrix is computed with CUDA when a device is available.
        ''' </summary>
        Public Function DistanceMatrixRmsd(predicted As Double(), native As Double()) As Double
            Dim n As Integer = predicted.Length \ 3
            Dim a As Double() = GpuDistanceEngine.SquaredDistanceMatrix(predicted, n)
            Dim b As Double() = GpuDistanceEngine.SquaredDistanceMatrix(native, n)
            Dim sum As Double = 0.0
            Dim count As Integer = 0

            For i As Integer = 0 To n - 1
                For j As Integer = i + 1 To n - 1
                    Dim d As Double = std.Sqrt(a(i * n + j)) - std.Sqrt(b(i * n + j))
                    sum += d * d
                    count += 1
                Next
            Next

            Return If(count = 0, Double.NaN, std.Sqrt(sum / count))
        End Function

        Private Function MaxEigenVector(input As Double(,), size As Integer) As Double()
            Dim a(size - 1, size - 1) As Double
            Dim v(size - 1, size - 1) As Double

            For i As Integer = 0 To size - 1
                v(i, i) = 1.0

                For j As Integer = 0 To size - 1
                    a(i, j) = input(i, j)
                Next
            Next

            For sweep As Integer = 1 To 100
                Dim p As Integer = 0, q As Integer = 1
                Dim max As Double = 0.0

                For i As Integer = 0 To size - 1
                    For j As Integer = i + 1 To size - 1
                        If std.Abs(a(i, j)) > max Then
                            max = std.Abs(a(i, j))
                            p = i
                            q = j
                        End If
                    Next
                Next

                If max < 0.000000000001 Then
                    Exit For
                End If

                Dim tau As Double = (a(q, q) - a(p, p)) / (2.0 * a(p, q))
                Dim t As Double = If(tau >= 0, 1.0, -1.0) / (std.Abs(tau) + std.Sqrt(1.0 + tau * tau))
                Dim c As Double = 1.0 / std.Sqrt(1.0 + t * t)
                Dim s As Double = t * c

                For k As Integer = 0 To size - 1
                    Dim akp As Double = a(k, p)
                    Dim akq As Double = a(k, q)
                    a(k, p) = c * akp - s * akq
                    a(k, q) = s * akp + c * akq
                Next

                For k As Integer = 0 To size - 1
                    Dim apk As Double = a(p, k)
                    Dim aqk As Double = a(q, k)
                    a(p, k) = c * apk - s * aqk
                    a(q, k) = s * apk + c * aqk
                Next

                For k As Integer = 0 To size - 1
                    Dim vkp As Double = v(k, p)
                    Dim vkq As Double = v(k, q)
                    v(k, p) = c * vkp - s * vkq
                    v(k, q) = s * vkp + c * vkq
                Next
            Next

            Dim best As Integer = 0

            For i As Integer = 1 To size - 1
                If std.Abs(a(i, i)) > std.Abs(a(best, best)) Then
                    best = i
                End If
            Next

            Dim result(size - 1) As Double

            For i As Integer = 0 To size - 1
                result(i) = v(i, best)
            Next

            Return result
        End Function

        ''' <summary>Extract ordered C-alpha coordinates of one chain from a loaded PDB.</summary>
        Public Function CaCoordinates(pdb As PDB, Optional chain As String = "A") As Double()
            If pdb Is Nothing OrElse pdb.AtomStructures Is Nothing OrElse Not pdb.AtomStructures.Any() Then
                Throw New ArgumentException("PDB structure contains no ATOM records", NameOf(pdb))
            End If

            Dim atoms As New List(Of SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit)

            For Each atom As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit In pdb.Model(0).Atoms
                If atom.AtomName.Trim() = "CA" AndAlso (String.IsNullOrEmpty(chain) OrElse atom.ChainID.Trim() = chain) Then
                    If String.IsNullOrEmpty(atom.AltLoc) OrElse atom.AltLoc = "A" Then
                        atoms.Add(atom)
                    End If
                End If
            Next

            atoms.Sort(Function(a As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit, b As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit) a.ResSeq.CompareTo(b.ResSeq))

            Dim coordinates(atoms.Count * 3 - 1) As Double

            For i As Integer = 0 To atoms.Count - 1
                coordinates(i * 3) = atoms(i).X
                coordinates(i * 3 + 1) = atoms(i).Y
                coordinates(i * 3 + 2) = atoms(i).Z
            Next

            Return coordinates
        End Function

        ''' <summary>Recover the one letter sequence from the ATOM records of a PDB chain.</summary>
        Public Function SequenceFromPdb(pdb As PDB, Optional chain As String = "A") As String
            If pdb Is Nothing OrElse pdb.AtomStructures Is Nothing OrElse Not pdb.AtomStructures.Any() Then
                Throw New ArgumentException("PDB structure contains no ATOM records", NameOf(pdb))
            End If

            Dim residues As New List(Of Tuple(Of Integer, String))

            For Each atom As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit In pdb.Model(0).Atoms
                If atom.AtomName.Trim() = "CA" AndAlso (String.IsNullOrEmpty(chain) OrElse atom.ChainID.Trim() = chain) Then
                    If String.IsNullOrEmpty(atom.AltLoc) OrElse atom.AltLoc = "A" Then
                        residues.Add(New Tuple(Of Integer, String)(atom.ResSeq, atom.ResName))
                    End If
                End If
            Next

            residues.Sort(Function(a As Tuple(Of Integer, String), b As Tuple(Of Integer, String)) a.Item1.CompareTo(b.Item1))

            Dim letters(residues.Count - 1) As Char

            For i As Integer = 0 To residues.Count - 1
                Dim raw As String = residues(i).Item2.Trim()
                Dim normalised As String = If(raw.Length = 0, raw,
                    raw.Substring(0, 1).ToUpperInvariant() & raw.Substring(1).ToLowerInvariant())
                Dim one As Char = Nothing

                If AminoAcidObjUtility.ThreeLetter2OneChar.TryGetValue(normalised, one) Then
                    letters(i) = one
                Else
                    Dim upper As String = raw.ToUpperInvariant()

                    If upper = "UNK" OrElse String.IsNullOrEmpty(raw) Then
                        letters(i) = "X"c
                    ElseIf upper = "MSE" Then
                        letters(i) = "M"c
                    Else
                        letters(i) = "X"c
                    End If
                End If
            Next

            Return New String(letters)
        End Function
    End Module
End Namespace