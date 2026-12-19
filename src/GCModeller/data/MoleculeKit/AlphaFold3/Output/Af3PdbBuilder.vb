Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Features

Namespace Output

    ''' <summary>
    ''' Converts AF3 padded token-atom coordinates into the RCSB-PDB molecule model and PDB document.
    ''' </summary>
    Public Module Af3PdbBuilder

        ''' <summary>
        ''' Builds a full-atom <see cref="Molecule(Of Atom)"/> from a diffusion sample.
        ''' <paramref name="tokenAtomCoordinates"/> is [num_tokens, 24, 3]; <paramref name="predictedLddt"/>
        ''' is optional [num_tokens, 24] in 0..100 scale written to <see cref="Atom.TempFactor"/>.
        ''' </summary>
        Public Function BuildModel(features As Af3Features,
                                   tokenAtomCoordinates As Single(),
                                   Optional predictedLddt As Single() = Nothing,
                                   Optional moleculeId As String = Nothing,
                                   Optional chainId As String = Nothing) As Molecule(Of Atom)
            If features Is Nothing Then Throw New ArgumentNullException(NameOf(features))
            If tokenAtomCoordinates Is Nothing Then Throw New ArgumentNullException(NameOf(tokenAtomCoordinates))

            Dim expected As Integer = features.NumTokens * features.MaxAtomsPerToken * 3
            If tokenAtomCoordinates.Length <> expected Then
                Throw New ArgumentException(
                    $"coordinate length {tokenAtomCoordinates.Length} does not match padded token-atom shape ({features.NumTokens}, {features.MaxAtomsPerToken}, 3) = {expected}",
                    NameOf(tokenAtomCoordinates))
            End If
            If predictedLddt IsNot Nothing AndAlso predictedLddt.Length <> features.NumTokens * features.MaxAtomsPerToken Then
                Throw New ArgumentException("pLDDT array must have shape [num_tokens, max_atoms_per_token]", NameOf(predictedLddt))
            End If

            Dim id As String = If(String.IsNullOrEmpty(moleculeId), "AF3", moleculeId)
            Dim mol As New Molecule(Of Atom) With {.Id = id}
            Dim serial As Integer = 1

            For Each fa As Af3FlatAtom In features.FlatAtoms
                Dim slotIndex As Integer = fa.TokenIndex * features.MaxAtomsPerToken + fa.AtomSlot
                Dim coordIndex As Integer = slotIndex * 3
                Dim atom As New Atom With {
                    .Serial = serial,
                    .AtomName = fa.AtomName,
                    .Element = fa.Element,
                    .ResName = fa.ResName,
                    .ResSeq = fa.ResId,
                    .ChainID = If(String.IsNullOrEmpty(chainId), fa.ChainId, chainId),
                    .X = tokenAtomCoordinates(coordIndex),
                    .Y = tokenAtomCoordinates(coordIndex + 1),
                    .Z = tokenAtomCoordinates(coordIndex + 2),
                    .Occupancy = 1.0,
                    .TempFactor = If(predictedLddt Is Nothing, 0.0, CDbl(predictedLddt(slotIndex))),
                    .IsHet = False
                }
                Call mol.Atoms.Add(atom)
                serial += 1
            Next

            Return mol
        End Function

        ''' <summary>Formats a model into PDB text via the RCSB-PDB document writer.</summary>
        Public Function ComposePdb(model As Molecule(Of Atom), Optional title As String = Nothing) As String
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            Return PdbDocumentWriter.Compose(model, If(String.IsNullOrEmpty(title), model.Id, title), "AlphaFold3 inference (VB.NET port)")
        End Function

        ''' <summary>Builds the RCSB-PDB <see cref="PDB"/> object from a molecule.</summary>
        Public Function BuildPdb(model As Molecule(Of Atom), Optional title As String = Nothing) As PDB
            Return PDB.Parse(ComposePdb(model, title))
        End Function

    End Module

End Namespace
