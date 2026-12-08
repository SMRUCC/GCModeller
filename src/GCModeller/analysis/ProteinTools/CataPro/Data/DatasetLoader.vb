Imports System.IO
Imports Microsoft.VisualBasic.Data.Framework.Extensions

Namespace Data

    ''' <summary>CataPro 的三个预测目标。</summary>
    Public Enum CataProTarget
        Kcat
        Km
        Activity
    End Enum

    ''' <summary>已加载并对齐标签的原始数据集。</summary>
    Public Class CataProDataset

        Public Property Samples As New List(Of CataProSample)
        Public Property Labels As Double()
        Public Property Folds As Integer()
        Public Property Target As CataProTarget

        Public ReadOnly Property Count As Integer
            Get
                Return Samples.Count
            End Get
        End Property

    End Class

    ''' <summary>用 LoadCsv 反射加载 CataPro 的训练表格，并按 Python 版语义生成 log10 标签。</summary>
    Public Module DatasetLoader

        ''' <summary>
        ''' 从 CSV 读取数据。
        ''' </summary>
        ''' <param name="path">CSV 路径。</param>
        ''' <param name="target">预测目标。</param>
        ''' <param name="maxSamples">最多保留的样本数；小于等于 0 表示不限制。</param>
        ''' <param name="onlyFolds">只保留这些折；Nothing 表示全部。</param>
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
