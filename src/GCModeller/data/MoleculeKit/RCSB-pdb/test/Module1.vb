Imports System
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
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
