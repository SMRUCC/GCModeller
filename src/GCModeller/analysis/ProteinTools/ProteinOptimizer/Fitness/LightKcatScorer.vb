Imports SMRUCC.genomics.Analysis.CataPro.LightKcat

Namespace Fitness

    ''' <summary>
    ''' A lightweight kinetic scorer for a fixed substrate. The substrate feature is encoded once,
    ''' and each candidate sequence only computes its protein feature and the three LightKcat heads.
    ''' </summary>
    ''' <remarks>
    ''' The scorer does not need ProtT5, MolT5, Torch, or the CataPro official fold models. It can be
    ''' used as a drop-in <see cref="IScorer"/> backend for the same NSGA-II objective and engines.
    ''' </remarks>
    Public Class LightKcatScorer : Implements IScorer

        ''' <summary>
        ''' The loaded LightKcat model containing kcat, Km and activity regression heads.
        ''' </summary>
        Private ReadOnly _model As LightKcatModel
        ''' <summary>
        ''' The precomputed substrate feature block for the fixed substrate.
        ''' </summary>
        Private ReadOnly _substrateFeature As Double()
        ''' <summary>
        ''' The synchronization object guarding model prediction and evaluation counting.
        ''' </summary>
        Private ReadOnly _sync As New Object()
        ''' <summary>
        ''' The number of actual LightKcat model evaluations performed.
        ''' </summary>
        Private _evaluations As Long

        ''' <summary>
        ''' Gets the number of actual LightKcat model evaluations performed.
        ''' </summary>
        Public ReadOnly Property Evaluations As Long Implements IScorer.Evaluations
            Get
                Return _evaluations
            End Get
        End Property

        ''' <summary>
        ''' Initializes a scorer from a saved LightKcat model directory and a fixed substrate SMILES string.
        ''' </summary>
        ''' <param name="modelDirectory">Directory containing the saved LightKcat model.</param>
        ''' <param name="smiles">SMILES string of the fixed substrate.</param>
        Public Sub New(modelDirectory As String, smiles As String)
            Me.New(loadModel(modelDirectory), smiles)
        End Sub

        ''' <summary>
        ''' Initializes a scorer from an already loaded LightKcat model and a fixed substrate SMILES string.
        ''' </summary>
        ''' <param name="model">The loaded trained LightKcat model.</param>
        ''' <param name="smiles">SMILES string of the fixed substrate.</param>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="model"/> is Nothing.</exception>
        ''' <exception cref="ArgumentException">Thrown when the substrate SMILES is empty or cannot be encoded.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when the model does not contain all three target heads.</exception>
        Public Sub New(model As LightKcatModel, smiles As String)
            If model Is Nothing Then Throw New ArgumentNullException(NameOf(model))
            If String.IsNullOrWhiteSpace(smiles) Then Throw New ArgumentException("底物 SMILES 不能为空", NameOf(smiles))
            If Not model.IsTrained Then
                Throw New InvalidOperationException("LightKcat 模型缺少 kcat、Km 或 activity 目标头")
            End If

            Dim [error] As String = Nothing
            Dim substrate As Double() = model.EncodeSubstrateFeature(smiles, [error])

            If substrate Is Nothing Then
                Throw New ArgumentException($"底物 SMILES 特征编码失败：{[error]}", NameOf(smiles))
            End If

            _model = model
            _substrateFeature = substrate
        End Sub

        ''' <summary>
        ''' Scores a single candidate protein sequence against the fixed substrate.
        ''' </summary>
        ''' <param name="sequence">The protein amino acid sequence to score.</param>
        ''' <returns>A <see cref="CataProScore"/> containing predicted log10 kcat, Km and activity values.</returns>
        ''' <exception cref="ArgumentException">Thrown when the sequence is empty or cannot be encoded.</exception>
        Public Function Score(sequence As String) As CataProScore Implements IScorer.Score
            If String.IsNullOrWhiteSpace(sequence) Then
                Throw New ArgumentException("蛋白序列不能为空", NameOf(sequence))
            End If

            SyncLock _sync
                Dim [error] As String = Nothing
                Dim protein As Double() = _model.EncodeProteinFeature(sequence, [error])

                If protein Is Nothing Then
                    Throw New ArgumentException($"蛋白序列特征编码失败：{[error]}", NameOf(sequence))
                End If

                Dim values As Double() = _model.PredictEncoded(protein, _substrateFeature)

                _evaluations += 1

                Return New CataProScore With {
                    .LogKcat = values(0),
                    .LogKm = values(1),
                    .LogActivity = values(2)
                }
            End SyncLock
        End Function

        Private Shared Function loadModel(modelDirectory As String) As LightKcatModel
            If String.IsNullOrWhiteSpace(modelDirectory) Then
                Throw New ArgumentException("LightKcat 模型目录不能为空", NameOf(modelDirectory))
            End If

            Dim model As New LightKcatModel()

            Try
                Call model.LoadModel(modelDirectory)
            Catch ex As Exception
                Throw New ArgumentException($"无法装载 LightKcat 模型：{ex.Message}", NameOf(modelDirectory), ex)
            End Try

            Return model
        End Function

    End Class

End Namespace
