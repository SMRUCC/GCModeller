Imports System.IO
Imports SMRUCC.genomics.Analysis.CataPro.Data
Imports SMRUCC.genomics.Analysis.HTS.DataFrame
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace Features

    ''' <summary>
    ''' Concatenates a 1024-dimensional enzyme embedding, a 768-dimensional substrate embedding, and 167 MACCS fingerprint bits to produce the 1959-dimensional CataPro input vector.
    ''' </summary>
    Public Class FeatureBuilder

        ''' <summary>
        ''' The fixed total number of CataPro input features (1024 + 768 + 167).
        ''' </summary>
        Public Const Dimension As Integer = 1959

        ''' <summary>
        ''' The enzyme sequence feature provider (1024 dimensions).
        ''' </summary>
        Private ReadOnly enzyme As IFeatureProvider(Of String)
        ''' <summary>
        ''' The substrate molecule feature provider (768 dimensions).
        ''' </summary>
        Private ReadOnly substrate As IFeatureProvider(Of String)

        ''' <summary>
        ''' Initializes a new feature builder from the enzyme and substrate feature providers.
        ''' </summary>
        ''' <param name="enzymeProvider">The enzyme feature provider, which must produce 1024 dimensions.</param>
        ''' <param name="substrateProvider">The substrate feature provider, which must produce 768 dimensions.</param>
        ''' <exception cref="ArgumentException">Thrown when either provider is missing or produces an unexpected dimension.</exception>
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

        ''' <summary>
        ''' Builds the 1959-dimensional feature matrix for the specified samples.
        ''' </summary>
        ''' <param name="samples">The CataPro samples whose sequences and SMILES strings are encoded.</param>
        ''' <returns>A two-dimensional feature matrix with one row per sample and 1959 columns.</returns>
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

        ''' <summary>
        ''' Streams the computed features into a binary feature cache file; each row corresponds to one sample and always contains 1959 columns.
        ''' </summary>
        ''' <param name="path">Destination path of the feature cache file.</param>
        ''' <param name="samples">The CataPro samples whose features are written.</param>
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

        ''' <summary>
        ''' Reads a feature row from an opened feature cache by its zero-based row index.
        ''' </summary>
        ''' <param name="reader">The feature cache reader returned by <see cref="OpenCache"/>.</param>
        ''' <param name="index">Zero-based index of the sample row to read.</param>
        ''' <returns>The 1959-dimensional feature vector for the requested row.</returns>
        Public Shared Function ReadRow(reader As HTSMatrixReader, index As Integer) As Double()
            Return reader.GetRow(index)
        End Function

        ''' <summary>
        ''' Opens an existing binary feature cache file for reading.
        ''' </summary>
        ''' <param name="path">Path to the feature cache file.</param>
        ''' <returns>An open <see cref="HTSMatrixReader"/> for the cache file.</returns>
        ''' <exception cref="FileNotFoundException">Thrown when <paramref name="path"/> does not exist.</exception>
        Public Shared Function OpenCache(path As String) As HTSMatrixReader
            If Not File.Exists(path) Then
                Throw New FileNotFoundException("特征缓存不存在：" & path, path)
            End If

            Return BinaryMatrix.Open(path)
        End Function

        ''' <summary>
        ''' Copies a slice of columns from a source matrix row into a target matrix row.
        ''' </summary>
        ''' <param name="source">The source feature matrix.</param>
        ''' <param name="sourceRow">Row index in the source matrix.</param>
        ''' <param name="sourceColumns">Starting column offset in the source row.</param>
        ''' <param name="target">The destination feature matrix.</param>
        ''' <param name="targetRow">Row index in the destination matrix.</param>
        ''' <param name="targetOffset">Starting column offset in the destination row.</param>
        ''' <param name="count">Number of values to copy.</param>
        Private Shared Sub copyRow(source As Double(,), sourceRow As Integer, sourceColumns As Integer,
                                   target As Double(,), targetRow As Integer, targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetRow, targetOffset + j) = source(sourceRow, j)
            Next
        End Sub

        ''' <summary>
        ''' Copies a slice of columns from a source matrix row into a target vector.
        ''' </summary>
        ''' <param name="source">The source feature matrix.</param>
        ''' <param name="sourceRow">Row index in the source matrix.</param>
        ''' <param name="sourceColumns">Starting column offset in the source row.</param>
        ''' <param name="target">The destination feature vector.</param>
        ''' <param name="targetOffset">Starting offset in the destination vector.</param>
        ''' <param name="count">Number of values to copy.</param>
        Private Shared Sub copyRow(source As Double(,), sourceRow As Integer, sourceColumns As Integer,
                                   target As Double(), targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetOffset + j) = source(sourceRow, j)
            Next
        End Sub

        ''' <summary>
        ''' Copies values from a source vector into a slice of columns in a target matrix row.
        ''' </summary>
        ''' <param name="source">The source feature vector.</param>
        ''' <param name="target">The destination feature matrix.</param>
        ''' <param name="targetRow">Row index in the destination matrix.</param>
        ''' <param name="targetOffset">Starting column offset in the destination row.</param>
        ''' <param name="count">Number of values to copy.</param>
        Private Shared Sub copyRow(source As Double(), target As Double(,),
                                   targetRow As Integer, targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetRow, targetOffset + j) = source(j)
            Next
        End Sub

        ''' <summary>
        ''' Copies values from a source vector into a target vector.
        ''' </summary>
        ''' <param name="source">The source feature vector.</param>
        ''' <param name="target">The destination feature vector.</param>
        ''' <param name="targetOffset">Starting offset in the destination vector.</param>
        ''' <param name="count">Number of values to copy.</param>
        Private Shared Sub copyRow(source As Double(), target As Double(),
                                   targetOffset As Integer, count As Integer)
            For j As Integer = 0 To count - 1
                target(targetOffset + j) = source(j)
            Next
        End Sub

    End Class

End Namespace
