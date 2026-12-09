Imports System.IO
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.HTS.DataFrame
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace Features

    ''' <summary>拼接 1024 维酶特征 + 768 维底物特征 + 167 位 MACCS，得到 CataPro 的 1959 维输入。</summary>
    Public Class FeatureBuilder

        Public Const Dimension As Integer = 1959

        Private ReadOnly enzyme As IFeatureProvider(Of String)
        Private ReadOnly substrate As IFeatureProvider(Of String)

        Public Sub New(enzymeProvider As IFeatureProvider(Of String), substrateProvider As IFeatureProvider(Of String))
            If enzymeProvider Is Nothing OrElse enzymeProvider.Dimension <> 1024 Then
                Throw New ArgumentException("酶特征提供器必须输出 1024 维")
            End If
            If substrateProvider Is Nothing OrElse substrateProvider.Dimension <> 768 Then
                Throw New ArgumentException("底物特征提供器必须输出 768 维")
            End If

            enzyme = enzymeProvider
            substrate = substrateProvider
        End Sub

        Public Function Build(samples As IEnumerable(Of CataProSample)) As Double(,)
            Dim list As List(Of CataProSample) = samples.ToList()
            Dim result(list.Count - 1, Dimension - 1) As Double
            Dim protein As Double(,) = enzyme.EncodeBatch(list.Select(Function(s) s.Sequence))
            Dim molecule As Double(,) = substrate.EncodeBatch(list.Select(Function(s) s.Smiles))

            For i As Integer = 0 To list.Count - 1
                Call copyRow(protein, i, 0, result, i, 0, 1024)
                Call copyRow(molecule, i, 768, result, i, 1024, 768)
                Call copyRow(MaccsFingerprint.Compute(list(i).Smiles), result, i, 1792, 167)
            Next

            Return result
        End Function

        ''' <summary>流式写出特征缓存；每行一个样本，列数固定为 1959。</summary>
        Public Sub WriteCache(path As String, samples As IEnumerable(Of CataProSample))
            Dim list As List(Of CataProSample) = samples.ToList()
            Dim protein As Double(,) = enzyme.EncodeBatch(list.Select(Function(s) s.Sequence))
            Dim molecule As Double(,) = substrate.EncodeBatch(list.Select(Function(s) s.Smiles))
            Dim ids As String() = Enumerable.Range(0, Dimension).Select(Function(i) "f" & i).ToArray()

            Using writer = HTSMatrixWriter.CreateFile(path, ids)
                For i As Integer = 0 To list.Count - 1
                    Dim row As Double() = New Double(Dimension - 1) {}

                    Call copyRow(protein, i, 1024, row, 0, 1024)
                    Call copyRow(molecule, i, 768, row, 1024, 768)
                    Call copyRow(MaccsFingerprint.Compute(list(i).Smiles), row, 1792, 167)

                    Call writer.WriteRow(list(i).SampleId, row)
                Next

                Call writer.Complete()
            End Using
        End Sub

        ''' <summary>从缓存中按行号读取特征。</summary>
        Public Shared Function ReadRow(reader As HTSMatrixReader, index As Integer) As Double()
            Return reader.GetRow(index)
        End Function

        ''' <summary>打开特征缓存。</summary>
        Public Shared Function OpenCache(path As String) As HTSMatrixReader
            If Not File.Exists(path) Then
                Throw New FileNotFoundException("特征缓存不存在：" & path, path)
            End If

            Return BinaryMatrix.Open(path)
        End Function

        Private Shared Sub copyRow(source As Double(,), sourceRow As Integer, sourceColumns As Integer,
                                   target As Double(,), targetRow As Integer, targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetRow, targetOffset + j) = source(sourceRow, j)
            Next
        End Sub

        Private Shared Sub copyRow(source As Double(,), sourceRow As Integer, sourceColumns As Integer,
                                   target As Double(), targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetOffset + j) = source(sourceRow, j)
            Next
        End Sub

        Private Shared Sub copyRow(source As Double(), target As Double(,),
                                   targetRow As Integer, targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetRow, targetOffset + j) = source(j)
            Next
        End Sub

        Private Shared Sub copyRow(source As Double(), target As Double(),
                                   targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetOffset + j) = source(j)
            Next
        End Sub

    End Class

End Namespace
