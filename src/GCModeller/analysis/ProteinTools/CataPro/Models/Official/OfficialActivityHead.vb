Imports System.IO
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.Compute
Imports Microsoft.VisualBasic.MachineLearning.Transformer

Namespace Models.Official

    ''' <summary>
    ''' CataPro 官方 <c>kcat/Km</c> 校正头：嵌套的 kcat/Km 预测 + 特征注意力校正。
    ''' </summary>
    ''' <remarks>
    ''' <c>activity = (kcat - Km) × (1 - α) + correction × α</c>，官方默认 <c>α = 0.4</c>。
    ''' 嵌套的 <c>kcat_model</c> / <c>Km_model</c> 权重来自 act 文件本身，而不是另外两个折文件。
    ''' </remarks>
    Public Class OfficialActivityHead

        Public Property Alpha As Double = 0.4

        Public Property KcatModel As OfficialKineticHead
        Public Property KmModel As OfficialKineticHead

        Public Property ProtNorm As BatchNorm1d
        Public Property Molt5Norm As BatchNorm1d
        Public Property HiddenNorm As BatchNorm1d

        Public Property HiddenWeight As Double()
        Public Property HiddenBias As Double()

        Public Property AttnWeight As Double()
        Public Property AttnBias As Double()

        Public Property OutputWeight As Double()
        Public Property OutputBias As Double()

        Public Sub New()
            KcatModel = New OfficialKineticHead()
            KmModel = New OfficialKineticHead()

            ProtNorm = New BatchNorm1d(1024)
            Molt5Norm = New BatchNorm1d(768)
            HiddenNorm = New BatchNorm1d(256)
        End Sub

        Public Sub LoadFrom(weights As IDictionary(Of String, Tensor))
            KcatModel.LoadFrom(weights, "kcat_model.")
            KmModel.LoadFrom(weights, "Km_model.")

            ProtNorm.LoadFrom(weights, "prot_norm")
            Molt5Norm.LoadFrom(weights, "molt5_norm")
            HiddenNorm.LoadFrom(weights, "decoder.1")

            HiddenWeight = OfficialKineticHead.read(weights, "decoder.0.weight", 256, OfficialKineticHead.InputDimension)
            HiddenBias = OfficialKineticHead.read(weights, "decoder.0.bias", 256)
            AttnWeight = OfficialKineticHead.read(weights, "attn.0.weight", 256, 256)
            AttnBias = OfficialKineticHead.read(weights, "attn.0.bias", 256)
            OutputWeight = OfficialKineticHead.read(weights, "out.weight", 1, 256)
            OutputBias = OfficialKineticHead.read(weights, "out.bias", 1)
        End Sub

        Public Function Predict(features As Double()) As Double
            Dim predKcat = KcatModel.Predict(features)
            Dim predKm = KmModel.Predict(features)
            Dim ratio = predKcat - predKm

            Dim cplx(OfficialKineticHead.InputDimension - 1) As Double
            Dim prot = OfficialKineticHead.normalize(ProtNorm, features, 0, 1024)
            Dim mol = OfficialKineticHead.normalize(Molt5Norm, features, 1024, 768)

            Call Array.Copy(prot, 0, cplx, 0, 1024)
            Call Array.Copy(mol, 0, cplx, 1024, 768)
            Call Array.Copy(features, 1792, cplx, 1792, 167)

            Dim hidden(255) As Double

            Call FlatGemm.MatMulTransposed(cplx, OfficialKineticHead.InputDimension,
                                           HiddenWeight, OfficialKineticHead.InputDimension,
                                           hidden, 256, 1, 256, OfficialKineticHead.InputDimension)

            For j As Integer = 0 To 255
                hidden(j) += HiddenBias(j)
            Next

            Dim activated = OfficialKineticHead.normalize(HiddenNorm, hidden)

            For j As Integer = 0 To 255
                If activated(j) < 0.0 Then activated(j) = 0.0
            Next

            Dim scores(255) As Double

            Call FlatGemm.MatMulTransposed(activated, 256, AttnWeight, 256, scores, 256, 1, 256, 256)

            For j As Integer = 0 To 255
                scores(j) += AttnBias(j)
            Next

            Call softmax(scores)

            Dim attnFeats(255) As Double

            For j As Integer = 0 To 255
                attnFeats(j) = scores(j) * activated(j)
            Next

            Dim correction(0) As Double

            Call FlatGemm.MatMulTransposed(attnFeats, 256, OutputWeight, 256, correction, 1, 1, 1, 256)

            Dim corrected As Double = correction(0) + OutputBias(0)

            Return ratio * (1.0 - Alpha) + corrected * Alpha
        End Function

        Private Shared Sub softmax(values As Double())
            Dim max As Double = Double.NegativeInfinity

            For i As Integer = 0 To values.Length - 1
                If values(i) > max Then max = values(i)
            Next

            Dim total As Double = 0.0

            For i As Integer = 0 To values.Length - 1
                values(i) = System.Math.Exp(values(i) - max)
                total += values(i)
            Next

            For i As Integer = 0 To values.Length - 1
                values(i) /= total
            Next
        End Sub

    End Class

End Namespace
