#Region "Microsoft.VisualBasic::c5922863c35a398dbe640616a7687c64, R#\seqtoolkit\Annotations\genbankKit.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 723
    '    Code Lines: 474 (65.56%)
    ' Comment Lines: 170 (23.51%)
    '    - Xml Docs: 92.94%
    ' 
    '   Blank Lines: 79 (10.93%)
    '     File Size: 29.27 KB


    ' Module genbankKit
    ' 
    '     Function: accession_id, addFeature, addMeta, addproteinSeq, addRNAGene
    '               asGenbank, create_tabular, createFeature, enumerateFeatures, exportGeneNtFasta
    '               featureMeta, getOrAddNtOrigin, getRNASeq, isPlasmidSource, keyNames
    '               populateGenbanks, Populates, read_genetable, readGenbank, Taxon_Id
    '               taxonomy, writeGenbank
    ' 
    '     Sub: SetProteinSeqs
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging.Logging
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.Repository
Imports Microsoft.VisualBasic.Data.Framework
Imports Microsoft.VisualBasic.Language
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Net.Http
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Assembly.NCBI
Imports SMRUCC.genomics.Assembly.NCBI.GenBank
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES
Imports SMRUCC.genomics.Assembly.NCBI.GenBank.TabularFormat
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.ComponentModel.Loci
Imports SMRUCC.genomics.Interops.NCBI.Extensions.LocalBLAST.Application.NtMapping
Imports SMRUCC.genomics.Metagenomics
Imports SMRUCC.genomics.SequenceModel.FASTA
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports SMRUCC.Rsharp.Runtime.Vectorization
Imports featureLocation = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.Location
Imports gbffFeature = SMRUCC.genomics.Assembly.NCBI.GenBank.GBFF.Keywords.FEATURES.Feature
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

''' <summary>
''' NCBI genbank assembly file I/O toolkit
''' </summary>
<Package("GenBank", Category:=APICategories.UtilityTools, Publisher:="xie.guigang@gcmodeller.org")>
Module genbankKit

    ''' <summary>
    ''' read the given genbank assembly file.
    ''' </summary>
    ''' <param name="file">the file path of the given genbank assembly file.</param>
    ''' <param name="repliconTable">
    ''' read the replicon table data of the genbank assembly file?
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a <see cref="GBFF.File"/> ncbi genbank assembly object that read from 
    ''' the given genbank assembly file;
    ''' 
    ''' this function returns a R# error message object if the given file is 
    ''' not exists.
    ''' </returns>
    <ExportAPI("read.genbank")>
    <RApiReturn(GetType(GBFF.File))>
    Public Function readGenbank(file As String,
                                Optional repliconTable As Boolean = False,
                                Optional env As Environment = Nothing) As Object

        If Not file.FileExists(True) Then
            Return RInternal.debug.stop($"invalid file resource: '{file}'!", env)
        End If

        If repliconTable Then
            Return GenBank.loadRepliconTable(file)
        Else
            Return GBFF.File.Load(file)
        End If
    End Function

    ''' <summary>
    ''' get ncbi taxonomy id from the given genbank assembly file.
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for extract 
    ''' its ncbi taxonomy id.
    ''' </param>
    ''' <returns>the ncbi taxonomy id</returns>
    <ExportAPI("taxon_id")>
    <RApiReturn(TypeCodes.integer)>
    Public Function Taxon_Id(gb As GBFF.File) As Object
        Return gb.Taxon
    End Function

    ''' <summary>
    ''' extract the taxonomy lineage information from the genbank file
    ''' </summary>
    ''' <param name="gb">
    ''' a <see cref="GBFF.File"/> ncbi genbank assembly object for extract its 
    ''' taxonomy lineage information.
    ''' </param>
    ''' <returns>
    ''' a <see cref="Taxonomy"/> taxonomy lineage object.
    ''' </returns>
    <ExportAPI("taxonomy_lineage")>
    Public Function taxonomy(gb As GBFF.File) As Taxonomy
        Return gb.Source.GetTaxonomy
    End Function

    ''' <summary>
    ''' extract all gene features from genbank and cast to tabular data
    ''' </summary>
    ''' <param name="gbff">
    ''' a <see cref="GBFF.File"/> ncbi genbank assembly object for extract its 
    ''' gene features.
    ''' </param>
    ''' <param name="ORF">
    ''' export the gene features with its ORF region data?
    ''' </param>
    ''' <returns>
    ''' a vector of the <see cref="GeneTable"/> gene table record object.
    ''' </returns>
    <ExportAPI("as_tabular")>
    <RApiReturn(GetType(GeneTable))>
    Public Function create_tabular(gbff As GBFF.File, Optional ORF As Boolean = True) As Object
        If ORF Then
            Return gbff.ExportGeneFeatures
        Else
            Return gbff _
                .EnumerateGeneFeatures(ORF:=False) _
                .AsParallel _
                .Select(Function(gene) gene.DumpExportFeature) _
                .ToArray
        End If
    End Function

    ''' <summary>
    ''' read gene table from the given csv tabular data file
    ''' </summary>
    ''' <param name="file">the file path of the target csv table file, which could be de-serialized as <see cref="GeneTable"/> array.</param>
    ''' <returns>
    ''' a vector of the <see cref="GeneTable"/> gene table record object that 
    ''' loaded from the given csv table file.
    ''' </returns>
    <ExportAPI("read_genetable")>
    <RApiReturn(GetType(GeneTable))>
    Public Function read_genetable(file As String) As Object
        Return file.LoadCsv(Of GeneTable)(mute:=True).ToArray
    End Function

    ''' <summary>
    ''' get current genbank assembly accession id 
    ''' </summary>
    ''' <param name="genbank">
    ''' a collection of the <see cref="GBFF.File"/> ncbi genbank assembly 
    ''' object for get its accession id.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a character vector of the ncbi accession id of each genbank assembly;
    ''' 
    ''' this function returns a R# error message object if the input genbank 
    ''' data can not be cast to a collection of the <see cref="GBFF.File"/> 
    ''' object.
    ''' </returns>
    <ExportAPI("accession_id")>
    <RApiReturn(TypeCodes.string)>
    Public Function accession_id(<RRawVectorArgument> genbank As Object, Optional env As Environment = Nothing) As Object
        Dim pull = pipeline.TryCreatePipeline(Of GBFF.File)(genbank, env)

        If pull.isError Then
            Return pull.getError
        End If

        Return pull.populates(Of GBFF.File)(env) _
            .Select(Function(gb) gb.Accession.AccessionId) _
            .ToArray
    End Function

    ''' <summary>
    ''' check of the given genbank assembly is the data source of a plasmid or not?
    ''' </summary>
    ''' <param name="gb">
    ''' the ncbi genbank assembly data for make the plasmid source check, 
    ''' which can be a vector of the <see cref="GBFF.File"/> object or a named 
    ''' list of this assembly object.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a boolean value of the plasmid source check result when the input is a 
    ''' vector of the genbank assembly object, or a named list of the check 
    ''' result when the input is a named list;
    ''' 
    ''' this function returns a R# error message object if the input genbank 
    ''' data can not be cast to a collection of the <see cref="GBFF.File"/> 
    ''' object.
    ''' </returns>
    <ExportAPI("is.plasmid")>
    <RApiReturn(GetType(Boolean))>
    Public Function isPlasmidSource(<RRawVectorArgument> gb As Object, Optional env As Environment = Nothing) As Object
        If gb Is Nothing Then
            Return Nothing
        ElseIf TypeOf gb Is list Then
            Return DirectCast(gb, list) _
                .asGeneric(Of GBFF.File)(env) _
                .ToDictionary(Function(a) a.Key,
                              Function(a)
                                  Return CObj(a.Value.isPlasmid)
                              End Function) _
                .DoCall(Function(data)
                            Return New list With {
                                .slots = data
                            }
                        End Function)
        Else
            Dim source As pipeline = pipeline.TryCreatePipeline(Of GBFF.File)(gb, env)

            If source.isError Then
                Return source.getError
            End If

            Return source _
                .populates(Of GBFF.File)(env) _
                .Select(Function(a) a.isPlasmid) _
                .DoCall(AddressOf vector.asVector)
        End If
    End Function

    ''' <summary>
    ''' get the molecule type evidence annotation of the given genbank 
    ''' assembly
    ''' </summary>
    ''' <param name="gb">
    ''' a collection of the <see cref="GBFF.File"/> ncbi genbank assembly 
    ''' object for get its molecule type evidence.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a vector of the <see cref="MolTypeEvidence"/> molecule type evidence 
    ''' object;
    ''' 
    ''' this function returns a R# error message object if the input genbank 
    ''' data can not be cast to a collection of the <see cref="GBFF.File"/> 
    ''' object.
    ''' </returns>
    <ExportAPI("moltype")>
    <RApiReturn(GetType(MolTypeEvidence))>
    Public Function moltype(<RRawVectorArgument(GetType(GBFF.File))> gb As Object, Optional env As Environment = Nothing) As Object
        Dim pull As PipeIterator(Of GBFF.File) = pipeline.Stream(Of GBFF.File)(gb, env)

        If pull.isError Then
            Return pull.getError
        End If

        Return pull.Select(Function(g) g.GetMolTypeEvidence).ToArray
    End Function

    ''' <summary>
    ''' get the assembly level evidence annotation of the given genbank 
    ''' assembly
    ''' </summary>
    ''' <param name="gb">
    ''' a collection of the <see cref="GBFF.File"/> ncbi genbank assembly 
    ''' object for get its assembly level evidence.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a vector of the <see cref="AssemblyLevelEvidence"/> assembly level 
    ''' evidence object;
    ''' 
    ''' this function returns a R# error message object if the input genbank 
    ''' data can not be cast to a collection of the <see cref="GBFF.File"/> 
    ''' object.
    ''' </returns>
    <ExportAPI("assembly_level")>
    <RApiReturn(GetType(AssemblyLevelEvidence))>
    Public Function assembly_level(<RRawVectorArgument(GetType(GBFF.File))> gb As Object, Optional env As Environment = Nothing) As Object
        Dim pull As PipeIterator(Of GBFF.File) = pipeline.Stream(Of GBFF.File)(gb, env)

        If pull.isError Then
            Return pull.getError
        End If

        Return pull.Select(Function(g) g.GetAssemblyLevelEvidence).ToArray
    End Function

    ''' <summary>
    ''' populate a list of genbank data objects from a given list of files or stream.
    ''' </summary>
    ''' <param name="files">a list of files or file stream</param>
    ''' <param name="extract_genomics">
    ''' only returns the genomics chromosome data? set this parameter value to TRUE will filter out the plasmid, mitochondrion, plastid type sequence data.
    ''' set this parameter value to TRUE if use this data source for pan-genome analysis.
    ''' </param>
    ''' <param name="autoClose">
    ''' auto close of the <see cref="Stream"/> if the <paramref name="files"/> contains stream object?
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a lazy pipeline collection of the <see cref="GBFF.File"/> ncbi genbank 
    ''' assembly object;
    ''' 
    ''' this function returns a R# error message object if the given file list 
    ''' is nothing.
    ''' </returns>
    ''' <remarks>
    ''' this function supports of read assembly data directly from *.gz genbank archive file.
    ''' </remarks>
    <ExportAPI("load_genbanks")>
    <RApiReturn(GetType(GBFF.File))>
    Public Function populateGenbanks(<RRawVectorArgument>
                                     files As Object,
                                     Optional extract_genomics As Boolean = False,
                                     Optional autoClose As Boolean = True,
                                     Optional env As Environment = Nothing) As Object
        If files Is Nothing Then
            Return RInternal.debug.stop("the required file list can not be nothing!", env)
        End If

        Dim source As IEnumerable(Of GBFF.File) = Populates(files, autoClose, env)

        ' CLRIterator
        If extract_genomics Then
            Return pipeline.CreateFromPopulator(
                From gb As GBFF.File
                In source
                Let asmLevel = gb.GetAssemblyLevel
                Where gb.GetMolType = GenomeMolType.Nuclear AndAlso
                    (asmLevel = GenomeAssemblyLevel.CompleteGenome OrElse asmLevel = GenomeAssemblyLevel.ChromosomeLevel
                )
                Select gb
            )
        Else
            Return pipeline.CreateFromPopulator(source)
        End If
    End Function

    Private Iterator Function Populates(files As Object, autoClose As Boolean, env As Environment) As IEnumerable(Of GBFF.File)
        For Each file As SeqValue(Of Object) In CLRVector.asObject(files) _
            .AsObjectEnumerator _
            .SeqIterator

            If file.value Is Nothing Then
                Call env.AddMessage({
                    $"file object in position {file.i} is nothing!",
                    "index: " & file.i
                }, MSG_TYPES.WRN)
            ElseIf TypeOf file.value Is String Then
                Dim filepath As String = CStr(file.value)

                If filepath.ExtensionSuffix("gz") Then
                    Try
                        Using s As Stream = filepath.Open(FileMode.Open, doClear:=False, [readOnly]:=True)
                            For Each gb As GBFF.File In GBFF.File.LoadDatabase(s.UnGzipStream, suppressError:=True)
                                Yield gb
                            Next
                        End Using
                    Catch ex As Exception
                        Call App.LogException(ex, filepath)
                        Call $"gzip decompress error: {filepath}".warning
                    End Try
                Else
                    For Each gb As GBFF.File In GBFF.File.LoadDatabase(filepath, suppressError:=True)
                        Yield gb
                    Next
                End If
            ElseIf TypeOf file.value Is Stream Then
                For Each gb As GBFF.File In GBFF.File.LoadDatabase(DirectCast(file.value, Stream), suppressError:=True)
                    Yield gb
                Next

                If autoClose Then
                    Try
                        Call DirectCast(file.value, Stream).Dispose()
                    Catch ex As Exception
                        ' just ignores of this file close error
                    End Try
                End If
            Else
                Call env.AddMessage({
                    $"file object in position {file.i} is not a file...",
                    "index: " & file.i
                }, MSG_TYPES.WRN)
            End If
        Next
    End Function

    ''' <summary>
    ''' save the modified genbank file
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for save to 
    ''' the target file.
    ''' </param>
    ''' <param name="file">the file path of the genbank assembly file to write data.</param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a boolean value of the file save result: TRUE means the genbank 
    ''' assembly data has been written into the target file successfully;
    ''' 
    ''' this function returns a R# error message object if the input genbank 
    ''' assembly data is nothing.
    ''' </returns>
    <ExportAPI("write.genbank")>
    <RApiReturn(TypeCodes.boolean)>
    Public Function writeGenbank(<RRawVectorArgument(GetType(GBFF.File))> gb As Object, file$, Optional env As Environment = Nothing) As Object
        Dim gbSet As PipeIterator(Of GBFF.File) = pipeline.Stream(Of GBFF.File)(gb, env)

        If gbSet Is Nothing Then
            Return RInternal.debug.stop("write data is nothing!", env)
        ElseIf gbSet.isError Then
            Return gbSet.getError
        Else
            Return gbSet.WriteGenbank(file)
        End If
    End Function

    ''' <summary>
    ''' converts tabular data file to genbank assembly object
    ''' </summary>
    ''' <param name="x">
    ''' the tabular data object for convert as the genbank assembly object. 
    ''' Only the <see cref="PTT"/> tabular table object is supported at this 
    ''' moment.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a <see cref="GBFF.File"/> ncbi genbank assembly object that converted 
    ''' from the given tabular data;
    ''' 
    ''' this function returns a R# error message object if the given tabular 
    ''' data type is not supported.
    ''' </returns>
    <ExportAPI("as.genbank")>
    <RApiReturn(GetType(GBFF.File))>
    Public Function asGenbank(<RRawVectorArgument> x As Object, Optional env As Environment = Nothing) As Object
        If x Is Nothing Then
            env.AddMessage("The genome information data object is nothing!", MSG_TYPES.WRN)
            Return Nothing
        End If

        If TypeOf x Is PTT Then
            Return DirectCast(x, PTT).CreateGenbankObject
        Else
            Return RInternal.debug.stop(New NotImplementedException(x.GetType.FullName), env)
        End If
    End Function

    ''' <summary>
    ''' create new feature site
    ''' </summary>
    ''' <param name="keyName">
    ''' the feature key name, example as ``gene``, ``CDS`` or ``tRNA``.
    ''' </param>
    ''' <param name="location">
    ''' the location region of the target feature site.
    ''' </param>
    ''' <param name="data">
    ''' a R# list object of the feature qualifiers data: the name of each list 
    ''' element is the qualifier name, and the element value is a character 
    ''' vector of the qualifier value.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a new <see cref="Feature"/> genbank feature site object.
    ''' </returns>
    <ExportAPI("feature")>
    Public Function createFeature(keyName$, location As NucleotideLocation,
                                  <RListObjectArgument>
                                  Optional data As list = Nothing,
                                  Optional env As Environment = Nothing) As Feature

        Dim loci As New Feature With {
            .KeyName = keyName,
            .Location = New featureLocation With {
                .Complement = location.Strand = Strands.Reverse,
                .Locations = {
                    New RegionSegment With {.Left = location.left, .Right = location.right}
                }
            }
        }
        Dim values As String()

        For Each name As String In data.slots.Keys
            values = data.getValue(Of String())(name, env)

            For Each val As String In values.SafeQuery
                loci.Add(name, val)
            Next
        Next

        Return loci
    End Function

    ''' <summary>
    ''' add feature into a given genbank object
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for add the 
    ''' target feature site.
    ''' </param>
    ''' <param name="feature">
    ''' the <see cref="Feature"/> genbank feature object for add, which is 
    ''' created by the ``feature`` api.
    ''' </param>
    ''' <returns>
    ''' the modified <see cref="GBFF.File"/> ncbi genbank assembly object.
    ''' </returns>
    ''' <example>
    ''' let gb_asm = read.genbank("./xxx.gbff");
    ''' let mics_site = GenBank::feature("micsRNA", nucl_location(5656,33,"+"));
    ''' 
    ''' # use the operator
    ''' gb_asm = gb_asm + mics_site;
    ''' # or use the function
    ''' gb_asm = gb_asm |> add_feature(mics_site);
    ''' </example>
    <ExportAPI("add_feature")>
    <ROperator("+")>
    Public Function addFeature(gb As GBFF.File, feature As Feature) As GBFF.File
        gb.Features.Add(feature)
        Return gb
    End Function

    ''' <summary>
    ''' enumerate all features in the given NCBI genbank database object
    ''' </summary>
    ''' <param name="gb">a NCBI genbank database object</param>
    ''' <param name="keys">
    ''' a character vector of the feature key name for filter the target 
    ''' features. If this parameter is not specified, then all of the features 
    ''' inside the given genbank object will be returned.
    ''' </param>
    ''' <returns>
    ''' a vector of the <see cref="Feature"/> genbank feature object.
    ''' </returns>
    <ExportAPI("enumerateFeatures")>
    Public Function enumerateFeatures(gb As GBFF.File, Optional keys As String() = Nothing) As Feature()
        If keys.IsNullOrEmpty Then
            Return gb.Features.ToArray
        Else
            With keys.Indexing
                Return gb.Features _
                    .Where(Function(f) .IndexOf(f.KeyName) > -1) _
                    .ToArray
            End With
        End If
    End Function

    ''' <summary>
    ''' get all feature key names 
    ''' </summary>
    ''' <param name="features">a collection of the genbank feature object or a genbank clr object.</param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a character vector of the feature key name;
    ''' 
    ''' this function returns a R# error message object if the input features 
    ''' data can not be cast to a collection of the genbank feature object.
    ''' </returns>
    <ExportAPI("featureKeys")>
    <RApiReturn(GetType(String))>
    Public Function keyNames(<RRawVectorArgument> features As Object, Optional env As Environment = Nothing) As Object
        Dim featureArray As pipeline

        If TypeOf features Is GBFF.File Then
            Dim featureSet = DirectCast(features, GBFF.File).Features _
                .AsEnumerable _
                .ToArray

            featureArray = pipeline.CreateFromPopulator(featureSet)
        Else
            featureArray = pipeline.TryCreatePipeline(Of gbffFeature)(features, env)
        End If

        If featureArray.isError Then
            Return featureArray.getError
        End If

        Return featureArray _
            .populates(Of Feature)(env) _
            .Select(Function(feature) feature.KeyName) _
            .ToArray
    End Function

    ''' <summary>
    ''' extract the feature metadata from a genbank clr feature object
    ''' </summary>
    ''' <param name="features">
    ''' a collection of the genbank feature object for extract its metadata 
    ''' information.
    ''' </param>
    ''' <param name="attrName$">
    ''' the qualifier name of the target metadata. If this parameter is not 
    ''' specified, then all of the metadata of the target features will be 
    ''' returned.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a named list of the feature metadata or a character vector of the 
    ''' specific qualifier value;
    ''' 
    ''' this function returns a R# error message object if the input features 
    ''' data can not be cast to a collection of the genbank feature object.
    ''' </returns>
    <ExportAPI("featureMeta")>
    <RApiReturn(GetType(String))>
    Public Function featureMeta(<RRawVectorArgument> features As Object,
                                Optional attrName$ = Nothing,
                                Optional env As Environment = Nothing) As Object

        Dim featureArray As pipeline = pipeline.TryCreatePipeline(Of gbffFeature)(features, env)

        If featureArray.isError Then
            Return featureArray.getError
        End If

        Dim all As gbffFeature() = featureArray _
            .populates(Of gbffFeature)(env) _
            .ToArray

        If attrName.StringEmpty(, True) Then
            ' populate all features
            If all.Length = 1 Then
                Return New list With {
                    .slots = all(0).PairedValues _
                        .GroupBy(Function(f) f.Name) _
                        .ToDictionary(Function(f) f.Key,
                                      Function(f)
                                          Return CObj(f.Values)
                                      End Function)
                }
            Else
                Dim list As list = list.empty

                For Each feature As gbffFeature In all
                    list.add(feature.ToString, feature.PairedValues _
                        .GroupBy(Function(f) f.Name) _
                        .ToDictionary(Function(f) f.Key,
                                      Function(f)
                                          Return CObj(f.Values)
                                      End Function))
                Next

                Return list
            End If
        Else
            ' populate a specific feature metadata vector
            Return all _
                .Select(Function(feature) feature.Query(attrName)) _
                .ToArray
        End If
    End Function

    ''' <summary>
    ''' add metadata into a given feature object
    ''' </summary>
    ''' <param name="feature">
    ''' the target <see cref="Feature"/> genbank feature object for add the 
    ''' metadata.
    ''' </param>
    ''' <param name="meta">
    ''' a R# list object of the metadata: the name of each list element is the 
    ''' qualifier name, and the element value is the qualifier value.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' the modified <see cref="Feature"/> genbank feature object.
    ''' </returns>
    <ExportAPI("addMeta")>
    Public Function addMeta(feature As Feature, <RListObjectArgument> meta As list, Optional env As Environment = Nothing) As Feature
        Dim metadata As Dictionary(Of String, String) = meta.AsGeneric(Of String)(env)

        For Each attr As KeyValuePair(Of String, String) In metadata
            Call feature.Add(attr)
        Next

        Return feature
    End Function

    ''' <summary>
    ''' get, add or replace the genome origin fasta sequence in the given genbank assembly file.
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for get, add 
    ''' or replace its genome origin sequence data.
    ''' </param>
    ''' <param name="nt">
    ''' the fasta sequence object for update the genome origin sequence data.
    ''' </param>
    ''' <param name="mol_type">
    ''' the molecule type of the genome origin sequence, default value is 
    ''' ``genomic DNA``.
    ''' </param>
    ''' <returns>
    ''' if the ``<paramref name="nt"/>`` parameter is nothing, 
    ''' means get fasta sequence, otherwise is add/update fasta 
    ''' sequence in the genbank assembly, the returns type of 
    ''' the api will change from the getted fasta sequence to 
    ''' the modified genbank assembly object.
    ''' </returns>
    <ExportAPI("origin_fasta")>
    <RApiReturn(GetType(GBFF.File), GetType(FastaSeq))>
    Public Function getOrAddNtOrigin(gb As GBFF.File, Optional nt As FastaSeq = Nothing, Optional mol_type$ = "genomic DNA") As Object
        If nt Is Nothing Then
            ' export genomics origin source fasta sequence object
            Return gb.Origin.ToFasta
        Else
            Dim source As New gbffFeature With {
                .KeyName = "source",
                .Location = New featureLocation With {
                    .Complement = False,
                    .Locations = {
                        New RegionSegment With {.Left = 1, .Right = nt.Length}
                    }
                }
            }

            gb.Origin = New ORIGIN With {
                .Headers = nt.Headers,
                .SequenceData = nt.SequenceData
            }
            gb.Features.SetSourceFeature(source)

            source.SetValue(FeatureQualifiers.mol_type, mol_type)
            source.SetValue(FeatureQualifiers.organism, nt.Title)

            Return gb
        End If
    End Function

    ''' <summary>
    ''' get all of the RNA gene its gene sequence in fasta sequence format.
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for extract 
    ''' its RNA gene sequence data.
    ''' </param>
    ''' <returns>
    ''' a <see cref="FastaFile"/> RNA gene sequence collection object.
    ''' </returns>
    <ExportAPI("getRNA.fasta")>
    Public Function getRNASeq(gb As GBFF.File) As FastaFile
        Dim rnaGenes = gb.Features.Where(Function(region) InStr(region.KeyName, "RNA") > 0).ToArray
        Dim fasta As FastaSeq() = rnaGenes _
            .Select(Function(rna)
                        Dim attrs = {rna.Query(FeatureQualifiers.locus_tag) & " " & rna.KeyName & "|" & rna.Query(FeatureQualifiers.product)}
                        Dim fa As New FastaSeq With {
                            .Headers = attrs,
                            .SequenceData = rna.SequenceData
                        }

                        Return fa
                    End Function) _
            .ToArray

        Return New FastaFile(fasta)
    End Function

    ''' <summary>
    ''' export gene fasta from the given genbank assembly file
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for export 
    ''' its gene nucleotide sequence data.
    ''' </param>
    ''' <param name="title">
    ''' the fasta headers title template string for export of the gene 
    ''' sequence data.
    ''' </param>
    ''' <param name="key">
    ''' the feature key name for extract the gene sequence data, example as 
    ''' ``gene`` or ``CDS``.
    ''' </param>
    ''' <param name="required">
    ''' a character vector of the template keyword name for filter the gene 
    ''' export: the gene that its template data is missing any of the required 
    ''' keyword will be skipped.
    ''' </param>
    ''' <param name="unique_names">
    ''' processing the possible duplicated header as unique id, this option is usually when you use this function for build a sequence database for salmon tool.
    ''' </param>
    ''' <returns>
    ''' a <see cref="FastaFile"/> gene nucleotide sequence collection object.
    ''' </returns>
    ''' <remarks>
    ''' fasta title is build with a string template, there are some reserved template keyword for this function:
    ''' 
    ''' 1. ncbi_taxid - is the ncbi taxonomy id that extract from the genbank assembly
    ''' 2. lineage - taxonomy lineage in biom style string, which is extract from the genbank assembly its source information
    ''' 3. gb_asm_id - the ncbi accession id of the genbank assembly
    ''' 4. nucl_loc - the nucleotide sequence location on the genomics sequence
    ''' 
    ''' ##### about the salmon duplicated id error
    ''' 
    ''' if you encounter this error while build sequence index by using salmon tool, please set the ``unique.names`` parameter to TRUE
    ''' 
    ''' ```
    ''' counted k-mers for 110000 transcripts[2026-01-06 15:08:42.160] [puff::index::jointLog] [error] In FixFasta, two references with the same name but different sequences: AM295250.SCA_1840. We require that all input records have a unique name up to the first whitespace (or user-provided separator) character.
    ''' ```
    ''' </remarks>
    <ExportAPI("export_geneNt_fasta")>
    Public Function exportGeneNtFasta(gb As GBFF.File,
                                      Optional title As String = "<gb_asm_id>.<locus_tag> <nucl_loc> <product>|<lineage>",
                                      <RRawVectorArgument(TypeCodes.string)>
                                      Optional key As Object = "gene|CDS",
                                      Optional required As String() = Nothing,
                                      Optional unique_names As Boolean = False) As FastaFile

        Dim keyStr As String = If(CLRVector.asScalarCharacter(key), "gene")
        Dim geneList As gbffFeature() = gb.Features _
            .Where(Function(g) g.KeyName = keyStr) _
            .ToArray
        Dim fastaFile As New FastaFile
        Dim accessionId As String = gb.Accession.AccessionId
        Dim lineage As String = gb.Source.BiomString
        Dim template As New StringTemplate(title, defaults:=New Dictionary(Of String, String) From {
            {"ncbi_taxid", gb.Taxon},
            {"lineage", lineage},
            {"gb_asm_id", accessionId}
        })
        Dim i As i32 = 1

        For Each gene As Feature In geneList
            Call template.SetDefaultKey("nucl_loc", gene.Location.ContiguousRegion.ToString)
            Call template.SetDefaultKey("locus_tag", $"locus_{++i}")

            Dim fa As FastaSeq = gene.ToGeneFasta(template)

            If required.IsNullOrEmpty Then
                Call fastaFile.Add(fa)
            ElseIf Not template.GetLastMissingKeys.Intersect(required).Any Then
                Call fastaFile.Add(fa)
            End If
        Next

        If unique_names Then
            Dim check As String() = Nothing
            Dim id As String() = fastaFile _
                .Select(Function(s) s.Headers(0).Split.First) _
                .UniqueNames(duplicated:=check)

            If Not check.IsNullOrEmpty Then
                Dim parsed As NamedValue(Of String)

                For k As Integer = 0 To id.Length - 1
                    parsed = fastaFile(k).Headers(0).GetTagValue
                    fastaFile(k).Headers = {id(k) & " " & parsed.Value}
                Next
            End If
        End If

        Return fastaFile
    End Function

    ''' <summary>
    ''' get or set fasta sequence of all CDS feature in the given genbank assembly file. 
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for get or 
    ''' set its CDS protein sequence data.
    ''' </param>
    ''' <param name="proteins">set the genbank feature CDS protein sequence if this value is existsed.</param>
    ''' <param name="title">
    ''' the fasta headers title template string for export of the protein 
    ''' sequence data.
    ''' </param>
    ''' <param name="filter_empty">
    ''' Filter out the empty protein sequence when do export of the protein sequence data.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a collection of the <see cref="FastaSeq"/> protein sequence data or a 
    ''' lazy pipeline collection of this sequence data when the ``proteins`` 
    ''' parameter is not specified, or the modified 
    ''' <see cref="GBFF.File"/> ncbi genbank assembly object when the 
    ''' ``proteins`` parameter is specified;
    ''' 
    ''' this function returns a R# error message object if the given protein 
    ''' sequence data can not be cast to a fasta sequence collection.
    ''' </returns>
    <ExportAPI("protein_seqs")>
    <RApiReturn(GetType(GBFF.File))>
    Public Function addproteinSeq(gb As GBFF.File,
                                  <RRawVectorArgument>
                                  <RByRefValueAssign>
                                  Optional proteins As Object = Nothing,
                                  Optional title As String = Nothing,
                                  Optional filter_empty As Boolean = True,
                                  Optional env As Environment = Nothing) As Object

        Dim seqs As IEnumerable(Of FastaSeq)

        If proteins Is Nothing Then
            If title.StringEmpty(, True) Then
                Return gb.ExportProteins_Short
            Else
                Return pipeline.CreateFromPopulator(gb.ExportProteins(New StringTemplate(title), filterEmpty:=filter_empty))
            End If
        Else
            seqs = GetFastaSeq(proteins, env)
        End If

        If seqs Is Nothing Then
            Return RInternal.debug.stop("no protein sequence data provided!", env)
        Else
            Call SetProteinSeqs(gb, seqs)
        End If

        Return gb
    End Function

    Private Sub SetProteinSeqs(gb As GBFF.File, seqs As IEnumerable(Of FastaSeq))
        ' make input sequence fasta index
        Dim seqTable = seqs.ToDictionary(Function(fa) fa.Title.Split.First)
        Dim geneId As String
        Dim prot As FastaSeq
        Dim missing As New List(Of String)

        ' set protein fasta sequence
        For Each feature In gb.Features.Where(Function(a) a.KeyName = "CDS")
            geneId = feature.Query(FeatureQualifiers.locus_tag)
            prot = seqTable.TryGetValue(geneId)

            If prot Is Nothing Then
                Call missing.Add(geneId)
                Continue For
            End If

            feature.SetValue(FeatureQualifiers.translation, prot.SequenceData)
            feature.SetValue(FeatureQualifiers.product, prot.Title)
        Next

        If missing.Any Then
            Call $"found {missing.Count} missing protein sequence of {missing.JoinBy(", ")} while make updates of the genbank CDS feature translation data...".warning
        End If
    End Sub

    ''' <summary>
    ''' add the RNA gene feature data into the given genbank assembly by the 
    ''' blastn mapping result
    ''' </summary>
    ''' <param name="gb">
    ''' the <see cref="GBFF.File"/> ncbi genbank assembly object for add the 
    ''' RNA gene feature data.
    ''' </param>
    ''' <param name="RNA">
    ''' the blastn mapping result data of the RNA sequence, which can be a 
    ''' vector of the <see cref="BlastnMapping"/> object or a pipeline object 
    ''' that produces this mapping data.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' the modified <see cref="GBFF.File"/> ncbi genbank assembly object;
    ''' 
    ''' this function returns a R# error message object if the input RNA 
    ''' mapping data is not a supported data model.
    ''' </returns>
    <ExportAPI("add.RNA.gene")>
    <RApiReturn(GetType(GBFF.File))>
    Public Function addRNAGene(gb As GBFF.File, <RRawVectorArgument> RNA As Object, Optional env As Environment = Nothing) As Object
        If RNA Is Nothing Then
            Return gb
        End If

        Dim rnaMaps As Dictionary(Of String, BlastnMapping)
        Dim geneId As String
        Dim mapHit As BlastnMapping
        Dim type, product As String
        Dim RNAfeature As gbffFeature

        If TypeOf RNA Is BlastnMapping() Then
            rnaMaps = DirectCast(RNA, BlastnMapping()) _
                .GroupBy(Function(map) map.Reference) _
                .ToDictionary(Function(map) map.Key,
                              Function(map)
                                  Return map.First
                              End Function)
        ElseIf TypeOf RNA Is pipeline AndAlso DirectCast(RNA, pipeline).elementType Like GetType(BlastnMapping) Then
            rnaMaps = DirectCast(RNA, pipeline) _
                .populates(Of BlastnMapping)(env) _
                .GroupBy(Function(map) map.Reference) _
                .ToDictionary(Function(map) map.Key,
                              Function(map)
                                  Return map.First
                              End Function)
        Else
            Return RInternal.debug.stop($"invalid data source type: '{RNA.GetType.FullName}'!", env)
        End If

        For Each feature In gb.Features.Where(Function(a) a.KeyName = "gene")
            geneId = feature.Query(FeatureQualifiers.locus_tag)

            If rnaMaps.ContainsKey(geneId) Then
                mapHit = rnaMaps(geneId)
                type = mapHit.ReadQuery.GetTagValue.Value
                product = type.GetTagValue("|").Value
                type = type.Split("|"c).First

                RNAfeature = New gbffFeature With {.KeyName = type, .Location = feature.Location}
                RNAfeature.SetValue(FeatureQualifiers.product, product)
                RNAfeature.SetValue(FeatureQualifiers.locus_tag, geneId)

                Call gb.Features.Delete(type, geneId)
                Call gb.Features.Delete("CDS", geneId)
                Call gb.Features.Add(RNAfeature)
            End If
        Next

        Return gb
    End Function
End Module
