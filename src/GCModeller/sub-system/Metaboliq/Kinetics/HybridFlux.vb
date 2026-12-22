' ============================================================
' HybridFlux.vb - 混合机理通量前向/反向缓存类型
' ============================================================

Imports Microsoft.VisualBasic.MachineLearning.TensorFlow

Namespace SMRUCC.genomics.Analysis.Metaboliq

    ''' <summary>一次混合通量求值的缓存（包含机理通量与反向所需导数）</summary>
    Public Class HybridFluxStep

        Public Property Flux As Tensor
        Public Property NeuralFlux As Tensor
        Public Property MechanisticFlux As Tensor
        Public Property Alpha As Double()
        Public Property Active As Boolean()
        Public Property OutNorm As Tensor
        Public Property BoundaryNorm As Tensor

        ''' <summary>物理浓度（graph.MetaboliteIds 顺序），needBackward=True 时保存</summary>
        Public Property PhysicalConcentrations As Double()

        ''' <summary>逐反应：公式绑定的 full graph 代谢物索引（与 Derivatives 对齐）</summary>
        Public Property BoundMetaboliteIndices As Integer()()

        ''' <summary>逐反应：d(v_mech_norm)/d(physical concentration)</summary>
        Public Property Derivatives As Double()()

        ''' <summary>是否存在任何有效机理通量</summary>
        Public Property HasKinetics As Boolean

    End Class

    ''' <summary>混合通量反向得到的两个 adjoint</summary>
    Public Class HybridFluxAdjoint

        ''' <summary>对归一化浓度输出 outNorm 的梯度（应并入 dOut 后再走 BackwardOutput）</summary>
        Public Property DOut As Tensor

        ''' <summary>对神经网络通量分支的 adjoint（需传给 FluxBackward 计算对 h 的梯度）</summary>
        Public Property AdjVNeural As Tensor

    End Class

    ''' <summary>StateCoupled 模式下一个外部状态漂移子步的记录（用于 BPTT 回放）</summary>
    Public Class HybridDriftRecord

        Public Property StateBeforeDrift As Tensor
        Public Property U As Tensor
        Public Property Dt As Double
        Public Property FluxStep As HybridFluxStep

    End Class

    ''' <summary>化学计量稀疏项：hidden metabolite index / reaction index / coefficient</summary>
    Public Structure StoichEntry

        Public Property MetaboliteIndex As Integer
        Public Property ReactionIndex As Integer
        Public Property Coefficient As Double

        Public Sub New(metaboliteIndex As Integer, reactionIndex As Integer, coefficient As Double)
            Me.MetaboliteIndex = metaboliteIndex
            Me.ReactionIndex = reactionIndex
            Me.Coefficient = coefficient
        End Sub

    End Structure

End Namespace
