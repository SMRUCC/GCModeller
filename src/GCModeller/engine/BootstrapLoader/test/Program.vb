#Region "Microsoft.VisualBasic::b7c1f4a2e0d34a1d9a6f3c8e2b5d7041, engine\BootstrapLoader\test\Program.vb"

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

#End Region

Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.GCModeller.Assembly.GCMarkupLanguage.v2
Imports SMRUCC.genomics.GCModeller.ModellingEngine.BootstrapLoader.ModelLoader
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Core.Components
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Dynamics.Definitions
Imports SMRUCC.genomics.GCModeller.ModellingEngine.Model.Cellular
Imports DynamicsEngine = SMRUCC.genomics.GCModeller.ModellingEngine.BootstrapLoader.Engine.Engine

''' <summary>
''' BootstrapLoader 的生物学修正以及GO功能蛋白映射的验证程序。
''' 
''' 运行方式：
''' <code>
''' dotnet run --project BootstrapLoaderTest.vbproj -- [model.gcm.xml]
''' </code>
''' </summary>
Module Program

    ''' <summary>
    ''' 当前测试程序自身的断言失败次数。
    ''' 
    ''' 这里不能使用 <see cref="DebugAudit.FailureCount"/>，因为引擎内部的运行期诊断
    ''' 断言也会被记录到同一个审计缓冲区之中。
    ''' </summary>
    Private failures As Integer = 0

    Private Sub check(condition As Boolean, msg As String)
        If Not DebugAudit.Test(condition, msg) Then
            failures += 1
            Call Console.Error.WriteLine($"[FAILED] {msg}")
        End If
    End Sub

    Public Function Main(args As String()) As Integer
        Call DebugAudit.Reset()
        DebugAudit.MaxEvents = 2048

        Dim modelFile As String = args.ElementAtOrDefault(0)

        If modelFile.StringEmpty(, True) Then
            modelFile = findModel(AppContext.BaseDirectory)
        End If

        Call Console.WriteLine($"model: {modelFile}")

        If Not modelFile.FileExists(True) Then
            Call Console.Error.WriteLine($"model file not found: {modelFile}")
            Return 2
        End If

        ' ---------------------------------------------------------------
        ' 1. 加载GCMarkup模型并转换为计算模型
        ' ---------------------------------------------------------------
        Dim model As VirtualCell

        Try
            model = LoadXml(Of VirtualCell)(modelFile)
        Catch ex As Exception
            Call Console.Error.WriteLine($"unable to load the virtual cell model: {ex.Message}")
            Return 3
        End Try

        Call DebugAudit.Mark("load model", modelFile)
        Call check(Not model Is Nothing, "the virtual cell model has been loaded")
        Call check(Not model.genome Is Nothing, "the genome structure exists")

        Dim annotated As Integer = model.genome.proteins _
            .SafeQuery _
            .Count(Function(p) Not p.goTerms.IsNullOrEmpty)

        Call DebugAudit.Mark("protein GO annotation", $"{annotated}/{model.genome.proteins.TryCount} proteins have GO terms")
        Call check(annotated > 0, "the model contains protein GO annotations")

        Dim cell As CellularModule = model.CreateModel()
        Dim withGo As Integer = cell.Phenotype.proteins _
            .SafeQuery _
            .Count(Function(p) Not p.goTerms.IsNullOrEmpty)

        Call DebugAudit.Mark("create cellular module", $"{cell.Genotype.centralDogmas.Length} genes, {withGo} proteins with GO terms")
        Call check(withGo > 0, "the GO annotations are carried into the cellular module")

        ' ---------------------------------------------------------------
        ' 2. 功能组件表(内嵌CSV)自检
        ' ---------------------------------------------------------------
        Dim map As GoComponentMap = GoComponentMap.Default

        Call DebugAudit.Mark("GO component map", $"{map.components.Count} components")
        Call check(map.components.Count = 118, $"the component map contains {map.components.Count} components")
        Call check(map.Validate(FunctionalFactors.RNAPolymerase, FunctionalFactors.GO_RNAPolymerase),
                               $"anchor {FunctionalFactors.GO_RNAPolymerase} is annotated in {FunctionalFactors.RNAPolymerase}")
        Call check(map.Validate(FunctionalFactors.RibosomalLarge, FunctionalFactors.GO_RibosomalLarge),
                               $"anchor {FunctionalFactors.GO_RibosomalLarge} is annotated in {FunctionalFactors.RibosomalLarge}")
        Call check(map.Validate(FunctionalFactors.RibosomalSmall, FunctionalFactors.GO_RibosomalSmall),
                               $"anchor {FunctionalFactors.GO_RibosomalSmall} is annotated in {FunctionalFactors.RibosomalSmall}")
        Call check(map.Validate(FunctionalFactors.ElongationFactor, FunctionalFactors.GO_ElongationFactor),
                               $"anchor {FunctionalFactors.GO_ElongationFactor} is annotated in {FunctionalFactors.ElongationFactor}")
        Call check(map.Validate(FunctionalFactors.ReleaseFactor, FunctionalFactors.GO_ReleaseFactor),
                               $"anchor {FunctionalFactors.GO_ReleaseFactor} is annotated in {FunctionalFactors.ReleaseFactor}")

        ' ---------------------------------------------------------------
        ' 3. 构建计算引擎(展开动力学方程)
        ' ---------------------------------------------------------------
        Dim allCompounds As String() = cell.Phenotype.fluxes _
            .Select(Function(r) r.AllCompounds) _
            .IteratesALL _
            .Distinct _
            .ToArray
        Dim define As Definition = DbContextMapping.BioCyc(allCompounds)
        Dim initialStatus As Dictionary(Of String, Double) = allCompounds _
            .ToDictionary(Function(id) id, Function(id) 100.0)
        ' Reset()需要按照细胞区室来查找初始状态，所以每一个区室都需要提供一个上下文对象
        Dim compartments As String() = cell _
            .GetCompartments _
            .JoinIterates({define.CultureMedium}) _
            .Where(Function(id) Not id.StringEmpty(, True)) _
            .Distinct _
            .ToArray

        define.context = compartments _
            .Select(Function(compart)
                        Return New CellContext With {
                            .name = compart,
                            .status = initialStatus
                        }
                    End Function) _
            .ToArray

        Dim loader As Loader = Nothing
        Dim engine As DynamicsEngine = New DynamicsEngine(define,
                                                          New FluxBaseline With {.boost = 1},
                                                          {cell.CellularEnvironmentName},
                                                          iterations:=0,
                                                          showProgress:=False,
                                                          n_threads:=1,
                                                          debug:=True) _
            .LoadModel(cell, getLoader:=loader)
        Dim vessel As Vessel = engine.getCore
        Dim massTable As MassTable = loader.massTable

        Call DebugAudit.Mark("build dynamics network", $"{vessel.Channels.Length} channels, {massTable.GetRole(MassRoles.protein).Count} protein factors")

        ' ---------------------------------------------------------------
        ' 4. GO功能蛋白解析结果
        ' ---------------------------------------------------------------
        Dim rnap As String() = loader.factors.RNAPolymerase
        Dim large As String() = loader.factors.RibosomalLarge
        Dim small As String() = loader.factors.RibosomalSmall

        Call DebugAudit.Capture(name:="RNAPolymerase", val:=rnap.JoinBy(", "))
        Call DebugAudit.Capture(name:="RibosomalLarge", val:=large.JoinBy(", "))
        Call DebugAudit.Capture(name:="RibosomalSmall", val:=small.JoinBy(", "))

        Call check(rnap.Length > 0, $"RNA polymerase resolved by {FunctionalFactors.GO_RNAPolymerase}: {rnap.Length} protein(s)")
        Call check(large.Length > 0, $"large ribosomal subunit proteins resolved: {large.Length}")
        Call check(small.Length > 0, $"small ribosomal subunit proteins resolved: {small.Length}")

        ' ---------------------------------------------------------------
        ' 5. 硬编码功能蛋白的生物学修正
        ' ---------------------------------------------------------------
        Call check(compartments.All(Function(compart) Not massTable.Exists("DNAp", compart)),
                   "`DNAp` does not exist in any compartment")
        Call check(massTable.Exists("RNAp", cell.CellularEnvironmentName),
                   "the RNA polymerase status factor `RNAp` exists")
        Call check(massTable.Exists(RibosomeAssembly.Ribosomal50s, cell.CellularEnvironmentName),
                   "the 50S ribosomal subunit exists")
        Call check(massTable.Exists(RibosomeAssembly.Ribosomal30s, cell.CellularEnvironmentName),
                   "the 30S ribosomal subunit exists")

        Dim rnapView As Factor = massTable.GetVariable($"RNAp@{cell.CellularEnvironmentName}")

        Call check(rnapView IsNot Nothing AndAlso rnapView.Value > 0,
                              $"the RNA polymerase status factor is not a zero proxy: {If(rnapView Is Nothing, "Nothing", rnapView.Value.ToString("G4"))}")

        ' ---------------------------------------------------------------
        ' 6. 通道结构检查
        ' ---------------------------------------------------------------
        Dim channels As Channel() = vessel.Channels
        Dim broken As Channel() = channels.Where(Function(c) c.isBroken).ToArray

        Call check(broken.Length = 0,
                              $"all {channels.Length} channels are well-formed: {broken.Take(10).Select(Function(c) c.ID).JoinBy("; ")}")

        Dim missing As String() = channels _
            .Select(Function(c) c.GetReactants().JoinIterates(c.GetProducts())) _
            .IteratesALL _
            .Select(Function(v) v.mass.ID) _
            .Distinct _
            .Where(Function(id) massTable.GetVariable(id) Is Nothing) _
            .ToArray

        Call check(missing.Length = 0, $"no broken mass reference in channels: {missing.Take(10).JoinBy(", ")}")

        Dim initiation As Channel() = channels.Where(Function(c) c.ID.StartsWith("[initiation]")).ToArray

        Call check(initiation.Length > 0, "the transcription initiation channels exist")
        Call check(initiation.All(Function(c) c.GetReactants().Count = 2),
                              "transcription initiation is RNAP + DNA (the DNA polymerase reactant has been removed)")
        Call check(Not initiation.Any(Function(c) HasMass(c.GetReactants(), "DNAp")),
                              "no transcription initiation channel consumes the `DNAp` factor")

        Dim elongation As Channel = channels.FirstOrDefault(Function(c) c.ID.StartsWith("[peptide_elongation]"))

        Call check(elongation IsNot Nothing, "the peptide elongation channel exists")
        Call check(HasMass(elongation.GetReactants(), define.GTP), "peptide elongation consumes GTP")
        Call check(HasMass(elongation.GetProducts(), define.GDP), "peptide elongation releases GDP")
        Call check(HasMass(elongation.GetProducts(), define.PI), "peptide elongation releases Pi")

        Dim recycle As Channel = channels.FirstOrDefault(Function(c) c.ID.StartsWith("[ribosomal_recycle]"))

        Call check(recycle IsNot Nothing, "the ribosomal recycle channel exists")
        Call check(HasMass(recycle.GetReactants(), define.GTP), "ribosomal recycle consumes GTP")
        Call check(HasMass(recycle.GetProducts(), define.GDP), "ribosomal recycle releases GDP")

        Dim charging As Channel = channels.FirstOrDefault(Function(c) c.ID.Contains("[tRNA-Charge]"))

        Call check(charging IsNot Nothing, "the tRNA charging channel exists")
        Call check(HasMass(charging.GetProducts(), define.AMP), "tRNA charging releases AMP")
        Call check(HasMass(charging.GetProducts(), define.PPI), "tRNA charging releases PPi")
        Call check(Not HasMass(charging.GetProducts(), define.ADP), "tRNA charging no longer releases ADP")

        ' ---------------------------------------------------------------
        ' 7. 通用化合物的反应不再被丢弃
        ' ---------------------------------------------------------------
        Dim generics As Dictionary(Of String, GeneralCompound) = define.GenericCompounds
        Dim genericReactions As Integer = cell.Phenotype.fluxes _
            .Count(Function(r) r.AllCompounds.Any(Function(id) generics.ContainsKey(id)))
        Dim metabolism As String() = loader.GetFluxIndex()(NameOf(MetabolismNetworkLoader))
        Dim transporter As String() = loader.GetFluxIndex()(MetabolismNetworkLoader.MembraneTransporter)

        Call DebugAudit.Mark("metabolism network", $"{metabolism.Length} reactions, {transporter.Length} transports")

        Call check(genericReactions > 0, $"the model contains {genericReactions} reactions with generic compounds")
        Call check(metabolism.Length + transporter.Length >= cell.Phenotype.fluxes.Length,
                              $"every metabolic reaction produced a channel: {metabolism.Length + transporter.Length}/{cell.Phenotype.fluxes.Length}")

        ' ---------------------------------------------------------------
        ' 8. 数值稳定性
        ' ---------------------------------------------------------------
        Dim solver = vessel.ContainerIterator(maxTime:=100, resolution:=20)

        For i As Integer = 0 To 19
            Call solver.Tick()

            For Each factor As Factor In vessel.MassEnvironment
                If factor.Value < 0 Then
                    Call factor.reset(0)
                End If
            Next
        Next

        Dim invalid As Factor() = vessel.MassEnvironment _
            .Where(Function(f) Double.IsNaN(f.Value) OrElse Double.IsInfinity(f.Value)) _
            .ToArray

        Call check(invalid.Length = 0,
                   $"{vessel.MassEnvironment.Length} mass factors are finite after 20 iterations: {invalid.Take(10).Select(Function(f) f.ID).JoinBy(", ")}")

        ' ---------------------------------------------------------------
        ' 9. 输出审计报告
        ' ---------------------------------------------------------------
        Call Console.WriteLine()
        Call Console.WriteLine(DebugAudit.Dump())

        Dim report As String = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bootstrap_go_audit.json")

        Call DebugAudit.SaveReport(report)
        Call Console.WriteLine($"audit report: {report}")

        Return If(failures = 0, 0, 1)
    End Function

    ''' <summary>
    ''' 从程序目录开始向上查找内置的示例模型文件
    ''' </summary>
    Private Function findModel(baseDir As String) As String
        Dim relative As String = "IO/BioCycCompiler/test/output/ecoli_virtualcell.xml"
        Dim dir As New DirectoryInfo(baseDir)

        For i As Integer = 0 To 8
            If dir Is Nothing Then
                Exit For
            End If

            Dim candidate As String = Path.Combine(dir.FullName, relative)

            If candidate.FileExists(True) Then
                Return candidate
            End If

            dir = dir.Parent
        Next

        Return Path.Combine(baseDir, relative)
    End Function

    Private Function HasMass(vars As IEnumerable(Of Variable), template_id As String) As Boolean
        If template_id.StringEmpty(, True) Then
            Return False
        End If

        Return vars.Any(Function(v) v.mass.template_id.TextEquals(template_id))
    End Function

End Module
