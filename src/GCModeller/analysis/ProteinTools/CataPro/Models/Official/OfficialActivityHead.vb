Imports System.IO
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow
Imports Microsoft.VisualBasic.MachineLearning.TensorFlow.Compute
Imports Microsoft.VisualBasic.MachineLearning.Transformer

Namespace Models.Official

    ''' <summary>
    ''' The official CataPro <c>kcat/Km</c> correction head: a nested kcat/Km ratio prediction plus feature-attention correction.
    ''' </summary>
    ''' <remarks>
    ''' The prediction is <c>activity = (kcat - Km) * (1 - alpha) + correction * alpha</c>, with the official default <c>alpha = 0.4</c>.
    ''' The nested <c>kcat_model</c> and <c>Km_model</c> weights come from the activity weights file itself rather than from the separate kcat and Km fold files.
    ''' </remarks>
    Public Class OfficialActivityHead

        ''' <summary>
        ''' The blending weight of the attention correction term; defaults to 0.4.
        ''' </summary>
        Public Property Alpha As Double = 0.4

        ''' <summary>
        ''' The nested kinetic head used to predict kcat inside the activity model.
        ''' </summary>
        Public Property KcatModel As OfficialKineticHead
        ''' <summary>
        ''' The nested kinetic head used to predict Km inside the activity model.
        ''' </summary>
        Public Property KmModel As OfficialKineticHead

        ''' <summary>
        ''' The batch normalization layers applied to the 1024-dimensional protein embedding.
        ''' </summary>
        Public Property ProtNorm As BatchNorm1d
        ''' <summary>
        ''' The batch normalization layers applied to the 768-dimensional molecule embedding.
        ''' </summary>
        Public Property Molt5Norm As BatchNorm1d
        ''' <summary>
        ''' The batch normalization layer applied to the 256-dimensional decoder hidden state.
        ''' </summary>
        Public Property HiddenNorm As BatchNorm1d

        ''' <summary>
        ''' The decoder hidden layer weight matrix at <c>decoder.0.weight</c>.
        ''' </summary>
        Public Property HiddenWeight As Double()
        ''' <summary>
        ''' The decoder hidden layer bias vector at <c>decoder.0.bias</c>.
        ''' </summary>
        Public Property HiddenBias As Double()

        ''' <summary>
        ''' The attention projection weight matrix at <c>attn.0.weight</c>.
        ''' </summary>
        Public Property AttnWeight As Double()
        ''' <summary>
        ''' The attention projection bias vector at <c>attn.0.bias</c>.
        ''' </summary>
        Public Property AttnBias As Double()

        ''' <summary>
        ''' The output layer weight matrix at <c>out.weight</c>.
        ''' </summary>
        Public Property OutputWeight As Double()
        ''' <summary>
        ''' The output layer bias vector at <c>out.bias</c>.
        ''' </summary>
        Public Property OutputBias As Double()

        ''' <summary>
        ''' Initializes an empty activity head with uninitialized normalization layers and nested kinetic heads.
        ''' </summary>
        Public Sub New()
            KcatModel = New OfficialKineticHead()
            KmModel = New OfficialKineticHead()

            ProtNorm = New BatchNorm1d(1024)
            Molt5Norm = New BatchNorm1d(768)
            HiddenNorm = New BatchNorm1d(256)
        End Sub

        ''' <summary>
        ''' Loads all nested kinetic weights, normalization parameters, attention parameters, and output parameters from a state dictionary.
        ''' </summary>
        ''' <param name="weights">The state dictionary of the official activity model.</param>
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

        ''' <summary>
        ''' Predicts log10(kcat/Km) for one 1959-dimensional feature vector using the nested heads and attention correction.
        ''' </summary>
        ''' <param name="features">The 1959-dimensional feature vector.</param>
        ''' <returns>The predicted log10 catalytic efficiency value.</returns>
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

        ''' <summary>
        ''' Applies a numerically stable softmax transformation in place.
        ''' </summary>
        ''' <param name="values">The score vector to normalize.</param>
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
