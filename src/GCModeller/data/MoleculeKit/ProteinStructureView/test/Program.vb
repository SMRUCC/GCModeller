Imports System.Drawing
Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Imaging.Driver
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.WebServices
Imports SMRUCC.genomics.Data.RCSB.PDB.WebServices.AlphaFold
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView

''' <summary>
''' End-to-end rendering test: download proteins of different lengths through the
''' existing RCSB / AlphaFold web APIs, then render all seven representations to PNG.
''' </summary>
''' <remarks>
''' Set PROTEIN_VIEW_TEST_DOWNLOAD=1 to skip all network calls and use cached PDB files
''' under test/output/pdb/. Reports are written to test/output/ via DebugAudit.
''' </remarks>
Module Program

    Private ReadOnly imageSize As New Size(900, 700)
    Private ReadOnly allModes As RenderMode() = {
        RenderMode.Wireframe, RenderMode.BallAndStick, RenderMode.CaTrace,
        RenderMode.Ribbon, RenderMode.Cartoon, RenderMode.CPK, RenderMode.Surface
    }

    Sub New()
        Call ImageDriver.Register()
    End Sub

    Function Main() As Integer
        Dim folder As String = Report.ResolveOutputDirectory()
        Dim pdbDir As String = Path.Combine(folder, "pdb")

        If Not Directory.Exists(pdbDir) Then Call Directory.CreateDirectory(pdbDir)

        Call DebugAudit.Reset()
        Call DebugAudit.Mark("output directory", folder)
        Call DebugAudit.Mark("pdb cache", pdbDir)

        Dim skipDownload As Boolean = Environment.GetEnvironmentVariable("PROTEIN_VIEW_TEST_DOWNLOAD") = "1"
        Dim cases As List(Of ProteinCase) = TestCases.All()

        Call Report.Section($"protein rendering ({cases.Count} structures x {allModes.Length} modes)")

        For Each item As ProteinCase In cases
            Call runCase(item, folder, pdbDir, skipDownload)
        Next

        Call Report.Section("audit report")

        Dim outputs = Report.Save(folder)

        Console.WriteLine(DebugAudit.Dump(includeRecords:=False))
        Console.WriteLine($"text report : {outputs.text}")
        Console.WriteLine($"json report : {outputs.json}")
        Console.WriteLine($"images      : {folder}")
        Console.WriteLine($"failures    : {DebugAudit.FailureCount}")

        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    Private Sub runCase(item As ProteinCase, folder As String, pdbDir As String, skipDownload As Boolean)
        Console.WriteLine()
        Console.WriteLine($"> {item}")

        Dim source As String = Nothing

        Try
            source = resolveSource(item, pdbDir, skipDownload)
        Catch ex As Exception
            Call DebugAudit.Test(False, $"{item.Name}: download failed -> {ex.GetType().Name}: {ex.Message}")
            Return
        End Try

        If String.IsNullOrEmpty(source) OrElse Not File.Exists(source) Then
            Call DebugAudit.Test(False, $"{item.Name}: no local PDB file (set PROTEIN_VIEW_TEST_DOWNLOAD=0 to fetch it)")
            Return
        End If

        Dim pdb As PDB = PDB.Load(source)

        If pdb Is Nothing Then
            Call DebugAudit.Test(False, $"{item.Name}: PDB parse returned Nothing")
            Return
        End If

        Dim scene As ProteinScene = ProteinScene.Compile(pdb)
        Dim viewer As New ProteinViewer(scene)

        Call DebugAudit.Test(scene.Atoms.Count > 0, $"{item.Name}: parsed {scene.Atoms.Count} heavy atoms")
        Call DebugAudit.Test(scene.CATrace.Length > 0, $"{item.Name}: C-alpha trace has {scene.CATrace.Length} residues")
        Call DebugAudit.Mark($"{item.Name} structure", $"atoms={scene.Atoms.Count}, residues={scene.Residues.Count}, bonds={scene.Bonds.Count}")

        For Each mode As RenderMode In allModes
            Dim png As String = Path.Combine(folder, $"{item.Name}.{RenderModes.FileToken(mode)}.png")

            Try
                Dim ok As Boolean = viewer.SavePng(png, mode, imageSize)
                Dim length As Long = If(File.Exists(png), New FileInfo(png).Length, 0)

                Call DebugAudit.Test(ok AndAlso length > 0,
                                     $"{item.Name}/{mode}: PNG written ({length} bytes)")
            Catch ex As Exception
                Call DebugAudit.Test(False, $"{item.Name}/{mode}: render failed -> {ex.GetType().Name}: {ex.Message}")
            End Try
        Next
    End Sub

    Private Function resolveSource(item As ProteinCase, pdbDir As String, skipDownload As Boolean) As String
        Dim local As String = Path.Combine(pdbDir, item.Name & ".pdb")

        If File.Exists(local) Then Return local
        If skipDownload Then Return Nothing

        If String.Equals(item.Source, "AlphaFold", StringComparison.OrdinalIgnoreCase) Then
            Dim entry As EntrySummary = AlphaFoldAPI.GetPrediction(item.Accession)

            If entry Is Nothing Then Return Nothing
            Return AlphaFoldAPI.DownloadModel(entry, local, AlphaFoldTypes.FormatPdb)
        Else
            Return PDBEntry.DownloadPDBStructure(item.Accession, pdbDir, item.Name & ".pdb")
        End If
    End Function
End Module
