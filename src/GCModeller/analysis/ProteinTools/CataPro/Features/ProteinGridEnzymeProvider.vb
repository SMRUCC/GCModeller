Imports ProteinKcat = SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace Features

    ''' <summary>
    ''' 用现有的 ProteinGridEncoder 作为 ProtT5 的本地替代：
    ''' 32×32×2 的序列图编码按通道求平均，压缩成 1024 维。
    ''' </summary>
    ''' <remarks>该特征不是 ProtT5 语义嵌入，仅保持与 Python 版相同的输入维度。</remarks>
    Public Class ProteinGridEnzymeProvider : Implements IFeatureProvider(Of String)

        Private ReadOnly encoder As ProteinKcat.ProteinGridEncoder
        Private ReadOnly sourceDimension As Integer

        Public Sub New(Optional gridSize As Integer = 32)
            encoder = New ProteinKcat.ProteinGridEncoder(New ProteinKcat.ProteinMatrixOptions With {
                .GridSize = gridSize
            })
            sourceDimension = encoder.GridSize * encoder.GridSize * encoder.ChannelCount

            If sourceDimension Mod Dimension <> 0 Then
                Throw New ArgumentException($"ProteinGridEncoder 输出 {sourceDimension} 维，无法压缩为 {Dimension} 维")
            End If
        End Sub

        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 1024
            End Get
        End Property

        Public Function EncodeBatch(values As IEnumerable(Of String)) As Double(,) Implements IFeatureProvider(Of String).EncodeBatch
            Dim list As List(Of String) = values.ToList()
            Dim result(list.Count - 1, Dimension - 1) As Double
            Dim fold As Integer = sourceDimension \ Dimension

            For i As Integer = 0 To list.Count - 1
                Dim raw As Double() = encoder.Encode(list(i))

                For j As Integer = 0 To Dimension - 1
                    Dim sum As Double = 0

                    For k As Integer = 0 To fold - 1
                        sum += raw(j * fold + k)
                    Next

                    result(i, j) = sum / fold
                Next
            Next

            Return result
        End Function

        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

    End Class

End Namespace
