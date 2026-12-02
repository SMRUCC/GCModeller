Namespace Traitar.Models

    ''' <summary>基模型在集成中的角色</summary>
    Public Enum EnsembleMemberKind
        Classifier = 0
        Regressor = 1
    End Enum

    ''' <summary>
    ''' 一个基学习器的元数据（算法、权重、交叉验证得分、超参、持久化载荷）。
    ''' </summary>
    Public Class EnsembleMember

        ''' <summary>算法名称，例如 <c>svm</c> / <c>naive-bayes</c> / <c>ridge</c></summary>
        Public Property Algorithm As String
        ''' <summary>分类器或回归器</summary>
        Public Property Kind As EnsembleMemberKind
        ''' <summary>归一化之后的投票权重</summary>
        Public Property Weight As Double
        ''' <summary>交叉验证得分（分类为准确率，回归为 R²）</summary>
        Public Property CVScore As Double
        ''' <summary>训练状态：trained / failed / skipped</summary>
        Public Property Status As String
        ''' <summary>训练失败原因</summary>
        Public Property ErrorMessage As String
        ''' <summary>本次训练使用的超参数快照</summary>
        Public Property Parameters As Dictionary(Of String, Double)
        ''' <summary>算法专用的持久化载荷（由 EnsembleModelDTO 写入）</summary>
        Public Property Payload As String
        ''' <summary>
        ''' 训练快照（仅用于无法导出内部状态的算法，例如朴素贝叶斯与贝叶斯回归，
        ''' 加载时用该快照重训该成员）。
        ''' </summary>
        Public Property Snapshot As String

        Public Overrides Function ToString() As String
            Return $"{Algorithm} w={Weight:F4} cv={CVScore:F4} [{Status}]"
        End Function

    End Class
End Namespace