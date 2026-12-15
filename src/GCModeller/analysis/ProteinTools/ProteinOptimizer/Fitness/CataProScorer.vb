' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Fitness\CataProScorer.vb
' /********************************************************************************/

Imports System.Runtime.CompilerServices
Imports Microsoft.VisualBasic.MachineLearning.Features
Imports SMRUCC.genomics.Analysis.CataPro
Imports SMRUCC.genomics.Analysis.CataPro.Features
Imports SMRUCC.genomics.Analysis.CataPro.Models.Official

Namespace Fitness

    ''' <summary>一次 CataPro 预测的三项结果。</summary>
    Public Class CataProScore

        Public Property LogKcat As Double
        Public Property LogKm As Double
        Public Property LogActivity As Double

    End Class

    ''' <summary>
    ''' 固定底物的 CataPro 评分器：底物 768 维 + MACCS 167 维只算一次，
    ''' 每个候选序列只重算蛋白 1024 维并拼成 1959 维行。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 不要用 <c>FeatureBuilder.Build</c> 做内循环，它会重复编码底物；
    ''' 也不要用 <c>CataProEngine.Predict</c>，它每次都会重新读取折模型的 JSON。
    ''' </para>
    ''' <para>
    ''' ProtT5/T5 模型把 <c>LastCache</c> 保存在实例字段上，无法并发前向；
    ''' 本类内部使用 <see cref="SyncLock"/> 串行化评分，调用方仍应保持单线程。
    ''' </para>
    ''' </remarks>
    Public Class CataProScorer

        Public Const EnzymeDimension As Integer = 1024
        Public Const SubstrateDimension As Integer = 768
        Public Const MaccsDimension As Integer = 167
        Public Const FeatureDimension As Integer = 1959

        Private ReadOnly _enzyme As IFeatureProvider(Of String)
        Private ReadOnly _official As OfficialModelSet
        Private ReadOnly _substrateBlock As Double()
        Private ReadOnly _sync As New Object()

        Private _evaluations As Long

        ''' <summary>实际调用 CataPro 模型（缓存未命中）的次数。</summary>
        Public ReadOnly Property Evaluations As Long
            Get
                Return _evaluations
            End Get
        End Property

        Public Sub New(protT5Directory As String, molt5Directory As String,
                       modelRoot As String, smiles As String)
            Me.New(New ProtT5EncoderProvider(protT5Directory),
                   New MolT5EncoderProvider(molt5Directory),
                   OfficialModelSet.Load(modelRoot),
                   smiles)
        End Sub

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Sub New(t5Models As CataProT5Model, modelRoot As String, smiles As String)
            Call Me.New(t5Models.Prot, t5Models.Molt, OfficialModelSet.Load(modelRoot), smiles)
        End Sub

        Public Sub New(enzyme As IFeatureProvider(Of String),
                       substrate As IFeatureProvider(Of String),
                       official As OfficialModelSet,
                       smiles As String)
            If enzyme Is Nothing OrElse enzyme.Dimension <> EnzymeDimension Then
                Throw New ArgumentException($"酶特征提供器必须输出 {EnzymeDimension} 维")
            End If
            If substrate Is Nothing OrElse substrate.Dimension <> SubstrateDimension Then
                Throw New ArgumentException($"底物特征提供器必须输出 {SubstrateDimension} 维")
            End If
            If official Is Nothing Then Throw New ArgumentNullException(NameOf(official))
            If String.IsNullOrWhiteSpace(smiles) Then Throw New ArgumentException("底物 SMILES 不能为空", NameOf(smiles))

            _enzyme = enzyme
            _official = official
            _substrateBlock = New Double(SubstrateDimension + MaccsDimension - 1) {}

            Dim molecule As Double() = substrate.Encode(smiles)
            Dim maccs As Double() = MaccsFingerprint.Compute(smiles)

            Call Array.Copy(molecule, 0, _substrateBlock, 0, SubstrateDimension)
            Call Array.Copy(maccs, 0, _substrateBlock, SubstrateDimension, MaccsDimension)
        End Sub

        ''' <summary>对一条蛋白序列做一次评分。</summary>
        Public Function Score(sequence As String) As CataProScore
            If String.IsNullOrWhiteSpace(sequence) Then
                Throw New ArgumentException("蛋白序列不能为空", NameOf(sequence))
            End If

            SyncLock _sync
                Dim protein As Double() = _enzyme.Encode(sequence)

                If protein Is Nothing OrElse protein.Length <> EnzymeDimension Then
                    Throw New InvalidOperationException(
                        $"酶特征维度错误：期望 {EnzymeDimension}，实际 {If(protein Is Nothing, 0, protein.Length)}")
                End If

                Dim features(FeatureDimension - 1) As Double

                Call Array.Copy(protein, 0, features, 0, EnzymeDimension)
                Call Array.Copy(_substrateBlock, 0, features, EnzymeDimension,
                                SubstrateDimension + MaccsDimension)

                Dim prediction As OfficialPrediction = _official.Predict(features)

                _evaluations += 1

                Return New CataProScore With {
                    .LogKcat = prediction.LogKcat,
                    .LogKm = prediction.LogKm,
                    .LogActivity = prediction.LogActivity
                }
            End SyncLock
        End Function

    End Class

End Namespace
