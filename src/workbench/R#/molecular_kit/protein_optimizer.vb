Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Analysis.CataPro
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
Imports SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports IProteinOptimizer = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.IProteinOptimizer
Imports OptimizerHistory = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting.OptimizerHistory
Imports ProteinOptimizationResult = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting.ProteinOptimizationResult
Imports ProteinOptimizerAlgorithm = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.ProteinOptimizerAlgorithm
Imports ProteinOptimizerFactory = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.ProteinOptimizerFactory
Imports ProteinOptimizerOptions = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization.ProteinOptimizerOptions
Imports ProteinVariantResult = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting.ProteinVariantResult
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

<Package("protein_optimizer", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module protein_optimizer_tools

    Sub Main()
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(ProteinOptimizerSession), AddressOf proteinOptimizeStatus)
    End Sub

    ''' <summary>
    ''' Creates a protein sequence optimization session with a configurable kinetic scoring backend.
    ''' The <c>catapro</c> backend uses ProtT5/MolT5 plus official CataPro fold models; the <c>light</c>
    ''' backend uses the lightweight LightKcat model and does not need a T5 handle.
    ''' </summary>
    ''' <param name="t5_models">The loaded CataPro T5 encoder handle; required only when <paramref name="backend"/> is <c>catapro</c>.</param>
    ''' <param name="models">CataPro official model directory for the catapro backend, or LightKcat model directory for the light backend.</param>
    ''' <param name="sequence">Wild-type protein amino acid sequence to optimize.</param>
    ''' <param name="smiles">SMILES string of the fixed substrate.</param>
    ''' <param name="name">Optional session and result label; defaults to <c>optimized</c>.</param>
    ''' <param name="population">Population size of the optimizer; defaults to 4.</param>
    ''' <param name="generations">Default number of generations for the optimization run; defaults to 2.</param>
    ''' <param name="max_evaluations">Maximum number of fitness evaluations allowed; defaults to 20.</param>
    ''' <param name="max_mutations">Maximum number of mutations introduced per variant; defaults to 2.</param>
    ''' <param name="seed">Random seed for reproducible optimization; defaults to 42.</param>
    ''' <param name="uniprot_xml">Optional UniProt XML file used to exclude annotated functional sites such as active, binding, and disulfide sites from mutation.</param>
    ''' <param name="mask">Optional Boolean residue mask aligned with <paramref name="sequence"/>; <c>True</c> marks a position as mutable.</param>
    ''' <param name="algorithm">Optimization algorithm to use; defaults to <see cref="ProteinOptimizerAlgorithm.NSGA2"/>.</param>
    ''' <param name="backend">Scoring backend name: <c>catapro</c> (default) or <c>light</c> (aliases: <c>kcat_light</c>, <c>lightkcat</c>).</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A <see cref="ProteinOptimizerSession"/> instance, or an R# error object when required arguments are missing or session creation fails.</returns>
    <ExportAPI("new")>
    <RApiReturn(GetType(ProteinOptimizerSession))>
    Public Function proteinOptimizerNew(Optional t5_models As Object = Nothing,
                                        Optional models As String = Nothing,
                                        Optional sequence As String = Nothing,
                                        Optional smiles As String = Nothing,
                                        Optional name As String = Nothing,
                                        Optional population As Integer = 4,
                                        Optional generations As Integer = 2,
                                        Optional max_evaluations As Integer = 20,
                                        Optional max_mutations As Integer = 2,
                                        Optional seed As Integer = 42,
                                        Optional uniprot_xml As String = Nothing,
                                        Optional mask As Boolean() = Nothing,
                                        Optional algorithm As ProteinOptimizerAlgorithm = ProteinOptimizerAlgorithm.NSGA2,
                                        Optional backend As String = "catapro",
                                        Optional env As Environment = Nothing) As Object

        If String.IsNullOrWhiteSpace(models) Then
            Return RInternal.debug.stop("the CataPro or LightKcat model directory is required!", env)
        End If
        If String.IsNullOrWhiteSpace(sequence) Then
            Return RInternal.debug.stop("the wild type protein sequence is required!", env)
        End If
        If String.IsNullOrWhiteSpace(smiles) Then
            Return RInternal.debug.stop("the substrate SMILES is required!", env)
        End If

        Dim backendName As String = normalizeBackend(backend)

        If backendName Is Nothing Then
            Return RInternal.debug.stop($"unknown scoring backend: {backend}", env)
        End If

        Try
            Dim options As New ProteinOptimizerOptions With {
                .PopulationSize = population,
                .Generations = generations,
                .MaxEvaluations = max_evaluations,
                .MaxMutations = max_mutations,
                .MinMutations = 1,
                .Seed = seed
            }

            Dim scorer As IScorer

            Select Case backendName
                Case "catapro"
                    Dim t5 As CataProT5Model = TryCast(t5_models, CataProT5Model)

                    If t5 Is Nothing Then
                        Return RInternal.debug.stop("the catapro backend requires a loaded CataPro T5 handle!", env)
                    End If

                    scorer = New CataProScorer(t5, models, smiles)
                Case Else
                    scorer = New LightKcatScorer(models, smiles)
            End Select

            Dim engine As IProteinOptimizer = ProteinOptimizerFactory.Create(sequence, options, scorer, algorithm, uniprot_xml, mask)

            Call $"make a new protein optmization session with algorithm: {algorithm.Description} (backend: {backendName})".info

            Return New ProteinOptimizerSession With {
                .Name = If(String.IsNullOrWhiteSpace(name), "optimized", name),
                .Options = options,
                .Engine = engine,
                .Backend = backendName
            }
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to create the protein optimizer session: {ex.Message}", env)
        End Try
    End Function

    Private Function normalizeBackend(backend As String) As String
        Select Case If(backend, "").Trim().ToLowerInvariant()
            Case "", "catapro", "cata_pro", "t5"
                Return "catapro"
            Case "light", "kcat_light", "lightkcat"
                Return "light"
            Case Else
                Return Nothing
        End Select
    End Function

    ''' <summary>
    ''' Advances the optimizer by a specified number of generations and returns the complete per-generation history table.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to advance.</param>
    ''' <param name="generations">Number of generations to advance; defaults to 1.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame containing the optimization history for every generation, or an R# error object when the session is Nothing or advancing fails.</returns>
    <ExportAPI("step")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeStep(session As ProteinOptimizerSession,
                                        Optional generations As Integer = 1,
                                        Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)
        If session.Completed Then Return historyTable(session)

        Try
            Call session.Engine.Advance(generations)
            Return historyTable(session)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to advance the optimizer: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Runs the optimizer until the generation budget, evaluation budget, or a stagnation condition is reached, then returns the Pareto front table.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to run.</param>
    ''' <param name="generations">Maximum number of generations to run; use -1 to rely on the configured budget or stopping conditions.</param>
    ''' <param name="max_evaluations">Maximum number of evaluations for this run; use -1 to rely on the configured budget.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame describing the variants on the final Pareto front, or an R# error object when the session is Nothing or the run fails.</returns>
    <ExportAPI("run")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeRun(session As ProteinOptimizerSession,
                                        Optional generations As Integer = -1,
                                        Optional max_evaluations As Integer = -1,
                                        Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Try
            Dim result As ProteinOptimizationResult = session.Engine.Run(generations, max_evaluations)

            session.LastResult = result
            session.Completed = True

            ' cast to table frame
            Return frontTable(session.Name, result.ParetoFront.ToArray())
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to run the optimizer: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Returns the current Pareto front table of the optimization session.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to query.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame describing the variants on the current Pareto front, or an R# error object when the session is Nothing.</returns>
    <ExportAPI("front")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeFront(session As ProteinOptimizerSession, Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Return frontTable(session.Name, session.Front)
    End Function

    ''' <summary>
    ''' Returns the variant with the highest kcat/Km (activity) on the Pareto front.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to query.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A one-row data.frame describing the best variant by activity, or an empty table when no best variant is available; returns an R# error object when the session is Nothing.</returns>
    <ExportAPI("best")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeBest(session As ProteinOptimizerSession, Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Dim result = session.LastResult

        If result Is Nothing Then result = session.Engine.LastResult

        If result.BestByActivity Is Nothing Then
            Return frontTable(session.Name, New ProteinVariantResult() {})
        End If

        Return frontTable(session.Name, {result.BestByActivity})
    End Function

    ''' <summary>
    ''' Returns the per-generation optimization history table.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to query.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame with one row per completed generation, or an R# error object when the session is Nothing.</returns>
    <ExportAPI("history")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeHistory(session As ProteinOptimizerSession, Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Return historyTable(session)
    End Function

    ''' <summary>
    ''' Requests the optimizer to stop after the current generation finishes.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to stop.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns><c>True</c> when the stop request is issued, or an R# error object when the session is Nothing.</returns>
    <ExportAPI("stop")>
    Public Function proteinOptimizeStop(session As ProteinOptimizerSession, Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Call session.Engine.RequestStop()

        Return True
    End Function

    ''' <summary>
    ''' Returns the current runtime status and evaluation statistics of the optimizer session.
    ''' </summary>
    ''' <param name="session">The protein optimizer session to query.</param>
    ''' <param name="env">Optional R# runtime environment used for reporting errors.</param>
    ''' <returns>A data.frame with columns <c>name</c>, <c>backend</c>, <c>algorithm</c>, <c>generation</c>, <c>front_size</c>, <c>unique_evaluations</c>, <c>total_evaluations</c>, <c>cache_hits</c>, and <c>completed</c>, or an R# error object when the session is Nothing.</returns>
    <ExportAPI("status")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeStatus(session As ProteinOptimizerSession, <RListObjectArgument> Optional args As list = Nothing, Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("name", New String() {session.Name})
        Call table.columns.Add("backend", New String() {If(String.IsNullOrWhiteSpace(session.Backend), "catapro", session.Backend)})
        Call table.columns.Add("algorithm", New String() {session.Engine.Algorithm})
        Call table.columns.Add("generation", New Integer() {session.Engine.Generation})
        Call table.columns.Add("front_size", New Integer() {session.Front.Length})
        Call table.columns.Add("unique_evaluations", New Long() {session.Engine.UniqueEvaluations})
        Call table.columns.Add("total_evaluations", New Long() {session.Engine.TotalEvaluations})
        Call table.columns.Add("cache_hits", New Long() {session.Engine.CacheHits})
        Call table.columns.Add("completed", New Boolean() {session.Completed})

        Return table
    End Function

    Private Function frontTable(name As String, variants As ProteinVariantResult()) As dataframe
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Dim n As Integer = variants.Length
        Dim ids = If(n = 0, Array.Empty(Of String)(), New String(n - 1) {})
        Dim mutations = If(n = 0, Array.Empty(Of String)(), New String(n - 1) {})
        Dim sequences = If(n = 0, Array.Empty(Of String)(), New String(n - 1) {})
        Dim kcat = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim km = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim activity = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim ranks = If(n = 0, Array.Empty(Of Integer)(), New Integer(n - 1) {})
        Dim crowding = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim mutationCount = If(n = 0, Array.Empty(Of Integer)(), New Integer(n - 1) {})

        For i As Integer = 0 To variants.Length - 1
            Dim item As ProteinVariantResult = variants(i)

            ids(i) = name
            sequences(i) = item.Sequence
            mutations(i) = String.Join(";", item.Mutations.Select(Function(m) m.ToString()))
            kcat(i) = item.LogKcat
            km(i) = item.LogKm
            activity(i) = item.LogActivity
            ranks(i) = item.Rank
            crowding(i) = item.CrowdingDistance
            mutationCount(i) = item.MutationCount
        Next

        Call table.columns.Add("fasta_id", ids)
        Call table.columns.Add("mutations", mutations)
        Call table.columns.Add("mutation_count", mutationCount)
        Call table.columns.Add("sequence", sequences)
        Call table.columns.Add("log_kcat", kcat)
        Call table.columns.Add("log_km", km)
        Call table.columns.Add("log_activity", activity)
        Call table.columns.Add("rank", ranks)
        Call table.columns.Add("crowding", crowding)

        Return table
    End Function

    Private Function historyTable(session As ProteinOptimizerSession) As dataframe
        Dim history As OptimizerHistory() = session.Progress
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Dim n As Integer = history.Length
        Dim generation = If(n = 0, Array.Empty(Of Integer)(), New Integer(n - 1) {})
        Dim frontSize = If(n = 0, Array.Empty(Of Integer)(), New Integer(n - 1) {})
        Dim bestKcat = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim bestKm = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim bestActivity = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})
        Dim unique = If(n = 0, Array.Empty(Of Long)(), New Long(n - 1) {})
        Dim total = If(n = 0, Array.Empty(Of Long)(), New Long(n - 1) {})
        Dim hits = If(n = 0, Array.Empty(Of Long)(), New Long(n - 1) {})
        Dim elapsed = If(n = 0, Array.Empty(Of Double)(), New Double(n - 1) {})

        For i As Integer = 0 To history.Length - 1
            Dim item As OptimizerHistory = history(i)

            generation(i) = item.Generation
            frontSize(i) = item.FrontSize
            bestKcat(i) = item.BestLogKcat
            bestKm(i) = item.BestLogKm
            bestActivity(i) = item.BestLogActivity
            unique(i) = item.UniqueEvaluations
            total(i) = item.TotalEvaluations
            hits(i) = item.CacheHits
            elapsed(i) = item.Elapsed
        Next

        Call table.columns.Add("generation", generation)
        Call table.columns.Add("front_size", frontSize)
        Call table.columns.Add("best_log_kcat", bestKcat)
        Call table.columns.Add("best_log_km", bestKm)
        Call table.columns.Add("best_log_activity", bestActivity)
        Call table.columns.Add("unique_evaluations", unique)
        Call table.columns.Add("total_evaluations", total)
        Call table.columns.Add("cache_hits", hits)
        Call table.columns.Add("elapsed", elapsed)

        Return table
    End Function

End Module
