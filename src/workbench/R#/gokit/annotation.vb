#Region "Microsoft.VisualBasic::e20ad86a293225bd9e81b4a7032e76d7, R#\gokit\annotation.vb"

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

    '   Total Lines: 64
    '    Code Lines: 51 (79.69%)
    ' Comment Lines: 7 (10.94%)
    '    - Xml Docs: 100.00%
    ' 
    '   Blank Lines: 6 (9.38%)
    '     File Size: 2.57 KB


    ' Module annotation
    ' 
    '     Function: CreateKO2GO, mapTop
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO
Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports Microsoft.VisualBasic.Text.Xml.Models
Imports SMRUCC.genomics.Assembly.Uniprot.XML
Imports SMRUCC.genomics.ComponentModel.DBLinkBuilder
Imports SMRUCC.genomics.Data.GeneOntology.Annotation
Imports SMRUCC.genomics.Data.GeneOntology.Annotation.xref2go
Imports SMRUCC.genomics.ProteinModel
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Internal
Imports SMRUCC.Rsharp.Runtime.Internal.Object
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

<Package("go.annotation")>
Module annotation

    <RInitialize>
    Public Sub Init()
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(AnnotationClusters), AddressOf annotationClustersTable)
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(ProteinAnnotation()), AddressOf proteinAnnotationsTable)
        Call RInternal.Object.Converts.makeDataframe.addHandler(GetType(toGO()), AddressOf toGoTable)
    End Sub

    ''' <summary>
    ''' parse the pfam to GO mapping data from the ``pfam2go.txt`` file.
    ''' </summary>
    ''' <param name="file">
    ''' the file path of the ``pfam2go.txt`` mapping file.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a vector of the <see cref="toGO"/> mapping records, one record for each
    ''' pfam to GO term mapping line in the mapping file.
    ''' </returns>
    <ExportAPI("read.pfam2go")>
    <RApiReturn(GetType(toGO))>
    Public Function ReadPfam2GO(file As String, Optional env As Environment = Nothing) As Object
        If String.IsNullOrEmpty(file) OrElse Not System.IO.File.Exists(file) Then
            Return debug.stop($"the pfam2go mapping file does not exists: {file}", env)
        End If

        Return toGO.Parse2GO(file).ToArray
    End Function

    ''' <summary>
    ''' assign the GO terms to the proteins based on the pfam protein domain annotation
    ''' result and the pfam to GO mapping data.
    ''' </summary>
    ''' <param name="annotations">
    ''' the pfam protein domain annotation result which is loaded by the
    ''' ``read.pfam_string`` api from the pfam annotation csv table.
    ''' </param>
    ''' <param name="mapping">
    ''' the pfam to GO mapping data, can be the file path of the ``pfam2go.txt`` file,
    ''' a vector of <see cref="toGO"/> records which is returned by ``read.pfam2go``,
    ''' or a dictionary of the pfam id to GO terms mapping.
    ''' </param>
    ''' <param name="env">the R# runtime environment object.</param>
    ''' <returns>
    ''' a <see cref="AnnotationClusters"/> object which contains the GO annotation
    ''' result for each protein in the input pfam annotation result.
    ''' </returns>
    <ExportAPI("pfam2go")>
    <RApiReturn(GetType(AnnotationClusters))>
    Public Function Pfam2Go(<RRawVectorArgument> annotations As Object,
                             <RRawVectorArgument> mapping As Object,
                             Optional env As Environment = Nothing) As Object

        Dim pull As pipeline = pipeline.TryCreatePipeline(Of PfamString)(annotations, env)

        If pull.isError Then
            Return pull.getError
        End If

        Dim maps As Object = getPfam2GOMapping(mapping, env)

        If TypeOf maps Is Dictionary(Of String, toGO()) Then
            Return pull.populates(Of PfamString)(env).PfamAssign(DirectCast(maps, Dictionary(Of String, toGO())))
        Else
            Return maps
        End If
    End Function

    Private Function LoadPfam2GOMapping(file As String) As Dictionary(Of String, toGO())
        Return toGO.Parse2GO(file) _
            .GroupBy(Function(pfam) pfam.entry) _
            .ToDictionary(Function(pfam) pfam.Key.Split(":"c).Last,
                          Function(group) group.ToArray)
    End Function

    Private Function getPfam2GOMapping(pfam2go As Object, env As Environment) As Object
        If pfam2go Is Nothing Then
            Return debug.stop("the pfam2go mapping data can not be nothing!", env)
        ElseIf TypeOf pfam2go Is String Then
            Return loadPfam2GOFile(DirectCast(pfam2go, String), env)
        ElseIf TypeOf pfam2go Is String() Then
            Return loadPfam2GOFile(DirectCast(pfam2go, String())(Scan0), env)
        ElseIf TypeOf pfam2go Is vector Then
            Dim vec As vector = DirectCast(pfam2go, vector)

            If TypeOf vec.data Is String() Then
                Dim files As String() = DirectCast(vec.data, String())

                If files.Length <> 1 Then
                    Return debug.stop("the pfam2go mapping file path should be a single string value!", env)
                End If

                Return loadPfam2GOFile(files(Scan0), env)
            End If
        ElseIf TypeOf pfam2go Is Dictionary(Of String, toGO()) Then
            Return DirectCast(pfam2go, Dictionary(Of String, toGO()))
        End If

        Dim pull As pipeline = pipeline.TryCreatePipeline(Of toGO)(pfam2go, env)

        If pull.isError Then
            Return pull.getError
        End If

        Return pull.populates(Of toGO)(env) _
            .GroupBy(Function(pfam) pfam.entry) _
            .ToDictionary(Function(pfam) pfam.Key.Split(":"c).Last,
                          Function(group) group.ToArray())
    End Function

    Private Function loadPfam2GOFile(file As String, env As Environment) As Object
        If Not System.IO.File.Exists(file) Then
            Return debug.stop($"the pfam2go mapping file does not exists: {file}", env)
        End If

        Return LoadPfam2GOMapping(file)
    End Function

    Private Function annotationClustersTable(clusters As AnnotationClusters, args As list, env As Environment) As dataframe
        Return annotationTable(clusters.proteins)
    End Function

    Private Function proteinAnnotationsTable(proteins As ProteinAnnotation(), args As list, env As Environment) As dataframe
        Return annotationTable(proteins)
    End Function

    Private Function annotationTable(proteins As ProteinAnnotation()) As dataframe
        If proteins Is Nothing Then
            proteins = New ProteinAnnotation() {}
        End If

        Dim ids As String() = proteins.Select(Function(p) p.proteinID).ToArray
        Dim df As New dataframe With {
            .columns = New Dictionary(Of String, Array),
            .rownames = ids
        }

        Call df.add("protein_id", ids)
        Call df.add("description", proteins.Select(Function(p) p.description).ToArray)
        Call df.add("go_id", proteins.Select(Function(p) String.Join("; ", goTerms(p).Select(Function(t) t.name))).ToArray)
        Call df.add("go_term", proteins.Select(Function(p) String.Join("; ", goTerms(p).Select(Function(t) t.text))).ToArray)
        Call df.add("n_go", proteins.Select(Function(p) goTerms(p).Length).ToArray)

        Return df
    End Function

    Private Function goTerms(protein As ProteinAnnotation) As NamedValue()
        If protein.GO_terms Is Nothing Then
            Return New NamedValue() {}
        End If

        Return protein.GO_terms.AsEnumerable.ToArray
    End Function

    Private Function toGoTable(mappings As toGO(), args As list, env As Environment) As dataframe
        If mappings Is Nothing Then
            mappings = New toGO() {}
        End If

        Dim df As New dataframe With {
            .columns = New Dictionary(Of String, Array)
        }

        Call df.add("entry", mappings.Select(Function(a) a.entry).ToArray)
        Call df.add("name", mappings.Select(Function(a) a.name).ToArray)
        Call df.add("go_id", mappings.Select(Function(a) a.map2GO_id).ToArray)
        Call df.add("go_term", mappings.Select(Function(a) a.map2GO_term).ToArray)

        Return df
    End Function

    ''' <summary>
    ''' export ko to go mapping data from the uniprot database.
    ''' </summary>
    ''' <param name="uniprot">the data reader of the uniprot xml database file.</param>
    ''' <param name="threshold">the supports coverage threshold value.</param>
    ''' <param name="env"></param>
    ''' <returns></returns>
    <ExportAPI("uniprot.ko2go")>
    <RApiReturn(GetType(SecondaryIDSolver))>
    Public Function CreateKO2GO(uniprot As pipeline, Optional threshold# = 0.8, Optional env As Environment = Nothing) As Object
        If uniprot Is Nothing Then
            Return debug.stop("the uniprot annotation source can not be nothing!", env)
        ElseIf Not uniprot.elementType Like GetType(entry) Then
            Return debug.stop({
                 $"invalid element type for input data!",
                 $"required: " & GetType(entry).FullName,
                 $"but given: " & uniprot.elementType.ToString
            }, env)
        End If

        Dim idmaps = uniprot.populates(Of entry)(env) _
            .PopulateMappings _
            .GroupBy(Function(a) a.KO)
        Dim mapper As SecondaryIDSolver = SecondaryIDSolver.Create(
            source:=idmaps,
            mainID:=Function(a) a.Key,
            secondaryID:=Function(a)
                             Return a.Select(Function(m) m.GO).mapTop(threshold)
                         End Function,
            skip2ndMaps:=True
        )

        Return mapper
    End Function

    <Extension>
    Private Function mapTop(groups As IEnumerable(Of String()), threshold#) As String()
        Dim allMatrix As String()() = groups.ToArray
        Dim counts = From go_id As String
                     In allMatrix.IteratesALL
                     Group By go_id
                     Into Count

        Return counts _
            .Where(Function(a) (a.Count / allMatrix.Length) >= threshold) _
            .Select(Function(a) a.go_id) _
            .ToArray
    End Function
End Module
