Imports ProteinKcat = SMRUCC.genomics.Model.MotifGraph.ProteinStructure.Kcat
Imports Microsoft.VisualBasic.MachineLearning.Features

Namespace Features

    ''' <summary>
    ''' A local fallback for the ProtT5 encoder that uses the existing <c>ProteinGridEncoder</c> as a substitute.
    ''' </summary>
    ''' <remarks>
    ''' The feature vector of a protein sequence graph with shape 32x32x2 is averaged across channels and compressed into 1024 dimensions.
    ''' These features are not semantic ProtT5 embeddings; they only preserve the same input dimensions as the Python implementation.
    ''' </remarks>
    Public Class ProteinGridEnzymeProvider : Implements IFeatureProvider(Of String)

        ''' <summary>
        ''' The underlying ProteinGrid encoder that produces raw sequence graph features.
        ''' </summary>
        Private ReadOnly encoder As ProteinKcat.ProteinGridEncoder
        ''' <summary>
        ''' The raw feature dimension produced by the ProteinGrid encoder before channel averaging.
        ''' </summary>
        Private ReadOnly sourceDimension As Integer

        ''' <summary>
        ''' Initializes a new ProteinGrid-based enzyme feature provider with the specified grid size.
        ''' </summary>
        ''' <param name="gridSize">Size of the square protein grid; defaults to 32.</param>
        ''' <exception cref="ArgumentException">Thrown when the encoder output dimension cannot be compressed to 1024 dimensions.</exception>
        Public Sub New(Optional gridSize As Integer = 32)
            encoder = New ProteinKcat.ProteinGridEncoder(New ProteinKcat.ProteinMatrixOptions With {
                .GridSize = gridSize
            })
            sourceDimension = encoder.GridSize * encoder.GridSize * encoder.ChannelCount

            If sourceDimension Mod Dimension <> 0 Then
                Throw New ArgumentException($"ProteinGridEncoder 输出 {sourceDimension} 维，无法压缩为 {Dimension} 维")
            End If
        End Sub

        ''' <summary>
        ''' Gets the output feature dimension (1024).
        ''' </summary>
        Public ReadOnly Property Dimension As Integer Implements IFeatureProvider(Of String).Dimension
            Get
                Return 1024
            End Get
        End Property

        ''' <summary>
        ''' Encodes a batch of protein sequences into a matrix of 1024-dimensional ProteinGrid features by averaging groups of channels.
        ''' </summary>
        ''' <param name="values">The protein sequences to encode.</param>
        ''' <returns>A two-dimensional matrix with one row per input sequence and 1024 columns.</returns>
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

        ''' <summary>
        ''' Encodes a single protein sequence into a 1024-dimensional feature vector.
        ''' </summary>
        ''' <param name="value">The protein amino acid sequence to encode.</param>
        ''' <returns>The 1024-dimensional feature vector.</returns>
        Public Function Encode(value As String) As Double() Implements IFeatureProvider(Of String).Encode
            Return FeatureMatrix.firstRow(EncodeBatch({value}))
        End Function

    End Class

End Namespace
