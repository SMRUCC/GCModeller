Imports System.IO
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.Compute
Imports Microsoft.VisualBasic.MachineLearning.Transformer

Namespace Models.Official

    ''' <summary>
    ''' The official CataPro kcat/Km prediction head with architecture <c>BN(1024) + BN(768) -> Linear(1959,256) -> BN(256) -> ReLU -> Linear(256,1)</c>.
    ''' </summary>
    Public Class OfficialKineticHead

        ''' <summary>
        ''' The number of input features (1959).
        ''' </summary>
        Public Const InputDimension As Integer = 1959
        ''' <summary>
        ''' The number of hidden units (256).
        ''' </summary>
        Public Const HiddenDimension As Integer = 256

        ''' <summary>
        ''' The batch normalization layer applied to the 1024-dimensional protein embedding.
        ''' </summary>
        Public Property ProtNorm As BatchNorm1d
        ''' <summary>
        ''' The batch normalization layer applied to the 768-dimensional molecule embedding.
        ''' </summary>
        Public Property Molt5Norm As BatchNorm1d
        ''' <summary>
        ''' The batch normalization layer applied to the 256-dimensional hidden state.
        ''' </summary>
        Public Property HiddenNorm As BatchNorm1d

        ''' <summary>
        ''' <c>decoder.0.weight</c> with shape <c>[256, 1959]</c>.
        ''' </summary>
        Public Property HiddenWeight As Double()

        ''' <summary>
        ''' The hidden layer bias vector at <c>decoder.0.bias</c>.
        ''' </summary>
        Public Property HiddenBias As Double()

        ''' <summary>
        ''' <c>out.0.weight</c> with shape <c>[1, 256]</c>.
        ''' </summary>
        Public Property OutputWeight As Double()

        ''' <summary>
        ''' The output layer bias vector at <c>out.0.bias</c>.
        ''' </summary>
        Public Property OutputBias As Double()

        ''' <summary>
        ''' Initializes an empty kinetic head with uninitialized normalization layers and weights.
        ''' </summary>
        Public Sub New()
            ProtNorm = New BatchNorm1d(1024)
            Molt5Norm = New BatchNorm1d(768)
            HiddenNorm = New BatchNorm1d(256)
        End Sub

        ''' <summary>
        ''' Loads normalization parameters and dense layer weights from a state dictionary, optionally using a parameter name prefix.
        ''' </summary>
        ''' <param name="weights">The PyTorch state dictionary containing the official head weights.</param>
        ''' <param name="prefix">Optional prefix prepended to every expected parameter name, such as <c>kcat_model.</c>.</param>
        Public Sub LoadFrom(weights As IDictionary(Of String, Tensor), Optional prefix As String = Nothing)
            Dim scope As String = If(String.IsNullOrEmpty(prefix), "", prefix)

            ProtNorm.LoadFrom(weights, scope & "prot_norm")
            Molt5Norm.LoadFrom(weights, scope & "molt5_norm")
            HiddenNorm.LoadFrom(weights, scope & "decoder.1")

            HiddenWeight = read(weights, scope & "decoder.0.weight", 256, InputDimension)
            HiddenBias = read(weights, scope & "decoder.0.bias", 256)
            OutputWeight = read(weights, scope & "out.0.weight", 1, 256)
            OutputBias = read(weights, scope & "out.0.bias", 1)
        End Sub

        ''' <summary>
        ''' Runs a forward pass on one 1959-dimensional feature vector and returns the predicted log10 value.
        ''' </summary>
        ''' <param name="features">The 1959-dimensional feature vector to evaluate.</param>
        ''' <returns>The predicted log10 kinetic value.</returns>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="features"/> is Nothing or shorter than 1959.</exception>
        Public Function Predict(features As Double()) As Double
            If features Is Nothing OrElse features.Length < InputDimension Then
                Throw New ArgumentException($"特征长度应不少于 {InputDimension}")
            End If

            Dim cplx(InputDimension - 1) As Double
            Dim prot = normalize(ProtNorm, features, 0, 1024)
            Dim mol = normalize(Molt5Norm, features, 1024, 768)

            Call Array.Copy(prot, 0, cplx, 0, 1024)
            Call Array.Copy(mol, 0, cplx, 1024, 768)
            Call Array.Copy(features, 1792, cplx, 1792, 167)

            Dim hidden(HiddenDimension - 1) As Double

            Call FlatGemm.MatMulTransposed(cplx, InputDimension, HiddenWeight, InputDimension,
                                           hidden, HiddenDimension, 1, HiddenDimension, InputDimension)

            For j As Integer = 0 To HiddenDimension - 1
                hidden(j) += HiddenBias(j)
            Next

            Dim activated = normalize(HiddenNorm, hidden)

            For j As Integer = 0 To activated.Length - 1
                If activated(j) < 0.0 Then activated(j) = 0.0
            Next

            Dim output(0) As Double

            Call FlatGemm.MatMulTransposed(activated, HiddenDimension, OutputWeight, HiddenDimension,
                                           output, 1, 1, 1, HiddenDimension)

            Return output(0) + OutputBias(0)
        End Function

        ''' <summary>
        ''' Applies a batch normalization layer to a slice of a feature vector.
        ''' </summary>
        ''' <param name="norm">The batch normalization layer to apply.</param>
        ''' <param name="source">The source feature vector.</param>
        ''' <param name="offset">Starting offset of the slice in <paramref name="source"/>; defaults to 0.</param>
        ''' <param name="count">Number of elements in the slice; a negative value processes the remainder of the vector.</param>
        ''' <returns>A new array containing the normalized slice.</returns>
        Friend Shared Function normalize(norm As BatchNorm1d, source As Double(),
                                        Optional offset As Integer = 0,
                                        Optional count As Integer = -1) As Double()
            If count < 0 Then count = source.Length - offset

            Dim values As New Tensor(New Double(count - 1) {}, 1, count)

            Call Array.Copy(source, offset, values.Data, 0, count)

            Dim normalized = norm.Forward(values)
            Dim result(count - 1) As Double

            Call Array.Copy(normalized.Data, result, count)

            Return result
        End Function

        ''' <summary>
        ''' Retrieves a weight tensor from a state dictionary, validates its shape, and returns a copy of its data.
        ''' </summary>
        ''' <param name="weights">The state dictionary to search.</param>
        ''' <param name="name">The parameter name to look up.</param>
        ''' <param name="shape">The expected tensor shape dimensions.</param>
        ''' <returns>A copy of the tensor data.</returns>
        ''' <exception cref="KeyNotFoundException">Thrown when <paramref name="name"/> is not present in <paramref name="weights"/>.</exception>
        ''' <exception cref="InvalidDataException">Thrown when the tensor shape does not match <paramref name="shape"/>.</exception>
        Friend Shared Function read(weights As IDictionary(Of String, Tensor), name As String,
                                    ParamArray shape As Integer()) As Double()
            Dim source As Tensor = Nothing

            If Not weights.TryGetValue(name, source) Then
                Throw New KeyNotFoundException("缺少权重：" & name)
            End If

            If Not source.Shape.SequenceEqual(shape) Then
                Throw New InvalidDataException(
                    $"权重 {name} 形状应为 [{String.Join(",", shape)}]，实际 [{String.Join(",", source.Shape)}]")
            End If

            Return DirectCast(source.Data.Clone(), Double())
        End Function

    End Class

End Namespace
