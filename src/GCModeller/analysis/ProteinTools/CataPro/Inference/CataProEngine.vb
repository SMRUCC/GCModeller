Imports System.IO
Imports System.Text
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.CataPro.Models
Imports Microsoft.VisualBasic.Math.LinearAlgebra.Matrix
Imports Microsoft.VisualBasic.ComponentModel.DataSourceModel.SchemaMaps

Namespace Inference

    ''' <summary>
    ''' A single prediction result whose column order matches the output of <c>predict.py</c> in the Python implementation.
    ''' </summary>
    Public Class PredictionRow

        ''' <summary>
        ''' Identifier of the sample (<c>UniProtID_EnzymeType</c>).
        ''' </summary>
        <Column("fasta_id")> Public Property FastaId As String
        ''' <summary>
        ''' Substrate SMILES string of the sample.
        ''' </summary>
        <Column("smiles")> Public Property Smiles As String
        ''' <summary>
        ''' Predicted log10 kcat value in s^-1.
        ''' </summary>
        <Column("pred_log10[kcat(s^-1)]")> Public Property LogKcat As Double
        ''' <summary>
        ''' Predicted log10 Km value in mM.
        ''' </summary>
        <Column("pred_log10[Km(mM)]")> Public Property LogKm As Double
        ''' <summary>
        ''' Predicted log10 catalytic efficiency (kcat/Km) value in s^-1 mM^-1.
        ''' </summary>
        <Column("pred_log10[kcat/Km(s^-1mM^-1)]")> Public Property LogActivity As Double

    End Class

    ''' <summary>
    ''' Loads the ten-fold CataPro models and performs ensemble prediction for new samples.
    ''' </summary>
    Public Class CataProEngine

        ''' <summary>
        ''' The root directory containing the per-fold model folders.
        ''' </summary>
        Private ReadOnly modelRoot As String
        ''' <summary>
        ''' The sorted fold indices available for ensemble prediction.
        ''' </summary>
        Private ReadOnly foldIds As Integer()

        ''' <summary>
        ''' Initializes a new inference engine from a model root directory containing per-fold model folders.
        ''' </summary>
        ''' <param name="modelRoot">Root directory containing the <c>activity/fold_*</c> model folders.</param>
        ''' <exception cref="DirectoryNotFoundException">Thrown when <paramref name="modelRoot"/> or its activity directory does not exist.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when no valid fold directories are found.</exception>
        Public Sub New(modelRoot As String)
            If Not Directory.Exists(modelRoot) Then
                Throw New DirectoryNotFoundException("模型目录不存在：" & modelRoot)
            End If

            Me.modelRoot = modelRoot
            foldIds = discoverFolds(Path.Combine(modelRoot, "activity"))
        End Sub

        ''' <summary>
        ''' Gets a copy of the sorted fold indices used by the ensemble.
        ''' </summary>
        Public ReadOnly Property Folds As Integer()
            Get
                Return DirectCast(foldIds.Clone(), Integer())
            End Get
        End Property

        ''' <summary>
        ''' Predicts the kinetic parameters of the given samples by averaging the predictions of all loaded folds.
        ''' </summary>
        ''' <param name="samples">The samples corresponding to the rows of <paramref name="features"/>.</param>
        ''' <param name="features">A two-dimensional feature matrix with one row per sample.</param>
        ''' <returns>A list of <see cref="PredictionRow"/> results aligned with <paramref name="samples"/>.</returns>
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

        ''' <summary>
        ''' Writes prediction rows to a CSV file with the same header format as the Python <c>predict.py</c> output.
        ''' </summary>
        ''' <param name="path">Destination CSV file path.</param>
        ''' <param name="rows">The prediction rows to write.</param>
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

        ''' <summary>
        ''' Discovers and sorts the numeric fold indices from <c>fold_*</c> subdirectories.
        ''' </summary>
        ''' <param name="activityDir">The activity model directory containing per-fold subdirectories.</param>
        ''' <returns>The sorted array of fold indices.</returns>
        ''' <exception cref="DirectoryNotFoundException">Thrown when <paramref name="activityDir"/> does not exist.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when no fold folders are found.</exception>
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

        ''' <summary>
        ''' Escapes a CSV field by quoting it when it contains a comma or double quote.
        ''' </summary>
        ''' <param name="value">The field value to escape.</param>
        ''' <returns>The CSV-safe representation of <paramref name="value"/>.</returns>
        Private Shared Function escape(value As String) As String
            If String.IsNullOrEmpty(value) Then Return String.Empty

            If value.IndexOf(","c) >= 0 OrElse value.IndexOf(""""c) >= 0 Then
                Return """" & value.Replace("""", """""") & """"
            End If

            Return value
        End Function

    End Class

End Namespace
