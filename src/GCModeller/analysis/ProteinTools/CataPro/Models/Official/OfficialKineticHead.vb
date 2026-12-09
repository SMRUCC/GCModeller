Imports System.IO
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.Compute
Imports Microsoft.VisualBasic.MachineLearning.Transformer

Namespace Models.Official

    ''' <summary>
    ''' CataPro 官方 kcat / Km 预测头：<c>BN(1024) + BN(768) → Linear(1959,256) → BN(256) → ReLU → Linear(256,1)</c>。
    ''' </summary>
    Public Class OfficialKineticHead

        Public Const InputDimension As Integer = 1959
        Public Const HiddenDimension As Integer = 256

        Public Property ProtNorm As BatchNorm1d
        Public Property Molt5Norm As BatchNorm1d
        Public Property HiddenNorm As BatchNorm1d

        ''' <summary><c>decoder.0.weight</c>，形状 <c>[256, 1959]</c>。</summary>
        Public Property HiddenWeight As Double()

        Public Property HiddenBias As Double()

        ''' <summary><c>out.0.weight</c>，形状 <c>[1, 256]</c>。</summary>
        Public Property OutputWeight As Double()

        Public Property OutputBias As Double()

        Public Sub New()
            ProtNorm = New BatchNorm1d(1024)
            Molt5Norm = New BatchNorm1d(768)
            HiddenNorm = New BatchNorm1d(256)
        End Sub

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

        ''' <summary>对一条 1959 维特征做前向，返回 log10 预测值。</summary>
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
