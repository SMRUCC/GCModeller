
Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Analysis.BNLearn.Intervention
Imports SMRUCC.genomics.Analysis.BNLearn.ModularNetwork
Imports SMRUCC.genomics.BioSystem
Imports SMRUCC.genomics.BioSystem.Intervention
Imports SMRUCC.genomics.MetabolicModel
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.[Object]
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization

''' <summary>
''' permutation experiment and analysis tools for the in silico gene perturbation experiment
''' </summary>
<Package("intervention")>
Module InterventionTools

    ''' <summary>
    ''' run the in silico gene knockout experiment on the given network model
    ''' </summary>
    ''' <param name="bnlearn">
    ''' the trained network model object, which could be created by the ``bnlearn`` 
    ''' api or the ``GEARS::new`` api.
    ''' </param>
    ''' <param name="geneNames">
    ''' a character vector of the gene id for run the knockout experiment, one 
    ''' <see cref="InterventionResult"/> object will be generated for each gene.
    ''' </param>
    ''' <returns>
    ''' a vector of the <see cref="InterventionResult"/> perturbation result: the 
    ''' ``WildtypeMeans`` is the wildtype expression value of each gene, the 
    ''' ``MutantMeans`` is the expression value of each gene after the gene has been 
    ''' knocked out, and the ``FoldChanges``, ``PercentChanges``, ``ZScores`` and 
    ''' ``IsSignificant`` data is the differential analysis result of the 
    ''' perturbation.
    ''' </returns>
    ''' 
    ''' <remarks>
    ''' the behavior of this function is determined by the ``strict`` option of the 
    ''' input network model: an error will be thrown when the target gene is missing 
    ''' from the network model in the strict mode, otherwise the wildtype expression 
    ''' data will be returned as the result with the ``Undefined`` flag marked as 
    ''' TRUE.
    ''' </remarks>
    <ExportAPI("knockouts")>
    <RApiReturn(GetType(InterventionResult), GetType(GlobalPerturbationResult))>
    Public Function KnockoutGene(bnlearn As Object, <RRawVectorArgument(TypeCodes.string)> geneNames As Object,
                                 Optional verbose As Boolean = False,
                                 Optional parallel As Boolean = False) As Object
        If TypeOf bnlearn Is ModularNetworkPipeline Then
            Return DirectCast(bnlearn, ModularNetworkPipeline).InsilicoPerturbation(CLRVector.asCharacter(geneNames), InterventionMode.Knockout).ToArray
        Else
            If TypeOf bnlearn Is CLRObject Then
                bnlearn = DirectCast(bnlearn, CLRObject).target
            ElseIf bnlearn Is Nothing Then
                Return Nothing
            End If

            Return RunAll(DirectCast(bnlearn, InsilicoPerturbationExperiment), CLRVector.asCharacter(geneNames),
                          InterventionMode.Knockout, verbose, parallel)
        End If
    End Function

    ''' <summary>
    ''' run the in silico gene overexpression experiment on the given network model
    ''' </summary>
    ''' <param name="bnlearn">
    ''' the trained network model object, which could be created by the ``bnlearn`` 
    ''' api or the ``GEARS::new`` api.
    ''' </param>
    ''' <param name="geneNames">
    ''' a character vector of the gene id for run the overexpression experiment, 
    ''' one <see cref="InterventionResult"/> object will be generated for each gene.
    ''' </param>
    ''' <returns>
    ''' a vector of the <see cref="InterventionResult"/> perturbation result: the 
    ''' ``WildtypeMeans`` is the wildtype expression value of each gene, the 
    ''' ``MutantMeans`` is the expression value of each gene after the gene has been 
    ''' overexpressed, and the ``FoldChanges``, ``PercentChanges``, ``ZScores`` and 
    ''' ``IsSignificant`` data is the differential analysis result of the 
    ''' perturbation.
    ''' </returns>
    <ExportAPI("overexpress")>
    <RApiReturn(GetType(InterventionResult), GetType(GlobalPerturbationResult))>
    Public Function overexpress(bnlearn As Object, <RRawVectorArgument(TypeCodes.string)> geneNames As Object,
                                Optional verbose As Boolean = False,
                                Optional parallel As Boolean = False) As Object
        If TypeOf bnlearn Is ModularNetworkPipeline Then
            Return DirectCast(bnlearn, ModularNetworkPipeline).InsilicoPerturbation(CLRVector.asCharacter(geneNames), InterventionMode.Overexpression).ToArray
        Else
            If TypeOf bnlearn Is CLRObject Then
                bnlearn = DirectCast(bnlearn, CLRObject).target
            ElseIf bnlearn Is Nothing Then
                Return Nothing
            End If

            Return RunAll(DirectCast(bnlearn, InsilicoPerturbationExperiment), CLRVector.asCharacter(geneNames),
                          InterventionMode.Overexpression, verbose, parallel)
        End If
    End Function

    ''' <summary>
    ''' run the in silico gene knockdown experiment on the given network model
    ''' </summary>
    ''' <param name="bnlearn">
    ''' the trained network model object, which could be created by the ``bnlearn`` 
    ''' api or the ``GEARS::new`` api.
    ''' </param>
    ''' <param name="geneNames">
    ''' a character vector of the gene id for run the knockdown experiment, one 
    ''' <see cref="InterventionResult"/> object will be generated for each gene.
    ''' </param>
    ''' <returns>
    ''' a vector of the <see cref="InterventionResult"/> perturbation result: the 
    ''' ``WildtypeMeans`` is the wildtype expression value of each gene, the 
    ''' ``MutantMeans`` is the expression value of each gene after the gene has been 
    ''' knocked down, and the ``FoldChanges``, ``PercentChanges``, ``ZScores`` and 
    ''' ``IsSignificant`` data is the differential analysis result of the 
    ''' perturbation.
    ''' </returns>
    <ExportAPI("knockdown")>
    <RApiReturn(GetType(InterventionResult), GetType(GlobalPerturbationResult))>
    Public Function knockdownGene(bnlearn As Object, <RRawVectorArgument(TypeCodes.string)> geneNames As Object,
                                  Optional verbose As Boolean = False,
                                  Optional parallel As Boolean = False) As Object
        If TypeOf bnlearn Is ModularNetworkPipeline Then
            Return DirectCast(bnlearn, ModularNetworkPipeline).InsilicoPerturbation(CLRVector.asCharacter(geneNames), InterventionMode.Knockdown).ToArray
        Else
            If TypeOf bnlearn Is CLRObject Then
                bnlearn = DirectCast(bnlearn, CLRObject).target
            ElseIf bnlearn Is Nothing Then
                Return Nothing
            End If

            Return RunAll(DirectCast(bnlearn, InsilicoPerturbationExperiment), CLRVector.asCharacter(geneNames),
                          InterventionMode.Knockdown, verbose, parallel)
        End If
    End Function

    ''' <summary>
    ''' 逐基因执行扰动；<paramref name="parallel"/> 为 <c>True</c> 时并行执行，
    ''' 但<b>返回顺序仍与基因顺序一致</b>（先按位置写结果，再整体返回）。
    ''' </summary>
    ''' <remarks>
    ''' 之所以默认串行：单次扰动内部已经用了多核（合成内核按基因并行），
    ''' 再在外层并行会造成嵌套并行、把线程池打满反而更慢。
    ''' 只有在"每个扰动都很小、需要靠外层并发吃满 CPU"时才建议开启。
    ''' </remarks>
    Private Function RunAll(experiment As InsilicoPerturbationExperiment, names As String(),
                            mode As InterventionMode, verbose As Boolean,
                            parallel As Boolean) As InterventionResult()
        If names Is Nothing OrElse names.Length = 0 Then
            Return New InterventionResult() {}
        End If

        If Not parallel OrElse names.Length < 2 Then
            Dim serial As New List(Of InterventionResult)

            For Each geneName As String In TqdmWrapper.Wrap(names, wrap_console:=verbose)
                Call serial.Add(RunOne(experiment, geneName, mode))
            Next

            Return serial.ToArray
        End If

        Dim result(names.Length - 1) As InterventionResult

        Call System.Threading.Tasks.Parallel.For(0, names.Length,
            Sub(i As Integer)
                result(i) = RunOne(experiment, names(i), mode)
            End Sub)

        Return result
    End Function

    Private Function RunOne(experiment As InsilicoPerturbationExperiment, geneName As String,
                            mode As InterventionMode) As InterventionResult
        Select Case mode
            Case InterventionMode.Knockout
                Return experiment.KnockoutGene(geneName)
            Case InterventionMode.Knockdown
                Return experiment.KnockDownGene(geneName)
            Case Else
                Return experiment.OverexpressGene(geneName)
        End Select
    End Function

    <ExportAPI("target_gene")>
    Public Function target_gene(result As InterventionResult) As String
        Return result.Spec.GeneName
    End Function

    ''' <summary>
    ''' export the virtual permutation result as csv table files
    ''' </summary>
    ''' <param name="results">
    ''' a collection of the in silico perturbation result, which can be a vector of 
    ''' the <see cref="InterventionResult"/> object, or a pipeline object that 
    ''' produces a set of the <see cref="InterventionResult"/> data.
    ''' </param>
    ''' <param name="dir">
    ''' the output directory for save the generated csv table files, this directory 
    ''' will be created if it is not exists.
    ''' </param>
    ''' <param name="pathway_info">
    ''' an optional tuple list of the <see cref="MetabolicPathway"/> knowledge data: 
    ''' the slot key of the list is the pathway id and the slot value is the 
    ''' corresponding pathway object, this parameter is used for run the pathway 
    ''' level analysis of the perturbation result.
    ''' </param>
    ''' <param name="top_n">
    ''' the top n affected genes for export in the intervention ranking table, by 
    ''' default is 50.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' TRUE will be returns if all of the result table files have been exported 
    ''' into the given directory successfully;
    ''' 
    ''' this function returns a R# error message object if the given data can not be 
    ''' cast to a collection of the <see cref="InterventionResult"/> data.
    ''' </returns>
    ''' 
    ''' <remarks>
    ''' the generated csv table files in the given output directory:
    ''' 
    ''' + ``foldchange_matrix.csv``, ``percentchange_matrix.csv``, 
    '''   ``significance_matrix.csv``, ``zscore_matrix.csv``, 
    '''   ``wildtype_means_matrix.csv``, ``mutant_means_matrix.csv``;
    ''' + ``comprehensive_comparison.csv``, ``condition_similarity.csv``;
    ''' + ``intervention_ranking.csv``: the top n affected genes of each 
    '''   perturbation condition;
    ''' + ``pathway_summary.csv`` and ``cross_impact_matrix.csv``: these two table 
    '''   files will be generated only when the ``pathway_info`` parameter is 
    '''   provided.
    ''' </remarks>
    <ExportAPI("make_exports")>
    Public Function make_exports(<RRawVectorArgument(GetType(InterventionResult))> results As Object, dir As String,
                                 <RRawVectorArgument>
                                 Optional pathway_info As List = Nothing,
                                 Optional top_n As Integer = 50,
                                 Optional env As Environment = Nothing) As Object

        Dim pull As PipeIterator(Of InterventionResult) = pipeline.Stream(Of InterventionResult)(results, env)
        Dim pathways As Dictionary(Of String, MetabolicPathway) = Nothing

        If pull.isError Then
            Return pull.getError
        End If
        If pathway_info IsNot Nothing Then
            pathways = pathway_info.asGeneric(Of MetabolicPathway)(env)
        End If

        Call New InterventionComparisonExporter(pull).ExportAll(dir, pathways, topN:=top_n)

        Return True
    End Function
End Module
