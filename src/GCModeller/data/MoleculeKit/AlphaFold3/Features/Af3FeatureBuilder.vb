Imports System.IO
Imports System.Linq
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Ccd
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Runtime

Namespace Features

    ''' <summary>
    ''' Builds the single-chain, protein-only AF3 inference features with the official
    ''' empty-MSA placeholder (2 query rows) and 4 blank templates.
    ''' </summary>
    Public Module Af3FeatureBuilder

        Public Function Build(sequence As Af3Sequence,
                              Optional options As Af3Options = Nothing) As Af3Features
            If sequence Is Nothing Then Throw New ArgumentNullException(NameOf(sequence))
            Dim opt As Af3Options = If(options, New Af3Options())
            If sequence.Length > opt.MaxTokens Then
                Throw New ArgumentOutOfRangeException(NameOf(sequence),
                    $"sequence length {sequence.Length} exceeds MaxTokens {opt.MaxTokens}")
            End If

            Dim ccd As StandardProteinCcd
            If String.IsNullOrWhiteSpace(opt.CcdResourcePath) Then
                ccd = StandardProteinCcd.SharedInstance
            Else
                ccd = StandardProteinCcd.LoadFromFile(opt.CcdResourcePath)
            End If
            Dim r As Integer = sequence.Length
            Dim n As Integer = CalculateBucketSize(r, opt.Buckets)
            If n > opt.MaxTokens Then
                Throw New ArgumentOutOfRangeException(NameOf(options),
                    $"bucket token count {n} exceeds MaxTokens {opt.MaxTokens}")
            End If

            Dim a As Integer = CInt(Math.Ceiling(Af3Features.AverageAtomsPerToken * CDbl(n) / Af3Features.AtomQueriesSubsetSize)) * Af3Features.AtomQueriesSubsetSize
            Dim s As Integer = a \ Af3Features.AtomQueriesSubsetSize
            Dim chainId As String = If(String.IsNullOrEmpty(opt.ChainId), "A", opt.ChainId)
            Dim maxAtoms As Integer = 24

            Dim tokenNames(n * maxAtoms - 1) As String
            Dim tokenElements(n * maxAtoms - 1) As String
            Dim tokenResNames(n * maxAtoms - 1) As String
            Dim tokenResIds(n * maxAtoms - 1) As Integer
            Dim tokenChainIds(n * maxAtoms - 1) As String
            Dim tokenChainTypes(n * maxAtoms - 1) As String
            Dim residueNames(r - 1) As String

            Dim flatList As New List(Of Af3FlatAtom)()

            ' Build real token-atom layout in CCD atom order (hydrogens skipped; OXT blank except C-terminus).
            For i As Integer = 0 To r - 1
                Dim resName As String = Af3Sequence.ThreeLetterName(sequence.Residues(i))
                residueNames(i) = resName
                Dim entry As CcdResidueEntry = ccd.GetResidue(resName)
                Dim isCTerminus As Boolean = (i = r - 1)
                Dim baseIdx As Integer = i * maxAtoms

                For slot As Integer = 0 To maxAtoms - 1
                    tokenResNames(baseIdx + slot) = resName
                    tokenResIds(baseIdx + slot) = i + 1
                    tokenChainIds(baseIdx + slot) = chainId
                    tokenChainTypes(baseIdx + slot) = Af3Features.ProteinChainType
                Next

                Dim atomSlot As Integer = 0
                For Each atom As CcdAtomEntry In entry.Atoms
                    If atom.IsHydrogen Then Continue For

                    Dim isOxt As Boolean = String.Equals(atom.Name, "OXT", StringComparison.OrdinalIgnoreCase)
                    If isOxt AndAlso Not isCTerminus Then
                        ' AF3 tokenizer keeps an empty slot for dropped leaving atoms such as OXT.
                        If atomSlot >= maxAtoms Then Continue For
                        tokenNames(baseIdx + atomSlot) = ""
                        tokenElements(baseIdx + atomSlot) = ""
                        atomSlot += 1
                        Continue For
                    End If

                    If atomSlot >= maxAtoms Then
                        Throw New InvalidDataException($"residue {resName} has more than {maxAtoms} heavy atoms")
                    End If

                    tokenNames(baseIdx + atomSlot) = atom.Name
                    tokenElements(baseIdx + atomSlot) = atom.Element
                    atomSlot += 1

                    Call flatList.Add(New Af3FlatAtom With {
                        .TokenIndex = i,
                        .AtomSlot = baseIdx + atomSlot - 1 - baseIdx,
                        .AtomName = atom.Name,
                        .Element = atom.Element,
                        .ResName = resName,
                        .ResId = i + 1,
                        .ChainId = chainId
                    })
                Next
            Next

            ' Token atom mask (also pred_dense_atom_mask).
            Dim tokenAtomMask(n * maxAtoms - 1) As Boolean
            For k As Integer = 0 To tokenAtomMask.Length - 1
                tokenAtomMask(k) = Not String.IsNullOrEmpty(tokenNames(k))
            Next

            Dim tokenAtomsLayout As AtomLayoutFields = MakeTokenAtomsLayout(
                n, maxAtoms, tokenNames, tokenElements, tokenResNames, tokenResIds, tokenChainIds, tokenChainTypes)

            ' Real-only token atom layout for pseudo-beta gather (mirrors AF3 source layout without padding).
            Dim realTokenAtomsLayout As AtomLayoutFields = SliceAtomLayout(tokenAtomsLayout, r * maxAtoms, {r, maxAtoms})

            ' Flat output layout and padded flat layout.
            Dim flatFields As AtomLayoutFields = AtomLayoutFields.Create({flatList.Count})
            For k As Integer = 0 To flatList.Count - 1
                Dim fa As Af3FlatAtom = flatList(k)
                flatFields.AtomName(k) = fa.AtomName
                flatFields.AtomElement(k) = fa.Element
                flatFields.ResName(k) = fa.ResName
                flatFields.ResId(k) = fa.ResId
                flatFields.ChainId(k) = fa.ChainId
                flatFields.ChainType(k) = Af3Features.ProteinChainType
            Next

            Dim paddedFlat As AtomLayoutFields = AtomLayoutFields.Create({a})
            For k As Integer = 0 To Math.Min(flatFields.Length, a) - 1
                paddedFlat.CopyFrom(flatFields, k, k)
            Next

            ' Queries layout = padded flat layout grouped into subsets of 32 (contiguous).
            Dim queriesLayout As AtomLayoutFields = AtomLayoutFields.Create({s, Af3Features.AtomQueriesSubsetSize})
            For k As Integer = 0 To a - 1
                queriesLayout.CopyFrom(paddedFlat, k, k)
            Next

            ' Keys layout = sliding 128-atom window around each query subset.
            Dim keysLayout As AtomLayoutFields = AtomLayoutFields.Create({s, Af3Features.AtomKeysSubsetSize})
            Dim realAtomCount As Integer = flatList.Count
            For subset As Integer = 0 To s - 1
                Dim center As Integer = Af3Features.AtomQueriesSubsetSize \ 2 + Af3Features.AtomQueriesSubsetSize * subset
                Dim idxs(Af3Features.AtomKeysSubsetSize - 1) As Integer
                For j As Integer = 0 To Af3Features.AtomKeysSubsetSize - 1
                    idxs(j) = center - Af3Features.AtomKeysSubsetSize \ 2 + j
                Next
                If idxs(0) < 0 Then
                    Dim shift As Integer = idxs(0)
                    For j As Integer = 0 To idxs.Length - 1 : idxs(j) -= shift : Next
                ElseIf idxs(idxs.Length - 1) > realAtomCount - 1 Then
                    Dim overflow As Integer = idxs(idxs.Length - 1) - (realAtomCount - 1)
                    For j As Integer = 0 To idxs.Length - 1 : idxs(j) -= overflow : Next
                End If

                For j As Integer = 0 To Af3Features.AtomKeysSubsetSize - 1
                    Dim src As Integer = idxs(j)
                    While src < 0
                        src += a
                    End While
                    Dim dst As Integer = subset * Af3Features.AtomKeysSubsetSize + j
                    If src >= 0 AndAlso src < a Then
                        keysLayout.CopyFrom(paddedFlat, src, dst)
                    End If
                Next
            Next

            ' Atom cross attention gather infos.
            Dim tokenAtomsToQueries As GatherInfo = ComputeGatherIdxs(tokenAtomsLayout, queriesLayout)
            Dim tokenAtomsToKeys As GatherInfo = ComputeGatherIdxs(tokenAtomsLayout, keysLayout)
            Dim queriesToKeys As GatherInfo = ComputeGatherIdxs(queriesLayout, keysLayout)
            Dim queriesToTokenAtoms As GatherInfo = ComputeGatherIdxs(queriesLayout, tokenAtomsLayout)

            Dim tokenIndexPerFlat(n * maxAtoms - 1) As Integer
            For k As Integer = 0 To tokenIndexPerFlat.Length - 1
                tokenIndexPerFlat(k) = k \ maxAtoms
            Next

            Dim tokensToQueries As New GatherInfo With {
                .Shape = {s, Af3Features.AtomQueriesSubsetSize},
                .InputShape = {n},
                .GatherIdxs = ConvertInts(tokenAtomsToQueries, tokenIndexPerFlat),
                .GatherMask = ConvertBools(tokenAtomsToQueries, tokenAtomMask)
            }
            Dim tokensToKeys As New GatherInfo With {
                .Shape = {s, Af3Features.AtomKeysSubsetSize},
                .InputShape = {n},
                .GatherIdxs = ConvertInts(tokenAtomsToKeys, tokenIndexPerFlat),
                .GatherMask = ConvertBools(tokenAtomsToKeys, tokenAtomMask)
            }

            ' Pseudo-beta gather (CB else CA else first valid atom per token).
            Dim pseudoLayout As AtomLayoutFields = AtomLayoutFields.Create({n})
            For token As Integer = 0 To n - 1
                Dim chosenSlot As Integer = 0
                If token < r Then
                    chosenSlot = FindTokenSlot(tokenNames, token, maxAtoms, "CB", "CA")
                End If
                pseudoLayout.CopyFrom(tokenAtomsLayout, token * maxAtoms + chosenSlot, token)
            Next
            Dim tokenAtomsToPseudoBeta As GatherInfo = ComputeGatherIdxs(realTokenAtomsLayout, pseudoLayout)

            ' Bond gather placeholders: protein-only structure has no polymer-ligand or ligand-ligand bonds.
            Dim tokensToPolymerLigandBonds As New GatherInfo With {
                .Shape = {n, 2}, .InputShape = {n},
                .GatherIdxs = New Integer(n * 2 - 1) {},
                .GatherMask = New Boolean(n * 2 - 1) {}
            }
            Dim tokenAtomsToPolymerLigandBonds As New GatherInfo With {
                .Shape = {n, 2}, .InputShape = {n, maxAtoms},
                .GatherIdxs = New Integer(n * 2 - 1) {},
                .GatherMask = New Boolean(n * 2 - 1) {}
            }
            Dim tokensToLigandLigandBonds As New GatherInfo With {
                .Shape = {n * 10, 2}, .InputShape = {n},
                .GatherIdxs = New Integer(n * 10 * 2 - 1) {},
                .GatherMask = New Boolean(n * 10 * 2 - 1) {}
            }

            ' MSA features (empty MSA -> two identical query rows, zero padding + mask false).
            Dim m As Integer = Af3Features.MsaCropSize
            Dim msaRows(m * n - 1) As SByte
            Dim msaMask(m * n - 1) As Boolean
            Dim deletionMatrix(m * n - 1) As SByte
            Dim profile(n * 31 - 1) As Single
            Dim deletionMean(n - 1) As Single

            For col As Integer = 0 To r - 1
                Dim code As Integer = ccd.AatypeOf(sequence.Residues(col))
                msaRows(col) = CType(code, SByte)
                msaRows(n + col) = CType(code, SByte)
                msaMask(col) = True
                msaMask(n + col) = True
                profile(col * 31 + code) = 1.0F
            Next

            ' Token features.
            Dim residueIndex(n - 1) As Integer
            Dim tokenIndex(n - 1) As Integer
            Dim aatype(n - 1) As Integer
            Dim seqMask(n - 1) As Boolean
            Dim asymId(n - 1) As Integer
            Dim entityId(n - 1) As Integer
            Dim symId(n - 1) As Integer
            Dim isProtein(n - 1) As Boolean
            Dim isRna(n - 1) As Boolean
            Dim isDna(n - 1) As Boolean
            Dim isLigand(n - 1) As Boolean
            Dim isNonStandard(n - 1) As Boolean
            Dim isWater(n - 1) As Boolean

            For i As Integer = 0 To r - 1
                residueIndex(i) = i + 1
                tokenIndex(i) = i + 1
                aatype(i) = ccd.AatypeOf(sequence.Residues(i))
                seqMask(i) = True
                asymId(i) = 1
                entityId(i) = 1
                symId(i) = 1
                isProtein(i) = True
            Next

            ' Templates: 4 blank templates.
            Dim maxTemplates As Integer = Af3Features.MaxTemplatesDefault
            Dim templateAatype(maxTemplates * n - 1) As Integer
            Dim templatePositions(maxTemplates * n * maxAtoms * 3 - 1) As Single
            Dim templateMask(maxTemplates * n * maxAtoms - 1) As Boolean

            ' Reference structure features.
            Dim refPositions(n * maxAtoms * 3 - 1) As Single
            Dim refMask(n * maxAtoms - 1) As Boolean
            Dim refElement(n * maxAtoms - 1) As Integer
            Dim refCharge(n * maxAtoms - 1) As Single
            Dim refAtomNameChars(n * maxAtoms * 4 - 1) As Integer
            Dim refSpaceUid(n * maxAtoms - 1) As Integer

            Dim rng As New Af3Random(opt.Seed)

            For token As Integer = 0 To r - 1
                Dim resName As String = residueNames(token)
                Dim entry As CcdResidueEntry = ccd.GetResidue(resName)
                Dim ideal(entry.Atoms.Length * 3 - 1) As Single
                For j As Integer = 0 To entry.Atoms.Length - 1
                    ideal(j * 3) = CSng(entry.Atoms(j).X)
                    ideal(j * 3 + 1) = CSng(entry.Atoms(j).Y)
                    ideal(j * 3 + 2) = CSng(entry.Atoms(j).Z)
                Next
                Dim augmented As Single() = rng.AugmentPositions(ideal)

                Dim atomIndexByName As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
                For j As Integer = 0 To entry.Atoms.Length - 1
                    If Not atomIndexByName.ContainsKey(entry.Atoms(j).Name) Then
                        atomIndexByName(entry.Atoms(j).Name) = j
                    End If
                Next

                For slot As Integer = 0 To maxAtoms - 1
                    Dim pos As Integer = token * maxAtoms + slot
                    refSpaceUid(pos) = token
                    Dim atomName As String = tokenNames(pos)
                    If String.IsNullOrEmpty(atomName) Then Continue For

                    Dim ai As Integer
                    If Not atomIndexByName.TryGetValue(atomName, ai) Then Continue For

                    refMask(pos) = True
                    refPositions(pos * 3) = augmented(ai * 3)
                    refPositions(pos * 3 + 1) = augmented(ai * 3 + 1)
                    refPositions(pos * 3 + 2) = augmented(ai * 3 + 2)
                    refElement(pos) = entry.Atoms(ai).AtomicNumber
                    refCharge(pos) = CSng(entry.Atoms(ai).Charge)
                    StandardProteinCcd.EncodeAtomNameChars(atomName, refAtomNameChars, pos * 4)
                Next
            Next

            ' Padded tokens share the blank ('',0) reference space uid, matching AF3 padding order.
            For token As Integer = r To n - 1
                For slot As Integer = 0 To maxAtoms - 1
                    refSpaceUid(token * maxAtoms + slot) = r
                Next
            Next

            Dim predDenseAtomMask As Boolean() = CType(tokenAtomMask.Clone(), Boolean())
            Dim residueCenterIndex(n - 1) As Integer
            For token As Integer = 0 To r - 1
                Dim chosen As Integer = FindTokenSlot(tokenNames, token, maxAtoms, "CA")
                residueCenterIndex(token) = chosen
            Next

            Dim framesMask(n - 1) As Boolean
            For i As Integer = 0 To r - 1
                framesMask(i) = True
            Next

            Dim features As New Af3Features With {
                .Sequence = sequence,
                .ChainId = chainId,
                .SeqLength = r,
                .NumTokens = n,
                .MsaSize = m,
                .NumTemplates = maxTemplates,
                .MaxAtomsPerToken = maxAtoms,
                .NumAtoms = a,
                .NumSubsets = s,
                .MsaRows = msaRows,
                .MsaMask = msaMask,
                .DeletionMatrix = deletionMatrix,
                .Profile = profile,
                .DeletionMean = deletionMean,
                .NumAlignments = 2,
                .TemplateAatype = templateAatype,
                .TemplateAtomPositions = templatePositions,
                .TemplateAtomMask = templateMask,
                .ResidueIndex = residueIndex,
                .TokenIndex = tokenIndex,
                .Aatype = aatype,
                .SeqMask = seqMask,
                .AsymId = asymId,
                .EntityId = entityId,
                .SymId = symId,
                .IsProtein = isProtein,
                .IsRna = isRna,
                .IsDna = isDna,
                .IsLigand = isLigand,
                .IsNonStandardPolymerChain = isNonStandard,
                .IsWater = isWater,
                .SeqLengthScalar = r,
                .TokenAtomNames = tokenNames,
                .TokenAtomElements = tokenElements,
                .TokenAtomResNames = tokenResNames,
                .TokenAtomResIds = tokenResIds,
                .TokenAtomChainIds = tokenChainIds,
                .TokenAtomChainTypes = tokenChainTypes,
                .TokenAtomMask = tokenAtomMask,
                .RefPositions = refPositions,
                .RefMask = refMask,
                .RefElement = refElement,
                .RefCharge = refCharge,
                .RefAtomNameChars = refAtomNameChars,
                .RefSpaceUid = refSpaceUid,
                .PredDenseAtomMask = predDenseAtomMask,
                .ResidueCenterIndex = residueCenterIndex,
                .FramesMask = framesMask,
                .TokenAtomsToQueries = tokenAtomsToQueries,
                .TokensToQueries = tokensToQueries,
                .TokensToKeys = tokensToKeys,
                .QueriesToKeys = queriesToKeys,
                .QueriesToTokenAtoms = queriesToTokenAtoms,
                .TokensToPolymerLigandBonds = tokensToPolymerLigandBonds,
                .TokenAtomsToPolymerLigandBonds = tokenAtomsToPolymerLigandBonds,
                .TokensToLigandLigandBonds = tokensToLigandLigandBonds,
                .TokenAtomsToPseudoBeta = tokenAtomsToPseudoBeta,
                .FlatAtoms = flatList.ToArray(),
                .ResidueNames = residueNames
            }

            Return features
        End Function

        Public Function CalculateBucketSize(numTokens As Integer, buckets As Integer()) As Integer
            If buckets Is Nothing OrElse buckets.Length = 0 Then Return numTokens
            For i As Integer = 0 To buckets.Length - 2
                If buckets(i) >= buckets(i + 1) Then
                    Throw New ArgumentException("buckets must be strictly increasing", NameOf(buckets))
                End If
            Next
            For Each b As Integer In buckets
                If b >= numTokens Then Return b
            Next
            Return numTokens
        End Function

        Private Function MakeTokenAtomsLayout(n As Integer, maxAtoms As Integer,
                                              names As String(), elements As String(),
                                              resNames As String(), resIds As Integer(),
                                              chainIds As String(), chainTypes As String()) As AtomLayoutFields
            Return New AtomLayoutFields With {
                .Shape = {n, maxAtoms},
                .AtomName = names,
                .AtomElement = elements,
                .ResName = resNames,
                .ResId = resIds,
                .ChainId = chainIds,
                .ChainType = chainTypes
            }
        End Function

        Private Function SliceAtomLayout(source As AtomLayoutFields, count As Integer, shape As Integer()) As AtomLayoutFields
            Dim result As AtomLayoutFields = AtomLayoutFields.Create(shape)
            Array.Copy(source.AtomName, result.AtomName, count)
            Array.Copy(source.AtomElement, result.AtomElement, count)
            Array.Copy(source.ResName, result.ResName, count)
            Array.Copy(source.ResId, result.ResId, count)
            Array.Copy(source.ChainId, result.ChainId, count)
            Array.Copy(source.ChainType, result.ChainType, count)
            Return result
        End Function

        Private Function FindTokenSlot(tokenNames As String(), token As Integer, maxAtoms As Integer,
                                       ParamArray preferred As String()) As Integer
            Dim baseIdx As Integer = token * maxAtoms
            For Each name As String In preferred
                For slot As Integer = 0 To maxAtoms - 1
                    If String.Equals(tokenNames(baseIdx + slot), name, StringComparison.OrdinalIgnoreCase) Then
                        Return slot
                    End If
                Next
            Next
            For slot As Integer = 0 To maxAtoms - 1
                If Not String.IsNullOrEmpty(tokenNames(baseIdx + slot)) Then Return slot
            Next
            Return 0
        End Function

    End Module

End Namespace
