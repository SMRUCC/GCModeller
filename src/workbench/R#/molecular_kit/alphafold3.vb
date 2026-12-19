Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports SMRUCC.genomics.Data.RCSB.PDB.WebServices
Imports SMRUCC.genomics.Data.RCSB.PDB.WebServices.AlphaFold
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3
Imports SMRUCC.genomics.MoleculeKit.AlphaFold3.Ccd
Imports SMRUCC.genomics.MoleculeKit.TrRosetta
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' R# scripting interface for the AlphaFold3 single-chain inference library.
''' </summary>
''' <remarks>
''' The exported functions wrap the sequence/options/result types of the
''' <c>AlphaFold3.vbproj</c> project plus thin helpers for downloading reference
''' structures through the RCSB-PDB web services, recovering a sequence from a PDB
''' file and comparing two PDB structures.
''' </remarks>
<Package("alphafold3", Category:=APICategories.ResearchTools, Publisher:="xie.guigang@gcmodeller.org")>
Public Module alphafold3

    Sub Main()
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(Af3StructureComparison), AddressOf comparisonTable)
    End Sub

#Region "Sequence"

    ''' <summary>
    ''' Create a validated single-chain standard amino-acid sequence object.
    ''' </summary>
    <ExportAPI("af3_sequence")>
    <RApiReturn(GetType(Af3Sequence))>
    Public Function newAf3Sequence(sequence As String,
                                Optional title As String = Nothing,
                                Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(sequence) Then
            Return RInternal.debug.stop("the protein sequence is empty!", env)
        End If

        Try
            Return New Af3Sequence(sequence, title)
        Catch ex As Exception
            Return RInternal.debug.stop($"invalid protein sequence: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Read the first sequence from a FASTA file.
    ''' </summary>
    <ExportAPI("af3_sequence_from_fasta")>
    <RApiReturn(GetType(Af3Sequence))>
    Public Function af3SequenceFromFasta(fasta_file As String,
                                         Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(fasta_file) Then
            Return RInternal.debug.stop("the FASTA file path is empty!", env)
        End If
        If Not File.Exists(fasta_file) Then
            Return RInternal.debug.stop($"FASTA file not found: {fasta_file}", env)
        End If

        Try
            Return Af3Sequence.FromFasta(fasta_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to read FASTA sequence: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Parse the first sequence from FASTA text or a bare one-letter sequence.
    ''' </summary>
    <ExportAPI("af3_sequence_from_fasta_text")>
    <RApiReturn(GetType(Af3Sequence))>
    Public Function af3SequenceFromFastaText(text As String,
                                             Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(text) Then
            Return RInternal.debug.stop("the FASTA text is empty!", env)
        End If

        Try
            Return Af3Sequence.FromFastaText(text)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to parse FASTA text: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Extract the one-letter amino-acid sequence from the C-alpha trace of a PDB chain.
    ''' </summary>
    <ExportAPI("af3_pdb_sequence")>
    <RApiReturn(GetType(String))>
    Public Function af3PdbSequence(pdb_file As String,
                                   Optional chain_id As String = "A",
                                   Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(pdb_file) OrElse Not File.Exists(pdb_file) Then
            Return RInternal.debug.stop($"PDB file not found: {pdb_file}", env)
        End If

        Try
            Dim pdb As PDB = PDB.Load(pdb_file)
            If pdb Is Nothing Then
                Return RInternal.debug.stop($"failed to parse PDB file: {pdb_file}", env)
            End If

            Return StructureMetrics.SequenceFromPdb(pdb, If(String.IsNullOrEmpty(chain_id), "A", chain_id))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to extract sequence from PDB: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Extract the sequence from a PDB chain and wrap it as an <see cref="Af3Sequence"/>.
    ''' </summary>
    <ExportAPI("af3_sequence_from_pdb")>
    <RApiReturn(GetType(Af3Sequence))>
    Public Function af3SequenceFromPdb(pdb_file As String,
                                       Optional chain_id As String = "A",
                                       Optional title As String = Nothing,
                                       Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(pdb_file) OrElse Not File.Exists(pdb_file) Then
            Return RInternal.debug.stop($"PDB file not found: {pdb_file}", env)
        End If

        Try
            Dim pdb As PDB = PDB.Load(pdb_file)
            If pdb Is Nothing Then
                Return RInternal.debug.stop($"failed to parse PDB file: {pdb_file}", env)
            End If

            Dim sequence As String = StructureMetrics.SequenceFromPdb(pdb, If(String.IsNullOrEmpty(chain_id), "A", chain_id))
            Dim seqTitle As String = If(String.IsNullOrEmpty(title), Path.GetFileNameWithoutExtension(pdb_file), title)
            Return New Af3Sequence(sequence, seqTitle)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to build AlphaFold3 sequence from PDB: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Format an <see cref="Af3Sequence"/> as FASTA text.
    ''' </summary>
    <ExportAPI("af3_to_fasta")>
    <RApiReturn(GetType(String))>
    Public Function af3ToFasta(sequence As Af3Sequence,
                               Optional header As String = Nothing,
                               Optional env As Environment = Nothing) As Object
        If sequence Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sequence is nothing!", env)
        End If

        Return sequence.ToFasta(header)
    End Function

    ''' <summary>
    ''' Get the three-letter residue names of an <see cref="Af3Sequence"/>.
    ''' </summary>
    <ExportAPI("af3_three_letter_names")>
    <RApiReturn(GetType(String))>
    Public Function af3ThreeLetterNames(sequence As Af3Sequence,
                                        Optional env As Environment = Nothing) As Object
        If sequence Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sequence is nothing!", env)
        End If

        Return sequence.ToThreeLetterNames()
    End Function

#End Region

#Region "Options and CCD resources"

    ''' <summary>
    ''' Create an <see cref="Af3Options"/> object for AlphaFold3 inference.
    ''' </summary>
    ''' <param name="weights">Path to the AF3 parameter file (such as <c>af3.bin.zst</c>).</param>
    ''' <param name="model_dir">Directory containing AF3 parameter files, used when <paramref name="weights"/> is empty.</param>
    ''' <param name="ccd_resource">Optional external CCD resource file (<c>ccd.msgpack</c> or <c>components.cif</c>).</param>
    ''' <param name="use_gpu">Enables the CUDA backend when available.</param>
    ''' <param name="use_cpu">Forces the CPU reference backend when true.</param>
    ''' <param name="seed">Random seed.</param>
    ''' <param name="num_recycles">Number of extra trunk passes.</param>
    ''' <param name="num_samples">Number of diffusion samples.</param>
    ''' <param name="diffusion_steps">Number of EDM denoising steps.</param>
    ''' <param name="buckets">Optional token padding bucket list; defaults to the official AF3 bucket list.</param>
    ''' <param name="max_tokens">Hard token guard.</param>
    ''' <param name="chain_id">Chain identifier written to generated PDB files.</param>
    ''' <param name="title">Optional structure title.</param>
    ''' <param name="simulate_bf16">Enables bfloat16 rounding simulation on the FP32 CPU path.</param>
    ''' <param name="env">Optional R# runtime environment.</param>
    ''' <returns>An <see cref="Af3Options"/> object or an R# error object.</returns>
    <ExportAPI("af3_options")>
    <RApiReturn(GetType(Af3Options))>
    Public Function newAf3Options(Optional weights As String = Nothing,
                               Optional model_dir As String = Nothing,
                               Optional ccd_resource As String = Nothing,
                               Optional use_gpu As Boolean = True,
                               Optional use_cpu As Boolean = False,
                               Optional seed As Integer = 42,
                               Optional num_recycles As Integer = 10,
                               Optional num_samples As Integer = 5,
                               Optional diffusion_steps As Integer = 200,
                               Optional buckets As Integer() = Nothing,
                               Optional max_tokens As Integer = 5120,
                               Optional chain_id As String = "A",
                               Optional title As String = Nothing,
                               Optional simulate_bf16 As Boolean = False,
                               Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(weights) AndAlso String.IsNullOrWhiteSpace(model_dir) Then
            Return RInternal.debug.stop("af3_options: either weights or model_dir must be specified!", env)
        End If
        If Not String.IsNullOrWhiteSpace(ccd_resource) AndAlso Not File.Exists(ccd_resource) Then
            Return RInternal.debug.stop($"af3_options: CCD resource file not found: {ccd_resource}", env)
        End If
        If num_recycles < 0 Then
            Return RInternal.debug.stop("af3_options: num_recycles must be >= 0!", env)
        End If
        If num_samples < 1 Then
            Return RInternal.debug.stop("af3_options: num_samples must be >= 1!", env)
        End If
        If diffusion_steps < 1 Then
            Return RInternal.debug.stop("af3_options: diffusion_steps must be >= 1!", env)
        End If
        If max_tokens < 1 Then
            Return RInternal.debug.stop("af3_options: max_tokens must be >= 1!", env)
        End If

        Dim opt As New Af3Options With {
            .WeightsPath = If(String.IsNullOrWhiteSpace(weights), Nothing, weights.Trim()),
            .ModelDirectory = If(String.IsNullOrWhiteSpace(model_dir), Nothing, model_dir.Trim()),
            .CcdResourcePath = If(String.IsNullOrWhiteSpace(ccd_resource), Nothing, ccd_resource.Trim()),
            .UseGpu = use_gpu,
            .UseCpu = use_cpu,
            .Seed = seed,
            .NumRecycles = num_recycles,
            .NumSamples = num_samples,
            .DiffusionSteps = diffusion_steps,
            .MaxTokens = max_tokens,
            .ChainId = If(String.IsNullOrEmpty(chain_id), "A", chain_id),
            .Title = title,
            .SimulateBf16 = simulate_bf16
        }

        If buckets IsNot Nothing AndAlso buckets.Length > 0 Then
            Dim valid As Integer() = buckets.Where(Function(b) b > 0).Distinct().OrderBy(Function(b) b).ToArray()
            If valid.Length = 0 Then
                Return RInternal.debug.stop("af3_options: buckets must contain positive integers!", env)
            End If

            opt.Buckets = valid
        End If

        Return opt
    End Function

    ''' <summary>
    ''' Load an external CCD resource (<c>ccd.msgpack</c> or mmCIF such as <c>components.cif</c>).
    ''' </summary>
    <ExportAPI("af3_ccd_load")>
    <RApiReturn(GetType(StandardProteinCcd))>
    Public Function af3CcdLoad(ccd_resource As String,
                               Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(ccd_resource) Then
            Return RInternal.debug.stop("the CCD resource file path is empty!", env)
        End If
        If Not File.Exists(ccd_resource) Then
            Return RInternal.debug.stop($"CCD resource file not found: {ccd_resource}", env)
        End If

        Try
            Return StandardProteinCcd.LoadFromFile(ccd_resource)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to load CCD resource: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' List the standard amino-acid entries of the embedded or an external CCD resource.
    ''' </summary>
    <ExportAPI("af3_ccd_table")>
    <RApiReturn(GetType(dataframe))>
    Public Function af3CcdTable(Optional ccd_resource As String = Nothing,
                                Optional env As Environment = Nothing) As Object
        Try
            Dim ccd As StandardProteinCcd = If(String.IsNullOrWhiteSpace(ccd_resource),
                                            StandardProteinCcd.SharedInstance,
                                            StandardProteinCcd.LoadFromFile(ccd_resource))
            Dim names As String() = ccd.ResidueNames.OrderBy(Function(n) n).ToArray()
            Dim oneLetter As New List(Of String)
            Dim aatype As New List(Of Integer)
            Dim atomCount As New List(Of Integer)
            Dim bondCount As New List(Of Integer)

            For Each name As String In names
                Dim entry As CcdResidueEntry = ccd.GetResidue(name)
                Call oneLetter.Add(entry.OneLetter)
                Call aatype.Add(entry.Aatype)
                Call atomCount.Add(If(entry.Atoms, {}).Length)
                Call bondCount.Add(If(entry.Bonds, {}).Length)
            Next

            Dim table As New dataframe With {
                .columns = New Dictionary(Of String, Array)
            }
            Call table.columns.Add("resname", names)
            Call table.columns.Add("one_letter", oneLetter.ToArray)
            Call table.columns.Add("aatype", aatype.ToArray)
            Call table.columns.Add("atom_count", atomCount.ToArray)
            Call table.columns.Add("bond_count", bondCount.ToArray)

            Return table
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to inspect CCD resource: {ex.Message}", env)
        End Try
    End Function

#End Region

#Region "Prediction"

    ''' <summary>
    ''' Predict a single-chain protein structure from a one-letter sequence string.
    ''' </summary>
    <ExportAPI("af3_predict")>
    <RApiReturn(GetType(Af3Result))>
    Public Function af3Predict(sequence As String,
                               Optional options As Af3Options = Nothing,
                               Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(sequence) Then
            Return RInternal.debug.stop("the protein sequence is empty!", env)
        End If
        If options Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 options object is required; create it with af3_options()", env)
        End If

        Try
            Return Af3Predictor.Predict(sequence, options)
        Catch ex As Exception
            Return RInternal.debug.stop($"AlphaFold3 prediction failed: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Predict a single-chain protein structure from an <see cref="Af3Sequence"/> object.
    ''' </summary>
    <ExportAPI("af3_predict_sequence")>
    <RApiReturn(GetType(Af3Result))>
    Public Function af3PredictSequence(sequence As Af3Sequence,
                                       Optional options As Af3Options = Nothing,
                                       Optional env As Environment = Nothing) As Object
        If sequence Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sequence is nothing!", env)
        End If
        If options Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 options object is required; create it with af3_options()", env)
        End If

        Try
            Return Af3Predictor.Predict(sequence, options)
        Catch ex As Exception
            Return RInternal.debug.stop($"AlphaFold3 prediction failed: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Read the first sequence from a FASTA file and predict its structure.
    ''' </summary>
    <ExportAPI("af3_predict_fasta")>
    <RApiReturn(GetType(Af3Result))>
    Public Function af3PredictFasta(fasta_file As String,
                                    Optional options As Af3Options = Nothing,
                                    Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(fasta_file) Then
            Return RInternal.debug.stop("the FASTA file path is empty!", env)
        End If
        If Not File.Exists(fasta_file) Then
            Return RInternal.debug.stop($"FASTA file not found: {fasta_file}", env)
        End If
        If options Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 options object is required; create it with af3_options()", env)
        End If

        Try
            Return Af3Predictor.PredictFasta(fasta_file, options)
        Catch ex As Exception
            Return RInternal.debug.stop($"AlphaFold3 prediction failed: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Extract the sequence from a PDB chain and immediately predict its structure.
    ''' </summary>
    <ExportAPI("af3_predict_pdb")>
    <RApiReturn(GetType(Af3Result))>
    Public Function af3PredictPdb(pdb_file As String,
                                  Optional options As Af3Options = Nothing,
                                  Optional chain_id As String = "A",
                                  Optional env As Environment = Nothing) As Object
        If options Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 options object is required; create it with af3_options()", env)
        End If

        Dim seq As Object = af3SequenceFromPdb(pdb_file, chain_id, options.Title, env)
        If TypeOf seq Is Message Then
            Return seq
        End If

        Return af3PredictSequence(DirectCast(seq, Af3Sequence), options, env)
    End Function

#End Region

#Region "Results"

    ''' <summary>
    ''' Get all diffusion samples of an AlphaFold3 result.
    ''' </summary>
    <ExportAPI("af3_samples")>
    <RApiReturn(GetType(Af3Sample))>
    Public Function af3Samples(result As Af3Result,
                               Optional env As Environment = Nothing) As Object
        If result Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 result is nothing!", env)
        End If

        Return result.Samples
    End Function

    ''' <summary>
    ''' Get the primary (first) diffusion sample of an AlphaFold3 result.
    ''' </summary>
    <ExportAPI("af3_primary")>
    <RApiReturn(GetType(Af3Sample))>
    Public Function af3Primary(result As Af3Result,
                               Optional env As Environment = Nothing) As Object
        If result Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 result is nothing!", env)
        End If
        If result.Primary Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 result contains no structures!", env)
        End If

        Return result.Primary
    End Function

    ''' <summary>
    ''' Save the primary structure of an AlphaFold3 result to a PDB file.
    ''' </summary>
    <ExportAPI("af3_save_pdb")>
    <RApiReturn(GetType(String))>
    Public Function af3SavePdb(result As Af3Result,
                               path As String,
                               Optional title As String = Nothing,
                               Optional env As Environment = Nothing) As Object
        If result Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 result is nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(path) Then
            Return RInternal.debug.stop("the output PDB path is empty!", env)
        End If

        Try
            Return result.SavePdb(path, title)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to save AlphaFold3 PDB: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Save one <see cref="Af3Sample"/> to a PDB file.
    ''' </summary>
    <ExportAPI("af3_sample_save_pdb")>
    <RApiReturn(GetType(String))>
    Public Function af3SampleSavePdb(sample As Af3Sample,
                                     path As String,
                                     Optional title As String = Nothing,
                                     Optional env As Environment = Nothing) As Object
        If sample Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sample is nothing!", env)
        End If
        If String.IsNullOrWhiteSpace(path) Then
            Return RInternal.debug.stop("the output PDB path is empty!", env)
        End If

        Try
            Return sample.SavePdb(path, title)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to save AlphaFold3 sample PDB: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Get the parsed PDB structure of an <see cref="Af3Sample"/>.
    ''' </summary>
    <ExportAPI("af3_sample_pdb")>
    <RApiReturn(GetType(PDB))>
    Public Function af3SamplePdb(sample As Af3Sample,
                                 Optional env As Environment = Nothing) As Object
        If sample Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sample is nothing!", env)
        End If
        If sample.Pdb Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sample contains no PDB object!", env)
        End If

        Return sample.Pdb
    End Function

    ''' <summary>
    ''' Summarise an <see cref="Af3Result"/> as a single-row data.frame.
    ''' </summary>
    <ExportAPI("af3_result_info")>
    <RApiReturn(GetType(dataframe))>
    Public Function af3ResultInfo(result As Af3Result,
                                  Optional env As Environment = Nothing) As Object
        If result Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 result is nothing!", env)
        End If

        Dim seqLen As Integer = If(result.Sequence Is Nothing, 0, result.Sequence.Length)
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }
        Call table.columns.Add("sequence_length", New Integer() {seqLen})
        Call table.columns.Add("sample_count", New Integer() {If(result.Samples, {}).Length})
        Call table.columns.Add("used_gpu", New Boolean() {result.UsedGpu})
        Call table.columns.Add("gpu_error", New String() {If(result.GpuError, "")})
        Call table.columns.Add("elapsed_seconds", New Double() {result.ElapsedSeconds})

        Return table
    End Function

    ''' <summary>
    ''' Summarise one <see cref="Af3Sample"/> (atom count, residue count and pLDDT statistics).
    ''' </summary>
    <ExportAPI("af3_sample_metrics")>
    <RApiReturn(GetType(dataframe))>
    Public Function af3SampleMetrics(sample As Af3Sample,
                                     Optional env As Environment = Nothing) As Object
        If sample Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sample is nothing!", env)
        End If
        If sample.Model Is Nothing Then
            Return RInternal.debug.stop("the AlphaFold3 sample contains no molecular model!", env)
        End If

        Dim atoms = sample.Model.Atoms
        Dim lddt As Double() = (From a In atoms Select a.TempFactor).ToArray()
        Dim residueCount As Integer = (From a In atoms
                                       Select ChainResidueKey(If(a.ChainID, " ").Trim(),
                                                              a.ResSeq,
                                                              If(a.InsertionCode, " ").Trim()) Distinct).Count()
        Dim n As Integer = lddt.Length
        Dim meanLddt As Double = If(n = 0, Double.NaN, lddt.Average())
        Dim minLddt As Double = If(n = 0, Double.NaN, lddt.Min())
        Dim maxLddt As Double = If(n = 0, Double.NaN, lddt.Max())
        Dim ge70 As Integer = lddt.Where(Function(v) v >= 70.0).Count()
        Dim ge90 As Integer = lddt.Where(Function(v) v >= 90.0).Count()

        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }
        Call table.columns.Add("atom_count", New Integer() {atoms.Count})
        Call table.columns.Add("residue_count", New Integer() {residueCount})
        Call table.columns.Add("mean_lddt", New Double() {meanLddt})
        Call table.columns.Add("min_lddt", New Double() {minLddt})
        Call table.columns.Add("max_lddt", New Double() {maxLddt})
        Call table.columns.Add("fraction_ge_70", New Double() {If(n = 0, 0.0, ge70 / CDbl(n))})
        Call table.columns.Add("fraction_ge_90", New Double() {If(n = 0, 0.0, ge90 / CDbl(n))})
        Call table.columns.Add("elapsed_seconds", New Double() {sample.ElapsedSeconds})
        Call table.columns.Add("used_gpu", New Boolean() {sample.UsedGpu})

        Return table
    End Function

#End Region

#Region "Web services and structure comparison"

    ''' <summary>
    ''' Query a canonical AlphaFold DB prediction entry through the RCSB-PDB AlphaFold web API.
    ''' </summary>
    <ExportAPI("af3_alphafold_entry")>
    <RApiReturn(GetType(EntrySummary))>
    Public Function af3AlphaFoldEntry(qualifier As String,
                                      Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(qualifier) Then
            Return RInternal.debug.stop("the UniProt accession or model ID is empty!", env)
        End If

        Try
            Dim entry As EntrySummary = AlphaFoldAPI.GetPrediction(qualifier)
            If entry Is Nothing Then
                Return RInternal.debug.stop($"no AlphaFold DB prediction found for '{qualifier}'", env)
            End If

            Return entry
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to query AlphaFold DB API: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Download an AlphaFold DB model PDB/MMCIF file through the RCSB-PDB web API.
    ''' </summary>
    <ExportAPI("af3_download_alphafold_model")>
    <RApiReturn(GetType(String))>
    Public Function af3DownloadAlphaFoldModel(qualifier As String,
                                              saved_file As String,
                                              Optional format As String = AlphaFoldTypes.FormatPdb,
                                              Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(qualifier) Then
            Return RInternal.debug.stop("the UniProt accession or model ID is empty!", env)
        End If
        If String.IsNullOrWhiteSpace(saved_file) Then
            Return RInternal.debug.stop("the output PDB file path is empty!", env)
        End If

        Try
            Dim entry As EntrySummary = AlphaFoldAPI.GetPrediction(qualifier)
            If entry Is Nothing Then
                Return RInternal.debug.stop($"no AlphaFold DB prediction found for '{qualifier}'", env)
            End If

            Dim fullPath As String = Path.GetFullPath(saved_file)
            Dim folder As String = Path.GetDirectoryName(fullPath)
            If Not String.IsNullOrEmpty(folder) AndAlso Not Directory.Exists(folder) Then
                Call Directory.CreateDirectory(folder)
            End If

            Return AlphaFoldAPI.DownloadModel(entry, fullPath, If(String.IsNullOrWhiteSpace(format), AlphaFoldTypes.FormatPdb, format))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to download AlphaFold model for '{qualifier}': {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Download a PDB structure from RCSB through the PDBEntry web API.
    ''' </summary>
    <ExportAPI("af3_download_rcsb_pdb")>
    <RApiReturn(GetType(String))>
    Public Function af3DownloadRcsbPdb(entry As String,
                                       saved_dir As String,
                                       Optional file_name As String = Nothing,
                                       Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(entry) Then
            Return RInternal.debug.stop("the PDB entry ID is empty!", env)
        End If
        If String.IsNullOrWhiteSpace(saved_dir) Then
            Return RInternal.debug.stop("the output directory is empty!", env)
        End If

        Try
            Dim fullDir As String = Path.GetFullPath(saved_dir)
            If Not Directory.Exists(fullDir) Then
                Call Directory.CreateDirectory(fullDir)
            End If

            Return PDBEntry.DownloadPDBStructure(entry, fullDir, file_name)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to download RCSB PDB entry '{entry}': {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' Compare a reference PDB structure with an AlphaFold3 predicted PDB structure.
    ''' </summary>
    ''' <param name="reference_pdb">The downloaded reference PDB file.</param>
    ''' <param name="predicted_pdb">The AlphaFold3 predicted PDB file.</param>
    ''' <param name="chain_id">Chain identifier to compare; defaults to <c>A</c>.</param>
    ''' <param name="env">Optional R# runtime environment.</param>
    <ExportAPI("af3_compare_pdb")>
    <RApiReturn(GetType(Af3StructureComparison))>
    Public Function af3ComparePdb(reference_pdb As String,
                                  predicted_pdb As String,
                                  Optional chain_id As String = "A",
                                  Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(reference_pdb) OrElse Not File.Exists(reference_pdb) Then
            Return RInternal.debug.stop($"reference PDB file not found: {reference_pdb}", env)
        End If
        If String.IsNullOrWhiteSpace(predicted_pdb) OrElse Not File.Exists(predicted_pdb) Then
            Return RInternal.debug.stop($"predicted PDB file not found: {predicted_pdb}", env)
        End If

        Try
            Dim refPdb As PDB = PDB.Load(reference_pdb)
            Dim predPdb As PDB = PDB.Load(predicted_pdb)
            If refPdb Is Nothing Then
                Return RInternal.debug.stop($"failed to parse reference PDB: {reference_pdb}", env)
            End If
            If predPdb Is Nothing Then
                Return RInternal.debug.stop($"failed to parse predicted PDB: {predicted_pdb}", env)
            End If

            Dim chain As String = If(String.IsNullOrEmpty(chain_id), "A", chain_id)
            Dim refSeq As String = StructureMetrics.SequenceFromPdb(refPdb, chain)
            Dim predSeq As String = StructureMetrics.SequenceFromPdb(predPdb, chain)
            Dim refCa As Double() = StructureMetrics.CaCoordinates(refPdb, chain)
            Dim predCa As Double() = StructureMetrics.CaCoordinates(predPdb, chain)

            Dim cmpLen As Integer = Math.Min(refSeq.Length, predSeq.Length)
            Dim matches As Integer = 0
            For i As Integer = 0 To cmpLen - 1
                If refSeq(i) = predSeq(i) Then matches += 1
            Next

            Dim identity As Double = If(cmpLen = 0, 0.0, matches / CDbl(cmpLen))
            Dim rmsd As Double = If(refCa.Length = predCa.Length AndAlso refCa.Length >= 9,
                                    StructureMetrics.SuperimposedRmsd(predCa, refCa),
                                    Double.NaN)

            Dim refModel = refPdb.Model(0)
            Dim predModel = predPdb.Model(0)
            Dim refAtoms As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit() = If(refModel Is Nothing OrElse refModel.Atoms Is Nothing, {}, refModel.Atoms)
            Dim predAtoms As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit() = If(predModel Is Nothing OrElse predModel.Atoms Is Nothing, {}, predModel.Atoms)
            Dim refMeanLddt As Double = If(refAtoms.Length = 0, Double.NaN, refAtoms.Average(Function(a) a.TempFactor))
            Dim predMeanLddt As Double = If(predAtoms.Length = 0, Double.NaN, predAtoms.Average(Function(a) a.TempFactor))

            Dim refCaAtoms = caAtoms(refPdb, chain)
            Dim predCaAtoms = caAtoms(predPdb, chain)
            Dim lddtAbsDiff As Double = Double.NaN
            If refCaAtoms.Length = predCaAtoms.Length AndAlso refCaAtoms.Length > 0 Then
                lddtAbsDiff = (From i As Integer In Enumerable.Range(0, refCaAtoms.Length)
                               Select Math.Abs(predCaAtoms(i).TempFactor - refCaAtoms(i).TempFactor)).Average()
            End If

            Return New Af3StructureComparison With {
                .ReferencePdb = Path.GetFullPath(reference_pdb),
                .PredictedPdb = Path.GetFullPath(predicted_pdb),
                .ChainId = chain,
                .ReferenceSequence = refSeq,
                .PredictedSequence = predSeq,
                .SequenceIdentity = identity,
                .ReferenceResidueCount = refCa.Length \ 3,
                .PredictedResidueCount = predCa.Length \ 3,
                .ReferenceAtomCount = refAtoms.Length,
                .PredictedAtomCount = predAtoms.Length,
                .CaRmsd = rmsd,
                .ReferenceMeanPlddt = refMeanLddt,
                .PredictedMeanPlddt = predMeanLddt,
                .MeanPlddtAbsDiff = lddtAbsDiff
            }
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to compare PDB structures: {ex.Message}", env)
        End Try
    End Function

    Private Function ChainResidueKey(chain As String, resSeq As Integer, insertion As String) As ValueTuple(Of String, Integer, String)
        Return (chain, resSeq, insertion)
    End Function

    Private Function caAtoms(pdb As PDB, chain As String) As SMRUCC.genomics.Data.RCSB.PDB.Keywords.AtomUnit()
        Dim model = pdb.Model(0)
        If model Is Nothing OrElse model.Atoms Is Nothing Then Return {}
        Return (From atom In model.Atoms
                Where atom.AtomName.Trim() = "CA" AndAlso
                    (String.IsNullOrEmpty(chain) OrElse atom.ChainID.Trim() = chain) AndAlso
                    (String.IsNullOrEmpty(atom.AltLoc) OrElse atom.AltLoc = "A")
                Order By atom.ResSeq, atom.InsertionCode
                Select atom).ToArray()
    End Function

#End Region

#Region "Data frame conversion"

    Private Function comparisonTable(x As Object, args As list, env As Environment) As dataframe
        Return comparisonTable(TryCast(x, Af3StructureComparison))
    End Function

    Private Function comparisonTable(cmp As Af3StructureComparison) As dataframe
        Dim table As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        If cmp Is Nothing Then Return table

        Call table.columns.Add("reference_pdb", New String() {cmp.ReferencePdb})
        Call table.columns.Add("predicted_pdb", New String() {cmp.PredictedPdb})
        Call table.columns.Add("chain_id", New String() {cmp.ChainId})
        Call table.columns.Add("sequence_identity", New Double() {cmp.SequenceIdentity})
        Call table.columns.Add("reference_residue_count", New Integer() {cmp.ReferenceResidueCount})
        Call table.columns.Add("predicted_residue_count", New Integer() {cmp.PredictedResidueCount})
        Call table.columns.Add("reference_atom_count", New Integer() {cmp.ReferenceAtomCount})
        Call table.columns.Add("predicted_atom_count", New Integer() {cmp.PredictedAtomCount})
        Call table.columns.Add("ca_rmsd", New Double() {cmp.CaRmsd})
        Call table.columns.Add("reference_mean_plddt", New Double() {cmp.ReferenceMeanPlddt})
        Call table.columns.Add("predicted_mean_plddt", New Double() {cmp.PredictedMeanPlddt})
        Call table.columns.Add("mean_plddt_abs_diff", New Double() {cmp.MeanPlddtAbsDiff})

        Return table
    End Function

#End Region

End Module

''' <summary>
''' Structure comparison metrics between a reference PDB and an AlphaFold3 predicted PDB.
''' </summary>
Public NotInheritable Class Af3StructureComparison

    Public Property ReferencePdb As String
    Public Property PredictedPdb As String
    Public Property ChainId As String
    Public Property ReferenceSequence As String
    Public Property PredictedSequence As String
    Public Property SequenceIdentity As Double
    Public Property ReferenceResidueCount As Integer
    Public Property PredictedResidueCount As Integer
    Public Property ReferenceAtomCount As Integer
    Public Property PredictedAtomCount As Integer
    Public Property CaRmsd As Double
    Public Property ReferenceMeanPlddt As Double
    Public Property PredictedMeanPlddt As Double
    Public Property MeanPlddtAbsDiff As Double

    Public Overrides Function ToString() As String
        Return $"CA RMSD={CaRmsd:F3} A, identity={SequenceIdentity:P1}, residues={PredictedResidueCount}/{ReferenceResidueCount}, atoms={PredictedAtomCount}/{ReferenceAtomCount}"
    End Function

End Class
