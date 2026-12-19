Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.SequenceModel.Polypeptides
Imports std = System.Math

Namespace ProteinStructure

    ''' <summary>
    ''' Reconstructs an all-atom backbone model from a C-alpha trace and exports it
    ''' with the PDB document writer of the RCSB-PDB project.
    ''' </summary>
    Public Module StructureBuilder

        Private Structure Vec3
            Public X As Double
            Public Y As Double
            Public Z As Double

            Public Sub New(x As Double, y As Double, z As Double)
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

            Public Shared Operator *(a As Vec3, s As Double) As Vec3
                Return New Vec3(a.X * s, a.Y * s, a.Z * s)
            End Operator

            Public ReadOnly Property Norm As Double
                Get
                    Return std.Sqrt(X * X + Y * Y + Z * Z)
                End Get
            End Property

            Public Function UnitVector() As Vec3
                Dim n As Double = Norm

                If n < 0.0000001 Then
                    Return New Vec3(1.0, 0.0, 0.0)
                End If

                Return New Vec3(X / n, Y / n, Z / n)
            End Function

            Public Shared Function Cross(a As Vec3, b As Vec3) As Vec3
                Return New Vec3(
                    a.Y * b.Z - a.Z * b.Y,
                    a.Z * b.X - a.X * b.Z,
                    a.X * b.Y - a.Y * b.X)
            End Function
        End Structure

        Public Function Build(sequence As ProteinSequence, caCoordinates As Double(),
                              Optional chainId As String = "A",
                              Optional moleculeId As String = "predicted") As Molecule(Of Atom)
            If caCoordinates Is Nothing OrElse caCoordinates.Length <> sequence.Length * 3 Then
                Throw New ArgumentException("C-alpha coordinate array does not match the sequence length")
            End If

            Dim molecule As New Molecule(Of Atom) With {
                .Id = moleculeId
            }
            Dim serial As Integer = 1
            Dim previousCarbon As Integer = -1

            For i As Integer = 0 To sequence.Length - 1
                Dim ca As New Vec3(caCoordinates(i * 3), caCoordinates(i * 3 + 1), caCoordinates(i * 3 + 2))

                Dim previous As Vec3 = If(i > 0,
                    New Vec3(caCoordinates((i - 1) * 3), caCoordinates((i - 1) * 3 + 1), caCoordinates((i - 1) * 3 + 2)),
                    ca + (ca - New Vec3(caCoordinates((i + 1) * 3), caCoordinates((i + 1) * 3 + 1), caCoordinates((i + 1) * 3 + 2))))
                Dim [next] As Vec3 = If(i < sequence.Length - 1,
                    New Vec3(caCoordinates((i + 1) * 3), caCoordinates((i + 1) * 3 + 1), caCoordinates((i + 1) * 3 + 2)),
                    ca + (ca - previous))

                Dim forward As Vec3 = ([next] - previous).UnitVector()
                Dim reference As Vec3 = If(std.Abs(forward.Z) < 0.9, New Vec3(0, 0, 1), New Vec3(0, 1, 0))
                Dim side As Vec3 = Vec3.Cross(reference, forward).UnitVector()
                Dim up As Vec3 = Vec3.Cross(forward, side).UnitVector()
                Dim nDirection As Vec3 = (forward * -1.0 + side * 0.6).UnitVector()
                Dim cDirection As Vec3 = (forward + side * 0.6).UnitVector()
                Dim oDirection As Vec3 = (forward * 0.3 + side * 0.95).UnitVector()

                Dim nitrogen As Vec3 = ca + nDirection * 1.46
                Dim carbon As Vec3 = ca + cDirection * 1.52
                Dim oxygen As Vec3 = carbon + oDirection * 1.23
                Dim cb As Vec3 = ca + up * 1.53
                Dim resName As String = ThreeLetterName(sequence.Residues(i))
                Dim resSeq As Integer = i + 1

                Dim nIndex As Integer = molecule.Atoms.Count

                Call molecule.Atoms.Add(New Atom With {
                    .Serial = serial, .AtomName = " N  ", .Element = "N",
                    .ResName = resName, .ResSeq = resSeq, .ChainID = chainId,
                    .X = nitrogen.X, .Y = nitrogen.Y, .Z = nitrogen.Z,
                    .Occupancy = 1.0, .TempFactor = 0.0
                })
                serial += 1

                Dim caIndex As Integer = molecule.Atoms.Count

                Call molecule.Atoms.Add(New Atom With {
                    .Serial = serial, .AtomName = " CA ", .Element = "C",
                    .ResName = resName, .ResSeq = resSeq, .ChainID = chainId,
                    .X = ca.X, .Y = ca.Y, .Z = ca.Z,
                    .Occupancy = 1.0, .TempFactor = 0.0
                })
                serial += 1

                Dim cIndex As Integer = molecule.Atoms.Count

                Call molecule.Atoms.Add(New Atom With {
                    .Serial = serial, .AtomName = " C  ", .Element = "C",
                    .ResName = resName, .ResSeq = resSeq, .ChainID = chainId,
                    .X = carbon.X, .Y = carbon.Y, .Z = carbon.Z,
                    .Occupancy = 1.0, .TempFactor = 0.0
                })
                serial += 1

                Call molecule.Atoms.Add(New Atom With {
                    .Serial = serial, .AtomName = " O  ", .Element = "O",
                    .ResName = resName, .ResSeq = resSeq, .ChainID = chainId,
                    .X = oxygen.X, .Y = oxygen.Y, .Z = oxygen.Z,
                    .Occupancy = 1.0, .TempFactor = 0.0
                })
                serial += 1

                Call molecule.Bonds.Add(New Bond(nIndex, caIndex, 1.0))
                Call molecule.Bonds.Add(New Bond(caIndex, cIndex, 1.0))
                Call molecule.Bonds.Add(New Bond(cIndex, cIndex + 1, 2.0))

                If i > 0 AndAlso sequence.Residues(i) <> "G"c Then
                    Dim cbIndex As Integer = molecule.Atoms.Count

                    Call molecule.Atoms.Add(New Atom With {
                        .Serial = serial, .AtomName = " CB ", .Element = "C",
                        .ResName = resName, .ResSeq = resSeq, .ChainID = chainId,
                        .X = cb.X, .Y = cb.Y, .Z = cb.Z,
                        .Occupancy = 1.0, .TempFactor = 0.0
                    })
                    serial += 1
                    Call molecule.Bonds.Add(New Bond(caIndex, cbIndex, 1.0))
                End If

                If previousCarbon >= 0 Then
                    Call molecule.Bonds.Add(New Bond(previousCarbon, nIndex, 1.0))
                End If

                previousCarbon = cIndex
            Next

            Return molecule
        End Function

        ''' <summary>Write the modelled structure through the RCSB-PDB document writer.</summary>
        Public Function SavePdb(mol As Molecule(Of Atom), path As String, Optional title As String = Nothing) As String
            Return PdbDocumentWriter.Save(mol, path, If(title, mol.Id), "Rosetta/trRosetta-style C-alpha modelling")
        End Function

        Private Function ThreeLetterName(aa As Char) As String
            Dim value As String = Nothing

            If AminoAcidObjUtility.OneChar2ThreeLetter.TryGetValue(aa, value) Then
                Return value.Substring(0, 1).ToUpperInvariant() & value.Substring(1).ToLowerInvariant()
            Else
                Return "UNK"
            End If
        End Function
    End Module

End Namespace
