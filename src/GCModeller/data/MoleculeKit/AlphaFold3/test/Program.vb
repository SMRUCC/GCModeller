Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Cif
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Ccd
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Features
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Output

''' <summary>
''' AlphaFold3 inference test console. Records results with DebugAudit per the GCModeller console test rule.
''' </summary>
Friend Module Program

    Private Sub Capture(name As String, value As Object)
        Call DebugAudit.Capture(name, value)
    End Sub

    Public Function Main(args As String()) As Integer
        Call DebugAudit.Reset()

        Dim workspace As String = GetArgument(args, "-workspace", Path.Combine(AppContext.BaseDirectory, "working"))
        Call Directory.CreateDirectory(workspace)
        Call Capture("workspace", workspace)
        Call Capture("stage", "scaffold")

        Dim weightsPath As String = GetArgument(args, "-weights", Nothing)
        Dim weightsSchema As String = GetArgument(args, "-probe", Nothing)
        If Not String.IsNullOrEmpty(weightsSchema) OrElse (args IsNot Nothing AndAlso args.Any(Function(a) String.Equals(a, "-probe", StringComparison.OrdinalIgnoreCase))) Then
            Dim probePath As String = If(String.IsNullOrEmpty(weightsPath), weightsSchema, weightsPath)
            If String.IsNullOrEmpty(probePath) Then probePath = "C:\Users\Administrator\Downloads\af3.bin.zst"
            Try
                Dim headers = SMRUCC.genomics.MoleculeKit.AlphaFold3.IO.Af3WeightsReader.Probe(probePath)
                Dim sb As New System.Text.StringBuilder()
                For Each h In headers
                    Call sb.AppendLine($"{h.Scope}:{h.Name}|{h.DType}|{String.Join(",", h.Shape)}")
                Next
                Dim schemaPath As String = Path.Combine(workspace, "weights-schema.txt")
                Call File.WriteAllText(schemaPath, sb.ToString())
                Call Capture("probeRecords", headers.Count)
                Call Capture("probeSchema", schemaPath)
                Call Console.WriteLine($"probed {headers.Count} records -> {schemaPath}")
            Catch ex As Exception
                Call Capture("probeError", ex.ToString())
                Call DebugAudit.Test(False, "weight probe failed: " & ex.Message)
            End Try

            Dim probeReport As String = Path.Combine(workspace, "debug-audit.json")
            Call File.WriteAllText(probeReport, DebugAudit.ToJson())
            Call Console.WriteLine(DebugAudit.Dump())
            Return If(DebugAudit.FailureCount = 0, 0, 1)
        End If

        Try
            TestSequenceValidation()
            TestOptionsDefaults()
            TestCcdResource()
            TestFeatureBuilder()
            TestPdbBuilder(workspace)
            TestExternalCcdResources(GetArgument(args, "-ccd-dir", "C:\Users\Administrator\Downloads\af3_ccd_resources"))
            If args IsNot Nothing AndAlso args.Any(Function(a) String.Equals(a, "-smoke", StringComparison.OrdinalIgnoreCase)) Then
                Dim useGpu As Boolean = args.Any(Function(a) String.Equals(a, "-gpu", StringComparison.OrdinalIgnoreCase))
                TestEndToEndSmoke(workspace, weightsPath, useGpu, GetArgument(args, "-ccd", Nothing))
            End If
        Catch ex As Exception
            Call Capture("exception", ex.ToString())
            Call DebugAudit.Test(False, "scaffold tests failed: " & ex.Message)
        End Try

        Dim report As String = Path.Combine(workspace, "debug-audit.json")
        Dim table As String = Path.Combine(workspace, "debug-audit.txt")

        Call File.WriteAllText(report, DebugAudit.ToJson())
        Call File.WriteAllText(table, DebugAudit.Dump())
        Call Console.WriteLine(DebugAudit.Dump())
        Call Console.WriteLine($"test report: {report}")

        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    Private Sub TestSequenceValidation()
        Dim seq As New Af3Sequence("acde  fghik", "demo")
        Call Capture("sequence", seq.Sequence)
        Call Capture("title", seq.Title)
        Call Capture("length", seq.Length)
        Call Capture("threeLetter", String.Join(",", seq.ToThreeLetterNames()))

        Call DebugAudit.Test(seq.Length = 9, "sequence accepts standard residues, removes whitespace and upper-cases")
        Call DebugAudit.Test(seq.Sequence = "ACDEFGHIK", "sequence content is normalised")
        Call DebugAudit.Test(Af3Sequence.ThreeLetterName("W"c) = "TRP", "one-letter to three-letter mapping works")
        Call DebugAudit.Test(Af3Sequence.FromFastaText(">demo" & vbLf & "ACD" & vbLf & "EFG" & vbCrLf).Sequence = "ACDEFG",
            "FASTA text parser joins wrapped lines")

        Dim rejected As Boolean = False
        Try
            Dim invalid As New Af3Sequence("ACDX")
        Catch ex As ArgumentException
            rejected = True
            Call Capture("rejectedMessage", ex.Message)
        End Try

        Call DebugAudit.Test(rejected, "non-standard residue is rejected")
    End Sub

    Private Sub TestOptionsDefaults()
        Dim options As New Af3Options With {.WeightsPath = "af3.bin.zst"}
        Call Capture("numRecycles", options.NumRecycles)
        Call Capture("numSamples", options.NumSamples)
        Call Capture("diffusionSteps", options.DiffusionSteps)

        Call DebugAudit.Test(options.NumRecycles = 10, "default recycle count matches official AF3")
        Call DebugAudit.Test(options.NumSamples = 5, "default sample count matches official AF3")
        Call DebugAudit.Test(options.DiffusionSteps = 200, "default diffusion steps match official AF3")
    End Sub

    Private Sub TestCcdResource()
        Dim ccd = SMRUCC.genomics.MoleculeKit.AlphaFold3.Ccd.StandardProteinCcd.SharedInstance
        Dim names = ccd.ResidueNames.ToArray()
        Call Capture("ccdResidueCount", names.Length)
        Call DebugAudit.Test(names.Length = 20, "embedded CCD resource contains 20 standard amino acids")

        Dim ala = ccd.GetResidue("ALA")
        Dim trp = ccd.GetResidue("TRP")
        Call Capture("alaAtomCount", ala.Atoms.Length)
        Call Capture("trpAtomCount", trp.Atoms.Length)
        Call LocalCapture("alaFirstAtom", ala.Atoms(0).Name & ":" & ala.Atoms(0).Element & ":" & ala.Atoms(0).AtomicNumber)
        Call DebugAudit.Test(ala.Atoms.Any(Function(a) a.Name = "N" AndAlso a.AtomicNumber = 7), "ALA has backbone N with atomic number 7")
        Call DebugAudit.Test(ala.Atoms.Any(Function(a) a.Name = "OXT"), "ALA CCD entry includes OXT")
        Call DebugAudit.Test(trp.Aatype = 17, "TRP maps to AF3 aatype 17")
    End Sub

    Private Sub TestFeatureBuilder()
        Dim seq As New Af3Sequence("ACDEFGHIKLMNPQRSTVWY", "standard20")
        Dim opts As New Af3Options With {.WeightsPath = "unused", .Seed = 42}
        Dim feats = Af3FeatureBuilder.Build(seq, opts)

        Call Capture("featureSeqLength", feats.SeqLength)
        Call Capture("featureNumTokens", feats.NumTokens)
        Call Capture("featureNumAtoms", feats.NumAtoms)
        Call Capture("featureNumSubsets", feats.NumSubsets)
        Call Capture("flatAtomCount", feats.FlatAtoms.Length)

        Call DebugAudit.Test(feats.SeqLength = 20, "feature builder keeps sequence length")
        Call DebugAudit.Test(feats.NumTokens = 128, "short sequence uses first AF3 bucket (128 tokens)")
        Call DebugAudit.Test(feats.NumAtoms = 3072 AndAlso feats.NumSubsets = 96, "atom padding rounds 24*N to 32-atom subsets")
        Call DebugAudit.Test(feats.MsaRows.Length = 16384 * 128, "MSA rows have official [16384, N] shape")
        Call DebugAudit.Test(feats.MsaMask(0) AndAlso feats.MsaMask(128) AndAlso Not feats.MsaMask(256),
            "only the first two MSA query rows are valid")
        Call DebugAudit.Test(feats.MsaRows(0) = 0 AndAlso feats.MsaRows(1) = 4, "MSA query encodes A=0 and C=4")
        Call DebugAudit.Test(feats.Profile(0 * 31 + 0) = 1.0F AndAlso feats.Profile(1 * 31 + 4) = 1.0F,
            "profile one-hot matches first residues")
        Call DebugAudit.Test(feats.Profile(20 * 31 + 0) = 0.0F, "padded profile columns are zero")
        Call DebugAudit.Test(feats.TemplateAatype.Length = 4 * 128 AndAlso feats.TemplateAtomMask.All(Function(x) Not x),
            "four blank templates are provided")
        Call DebugAudit.Test(feats.RefMask(0) AndAlso Not feats.RefMask(5),
            "ALA first atom valid; internal OXT blank slot has ref_mask false")
        Call DebugAudit.Test(feats.RefPositions.Skip(0).Take(3).Any(Function(v) v <> 0.0F), "reference positions are augmented")
        Call DebugAudit.Test(feats.TokenAtomNames(0) = "N" AndAlso feats.TokenAtomNames(23) = "", "token 0 slot 0 is N and padded slots are blank")
        Call DebugAudit.Test(feats.TokenAtomsToQueries.Shape(0) = 96 AndAlso feats.TokenAtomsToQueries.Shape(1) = 32,
            "token atoms to queries gather has [num_subsets, 32] shape")
        Call DebugAudit.Test(feats.TokensToQueries.Shape(0) = 96 AndAlso feats.TokensToQueries.Shape(1) = 32,
            "tokens to queries gather has [num_subsets, 32] shape")
        Call DebugAudit.Test(feats.TokensToKeys.Shape(0) = 96 AndAlso feats.TokensToKeys.Shape(1) = 128,
            "tokens to keys gather has [num_subsets, 128] shape")
        Call DebugAudit.Test(feats.QueriesToKeys.Shape(0) = 96 AndAlso feats.QueriesToKeys.Shape(1) = 128,
            "queries to keys gather has [num_subsets, 128] shape")
        Call DebugAudit.Test(feats.TokenAtomsToPseudoBeta.Shape(0) = 128, "pseudo-beta gather has [num_tokens] shape")
        Call DebugAudit.Test(feats.TokensToPolymerLigandBonds.Shape(0) = 128 AndAlso feats.TokensToPolymerLigandBonds.Shape(1) = 2,
            "bond placeholder gather has [num_tokens, 2] shape")
        Call DebugAudit.Test(feats.TokensToLigandLigandBonds.Shape(0) = 1280, "ligand-ligand bond placeholder has [10*num_tokens, 2] shape")

        Dim firstSlots As New List(Of String)()
        For slot As Integer = 0 To 23
            If Not String.IsNullOrEmpty(feats.TokenAtomNames(slot)) Then
                Call firstSlots.Add(feats.TokenAtomNames(slot))
            End If
        Next
        Call Capture("alaTokenSlotsHead", String.Join(",", firstSlots))
        Call DebugAudit.Test(firstSlots.Contains("N") AndAlso firstSlots.Contains("CA") AndAlso firstSlots.Contains("C") AndAlso firstSlots.Contains("O"),
            "ALA token contains standard backbone heavy atoms")
    End Sub

    Private Sub TestPdbBuilder(workspace As String)
        Dim seq As New Af3Sequence("ACDEFGHIK", "pdb-demo")
        Dim opts As New Af3Options With {.WeightsPath = "unused", .Seed = 7}
        Dim feats = Af3FeatureBuilder.Build(seq, opts)
        Dim coords(feats.NumTokens * feats.MaxAtomsPerToken * 3 - 1) As Single
        Dim lddt(feats.NumTokens * feats.MaxAtomsPerToken - 1) As Single
        For i As Integer = 0 To feats.FlatAtoms.Length - 1
            Dim fa = feats.FlatAtoms(i)
            Dim slot As Integer = fa.TokenIndex * feats.MaxAtomsPerToken + fa.AtomSlot
            coords(slot * 3) = CSng(i * 1.5)
            coords(slot * 3 + 1) = CSng(i * 0.25)
            coords(slot * 3 + 2) = CSng(i * -0.5)
            lddt(slot) = CSng(50.0 + i Mod 40)
        Next

        Dim mol = Af3PdbBuilder.BuildModel(feats, coords, lddt, "AF3DEMO")
        Dim pdb = Af3PdbBuilder.BuildPdb(mol, "pdb-demo")
        Dim outPath = Path.Combine(workspace, "af3-demo.pdb")
        Call PdbDocumentWriter.Save(mol, outPath, "pdb-demo", "AlphaFold3 test")
        Dim reloaded As PDB = PDB.Load(outPath)

        Call Capture("pdbAtomCount", mol.Atoms.Count)
        Call Capture("pdbFlatAtoms", feats.FlatAtoms.Length)
        Call Capture("pdbReloadedAtoms", reloaded.AtomStructures.SelectMany(Function(m) m.Atoms).Count())
        Call DebugAudit.Test(mol.Atoms.Count = feats.FlatAtoms.Length, "PDB model atom count equals flat output layout")
        Call DebugAudit.Test(pdb IsNot Nothing AndAlso pdb.AtomStructures.SelectMany(Function(m) m.Atoms).Count() = mol.Atoms.Count, "PDB object exposes all atoms")
        Call DebugAudit.Test(File.Exists(outPath) AndAlso reloaded.AtomStructures.SelectMany(Function(m) m.Atoms).Count() = mol.Atoms.Count, "written PDB can be read back by RCSB-PDB")
        Call DebugAudit.Test(Math.Abs(mol.Atoms(0).TempFactor - 50.0) < 0.001, "pLDDT is written into B-factor")
        Call DebugAudit.Test(mol.Atoms(0).ResName = "ALA" AndAlso mol.Atoms(0).ResSeq = 1 AndAlso mol.Atoms(0).ChainID = "A",
            "first atom carries residue and chain metadata")
    End Sub

    Private Sub LocalCapture(name As String, value As Object)
        Call DebugAudit.Capture(name, value)
    End Sub

    Private Sub TestExternalCcdResources(ccdDir As String)
        If String.IsNullOrWhiteSpace(ccdDir) OrElse Not Directory.Exists(ccdDir) Then
            Call DebugAudit.Mark("external CCD directory not present; skipped", ccdDir)
            Return
        End If

        Dim cifPath As String = Path.Combine(ccdDir, "components.cif")
        Dim msgpackPath As String = Path.Combine(ccdDir, "ccd.msgpack")

        If File.Exists(cifPath) Then
            Dim doc As CifDataFile = CifDataFile.Load(cifPath)
            Call Capture("cifBlockCount", doc.Blocks.Count)
            Call DebugAudit.Test(doc.Blocks.Count = 20, "RCSB-PDB CIF parser reads 20 CCD data blocks")

            Dim ala As CifDataBlock = doc.GetBlock("ALA")
            Dim atomIds As String() = ala.GetValues("_chem_comp_atom.atom_id")
            Dim bondIds As String() = ala.GetValues("_chem_comp_bond.atom_id_1")
            Call Capture("cifAlaAtomCount", atomIds.Length)
            Call Capture("cifAlaBondCount", bondIds.Length)
            Call Capture("cifAlaFirstAtoms", String.Join(",", atomIds.Take(6)))
            Call DebugAudit.Test(atomIds.Length = 13 AndAlso atomIds(0) = "N" AndAlso atomIds(1) = "CA" AndAlso atomIds(4) = "CB" AndAlso atomIds(5) = "OXT",
                "CIF parser preserves CCD atom order and OXT slot")
            Call DebugAudit.Test(bondIds.Length > 0, "CIF parser reads _chem_comp_bond loop columns")
        Else
            Call DebugAudit.Mark("components.cif missing; skipped", cifPath)
        End If

        Dim candidates As New List(Of Tuple(Of String, String))()
        If File.Exists(msgpackPath) Then Call candidates.Add(Tuple.Create("msgpack", msgpackPath))
        If File.Exists(cifPath) Then Call candidates.Add(Tuple.Create("cif", cifPath))
        Call DebugAudit.Test(candidates.Count > 0, "external CCD resources are present for testing")

        Dim baselineCcd As StandardProteinCcd = StandardProteinCcd.SharedInstance
        Dim baselineFeatures As Af3Features = BuildCcdTestFeatures(Nothing)

        For Each candidate In candidates
            Dim label As String = candidate.Item1
            Dim path As String = candidate.Item2
            Try
                Dim ccd As StandardProteinCcd = StandardProteinCcd.LoadFromFile(path)
                Call Capture($"{label}CcdResidueCount", ccd.ResidueNames.Count())
                Dim match As Boolean = True
                Dim detail As String = Nothing

                For Each code As String In baselineCcd.ResidueNames
                    Dim expected As CcdResidueEntry = baselineCcd.GetResidue(code)
                    Dim actual As CcdResidueEntry = Nothing
                    If Not ccd.TryGetResidue(code, actual) OrElse actual Is Nothing Then
                        match = False : detail = $"missing residue {code}" : Exit For
                    End If
                    If expected.Aatype <> actual.Aatype OrElse expected.OneLetter <> actual.OneLetter OrElse
                       expected.Atoms.Length <> actual.Atoms.Length Then
                        match = False : detail = $"metadata mismatch for {code}" : Exit For
                    End If
                    For i As Integer = 0 To expected.Atoms.Length - 1
                        Dim ea As CcdAtomEntry = expected.Atoms(i)
                        Dim aa As CcdAtomEntry = actual.Atoms(i)
                        If ea.Name <> aa.Name OrElse ea.Element <> aa.Element OrElse
                           ea.AtomicNumber <> aa.AtomicNumber OrElse ea.Charge <> aa.Charge OrElse
                           Math.Abs(ea.X - aa.X) > 0.000001 OrElse Math.Abs(ea.Y - aa.Y) > 0.000001 OrElse
                           Math.Abs(ea.Z - aa.Z) > 0.000001 OrElse ea.Leaving <> aa.Leaving Then
                            match = False
                            detail = $"{code} atom {i}: expected {ea.Name}/{ea.Element}/{ea.AtomicNumber}/{ea.Charge} vs {aa.Name}/{aa.Element}/{aa.AtomicNumber}/{aa.Charge}"
                            Exit For
                        End If
                    Next
                    If Not match Then Exit For
                Next

                Call DebugAudit.Test(match, $"{label} CCD atom table matches embedded JSON resource", detail)

                Dim features As Af3Features = BuildCcdTestFeatures(path)
                Dim sameFlat As Boolean = features.FlatAtoms.Length = baselineFeatures.FlatAtoms.Length
                If sameFlat Then
                    For i As Integer = 0 To features.FlatAtoms.Length - 1
                        Dim a As Af3FlatAtom = features.FlatAtoms(i)
                        Dim b As Af3FlatAtom = baselineFeatures.FlatAtoms(i)
                        If a.AtomName <> b.AtomName OrElse a.Element <> b.Element OrElse
                           a.ResName <> b.ResName OrElse a.ResId <> b.ResId OrElse
                           a.TokenIndex <> b.TokenIndex OrElse a.AtomSlot <> b.AtomSlot Then
                            sameFlat = False : Exit For
                        End If
                    Next
                End If

                Dim sameRef As Boolean = features.RefPositions.Length = baselineFeatures.RefPositions.Length AndAlso
                                         features.RefMask.SequenceEqual(baselineFeatures.RefMask)
                If sameRef Then
                    For i As Integer = 0 To features.RefPositions.Length - 1
                        If Math.Abs(features.RefPositions(i) - baselineFeatures.RefPositions(i)) > 0.00001F Then
                            sameRef = False : Exit For
                        End If
                    Next
                End If

                Call Capture($"{label}FeatureFlatAtomCount", features.FlatAtoms.Length)
                Call DebugAudit.Test(sameFlat, $"{label} CCD resource drives identical feature atom layout")
                Call DebugAudit.Test(sameRef, $"{label} CCD resource drives identical reference structure features")
            Catch ex As Exception
                Call Capture($"{label}CcdError", ex.ToString())
                Call DebugAudit.Test(False, $"{label} CCD resource failed to load: {ex.Message}")
            End Try
        Next

        Dim cloned As Af3Options = New Af3Options With {.CcdResourcePath = "custom.ccd"}.Clone()
        Call DebugAudit.Test(cloned.CcdResourcePath = "custom.ccd", "Af3Options.Clone preserves CcdResourcePath")
    End Sub

    Private Function BuildCcdTestFeatures(ccdPath As String) As Af3Features
        Dim seq As New Af3Sequence("ACDEFGHIKLMNPQRSTVWY", "ccd-test")
        Dim opt As New Af3Options With {
            .WeightsPath = "unused",
            .CcdResourcePath = ccdPath,
            .Buckets = {20},
            .MaxTokens = 128,
            .Seed = 1234
        }
        Return Af3FeatureBuilder.Build(seq, opt)
    End Function

    Private Sub TestEndToEndSmoke(workspace As String, weightsPath As String, useGpu As Boolean, Optional ccdPath As String = Nothing)
        If String.IsNullOrEmpty(weightsPath) Then
            weightsPath = "C:\Users\Administrator\Downloads\af3.bin.zst"
        End If

        Dim seq As String = "ACDE"
        Dim opts As New Af3Options With {
            .WeightsPath = weightsPath,
            .CcdResourcePath = ccdPath,
            .Buckets = {seq.Length},
            .MaxTokens = 128,
            .NumRecycles = 0,
            .NumSamples = 1,
            .DiffusionSteps = 1,
            .Seed = 42,
            .ChainId = "A",
            .UseGpu = useGpu
        }

        Using DebugAudit.Watch("tiny AF3 end-to-end inference")
            Dim result As Af3Result = Af3Predictor.Predict(seq, opts)
            Dim sample As Af3Sample = result.Primary
            Dim outPath As String = Path.Combine(workspace, "af3-tiny.pdb")
            Dim saved As String = sample.SavePdb(outPath)
            Dim reloaded As PDB = PDB.Load(saved)

            Call Capture("tinyAtomCount", sample.Model.Atoms.Count)
            Call Capture("tinySampleCount", result.Samples.Length)
            Call Capture("tinyElapsedSeconds", result.ElapsedSeconds)
            Call Capture("tinyUsedGpu", result.UsedGpu)
            Call Capture("tinyGpuError", result.GpuError)
            Call Capture("tinyCcdResourcePath", result.Options.CcdResourcePath)
            Call Capture("tinyFirstLddt", sample.PredictedLddt(0))
            Call DebugAudit.Test(result.Samples.Length = 1, "smoke run produced one diffusion sample")
            Call DebugAudit.Test(sample.Model.Atoms.Count > 0, "smoke model contains atoms")
            Call DebugAudit.Test(sample.TokenAtomCoordinates.All(Function(v) Not Single.IsNaN(v) AndAlso Not Single.IsInfinity(v)),
                "predicted coordinates are finite")
            Call DebugAudit.Test(sample.PredictedLddt(0) >= 0.0F AndAlso sample.PredictedLddt(0) <= 100.0F,
                "pLDDT is in 0..100 range")
            Call DebugAudit.Test(File.Exists(saved) AndAlso reloaded.AtomStructures.SelectMany(Function(m) m.Atoms).Count() = sample.Model.Atoms.Count,
                "small AF3 PDB writes and reads back")
        End Using
    End Sub

    Private Function GetArgument(args As String(), name As String, fallback As String) As String
        If args Is Nothing Then Return fallback

        For i As Integer = 0 To args.Length - 1
            If String.Equals(args(i), name, StringComparison.OrdinalIgnoreCase) Then
                If i + 1 < args.Length Then Return args(i + 1)
            End If
        Next

        Return fallback
    End Function

End Module
