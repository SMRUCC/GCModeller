Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.ComponentModel.Annotation
Imports SMRUCC.genomics.GCModeller.Assembly.GCMarkupLanguage
Imports SMRUCC.genomics.GCModeller.Assembly.GCMarkupLanguage.v2
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model
Imports SMRUCC.genomics.MetabolicModel

''' <summary>
''' 虚拟细胞模型知识库数据源（<see cref="ModelReader"/>）的命令行测试程序。
''' 
''' 用法：
''' 
''' <code>
''' dotnet run --project test.vbproj -- [model.xml | models_directory] [output_directory]
''' </code>
''' 
''' 默认使用 ``G:\fermenter\data\single\models`` 目录中的虚拟细胞模型文件，
''' 全部断言通过 <see cref="DebugAudit"/> 记录，并在输出目录生成测试报告。
''' </summary>
Public Class Program

    Const DefaultModels As String = "G:\fermenter\data\single\models"

    Shared assertions As Integer = 0

    Shared Function Main(args As String()) As Integer
        Dim sources As String() = ResolveModels(args)
        Dim output As String = ResolveOutput(args)

        If sources.Length = 0 Then
            Call Console.Error.WriteLine($"[test] no virtual cell model xml file was found: {DefaultModels}")
            Return 2
        End If

        Call Directory.CreateDirectory(output)
        Call Console.WriteLine($"[test] output: {output}")
        Call Console.WriteLine($"[test] model files: {sources.Length}")

        Dim stopwatch As Stopwatch = Stopwatch.StartNew()

        For Each path As String In sources
            Call TestModel(path)
        Next

        stopwatch.Stop()
        Call WriteReport(output, sources, stopwatch.Elapsed)

        Call Console.WriteLine($"[test] assertions: {assertions}, failures: {DebugAudit.FailureCount}")
        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    Private Shared Function ResolveModels(args As String()) As String()
        Dim source As String = If(args IsNot Nothing AndAlso args.Length > 0, args(0), DefaultModels)

        If Directory.Exists(source) Then
            Return Directory.GetFiles(source, "*.xml")
        ElseIf File.Exists(source) Then
            Return {source}
        Else
            Return {}
        End If
    End Function

    Private Shared Function ResolveOutput(args As String()) As String
        If Not args Is Nothing AndAlso args.Length > 1 AndAlso Not args(1).StringEmpty(, True) Then
            Return args(1)
        End If

        Dim dir As New DirectoryInfo(AppContext.BaseDirectory)

        Do While Not dir Is Nothing
            If File.Exists(Path.Combine(dir.FullName, "test.vbproj")) Then
                Return Path.Combine(dir.FullName, "output")
            End If

            dir = dir.Parent
        Loop

        Return Path.Combine(AppContext.BaseDirectory, "output")
    End Function

    Private Shared Sub TestModel(modelFile As String)
        Call Console.WriteLine($"[model] {Path.GetFileName(modelFile)}")
        Call DebugAudit.Mark("model file", modelFile)
        Call Check(File.Exists(modelFile), "the model file exists")

        If Not File.Exists(modelFile) Then
            Return
        End If

        Dim model As VirtualCell
        Dim stopwatch As Stopwatch = Stopwatch.StartNew()

        Try
            model = VirtualCell.ReadXml(modelFile)
        Catch ex As Exception
            stopwatch.Stop()
            Call DebugAudit.Test(False, $"load the virtual cell model: {ex.Message}")
            Return
        End Try

        stopwatch.Stop()
        Call DebugAudit.Mark("load model elapsed", stopwatch.Elapsed.ToString)
        Call Check(Not model Is Nothing, "the virtual cell model was deserialized from xml")

        If model Is Nothing Then
            Return
        End If

        Call Check(Not model.genome Is Nothing, "the genome model exists")
        Call Check(Not model.metabolismStructure Is Nothing, "the metabolism structure exists")

        If model.genome Is Nothing OrElse model.metabolismStructure Is Nothing Then
            Return
        End If

        Dim proteins As protein() = model.genome.proteins.SafeQuery.ToArray
        Dim koProteins As protein() = proteins _
            .Where(Function(p) Not p.koTerm.StringEmpty(, True)) _
            .ToArray
        Dim reactions As Reaction() = model.metabolismStructure.reactions.AsEnumerable.ToArray
        Dim enzymatic As Reaction() = reactions.Where(Function(r) r.is_enzymatic).ToArray

        Call DebugAudit.Mark("genome proteins", proteins.Length)
        Call DebugAudit.Mark("KO annotated proteins", koProteins.Length)
        Call DebugAudit.Mark("enzymes", model.metabolismStructure.enzymes.TryCount)
        Call DebugAudit.Mark("reactions", reactions.Length)

        Call Check(proteins.Length > 0, "the model contains protein records")
        Call Check(koProteins.Length > 0, "the model contains KO annotated proteins")
        Call Check(model.metabolismStructure.enzymes.TryCount > 0, "the model contains enzyme records")
        Call Check(reactions.Length > 0, "the model contains metabolic reactions")

        Dim reader As New ModelReader(model)
        Dim pathways As MetabolicPathway() = reader.GetPathways.ToArray

        Call DebugAudit.Mark("KEGG pathways", pathways.Length)
        Call Check(pathways.Length > 0, "KEGG pathways were generated from the KO annotations")
        Call Check(pathways.All(Function(p) Not p.ID.StringEmpty(, True)), "all pathways have a valid ID")
        Call Check(pathways.All(Function(p) Not p.name.StringEmpty(, True)), "all pathways have a name")
        Call Check(pathways.All(Function(p) Not p.genes.IsNullOrEmpty), "all pathways have linked genes")
        Call Check(pathways.All(Function(p) Not p.metabolicNetwork.IsNullOrEmpty), "all pathways have a metabolic network")
        Call Check(pathways.All(Function(p) Not p.metabolites.IsNullOrEmpty), "all pathways have linked metabolites")

        Dim ids As New HashSet(Of String)(reactions.Select(Function(r) r.ID), StringComparer.OrdinalIgnoreCase)

        Call Check(pathways.All(Function(p) p.metabolicNetwork.All(Function(r) ids.Contains(r.id))),
                   "all pathway reactions are sourced from the virtual cell model")

        ' 化合物查询
        Dim compound As Compound = model.metabolismStructure.compounds.SafeQuery.FirstOrDefault

        If Not compound Is Nothing Then
            Dim molecule = reader.GetMoleculeDataByID(compound.ID)

            Call Check(Not molecule Is Nothing, $"query molecule data by id: {compound.ID}")

            If Not molecule Is Nothing Then
                Call DebugAudit.AreEqual(compound.ID, molecule.id, "the queried molecule id is identical")
                assertions += 1
            End If

            Dim linked = reader.ExpandNetworkByCompound(compound.ID)

            Call Check(linked.Count > 0, $"expand the metabolic network by compound: {compound.ID}")
        End If

        ' EC 编号查询
        Dim example As Reaction = enzymatic.FirstOrDefault(Function(r) Not r.ec_number.IsNullOrEmpty)

        If Not example Is Nothing Then
            Dim ec As String = example.ec_number(0)
            Dim associated = reader.GetAssociatedReactions(New EnzymeProbe(ec))

            Call Check(associated.Count > 0, $"query associated reactions by EC number: {ec}")
        End If

        ' 模糊 EC 匹配
        If Not example Is Nothing AndAlso example.ec_number(0).Split("."c).Length = 4 Then
            Dim tokens As String() = example.ec_number(0).Split("."c)
            Dim fuzzy As String = $"{tokens(0)}.{tokens(1)}.{tokens(2)}.-"
            Dim found = reader _
                .SetOptions(New QueryOptions With {
                    .EnzymeFuzzyMatch = True,
                    .EnzymeMaxFuzzyLevel = 4
                }) _
                .GetAssociatedReactions(New EnzymeProbe(fuzzy))

            Call Check(found.Count > 0, $"fuzzy EC number matching: {fuzzy}")
        End If
    End Sub

    Private Shared Sub Check(condition As Boolean, msg As String)
        assertions += 1
        Call DebugAudit.Test(condition, msg)
    End Sub

    Private Shared Sub WriteReport(output As String, sources As String(), elapsed As TimeSpan)
        Dim summary As New StringBuilder

        Call summary.AppendLine("GCModeller :: virtual cell model repository test")
        Call summary.AppendLine($"completed: {Now}")
        Call summary.AppendLine($"elapsed: {elapsed}")
        Call summary.AppendLine($"models: {sources.Length}")
        Call summary.AppendLine($"assertions: {assertions}, failures: {DebugAudit.FailureCount}")
        Call summary.AppendLine()

        For Each source As String In sources
            Call summary.AppendLine($"  {Path.GetFileName(source)}")
        Next

        Dim text As String = summary.ToString

        Call File.WriteAllText(Path.Combine(output, "summary.txt"), text)
        Call File.WriteAllText(Path.Combine(output, "audit_report.txt"), DebugAudit.Dump(includeRecords:=True))
        Call File.WriteAllText(Path.Combine(output, "audit_report.json"), DebugAudit.ToJson(indent:=True))
        Call Console.WriteLine(text)
    End Sub

    Private Class EnzymeProbe : Implements IEnzymeObject

        Private ReadOnly ec As String

        Sub New(ec As String)
            Me.ec = ec
        End Sub

        Public ReadOnly Property ECNumber As String Implements IEnzymeObject.ECNumber
            Get
                Return ec
            End Get
        End Property

    End Class

End Class
