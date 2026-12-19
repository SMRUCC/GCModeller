Namespace Features

    ''' <summary>
    ''' One flat atom entry of the AF3 output atom layout (real predicted atoms only, no padding).
    ''' </summary>
    Public NotInheritable Class Af3FlatAtom
        Public Property TokenIndex As Integer
        Public Property AtomSlot As Integer
        Public Property AtomName As String
        Public Property Element As String
        Public Property ResName As String
        Public Property ResId As Integer
        Public Property ChainId As String
    End Class

    ''' <summary>
    ''' Full model input feature set for one single-chain protein sequence using the official
    ''' AF3 empty-MSA / empty-template inference path.
    ''' </summary>
    Public NotInheritable Class Af3Features

        ' ---- dimensions ----
        Public Property Sequence As Af3Sequence
        Public Property ChainId As String = "A"
        Public Property SeqLength As Integer
        Public Property NumTokens As Integer
        Public Property MsaSize As Integer = 16384
        Public Property NumTemplates As Integer = 4
        Public Property MaxAtomsPerToken As Integer = 24
        Public Property NumAtoms As Integer
        Public Property NumSubsets As Integer
        Public Property EffectiveMsaRows As Integer = 1024

        ' ---- fixed constants used by AF3 ----
        Public Const AtomQueriesSubsetSize As Integer = 32
        Public Const AtomKeysSubsetSize As Integer = 128
        Public Const MaxTemplatesDefault As Integer = 4
        Public Const MsaCropSize As Integer = 16384
        Public Const AverageAtomsPerToken As Integer = 24
        Public Const ProteinChainType As String = "polypeptide(L)"

        ' ---- MSA features (shape [MsaSize, NumTokens]) ----
        Public Property MsaRows As SByte()
        Public Property MsaMask As Boolean()
        Public Property DeletionMatrix As SByte()
        Public Property Profile As Single()      ' [NumTokens, 31]
        Public Property DeletionMean As Single() ' [NumTokens]
        Public Property NumAlignments As Integer

        ' ---- template features (4 empty templates) ----
        Public Property TemplateAatype As Integer()          ' [4, NumTokens]
        Public Property TemplateAtomPositions As Single()    ' [4, NumTokens, 24, 3]
        Public Property TemplateAtomMask As Boolean()        ' [4, NumTokens, 24]

        ' ---- token features ----
        Public Property ResidueIndex As Integer()  ' [N]
        Public Property TokenIndex As Integer()    ' [N]
        Public Property Aatype As Integer()        ' [N]
        Public Property SeqMask As Boolean()       ' [N]
        Public Property AsymId As Integer()        ' [N]
        Public Property EntityId As Integer()      ' [N]
        Public Property SymId As Integer()         ' [N]
        Public Property IsProtein As Boolean()     ' [N]
        Public Property IsRna As Boolean()         ' [N]
        Public Property IsDna As Boolean()         ' [N]
        Public Property IsLigand As Boolean()      ' [N]
        Public Property IsNonStandardPolymerChain As Boolean() ' [N]
        Public Property IsWater As Boolean()       ' [N]
        Public Property SeqLengthScalar As Integer

        ' ---- token atom layout [N, 24] ----
        Public Property TokenAtomNames As String()     ' N*24, '' = padding/blank slot
        Public Property TokenAtomElements As String()  ' N*24
        Public Property TokenAtomResNames As String()  ' N*24
        Public Property TokenAtomResIds As Integer()   ' N*24
        Public Property TokenAtomChainIds As String()  ' N*24
        Public Property TokenAtomChainTypes As String() ' N*24
        Public Property TokenAtomMask As Boolean()     ' N*24, atom_name non-empty

        ' ---- reference structure [N, 24, ...] ----
        Public Property RefPositions As Single()      ' N*24*3
        Public Property RefMask As Boolean()          ' N*24
        Public Property RefElement As Integer()       ' N*24
        Public Property RefCharge As Single()         ' N*24
        Public Property RefAtomNameChars As Integer() ' N*24*4
        Public Property RefSpaceUid As Integer()      ' N*24

        ' ---- predicted structure info ----
        Public Property PredDenseAtomMask As Boolean() ' N*24
        Public Property ResidueCenterIndex As Integer() ' N

        ' ---- frames ----
        Public Property FramesMask As Boolean() ' N

        ' ---- gather info for atom cross attention ----
        Public Property TokenAtomsToQueries As GatherInfo
        Public Property TokensToQueries As GatherInfo
        Public Property TokensToKeys As GatherInfo
        Public Property QueriesToKeys As GatherInfo
        Public Property QueriesToTokenAtoms As GatherInfo

        ' ---- gather info for bonds (protein-only placeholders) ----
        Public Property TokensToPolymerLigandBonds As GatherInfo
        Public Property TokenAtomsToPolymerLigandBonds As GatherInfo
        Public Property TokensToLigandLigandBonds As GatherInfo

        ' ---- pseudo beta gather ----
        Public Property TokenAtomsToPseudoBeta As GatherInfo

        ' ---- flat output atom layout ----
        Public Property FlatAtoms As Af3FlatAtom()

        ' ---- per-token residue names ----
        Public Property ResidueNames As String() ' [R] three-letter CCD names

        Public Function GetTokenIndex(row As Integer, col As Integer) As Integer
            Return row * MaxAtomsPerToken + col
        End Function

        ''' <summary>
        ''' Creates the 1024-row effective MSA feature input (2 identical query rows + 1022 zero/masked rows)
        ''' matching the result of shuffling/truncating the official 16384-row empty MSA.
        ''' </summary>
        Public Function GetEffectiveMsaRows() As SByte()
            Dim rows As Integer = EffectiveMsaRows
            Dim n As Integer = NumTokens
            Dim result(rows * n - 1) As SByte
            For row As Integer = 0 To Math.Min(1, rows - 1)
                For col As Integer = 0 To SeqLength - 1
                    result(row * n + col) = CType(Aatype(col), SByte)
                Next
            Next
            Return result
        End Function

        Public Function GetEffectiveMsaMask() As Boolean()
            Dim rows As Integer = EffectiveMsaRows
            Dim n As Integer = NumTokens
            Dim result(rows * n - 1) As Boolean
            For row As Integer = 0 To Math.Min(1, rows - 1)
                For col As Integer = 0 To SeqLength - 1
                    result(row * n + col) = True
                Next
            Next
            Return result
        End Function

        Public Function GetEffectiveDeletionMatrix() As SByte()
            Return New SByte(EffectiveMsaRows * NumTokens - 1) {}
        End Function

        Public Function GetEffectiveDeletionMean() As Single()
            Return New Single(NumTokens - 1) {}
        End Function

    End Class

End Namespace
