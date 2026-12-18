Imports System.Collections.Generic

Namespace Workflow

    ''' <summary>One receptor-ligand contact detected from a docking pose.</summary>
    Public Class DockingContact
        Public Property LigandAtom As String
        Public Property LigandElement As String
        Public Property Chain As String
        Public Property ResName As String
        Public Property ResSeq As Integer
        Public Property ProteinAtom As String
        Public Property Distance As Double
        Public Property InteractionType As String
    End Class

    ''' <summary>All metadata and generated artifact paths of one structure/docking/report run.</summary>
    Public Class DockingReportContext
        Public Property Title As String = "Structure Prediction and Molecular Docking Report"
        Public Property StructureMode As String = "cartoon"
        Public Property ProteinName As String = "optimized"
        Public Property SubstrateName As String = ""
        Public Property SubstrateSmiles As String = ""
        Public Property Mutations As String = ""
        Public Property LogKcat As Double = Double.NaN
        Public Property LogKm As Double = Double.NaN
        Public Property LogActivity As Double = Double.NaN

        Public Property SequenceLength As Integer
        Public Property ProteinAtoms As Integer
        Public Property StructureEnergy As Double
        Public Property FoldingSeconds As Double
        Public Property FoldingIterations As Integer
        Public Property FoldingSeed As Integer

        Public Property ReceptorPdb As String
        Public Property LigandPdb As String
        Public Property PosePdb As String
        Public Property ComplexPdb As String
        Public Property DockingJson As String
        Public Property PosesCsv As String
        Public Property ContactsCsv As String
        Public Property ManifestJson As String

        Public Property DockingExhaustiveness As Integer
        Public Property DockingSteps As Integer
        Public Property DockingModes As Integer
        Public Property DockingSeed As Integer
        Public Property BoxHalf As Double
        Public Property BoxCenter As String = "auto"
        Public Property BoxSize As Double = 12.0
        Public Property Mmgbsa As Boolean
        Public Property Nwat As Integer
        Public Property TopVinaScore As Double = Double.NaN
        Public Property TopDeltaG As Double = Double.NaN
        Public Property PoseCount As Integer

        Public Property ProteinFigure As String
        Public Property Ligand2dFigure As String
        Public Property Ligand3dFigure As String
        Public Property ComplexFigure As String
        Public Property PocketFigure As String
        Public Property ScoreFigure As String
        Public Property InteractionFigure As String

        Public Property PoseRows As String()()
        Public Property ContactRows As String()()
        Public Property Warnings As New List(Of String)

        Public Function FigureList() As IEnumerable(Of Tuple(Of String, String, String))
            Dim items As New List(Of Tuple(Of String, String, String))
            Call addFigure(items, ProteinFigure, "图 1 优化后蛋白结构的三维卡通（cartoon）结构图")
            Call addFigure(items, Ligand2dFigure, "图 2 底物分子的 2D 结构式")
            Call addFigure(items, Ligand3dFigure, "图 3 底物分子的 3D 构象示意图")
            Call addFigure(items, ComplexFigure, "图 4 受体-配体对接复合物三维卡通（cartoon）结构总览")
            Call addFigure(items, PocketFigure, "图 5 结合口袋局部三维卡通（cartoon）结构放大图")
            Call addFigure(items, ScoreFigure, "图 6 对接构象打分分布")
            Call addFigure(items, InteractionFigure, "图 7 配体-残基接触示意图")
            Return items
        End Function

        Private Shared Sub addFigure(items As List(Of Tuple(Of String, String, String)), path As String, caption As String)
            If Not String.IsNullOrWhiteSpace(path) Then Call items.Add(New Tuple(Of String, String, String)(path, caption, path))
        End Sub

    End Class

End Namespace
