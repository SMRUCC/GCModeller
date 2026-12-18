Imports System
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.Data.RCSB.PDB.WebServices.AlphaFold

''' <summary>
''' Live endpoint checks for the AlphaFold DB web request module.
''' Test results are recorded with DebugAudit and exported to test/output/.
''' </summary>
Module Module1

    Const Accession$ = "Q5VSL9"

    Function Main() As Integer
        Call DebugAudit.Reset()
        Call DebugAudit.Mark("api base", AlphaFoldAPI.API_BASE)

        Dim folder As String = ResolveOutputDirectory()

        Console.WriteLine($"AlphaFold DB API checks ({AlphaFoldAPI.API_BASE})")
        Console.WriteLine($"report folder: {folder}")

        ' 离线解析回归：不依赖网络
        Call Check("pdb parsing regression", AddressOf ParsingRegression)

        If Environment.GetEnvironmentVariable("RCSB_TEST_SKIP_NETWORK") = "1" Then
            Call DebugAudit.Mark("network tests", "skipped via RCSB_TEST_SKIP_NETWORK")
            GoTo Report
        End If

        Call Check("prediction", Sub()
                                     Dim entry As EntrySummary = AlphaFoldAPI.GetPrediction(Accession)

                                     Call DebugAudit.Test(entry IsNot Nothing, "prediction: entry returned")
                                     If entry IsNot Nothing Then
                                         Call DebugAudit.AreEqual("AF-Q5VSL9-F1", entry.modelEntityId, "prediction: model entity ID")
                                         Call DebugAudit.AreEqual(Accession, entry.uniprotAccession, "prediction: UniProt accession")
                                         Call DebugAudit.Test(entry.cifUrl?.StartsWith("https://") = True, "prediction: cifUrl is absolute")
                                         Call DebugAudit.Mark("pLDDT", entry.globalMetricValue)
                                     End If
                                 End Sub)

        Call Check("predictions (with complexes)", Sub()
                                                      Dim entries As EntrySummary() = AlphaFoldAPI.GetPredictions(Accession, includeComplexes:=True)

                                                      Call DebugAudit.Test(entries IsNot Nothing AndAlso entries.Length > 0,
                                                                           "predictions: at least one model")
                                                      Call DebugAudit.Mark("model count", If(entries, {}).Length)
                                                  End Sub)

        Call Check("complexes", Sub()
                                    Dim models As ComplexModel() = AlphaFoldAPI.GetComplexes("P24941")

                                    Call DebugAudit.Test(models IsNot Nothing AndAlso models.Length > 0,
                                                         "complexes: models returned")

                                    Call DebugAudit.Test(models IsNot Nothing, "complexes: response parsed")
                                    Call DebugAudit.Mark("complex count", If(models, {}).Length)
                                End Sub)

        Call Check("uniprot summary", Sub()
                                          Dim info As UniprotSummary = AlphaFoldAPI.GetUniprotSummary(Accession)

                                          Call DebugAudit.Test(info IsNot Nothing, "uniprot summary: response parsed")
                                          If info IsNot Nothing Then
                                              Call DebugAudit.AreEqual(Accession, info.uniprot_entry?.ac, "uniprot summary: accession")
                                              Call DebugAudit.Test(If(info.structures, {}).Length > 0, "uniprot summary: structures returned")
                                          End If
                                      End Sub)

        Call Check("sequence summary", Sub()
                                           Dim seq$ = AlphaFoldAPI.GetPrediction(Accession)?.sequence
                                           Dim info As SequenceSummary = AlphaFoldAPI.GetSequenceSummary(seq, rows:=3)

                                           Call DebugAudit.Test(info IsNot Nothing, "sequence summary: response parsed")
                                           If info IsNot Nothing Then
                                               Call DebugAudit.Test(info.entry?.checksum IsNot Nothing, "sequence summary: checksum returned")
                                               Call DebugAudit.Test(If(info.structures, {}).Length > 0, "sequence summary: structures returned")
                                           End If
                                       End Sub)

        Call Check("annotations", Sub()
                                      Dim data As AnnotationResponse = AlphaFoldAPI.GetAnnotations(Accession)

                                      Call DebugAudit.Test(data IsNot Nothing, "annotations: response parsed")
                                      If data IsNot Nothing Then
                                          Call DebugAudit.AreEqual(Accession, data.accession, "annotations: accession")
                                      End If
                                  End Sub)

        Call Check("kinase annotations", Sub()
                                             Dim data As KinaseAnnotationResidues = AlphaFoldAPI.GetKinaseAnnotations("P00520")

                                             Call DebugAudit.Test(data IsNot Nothing, "kinase annotations: response parsed")
                                             Call DebugAudit.Mark("kinase residues", If(data?.results, {}).Length)
                                         End Sub)

        Call Check("kinase substrates", Sub()
                                            Dim page As KinaseSubstratesPage = AlphaFoldAPI.GetKinaseSubstrates("P24941", limit:=5)

                                            Call DebugAudit.Test(page IsNot Nothing, "kinase substrates: response parsed")
                                            Call DebugAudit.Test(page?.total >= 0, "kinase substrates: total returned")
                                        End Sub)

        Call Check("kinase summary", Sub()
                                         Dim info As KinaseSummary = AlphaFoldAPI.GetKinaseSummary("P24941")

                                         Call DebugAudit.Test(info IsNot Nothing, "kinase summary: response parsed")
                                         Call DebugAudit.AreEqual("P24941", info?.kinase_accession, "kinase summary: accession")
                                     End Sub)

        Call Check("kinase substrates (POST batch)", Sub()
                                                         Dim json$ = AlphaFoldAPI.PostKinaseSubstrates({"P24941", "P06493"}, countOnly:=True)

                                                         Call DebugAudit.Test(json IsNot Nothing AndAlso json.Contains("total"),
                                                                              "POST kinase substrates: counts returned")
                                                     End Sub)

        Call Check("phosphorylation sites (POST)", Sub()
                                                      Dim data As PhosphorylationSitesResults = AlphaFoldAPI.PostPhosphorylationSites({"P00520"})

                                                      Call DebugAudit.Test(data IsNot Nothing, "POST phosphorylation sites: response parsed")
                                                      If data IsNot Nothing Then
                                                          Call DebugAudit.Test(If(data.results, {}).Length > 0,
                                                                               "POST phosphorylation sites: results returned")
                                                      End If
                                                  End Sub)

        Call Check("model download", Sub()
                                         Dim entry As EntrySummary = AlphaFoldAPI.GetPrediction(Accession)
                                         Dim saved$ = AlphaFoldAPI.DownloadModel(entry, Path.Combine(folder, "AF-Q5VSL9-F1.pdb"),
                                                                                 AlphaFoldTypes.FormatPdb)

                                         Call DebugAudit.Test(New FileInfo(saved).Length > 0, "model download: non-empty PDB file")
                                     End Sub)

Report:
        Dim textPath$ = Path.Combine(folder, "audit_report.txt")
        Dim jsonPath$ = Path.Combine(folder, "audit_report.json")

        Call File.WriteAllText(textPath, DebugAudit.Dump(includeRecords:=True))
        Call File.WriteAllText(jsonPath, DebugAudit.ToJson(indent:=True))

        Console.WriteLine()
        Console.WriteLine(DebugAudit.Dump(includeRecords:=False))
        Console.WriteLine($"text report : {textPath}")
        Console.WriteLine($"json report : {jsonPath}")
        Console.WriteLine($"failures    : {DebugAudit.FailureCount}")

        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    ''' <summary>
    ''' Offline regression for the parsing data required by 3D structure rendering.
    ''' </summary>
    Private Sub ParsingRegression()
        Dim text As String = String.Join(vbLf, New String() {
            Line("HELIX ", 80, "8", "1", "12", "1", "16", "ALA", "20", "A", "22", "100", "27", "A", "29", "GLY", "33", "A", "35", "105", "40", "A", "39", "1", "42", "6"),
            Line("SHEET ", 80, "8", "1", "12", "S1", "15", "2", "22", "A", "23", "30", "30", "VAL", "34", "A", "35", "40", "42", "LEU", "46", "B"),
            Line("TURN  ", 80, "8", "1", "12", "T1", "16", "ASP", "20", "A", "22", "50", "29", "GLU", "33", "A", "35", "53", "41", "I"),
            Line("ATOM  ", 80, "7", "1", "13", " CA", "18", "ALA", "22", "A", "23", "100", "27", "A", "31", "   10.000", "39", "   20.000", "47", "   30.000", "77", " C"),
            Line("ATOM  ", 80, "7", "2", "13", " CA", "18", "ALA", "22", "A", "23", "100", "27", "B", "31", "   40.000", "39", "   50.000", "47", "   60.000", "77", " C"),
            Line("CONECT", 80, "7", "1", "12", "2"),
            "FOOBAR unknown records must be ignored",
            "END"
        })

        Dim pdb As PDB = PDB.Parse(text)

        Call DebugAudit.Test(Not pdb Is Nothing, "parse: document created despite TURN/unknown records")
        If pdb Is Nothing Then Return

        Call DebugAudit.AreEqual(1, If(pdb.Helix?.Records.Count, 0), "HELIX: structured record exposed")
        Call DebugAudit.AreEqual(100, If(pdb.Helix?.Records(0).InitResSeq, -1), "HELIX: start residue parsed")
        Call DebugAudit.AreEqual(1, If(pdb.Sheet?.Records.Count, 0), "SHEET: structured record exposed")
        Call DebugAudit.AreEqual(1, If(pdb.Turn?.Records.Count, 0), "TURN: structured record exposed")

        Dim model = pdb.Model("1")
        Dim residues As List(Of Residue) = ResidueModel.GroupResidues(model.Atoms)

        Call DebugAudit.AreEqual(2, residues.Count, "insertion code: 100A/100B stay separate")
        Call DebugAudit.AreEqual("A", residues(0).InsertionCode.Trim(), "insertion code: first residue")
        Call DebugAudit.AreEqual("B", residues(1).InsertionCode.Trim(), "insertion code: second residue")

        Call DebugAudit.AreEqual(SSState.Helix, SecondaryStructure.GetState(pdb, "A", 100, "A"),
                                 "secondary structure: HELIX lookup")
        Call DebugAudit.AreEqual(SSState.Coil, SecondaryStructure.GetState(pdb, "A", 200, " "),
                                 "secondary structure: coil fallback")

        Dim bonds As List(Of Bond) = Connectivity.ConectBonds(model.Atoms, pdb.Conect)

        Call DebugAudit.AreEqual(1, bonds.Count, "CONECT: one bond resolved")
        If bonds.Count > 0 Then
            Call DebugAudit.AreEqual(0, bonds(0).A, "CONECT: serial 1 mapped to atom index 0")
            Call DebugAudit.AreEqual(1, bonds(0).B, "CONECT: serial 2 mapped to atom index 1")
        End If

        Call DebugAudit.AreEqual("Cl", PdbLineParser.NormalizeElement("CL"), "element: CL is not truncated")
        Call DebugAudit.AreEqual("Fe", PdbLineParser.NormalizeElement("FE"), "element: FE is not truncated")
        Call DebugAudit.AreEqual(1.7, ElementTable.VdwRadius("C"), "element: carbon vdW radius")
        Call DebugAudit.AreEqual("FF0D0D", ElementTable.CpkColor("O"), "element: oxygen CPK colour")
    End Sub

    ''' <summary>
    ''' Build a PDB fixed-column record line: fields are (1-based column, text) pairs.
    ''' </summary>
    Private Function Line(record As String, length As Integer, ParamArray fields As String()) As String
        Dim chars(length - 1) As Char

        For i As Integer = 0 To chars.Length - 1
            chars(i) = " "c
        Next

        For i As Integer = 0 To record.Length - 1
            chars(i) = record(i)
        Next

        For i As Integer = 0 To fields.Length - 1 Step 2
            Dim column As Integer = Integer.Parse(fields(i))
            Dim text As String = fields(i + 1)

            For k As Integer = 0 To text.Length - 1
                Dim pos As Integer = column - 1 + k

                If pos >= 0 AndAlso pos < chars.Length Then chars(pos) = text(k)
            Next
        Next

        Return New String(chars)
    End Function

    Private Sub Check(name As String, action As Action)
        Console.WriteLine($"> {name}")

        Try
            Call action()
        Catch ex As Exception
            Call DebugAudit.Test(False, $"{name}: {ex.GetType().Name}: {ex.Message}")
        End Try
    End Sub

    Private Function ResolveOutputDirectory() As String
        Dim folder As New DirectoryInfo(AppContext.BaseDirectory)

        While folder IsNot Nothing
            If File.Exists(Path.Combine(folder.FullName, "test.vbproj")) Then
                Return Ensure(Path.Combine(folder.FullName, "output"))
            End If

            folder = folder.Parent
        End While

        Return Ensure(Path.Combine(AppContext.BaseDirectory, "output"))
    End Function

    Private Function Ensure(folder As String) As String
        If Not Directory.Exists(folder) Then
            Call Directory.CreateDirectory(folder)
        End If

        Return folder
    End Function

End Module
