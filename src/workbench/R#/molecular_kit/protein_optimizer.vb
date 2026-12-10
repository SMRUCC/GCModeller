Imports System.IO
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal
Imports ProteinOptimizerOptions = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization.ProteinOptimizerOptions
Imports ProteinOptimizerAlgorithm = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.ProteinOptimizerAlgorithm
Imports IProteinOptimizer = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.IProteinOptimizer
Imports ProteinOptimizerFactory = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Algorithms.ProteinOptimizerFactory
Imports ProteinOptimizerEngine = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Optimization.ProteinOptimizerEngine
Imports CataProScorer = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Fitness.CataProScorer
Imports ProteinOptimizationResult = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting.ProteinOptimizationResult
Imports ProteinVariantResult = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting.ProteinVariantResult
Imports OptimizerHistory = SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer.Reporting.OptimizerHistory

''' <summary>一次蛋白序列优化运行的 R# 会话。</summary>
Public Class ProteinOptimizerSession

    Public Property Name As String
    Public Property Options As ProteinOptimizerOptions
    Public Property Engine As IProteinOptimizer
    Public Property LastResult As ProteinOptimizationResult
    Public Property Completed As Boolean

    Public ReadOnly Property Progress As OptimizerHistory()
        Get
            Return Engine.History
        End Get
    End Property

    Public ReadOnly Property Front As ProteinVariantResult()
        Get
            If LastResult IsNot Nothing Then Return LastResult.ParetoFront.ToArray()

            Return Engine.CurrentFront()
        End Get
    End Property

End Class

<Package("protein_optimizer", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module protein_optimizer_tools

    ''' <summary>
    ''' 创建蛋白序列优化会话：加载 ProtT5/MolT5、官方 CataPro 模型，并固定底物 SMILES。
    ''' </summary>
    <ExportAPI("protein_optimizer_new")>
    <RApiReturn(GetType(ProteinOptimizerSession))>
    Public Function proteinOptimizerNew(prot_t5 As String, molt5 As String, models As String,
                                        sequence As String, smiles As String,
                                        Optional name As String = Nothing,
                                        Optional population As Integer = 4,
                                        Optional generations As Integer = 2,
                                        Optional max_evaluations As Integer = 20,
                                        Optional max_mutations As Integer = 2,
                                        Optional seed As Integer = 42,
                                        Optional uniprot_xml As String = Nothing,
                                        Optional mask As Boolean() = Nothing,
                                        Optional algorithm As String = "nsga2",
                                        Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(prot_t5) OrElse String.IsNullOrWhiteSpace(molt5) Then
            Return RInternal.debug.stop("both the ProtT5 and MolT5 model directory are required!", env)
        End If
        If String.IsNullOrWhiteSpace(models) Then
            Return RInternal.debug.stop("the official CataPro model directory is required!", env)
        End If
        If String.IsNullOrWhiteSpace(sequence) Then
            Return RInternal.debug.stop("the wild type protein sequence is required!", env)
        End If
        If String.IsNullOrWhiteSpace(smiles) Then
            Return RInternal.debug.stop("the substrate SMILES is required!", env)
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

            Dim scorer As New CataProScorer(prot_t5, molt5, models, smiles)
            Dim kind As ProteinOptimizerAlgorithm = ProteinOptimizerFactory.Parse(algorithm)
            Dim engine As IProteinOptimizer = ProteinOptimizerFactory.Create(
                sequence, options, scorer, kind, uniprot_xml, mask)

            Return New ProteinOptimizerSession With {
                .Name = If(String.IsNullOrWhiteSpace(name), "optimized", name),
                .Options = options,
                .Engine = engine
            }
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to create the protein optimizer session: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>推进若干代，返回当前完整历史表。</summary>
    <ExportAPI("protein_optimize_step")>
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

    ''' <summary>运行到代数/评估预算/停滞条件触发，返回 Pareto 前沿表。</summary>
    <ExportAPI("protein_optimize_run")>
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

            Return frontTable(session.Name, result.ParetoFront.ToArray())
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to run the optimizer: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>返回当前 Pareto 前沿表。</summary>
    <ExportAPI("protein_optimize_front")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeFront(session As ProteinOptimizerSession,
                                         Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Return frontTable(session.Name, session.Front)
    End Function

    ''' <summary>返回前沿中 kcat/Km 最大的方案。</summary>
    <ExportAPI("protein_optimize_best")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeBest(session As ProteinOptimizerSession,
                                        Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Dim result = session.LastResult

        If result Is Nothing Then result = session.Engine.LastResult

        If result.BestByActivity Is Nothing Then
            Return frontTable(session.Name, New ProteinVariantResult() {})
        End If

        Return frontTable(session.Name, {result.BestByActivity})
    End Function

    ''' <summary>返回每代历史表。</summary>
    <ExportAPI("protein_optimize_history")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeHistory(session As ProteinOptimizerSession,
                                           Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Return historyTable(session)
    End Function

    ''' <summary>请求在当前代结束后停止。</summary>
    <ExportAPI("protein_optimize_stop")>
    Public Function proteinOptimizeStop(session As ProteinOptimizerSession,
                                        Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Call session.Engine.RequestStop()

        Return True
    End Function

    ''' <summary>返回会话状态。</summary>
    <ExportAPI("protein_optimize_status")>
    <RApiReturn(GetType(dataframe))>
    Public Function proteinOptimizeStatus(session As ProteinOptimizerSession,
                                          Optional env As Environment = Nothing) As Object
        If session Is Nothing Then Return RInternal.debug.stop("the optimizer session is nothing!", env)

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call table.columns.Add("name", New String() {session.Name})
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
