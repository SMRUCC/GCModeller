Imports System.IO
Imports Microsoft.VisualBasic.Data.Framework.Extensions

Namespace Data

    ''' <summary>
    ''' The prediction target of CataPro.
    ''' </summary>
    Public Enum CataProTarget
        ''' <summary>
        ''' Turnover number (kcat).
        ''' </summary>
        Kcat
        ''' <summary>
        ''' Michaelis constant (Km).
        ''' </summary>
        Km
        ''' <summary>
        ''' Catalytic efficiency (kcat/Km).
        ''' </summary>
        Activity
    End Enum

    ''' <summary>
    ''' A loaded CataPro dataset with rows filtered to valid values and labels aligned to the selected target.
    ''' </summary>
    Public Class CataProDataset

        ''' <summary>
        ''' The retained data samples in input order.
        ''' </summary>
        Public Property Samples As New List(Of CataProSample)

        ''' <summary>
        ''' Log10-transformed target labels aligned with <see cref="Samples"/>.
        ''' </summary>
        Public Property Labels As Double()

        ''' <summary>
        ''' Cross-validation fold indices aligned with <see cref="Samples"/>.
        ''' </summary>
        Public Property Folds As Integer()

        ''' <summary>
        ''' The prediction target used to derive <see cref="Labels"/>.
        ''' </summary>
        Public Property Target As CataProTarget

        ''' <summary>
        ''' Gets the number of retained samples.
        ''' </summary>
        Public ReadOnly Property Count As Integer
            Get
                Return Samples.Count
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Loads CataPro training tables by <c>LoadCsv</c> reflection and generates log10 labels according to the Python implementation semantics.
    ''' </summary>
    Public Module DatasetLoader

        ''' <summary>
        ''' Loads a CataPro dataset from a CSV file, skipping rows without a valid sequence, SMILES string, or target label.
        ''' </summary>
        ''' <param name="path">Path to the CSV file containing CataPro sample records.</param>
        ''' <param name="target">The kinetic parameter target used to compute log10 labels.</param>
        ''' <param name="maxSamples">Maximum number of samples to retain; values less than or equal to zero mean no limit.</param>
        ''' <param name="onlyFolds">Optional collection of fold indices to retain; Nothing means all folds.</param>
        ''' <returns>A <see cref="CataProDataset"/> containing the retained samples, aligned log10 labels, and fold indices.</returns>
        ''' <exception cref="FileNotFoundException">Thrown when <paramref name="path"/> does not exist.</exception>
        Public Function Load(path As String, target As CataProTarget,
                             Optional maxSamples As Integer = -1,
                             Optional onlyFolds As IEnumerable(Of Integer) = Nothing) As CataProDataset
            If Not File.Exists(path) Then
                Throw New FileNotFoundException("CataPro 数据集不存在：" & path, path)
            End If

            Dim selected As HashSet(Of Integer) = Nothing

            If onlyFolds IsNot Nothing Then
                selected = New HashSet(Of Integer)(onlyFolds)
            End If

            Dim rows As List(Of CataProSample) = path.LoadCsv(Of CataProSample)(explicit:=True, mute:=True)
            Dim samples As New List(Of CataProSample)
            Dim labels As New List(Of Double)
            Dim folds As New List(Of Integer)
            Dim perFold As Integer = maxSamples

            If selected IsNot Nothing AndAlso selected.Count > 0 AndAlso maxSamples > 0 Then
                perFold = System.Math.Max(1, maxSamples \ selected.Count)
            End If

            Dim foldCounts As New Dictionary(Of Integer, Integer)

            For Each row As CataProSample In rows
                If row Is Nothing OrElse String.IsNullOrWhiteSpace(row.Sequence) OrElse
                   String.IsNullOrWhiteSpace(row.Smiles) Then
                    Continue For
                End If

                If selected IsNot Nothing AndAlso Not selected.Contains(row.FoldIndex) Then
                    Continue For
                End If

                Dim value As Double

                Select Case target
                    Case CataProTarget.Kcat
                        value = row.LogKcat
                    Case CataProTarget.Km
                        value = row.LogKm
                    Case Else
                        value = row.LogActivity
                End Select

                If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then
                    Continue For
                End If

                samples.Add(row)
                labels.Add(value)
                folds.Add(row.FoldIndex)

                Dim count As Integer = 0
                Call foldCounts.TryGetValue(row.FoldIndex, count)
                foldCounts(row.FoldIndex) = count + 1

                If perFold > 0 AndAlso count + 1 >= perFold Then
                    Continue For
                End If

                If maxSamples > 0 AndAlso samples.Count >= maxSamples Then
                    Exit For
                End If
            Next

            Return New CataProDataset With {
                .Samples = samples,
                .Labels = labels.ToArray(),
                .Folds = folds.ToArray(),
                .Target = target
            }
        End Function

    End Module

End Namespace
