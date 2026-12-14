Imports System.IO
Imports System.Text
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Models
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Inference

    ''' <summary>一条预测结果，列顺序与 Python 版 predict.py 的输出一致。</summary>
    Public Class PredictionRow

        <Column("fasta_id")> Public Property FastaId As String
        <Column("smiles")> Public Property Smiles As String
        <Column("pred_log10[kcat(s^-1)]")> Public Property LogKcat As Double
        <Column("pred_log10[Km(mM)]")> Public Property LogKm As Double
        <Column("pred_log10[kcat/Km(s^-1mM^-1)]")> Public Property LogActivity As Double

    End Class

    ''' <summary>加载十折模型并对新样本做集成预测。</summary>
    Public Class CataProEngine

        Private ReadOnly modelRoot As String
        Private ReadOnly foldIds As Integer()

        Public Sub New(modelRoot As String)
            If Not Directory.Exists(modelRoot) Then
                Throw New DirectoryNotFoundException("模型目录不存在：" & modelRoot)
            End If

            Me.modelRoot = modelRoot
            foldIds = discoverFolds(Path.Combine(modelRoot, "activity"))
        End Sub

        Public ReadOnly Property Folds As Integer()
            Get
                Return DirectCast(foldIds.Clone(), Integer())
            End Get
        End Property

        Public Function Predict(samples As IList(Of CataProSample), features As Double(,)) As List(Of PredictionRow)
            If samples.Count = 0 Then Return New List(Of PredictionRow)

            Dim matrix As New NumericMatrix(features)
            Dim kcatSum(samples.Count - 1) As Double
            Dim kmSum(samples.Count - 1) As Double
            Dim activitySum(samples.Count - 1) As Double

            For Each fold As Integer In foldIds
                Dim foldDir As String = Path.Combine(modelRoot, "activity", "fold_" & fold)
                Dim kcat As KineticMlp = KineticMlp.Load(Path.Combine(foldDir, "kcat.json"))
                Dim km As KineticMlp = KineticMlp.Load(Path.Combine(foldDir, "km.json"))
                Dim corrector As ActivityCorrectionModel = ActivityCorrectionModel.Load(
                    Path.Combine(foldDir, "activity.json"), kcat, km)

                Dim kcatValues As Double() = kcat.Predict(matrix)
                Dim kmValues As Double() = km.Predict(matrix)
                Dim activityValues As Double() = corrector.Predict(matrix)

                For i As Integer = 0 To samples.Count - 1
                    kcatSum(i) += kcatValues(i)
                    kmSum(i) += kmValues(i)
                    activitySum(i) += activityValues(i)
                Next
            Next

            Dim count As Double = foldIds.Length
            Dim result As New List(Of PredictionRow)

            For i As Integer = 0 To samples.Count - 1
                result.Add(New PredictionRow With {
                    .FastaId = samples(i).SampleId,
                    .Smiles = samples(i).Smiles,
                    .LogKcat = kcatSum(i) / count,
                    .LogKm = kmSum(i) / count,
                    .LogActivity = activitySum(i) / count
                })
            Next

            Return result
        End Function

        Public Shared Sub SavePredictions(path As String, rows As IEnumerable(Of PredictionRow))
            Dim sb As New StringBuilder

            Call sb.AppendLine("fasta_id,smiles,pred_log10[kcat(s^-1)],pred_log10[Km(mM)],pred_log10[kcat/Km(s^-1mM^-1)]")

            For Each row As PredictionRow In rows
                Call sb.Append(escape(row.FastaId)).Append(","c)
                Call sb.Append(escape(row.Smiles)).Append(","c)
                Call sb.Append(row.LogKcat.ToString("G9", Globalization.CultureInfo.InvariantCulture)).Append(","c)
                Call sb.Append(row.LogKm.ToString("G9", Globalization.CultureInfo.InvariantCulture)).Append(","c)
                Call sb.AppendLine(row.LogActivity.ToString("G9", Globalization.CultureInfo.InvariantCulture))
            Next

            Call File.WriteAllText(path, sb.ToString(), New UTF8Encoding(encoderShouldEmitUTF8Identifier:=False))
        End Sub

        Private Shared Function discoverFolds(activityDir As String) As Integer()
            Dim result As New List(Of Integer)

            If Not Directory.Exists(activityDir) Then
                Throw New DirectoryNotFoundException("校正器模型目录不存在：" & activityDir)
            End If

            For Each dir As String In Directory.GetDirectories(activityDir, "fold_*")
                Dim name As String = Path.GetFileName(dir).Substring("fold_".Length)
                Dim fold As Integer

                If Integer.TryParse(name, fold) Then result.Add(fold)
            Next

            result.Sort()

            If result.Count = 0 Then
                Throw New InvalidOperationException("没有找到任何可加载的折模型：" & activityDir)
            End If

            Return result.ToArray()
        End Function

        Private Shared Function escape(value As String) As String
            If String.IsNullOrEmpty(value) Then Return String.Empty

            If value.IndexOf(","c) >= 0 OrElse value.IndexOf(""""c) >= 0 Then
                Return """" & value.Replace("""", """""") & """"
            End If

            Return value
        End Function

    End Class

End Namespace
