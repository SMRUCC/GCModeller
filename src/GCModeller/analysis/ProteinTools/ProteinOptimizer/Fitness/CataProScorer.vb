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

    ''' <summary>
    ''' The three predicted kinetic values from one CataPro evaluation.
    ''' </summary>
    Public Class CataProScore

        ''' <summary>
        ''' Predicted log10 kcat value.
        ''' </summary>
        Public Property LogKcat As Double
        ''' <summary>
        ''' Predicted log10 Km value.
        ''' </summary>
        Public Property LogKm As Double
        ''' <summary>
        ''' Predicted log10 catalytic efficiency (kcat/Km) value.
        ''' </summary>
        Public Property LogActivity As Double

    End Class

    Public Interface IScorer

        ''' <summary>
        ''' Gets the number of actual CataPro model calls performed (cache misses only).
        ''' </summary>
        ReadOnly Property Evaluations As Long

        ''' <summary>
        ''' Scores a single protein sequence against the fixed substrate.
        ''' </summary>
        ''' <param name="sequence">The protein amino acid sequence to score.</param>
        ''' <returns>A <see cref="CataProScore"/> containing the predicted log kinetic values.</returns>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="sequence"/> is empty.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when the enzyme embedding dimension is not 1024.</exception>
        Function Score(sequence As String) As CataProScore

    End Interface

    ''' <summary>
    ''' A CataPro scorer for a fixed substrate that computes the 768-dimensional substrate embedding and 167-bit MACCS fingerprint only once, and only recomputes the 1024-dimensional protein embedding for each candidate sequence to assemble a 1959-dimensional row.
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' Do not use <c>FeatureBuilder.Build</c> in an inner loop because it repeatedly encodes the substrate, and do not use <c>CataProEngine.Predict</c> because it reloads fold model JSON files on every call.
    ''' </para>
    ''' <para>
    ''' ProtT5/T5 models store <c>LastCache</c> on instance fields and cannot run forward passes concurrently; this class serializes scoring internally with a sync lock, and callers should still remain single-threaded.
    ''' </para>
    ''' </remarks>
    Public Class CataProScorer : Implements IScorer

        ''' <summary>
        ''' The enzyme embedding dimension (1024).
        ''' </summary>
        Public Const EnzymeDimension As Integer = 1024
        ''' <summary>
        ''' The substrate embedding dimension (768).
        ''' </summary>
        Public Const SubstrateDimension As Integer = 768
        ''' <summary>
        ''' The MACCS fingerprint dimension (167).
        ''' </summary>
        Public Const MaccsDimension As Integer = 167
        ''' <summary>
        ''' The total feature dimension (1959).
        ''' </summary>
        Public Const FeatureDimension As Integer = 1959

        ''' <summary>
        ''' The enzyme sequence feature provider (1024 dimensions).
        ''' </summary>
        Private ReadOnly _enzyme As IFeatureProvider(Of String)
        ''' <summary>
        ''' The official model set used for kinetic parameter prediction.
        ''' </summary>
        Private ReadOnly _official As OfficialModelSet
        ''' <summary>
        ''' The precomputed substrate embedding and MACCS fingerprint concatenated into one block.
        ''' </summary>
        Private ReadOnly _substrateBlock As Double()
        ''' <summary>
        ''' The synchronization object serializing access to the T5 encoder state.
        ''' </summary>
        Private ReadOnly _sync As New Object()

        ''' <summary>
        ''' The number of actual model evaluations performed.
        ''' </summary>
        Private _evaluations As Long

        ''' <summary>
        ''' Gets the number of actual CataPro model calls performed (cache misses only).
        ''' </summary>
        Public ReadOnly Property Evaluations As Long Implements IScorer.Evaluations
            Get
                Return _evaluations
            End Get
        End Property

        ''' <summary>
        ''' Initializes a new scorer from ProtT5 and MolT5 model directories, an official model root, and a fixed substrate SMILES string.
        ''' </summary>
        ''' <param name="protT5Directory">Directory containing the ProtT5 encoder model files.</param>
        ''' <param name="molt5Directory">Directory containing the MolT5 encoder model files.</param>
        ''' <param name="modelRoot">Root directory of the official CataPro fold models.</param>
        ''' <param name="smiles">SMILES string of the fixed substrate.</param>
        Public Sub New(protT5Directory As String, molt5Directory As String,
                       modelRoot As String, smiles As String)
            Me.New(New ProtT5EncoderProvider(protT5Directory),
                   New MolT5EncoderProvider(molt5Directory),
                   OfficialModelSet.Load(modelRoot),
                   smiles)
        End Sub

        ''' <summary>
        ''' Initializes a new scorer from an existing T5 encoder handle, an official model root, and a fixed substrate SMILES string.
        ''' </summary>
        ''' <param name="t5Models">The loaded T5 encoder handle providing the ProtT5 and MolT5 providers.</param>
        ''' <param name="modelRoot">Root directory of the official CataPro fold models.</param>
        ''' <param name="smiles">SMILES string of the fixed substrate.</param>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Sub New(t5Models As CataProT5Model, modelRoot As String, smiles As String)
            Call Me.New(t5Models.Prot, t5Models.Molt, OfficialModelSet.Load(modelRoot), smiles)
        End Sub

        ''' <summary>
        ''' Initializes a new scorer from explicit feature providers, an already loaded official model set, and a fixed substrate SMILES string.
        ''' </summary>
        ''' <param name="enzyme">The enzyme feature provider, which must produce 1024 dimensions.</param>
        ''' <param name="substrate">The substrate feature provider, which must produce 768 dimensions.</param>
        ''' <param name="official">The loaded official CataPro model set used for prediction.</param>
        ''' <param name="smiles">SMILES string of the fixed substrate.</param>
        ''' <exception cref="ArgumentException">Thrown when a provider has an unexpected dimension or <paramref name="smiles"/> is empty.</exception>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="official"/> is Nothing.</exception>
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

        ''' <summary>
        ''' Scores a single protein sequence against the fixed substrate.
        ''' </summary>
        ''' <param name="sequence">The protein amino acid sequence to score.</param>
        ''' <returns>A <see cref="CataProScore"/> containing the predicted log kinetic values.</returns>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="sequence"/> is empty.</exception>
        ''' <exception cref="InvalidOperationException">Thrown when the enzyme embedding dimension is not 1024.</exception>
        Public Function Score(sequence As String) As CataProScore Implements IScorer.Score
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
