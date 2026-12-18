Imports System.Drawing
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Text.Json
Imports System.Text.Json.Serialization
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Analysis.DockingReporting.Reporting
Imports SMRUCC.genomics.Analysis.DockingReporting.Visualization
Imports SMRUCC.genomics.Analysis.DockingReporting.Workflow
Imports SMRUCC.genomics.Molecule.SMILES
Imports SMRUCC.genomics.Molecule.SMILES.Graph
Imports SMRUCC.genomics.Molecule.SMILES.PDBExport
Imports SMRUCC.genomics.Molecule.VinaDock.Core
Imports SMRUCC.genomics.Molecule.VinaDock.Model
Imports SMRUCC.genomics.MoleculeKit.ProteinStructure
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' End-to-end structure prediction, PDB-based molecular docking, visualization and Word report
''' workflow for optimized protein sequences and substrates.
''' </summary>
<Package("docking", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module docking_workflow_tools

    ''' <summary>Predict a coarse-grained protein 3D structure from sequence and save it as PDB.</summary>
    <ExportAPI("protein_to_pdb")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinToPdb(sequence As String, pdb_file As String,
                                 Optional sa_iterations As Integer = 300,
                                 Optional lbfgs_iterations As Integer = 100,
                                 Optional restarts As Integer = 1,
                                 Optional seed As Integer = 42,
                                 Optional use_tr_rosetta As Boolean = True,
                                 Optional tr_rosetta_weight As Double = 5.0,
                                 Optional title As String = Nothing,
                                 Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(sequence) Then Return RInternal.debug.stop("protein sequence is required!", env)
        If String.IsNullOrWhiteSpace(pdb_file) Then Return RInternal.debug.stop("output pdb file is required!", env)

        Try
            Dim opts As New FoldingOptions With {
                .SaIterations = Math.Max(1, sa_iterations),
                .LbfgsIterations = Math.Max(0, lbfgs_iterations),
                .Restarts = Math.Max(1, restarts),
                .RandomSeed = seed,
                .UseTrRosetta = use_tr_rosetta,
                .TrRosettaWeight = tr_rosetta_weight,
                .TrRosettaCutoffs = New Double() {0.15},
                .TrRosettaStages = New Integer() {3}
            }
            Dim result As FoldingResult = ProteinFolder.Fold(sequence, opts)
            Dim path As String = result.SavePdb(pdb_file, If(String.IsNullOrWhiteSpace(title), "predicted_protein", title))

            Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
            Call table.columns.Add("status", New String() {"ok"})
            Call table.columns.Add("pdb_file", New String() {IO.Path.GetFullPath(path)})
            Call table.columns.Add("sequence_length", New Integer() {result.Sequence.Length})
            Call table.columns.Add("atom_count", New Integer() {result.Model.Atoms.Count})
            Call table.columns.Add("energy", New Double() {result.Energy})
            Call table.columns.Add("elapsed_seconds", New Double() {result.ElapsedSeconds})
            Call table.columns.Add("sa_evaluations", New Long() {result.SaEvaluations})
            Call table.columns.Add("gpu_available", New Boolean() {result.GpuAvailable})
            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to predict protein structure: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>Generate a 3D ligand PDB from a SMILES string with embedded source metadata.</summary>
    <ExportAPI("substrate_to_pdb")>
    <RApiReturn(GetType(dataframe))>
    Public Function substrateToPdb(smiles As String, pdb_file As String,
                                   Optional seed As Integer = 20240101,
                                   Optional res_name As String = "LIG",
                                   Optional chain As String = "L",
                                   Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(smiles) Then Return RInternal.debug.stop("smiles is required!", env)
        If String.IsNullOrWhiteSpace(pdb_file) Then Return RInternal.debug.stop("output pdb file is required!", env)

        Try
            Dim graph As MoleculeGraph = MoleculeIO.ParseSmiles(smiles.Trim())
            Call graph.Embed3D(New Embed3DOptions With {
                .AddHydrogens = False,
                .RespectStereo = True,
                .RandomSeed = seed
            })
            Dim opts As New PdbExportOptions With {
                .ResName = res_name,
                .ChainID = chain,
                .ResSeq = 1,
                .UseHetatm = True,
                .IncludeHydrogens = False,
                .Ensure3D = False,
                .WriteConect = True,
                .WriteRemarks = True
            }
            Dim path As String = MoleculeToPdb.SaveAsPdb(graph, pdb_file, opts)

            Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
            Call table.columns.Add("status", New String() {"ok"})
            Call table.columns.Add("pdb_file", New String() {IO.Path.GetFullPath(path)})
            Call table.columns.Add("smiles", New String() {smiles.Trim()})
            Call table.columns.Add("formula", New String() {graph.MolecularFormula()})
            Call table.columns.Add("atom_count", New Integer() {graph.AtomCount})
            Call table.columns.Add("bond_count", New Integer() {graph.Bonds.Count})
            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to generate ligand PDB from SMILES: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>Run MiniDock docking from receptor PDB and substrate ligand PDB.</summary>
    <ExportAPI("dock_pdb_files")>
    <RApiReturn(GetType(LigandResult))>
    Public Function dockPdbFiles(receptor_pdb As String, ligand_pdb As String,
                                 Optional smiles As String = Nothing,
                                 Optional options As Object = Nothing,
                                 <RRawVectorArgument> Optional box_center As Object = Nothing,
                                 Optional box_half As Double = 12.0,
                                 Optional exhaustiveness As Integer = 8,
                                 Optional steps_per_run As Integer = 30,
                                 Optional num_modes As Integer = 9,
                                 Optional min_rmsd As Double = 1.5,
                                 Optional seed As Integer = 0,
                                 Optional mmgbsa As Boolean = False,
                                 Optional nwat As Integer = 0,
                                 Optional mmgbsa_top As Integer = 3,
                                 Optional target_charge As Double = 0,
                                 Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(receptor_pdb) OrElse Not File.Exists(receptor_pdb) Then
            Return RInternal.debug.stop($"receptor PDB not found: {receptor_pdb}", env)
        End If
        If String.IsNullOrWhiteSpace(ligand_pdb) OrElse Not File.Exists(ligand_pdb) Then
            Return RInternal.debug.stop($"ligand PDB not found: {ligand_pdb}", env)
        End If

        Try
            Dim receptor As Object = Vina.readReceptor(receptor_pdb, env)
            If Not TypeOf receptor Is VinaMolecule Then Return receptor

            Dim ligand As Object = Vina.ligandFromPdb(ligand_pdb, smiles, target_charge, env)
            If Not TypeOf ligand Is VinaMolecule Then Return ligand

            Return Vina.vinaDock(DirectCast(receptor, VinaMolecule), DirectCast(ligand, VinaMolecule),
                                 options, box_center, box_half, exhaustiveness, steps_per_run,
                                 num_modes, min_rmsd, seed, mmgbsa, nwat, mmgbsa_top, env)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to dock PDB structures: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>Export docking poses table, JSON report, top pose PDB and complex PDB.</summary>
    <ExportAPI("export_docking_outputs")>
    <RApiReturn(GetType(dataframe))>
    Public Function exportDockingOutputs(result As LigandResult, receptor_pdb As String, output_dir As String,
                                         Optional ligand_pdb As String = Nothing,
                                         Optional ligand As Object = Nothing,
                                         Optional rank As Integer = 1,
                                         Optional env As Environment = Nothing) As Object
        If result Is Nothing Then Return RInternal.debug.stop("docking result is nothing!", env)
        If String.IsNullOrWhiteSpace(output_dir) Then Return RInternal.debug.stop("output directory is required!", env)
        If String.IsNullOrWhiteSpace(receptor_pdb) OrElse Not File.Exists(receptor_pdb) Then
            Return RInternal.debug.stop($"receptor PDB not found: {receptor_pdb}", env)
        End If

        Try
            Call Directory.CreateDirectory(output_dir)
            Dim poses_csv As String = Path.Combine(output_dir, "docking_poses.csv")
            Dim json As String = Path.Combine(output_dir, "docking_report.json")
            Dim pose_pdb As String = Path.Combine(output_dir, "pose_top.pdb")
            Dim complex_pdb As String = Path.Combine(output_dir, "complex_top.pdb")

            Call writePoseCsv(result, poses_csv)
            Dim jsonPath As Object = Vina.writeDockReport(result, json, mode:="ligand", pretty:=True, env:=env)
            If TypeOf jsonPath Is Message Then Throw New Exception(CStr(jsonPath))

            Dim posePath As Object = Vina.writePosePdb(result, pose_pdb, rank, ligand:=ligand, env:=env)
            If TypeOf posePath Is Message Then Throw New Exception(CStr(posePath))

            Dim complexPath As Object = Vina.writeComplexPdb(result, receptor_pdb, complex_pdb, rank, ligand:=ligand, env:=env)
            If TypeOf complexPath Is Message Then Throw New Exception(CStr(complexPath))

            Dim top As Pose = findPose(result, rank)
            Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
            Call table.columns.Add("poses_csv", New String() {IO.Path.GetFullPath(poses_csv)})
            Call table.columns.Add("docking_json", New String() {IO.Path.GetFullPath(json)})
            Call table.columns.Add("pose_pdb", New String() {IO.Path.GetFullPath(pose_pdb)})
            Call table.columns.Add("complex_pdb", New String() {IO.Path.GetFullPath(complex_pdb)})
            Call table.columns.Add("pose_count", New Integer() {If(result.Poses Is Nothing, 0, result.Poses.Count)})
            Call table.columns.Add("top_vina_score", New Double() {If(top Is Nothing, Double.NaN, top.VinaScore)})
            Call table.columns.Add("top_delta_g", New Double() {If(top Is Nothing OrElse top.Mmgbsa Is Nothing, Double.NaN, top.Mmgbsa.DeltaG)})
            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to export docking outputs: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("plot_protein_pdb")>
    <RApiReturn(GetType(String))>
    Public Function plotProteinPdb(pdb_file As String, png_file As String,
                                   Optional width As Integer = 1600, Optional height As Integer = 1200,
                                   Optional ligand_pdb As String = Nothing,
                                   Optional mode As RenderMode = RenderMode.Ribbon,
                                   Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(pdb_file) OrElse Not File.Exists(pdb_file) Then
            Return RInternal.debug.stop($"PDB file not found: {pdb_file}", env)
        End If

        Try
            Call DockingPlot.RenderProteinPdb(pdb_file, png_file, width, height, ligand_pdb, renderMode:=mode)
            Return IO.Path.GetFullPath(png_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to plot protein PDB: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("plot_complex")>
    <RApiReturn(GetType(String))>
    Public Function plotComplex(result As LigandResult, receptor_pdb As String, png_file As String,
                                Optional ligand_pdb As String = Nothing,
                                Optional rank As Integer = 1,
                                Optional width As Integer = 1600, Optional height As Integer = 1200,
                                Optional mode As RenderMode = RenderMode.Ribbon,
                                Optional env As Environment = Nothing) As Object
        Try
            Dim ligand As Object = loadLigand(ligand_pdb, env)
            If TypeOf ligand Is Message Then Return ligand
            Call DockingPlot.RenderComplexOverview(receptor_pdb, result, DirectCast(ligand, VinaMolecule),
                                                   png_file, rank, width, height, "Receptor-Ligand Docking Complex", renderMode:=mode)
            Return IO.Path.GetFullPath(png_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to plot docking complex: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("plot_binding_pocket")>
    <RApiReturn(GetType(String))>
    Public Function plotBindingPocket(result As LigandResult, receptor_pdb As String, png_file As String,
                                      Optional ligand_pdb As String = Nothing,
                                      Optional rank As Integer = 1,
                                      Optional cutoff As Double = 5.0,
                                      Optional width As Integer = 1600, Optional height As Integer = 1200,
                                      Optional mode As RenderMode = RenderMode.Ribbon,
                                      Optional env As Environment = Nothing) As Object
        Try
            Dim ligand As Object = loadLigand(ligand_pdb, env)
            If TypeOf ligand Is Message Then Return ligand
            Call DockingPlot.RenderBindingPocket(receptor_pdb, result, DirectCast(ligand, VinaMolecule),
                                                 png_file, rank, cutoff, width, height, renderMode:=mode)
            Return IO.Path.GetFullPath(png_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to plot binding pocket: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("plot_pose_scores")>
    <RApiReturn(GetType(String))>
    Public Function plotPoseScores(result As LigandResult, png_file As String,
                                   Optional width As Integer = 1600, Optional height As Integer = 1000,
                                   Optional env As Environment = Nothing) As Object
        Try
            Call DockingPlot.RenderPoseScores(result, png_file, width, height)
            Return IO.Path.GetFullPath(png_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to plot pose scores: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("analyze_contacts")>
    <RApiReturn(GetType(dataframe))>
    Public Function analyzeContacts(receptor_pdb As String, result As LigandResult,
                                    Optional rank As Integer = 1, Optional cutoff As Double = 4.5,
                                    Optional env As Environment = Nothing) As Object
        Try
            Dim contacts As List(Of DockingContact) = DockingPlot.AnalyzeContacts(receptor_pdb, result, rank, cutoff)
            Return contactsFrame(contacts)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to analyze contacts: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("plot_interactions")>
    <RApiReturn(GetType(String))>
    Public Function plotInteractions(contacts As dataframe, receptor_pdb As String, result As LigandResult, png_file As String,
                                     Optional ligand_pdb As String = Nothing,
                                     Optional rank As Integer = 1,
                                     Optional width As Integer = 1600, Optional height As Integer = 1200,
                                     Optional env As Environment = Nothing) As Object
        Try
            Dim ligand As Object = loadLigand(ligand_pdb, env)
            If TypeOf ligand Is Message Then Return ligand
            Dim list As List(Of DockingContact) = contactsFromFrame(contacts)
            Dim pose As Pose = findPose(result, rank)
            Call DockingPlot.RenderInteractionMap(list, pose, DirectCast(ligand, VinaMolecule), png_file, width, height)
            Return IO.Path.GetFullPath(png_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to plot interactions: {ex.Message}", env)
        End Try
    End Function

    <ExportAPI("write_docking_report")>
    <RApiReturn(GetType(String))>
    Public Function writeDockingReport(workflow_dir As String, docx_file As String,
                                       Optional title As String = Nothing,
                                       Optional author As String = "GCModeller",
                                       Optional toc As Boolean = True,
                                       Optional env As Environment = Nothing) As Object
        Try
            Dim manifest As String = Path.Combine(workflow_dir, "workflow_manifest.json")
            If Not File.Exists(manifest) Then
                Return RInternal.debug.stop($"workflow_manifest.json not found in: {workflow_dir}", env)
            End If
            Dim ctx As DockingReportContext = JsonSerializer.Deserialize(Of DockingReportContext)(
                File.ReadAllText(manifest, Encoding.UTF8), manifestJsonOptions())
            If ctx Is Nothing Then Return RInternal.debug.stop("failed to parse workflow manifest!", env)
            DockingReportBuilder.WriteDocx(ctx, docx_file, title, author, toc)
            Return IO.Path.GetFullPath(docx_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to write docking report: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>One-shot workflow: sequence -> protein PDB, SMILES -> ligand PDB, docking, plots, report.</summary>
    <ExportAPI("run_docking_report")>
    <RApiReturn(GetType(dataframe))>
    Public Function runDockingReport(sequence As String, smiles As String, output_dir As String,
                                     Optional protein_name As String = "optimized",
                                     Optional substrate_name As String = "",
                                     Optional mutations As String = "",
                                     Optional log_kcat As Object = Nothing,
                                     Optional log_km As Object = Nothing,
                                     Optional log_activity As Object = Nothing,
                                     Optional sa_iterations As Integer = 300,
                                     Optional lbfgs_iterations As Integer = 100,
                                     Optional restarts As Integer = 1,
                                     Optional fold_seed As Integer = 42,
                                     Optional use_tr_rosetta As Boolean = True,
                                     Optional exhaustiveness As Integer = 4,
                                     Optional steps_per_run As Integer = 10,
                                     Optional num_modes As Integer = 5,
                                     Optional box_center As Object = Nothing,
                                     Optional box_half As Double = 12.0,
                                     Optional docking_seed As Integer = 42,
                                     Optional mmgbsa As Boolean = False,
                                     Optional nwat As Integer = 0,
                                     Optional report_title As String = Nothing,
                                     Optional author As String = "GCModeller",
                                     Optional toc As Boolean = True,
                                     Optional structure_mode As RenderMode = RenderMode.Ribbon,
                                     Optional width As Integer = 1600,
                                     Optional height As Integer = 1200,
                                     Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(sequence) Then Return RInternal.debug.stop("sequence is required!", env)
        If String.IsNullOrWhiteSpace(smiles) Then Return RInternal.debug.stop("smiles is required!", env)
        If String.IsNullOrWhiteSpace(output_dir) Then Return RInternal.debug.stop("output directory is required!", env)

        Try
            Call Directory.CreateDirectory(output_dir)
            Dim structureDir As String = Path.Combine(output_dir, "structure")
            Dim dockingDir As String = Path.Combine(output_dir, "docking")
            Dim figuresDir As String = Path.Combine(output_dir, "figures")
            Call Directory.CreateDirectory(structureDir)
            Call Directory.CreateDirectory(dockingDir)
            Call Directory.CreateDirectory(figuresDir)

            Dim proteinPdb As String = Path.Combine(structureDir, "optimized_protein.pdb")
            Dim ligandPdb As String = Path.Combine(structureDir, "substrate_ligand.pdb")

            Dim foldObj As Object = proteinToPdb(sequence, proteinPdb, sa_iterations, lbfgs_iterations,
                                                 restarts, fold_seed, use_tr_rosetta, 5.0,
                                                 $"{protein_name} predicted structure", env)
            If Not TypeOf foldObj Is dataframe Then Return foldObj
            Dim foldInfo As dataframe = DirectCast(foldObj, dataframe)

            Dim ligandObj As Object = substrateToPdb(smiles, ligandPdb, 20240101, "LIG", "L", env)
            If Not TypeOf ligandObj Is dataframe Then Return ligandObj
            Dim ligandInfo As dataframe = DirectCast(ligandObj, dataframe)

            Dim receptor As Object = Vina.readReceptor(proteinPdb, env)
            If Not TypeOf receptor Is VinaMolecule Then Return receptor
            Dim ligand As Object = Vina.ligandFromPdb(ligandPdb, smiles, 0, env)
            If Not TypeOf ligand Is VinaMolecule Then Return ligand

            Dim opts As New DockOptions With {
                .Exhaustiveness = Math.Max(1, exhaustiveness),
                .StepsPerRun = Math.Max(1, steps_per_run),
                .NumModes = Math.Max(1, num_modes),
                .MinRmsd = 1.5,
                .BoxCenter = asBoxCenter(box_center),
                .BoxHalfSize = If(box_half <= 0, 12.0, box_half),
                .Seed = docking_seed,
                .Mmgbsa = mmgbsa,
                .Nwat = Math.Max(nwat, 0),
                .MmgbsaTop = 3
            }

            Dim dockObj As Object = Vina.vinaDock(DirectCast(receptor, VinaMolecule), DirectCast(ligand, VinaMolecule),
                                                  opts, env:=env)
            If Not TypeOf dockObj Is LigandResult Then Return dockObj
            Dim result As LigandResult = DirectCast(dockObj, LigandResult)

            Dim exportObj As Object = exportDockingOutputs(result, proteinPdb, dockingDir, ligandPdb, ligand, 1, env)
            If Not TypeOf exportObj Is dataframe Then Return exportObj

            Dim contacts As List(Of DockingContact) = DockingPlot.AnalyzeContacts(proteinPdb, result, 1, 4.5, DirectCast(ligand, VinaMolecule))
            Dim contactsCsv As String = Path.Combine(dockingDir, "contacts.csv")
            Call writeContactsCsv(contacts, contactsCsv)

            ' ligand 2D/3D images via existing SMILESView
            Dim ligand2d As String = Path.Combine(figuresDir, "ligand_2d.png")
            Dim ligand3d As String = Path.Combine(figuresDir, "ligand_3d.png")
            Dim graph As MoleculeGraph = MoleculeIO.ParseSmiles(smiles.Trim())
            Dim viewer As New StructureViewer(graph)
            Dim ok2d As Boolean = viewer.SavePng2D(ligand2d, New Size(1200, 900))
            Dim graph3 As MoleculeGraph = graph.Clone()
            Call graph3.Embed3D(New Embed3DOptions With {.AddHydrogens = False, .RespectStereo = True, .RandomSeed = 20240101})
            Dim ok3d As Boolean = New StructureViewer(graph3).SavePng3D(ligand3d, New Size(1200, 900))

            Dim proteinFig As String = Path.Combine(figuresDir, "protein_structure.png")
            Dim complexFig As String = Path.Combine(figuresDir, "complex_overview.png")
            Dim pocketFig As String = Path.Combine(figuresDir, "binding_pocket.png")
            Dim scoreFig As String = Path.Combine(figuresDir, "docking_scores.png")
            Dim interactionFig As String = Path.Combine(figuresDir, "interactions.png")

            Call DockingPlot.RenderProteinPdb(proteinPdb, proteinFig, width, height, Nothing, renderMode:=structure_mode)
            Call DockingPlot.RenderComplexOverview(proteinPdb, result, DirectCast(ligand, VinaMolecule), complexFig, 1, width, height, renderMode:=structure_mode)
            Call DockingPlot.RenderBindingPocket(proteinPdb, result, DirectCast(ligand, VinaMolecule), pocketFig, 1, 5.0, width, height, renderMode:=structure_mode)
            Call DockingPlot.RenderPoseScores(result, scoreFig, width, CSng(height * 0.75))
            Call DockingPlot.RenderInteractionMap(contacts, findPose(result, 1), DirectCast(ligand, VinaMolecule), interactionFig, width, height)

            Dim docxPath As String = Path.Combine(output_dir, "docking_report.docx")
            Dim ctx As New DockingReportContext With {
                .Title = If(String.IsNullOrWhiteSpace(report_title), $"{protein_name} x {substrate_name} Structure & Docking Report", report_title),
                .ProteinName = protein_name,
                .SubstrateName = substrate_name,
                .SubstrateSmiles = smiles,
                .Mutations = mutations,
                .StructureMode = If(String.IsNullOrWhiteSpace(structure_mode), "ribbon", structure_mode),
                .LogKcat = toDouble(log_kcat),
                .LogKm = toDouble(log_km),
                .LogActivity = toDouble(log_activity),
                .SequenceLength = sequence.Length,
                .ReceptorPdb = proteinPdb,
                .LigandPdb = ligandPdb,
                .PosePdb = Path.Combine(dockingDir, "pose_top.pdb"),
                .ComplexPdb = Path.Combine(dockingDir, "complex_top.pdb"),
                .DockingJson = Path.Combine(dockingDir, "docking_report.json"),
                .PosesCsv = Path.Combine(dockingDir, "docking_poses.csv"),
                .ContactsCsv = contactsCsv,
                .DockingExhaustiveness = opts.Exhaustiveness,
                .DockingSteps = opts.StepsPerRun,
                .DockingModes = opts.NumModes,
                .DockingSeed = opts.Seed,
                .BoxHalf = opts.BoxHalfSize,
                .BoxCenter = If(opts.BoxCenter Is Nothing, "auto", joinVector(opts.BoxCenter)),
                .Mmgbsa = opts.Mmgbsa,
                .Nwat = opts.Nwat,
                .PoseCount = If(result.Poses Is Nothing, 0, result.Poses.Count),
                .ProteinFigure = proteinFig,
                .Ligand2dFigure = If(ok2d, ligand2d, Nothing),
                .Ligand3dFigure = If(ok3d, ligand3d, Nothing),
                .ComplexFigure = complexFig,
                .PocketFigure = pocketFig,
                .ScoreFigure = scoreFig,
                .InteractionFigure = interactionFig,
                .PoseRows = buildPoseRows(result),
                .ContactRows = buildContactRows(contacts)
            }

            Call applyFoldMetrics(ctx, foldInfo)
            Call applyDockMetrics(ctx, result)

            Dim ctxPath As String = Path.Combine(output_dir, "workflow_manifest.json")
            Call File.WriteAllText(ctxPath, JsonSerializer.Serialize(ctx, manifestJsonOptions()), Encoding.UTF8)
            DockingReportBuilder.WriteDocx(ctx, docxPath, ctx.Title, author, toc)

            Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
            Call table.columns.Add("status", New String() {"ok"})
            Call table.columns.Add("output_dir", New String() {IO.Path.GetFullPath(output_dir)})
            Call table.columns.Add("protein_pdb", New String() {IO.Path.GetFullPath(proteinPdb)})
            Call table.columns.Add("ligand_pdb", New String() {IO.Path.GetFullPath(ligandPdb)})
            Call table.columns.Add("complex_pdb", New String() {IO.Path.GetFullPath(ctx.ComplexPdb)})
            Call table.columns.Add("pose_pdb", New String() {IO.Path.GetFullPath(ctx.PosePdb)})
            Call table.columns.Add("poses_csv", New String() {IO.Path.GetFullPath(ctx.PosesCsv)})
            Call table.columns.Add("contacts_csv", New String() {IO.Path.GetFullPath(contactsCsv)})
            Call table.columns.Add("docking_report_docx", New String() {IO.Path.GetFullPath(docxPath)})
            Call table.columns.Add("pose_count", New Integer() {ctx.PoseCount})
            Call table.columns.Add("top_vina_score", New Double() {ctx.TopVinaScore})
            Call table.columns.Add("top_delta_g", New Double() {ctx.TopDeltaG})
            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"docking report workflow failed: {ex.Message}", env)
        End Try
    End Function

    Private Function manifestJsonOptions() As JsonSerializerOptions
        Return New JsonSerializerOptions With {
            .WriteIndented = True,
            .NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        }
    End Function

    Private Function loadLigand(ligand_pdb As String, env As Environment) As Object
        If String.IsNullOrWhiteSpace(ligand_pdb) OrElse Not File.Exists(ligand_pdb) Then
            Return RInternal.debug.stop("ligand PDB file is required for plotting!", env)
        End If
        Return Vina.ligandFromPdb(ligand_pdb, Nothing, 0, env)
    End Function

    Private Function asBoxCenter(boxCenter As Object) As Double()
        If boxCenter Is Nothing Then Return Nothing
        Dim v As Double() = CLRVector.asNumeric(boxCenter)
        If v Is Nothing OrElse v.Length < 3 Then Return Nothing
        Return New Double() {v(0), v(1), v(2)}
    End Function

    Private Function toDouble(value As Object) As Double
        If value Is Nothing Then Return Double.NaN
        Try
            Dim arr As Double() = CLRVector.asNumeric(value)
            If arr IsNot Nothing AndAlso arr.Length > 0 Then Return arr(0)
        Catch
        End Try
        Return Double.NaN
    End Function

    Private Function joinVector(v As Double()) As String
        Return String.Join(",", v.Select(Function(x) x.ToString("F2", CultureInfo.InvariantCulture)))
    End Function

    Private Function findPose(result As LigandResult, rank As Integer) As Pose
        If result Is Nothing OrElse result.Poses Is Nothing OrElse result.Poses.Count = 0 Then Return Nothing
        For Each p As Pose In result.Poses
            If p.Rank = rank Then Return p
        Next
        Dim idx As Integer = Math.Max(0, Math.Min(rank - 1, result.Poses.Count - 1))
        Return result.Poses(idx)
    End Function

    Private Function isOkFrame(df As dataframe) As Boolean
        If df Is Nothing OrElse df.columns Is Nothing OrElse Not df.columns.ContainsKey("status") Then Return False
        Return df.columns("status").Length > 0
    End Function

    Private Sub applyFoldMetrics(ctx As DockingReportContext, foldInfo As dataframe)
        If foldInfo Is Nothing OrElse foldInfo.columns Is Nothing Then Return
        If foldInfo.columns.ContainsKey("atom_count") Then ctx.ProteinAtoms = CInt(foldInfo.columns("atom_count")(0))
        If foldInfo.columns.ContainsKey("energy") Then ctx.StructureEnergy = CDbl(foldInfo.columns("energy")(0))
        If foldInfo.columns.ContainsKey("elapsed_seconds") Then ctx.FoldingSeconds = CDbl(foldInfo.columns("elapsed_seconds")(0))
    End Sub

    Private Sub applyDockMetrics(ctx As DockingReportContext, result As LigandResult)
        Dim top As Pose = findPose(result, 1)
        If top IsNot Nothing Then
            ctx.TopVinaScore = top.VinaScore
            If top.Mmgbsa IsNot Nothing Then ctx.TopDeltaG = top.Mmgbsa.DeltaG
        End If
    End Sub

    Private Sub writePoseCsv(result As LigandResult, file As String)
        Dim sb As New StringBuilder()
        Call sb.AppendLine("rank,vina_score,intermolecular,intramolecular,num_torsions,mmgbsa_delta_g,mmgbsa_vdw,mmgbsa_elec,mmgbsa_gb_polar,mmgbsa_sas_nonpolar,mmgbsa_nwat")

        If result IsNot Nothing AndAlso result.Poses IsNot Nothing Then
            For Each p As Pose In result.Poses
                Dim dG As Double = Double.NaN
                Dim vdw As Double = Double.NaN, elec As Double = Double.NaN, gb As Double = Double.NaN, sas As Double = Double.NaN
                Dim nwat As Integer = 0
                If p.Mmgbsa IsNot Nothing Then
                    dG = p.Mmgbsa.DeltaG
                    vdw = p.Mmgbsa.Vdw
                    elec = p.Mmgbsa.Elec
                    gb = p.Mmgbsa.GbPolar
                    sas = p.Mmgbsa.SasNonpolar
                    nwat = p.Mmgbsa.Nwat
                End If
                Call sb.AppendLine(String.Join(",", New String() {
                    p.Rank.ToString(), fmtNum(p.VinaScore), fmtNum(p.Intermolecular), fmtNum(p.Intramolecular),
                    p.NumTorsions.ToString(), fmtNum(dG), fmtNum(vdw), fmtNum(elec), fmtNum(gb), fmtNum(sas), nwat.ToString()
                }))
            Next
        End If

        Call IO.File.WriteAllText(file, sb.ToString(), New UTF8Encoding(False))
    End Sub

    Private Sub writeContactsCsv(contacts As List(Of DockingContact), file As String)
        Dim sb As New StringBuilder()
        Call sb.AppendLine("ligand_atom,ligand_element,chain,res_name,res_seq,protein_atom,distance,interaction_type")

        For Each c As DockingContact In contacts
            Call sb.AppendLine(String.Join(",", New String() {
                csv(c.LigandAtom), csv(c.LigandElement), csv(c.Chain), csv(c.ResName), c.ResSeq.ToString(),
                csv(c.ProteinAtom), c.Distance.ToString("F3", CultureInfo.InvariantCulture), csv(c.InteractionType)
            }))
        Next

        Call IO.File.WriteAllText(file, sb.ToString(), New UTF8Encoding(False))
    End Sub

    Private Function csv(text As String) As String
        Dim s As String = If(text, "")
        If s.Contains(",") OrElse s.Contains("""") OrElse s.Contains(",") Then
            Return """" & s.Replace("""", """""") & """"
        End If
        Return s
    End Function

    Private Function fmtNum(v As Double) As String
        If Double.IsNaN(v) Then Return "NA"
        If Double.IsPositiveInfinity(v) Then Return "Infinity"
        If Double.IsNegativeInfinity(v) Then Return "-Infinity"
        Return v.ToString("R", CultureInfo.InvariantCulture)
    End Function

    Private Function buildPoseRows(result As LigandResult) As String()()
        Dim rows As New List(Of String())
        If result IsNot Nothing AndAlso result.Poses IsNot Nothing Then
            For Each p As Pose In result.Poses
                Dim dg As String = If(p.Mmgbsa Is Nothing, "NA", p.Mmgbsa.DeltaG.ToString("F2", CultureInfo.InvariantCulture))
                Call rows.Add(New String() {p.Rank.ToString(), p.VinaScore.ToString("F2", CultureInfo.InvariantCulture),
                                            p.NumTorsions.ToString(), dg})
            Next
        End If
        Return rows.ToArray()
    End Function

    Private Function buildContactRows(contacts As List(Of DockingContact)) As String()()
        Return contacts.Take(80).Select(Function(c) New String() {
            c.LigandAtom, c.Chain, $"{c.ResName}{c.ResSeq}", c.ProteinAtom,
            c.Distance.ToString("F2", CultureInfo.InvariantCulture), c.InteractionType
        }).ToArray()
    End Function

    Private Function contactsFrame(contacts As List(Of DockingContact)) As dataframe
        Dim table As New dataframe With {.columns = New Dictionary(Of String, Array)}
        Call table.columns.Add("ligand_atom", contacts.Select(Function(c) c.LigandAtom).ToArray())
        Call table.columns.Add("ligand_element", contacts.Select(Function(c) c.LigandElement).ToArray())
        Call table.columns.Add("chain", contacts.Select(Function(c) c.Chain).ToArray())
        Call table.columns.Add("res_name", contacts.Select(Function(c) c.ResName).ToArray())
        Call table.columns.Add("res_seq", contacts.Select(Function(c) c.ResSeq).ToArray())
        Call table.columns.Add("protein_atom", contacts.Select(Function(c) c.ProteinAtom).ToArray())
        Call table.columns.Add("distance", contacts.Select(Function(c) c.Distance).ToArray())
        Call table.columns.Add("interaction_type", contacts.Select(Function(c) c.InteractionType).ToArray())
        Return table
    End Function

    Private Function contactsFromFrame(df As dataframe) As List(Of DockingContact)
        Dim result As New List(Of DockingContact)
        If df Is Nothing OrElse df.columns Is Nothing OrElse Not df.columns.ContainsKey("ligand_atom") Then Return result
        Dim n As Integer = df.columns("ligand_atom").Length
        For i As Integer = 0 To n - 1
            Call result.Add(New DockingContact With {
                .LigandAtom = CStr(df.columns("ligand_atom")(i)),
                .LigandElement = If(df.columns.ContainsKey("ligand_element"), CStr(df.columns("ligand_element")(i)), ""),
                .Chain = If(df.columns.ContainsKey("chain"), CStr(df.columns("chain")(i)), ""),
                .ResName = If(df.columns.ContainsKey("res_name"), CStr(df.columns("res_name")(i)), ""),
                .ResSeq = If(df.columns.ContainsKey("res_seq"), CInt(df.columns("res_seq")(i)), 0),
                .ProteinAtom = If(df.columns.ContainsKey("protein_atom"), CStr(df.columns("protein_atom")(i)), ""),
                .Distance = If(df.columns.ContainsKey("distance"), CDbl(df.columns("distance")(i)), 0),
                .InteractionType = If(df.columns.ContainsKey("interaction_type"), CStr(df.columns("interaction_type")(i)), "")
            })
        Next
        Return result
    End Function

End Module
