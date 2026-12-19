Namespace Traitar

    ''' <summary>
    ''' index.json 之中的单条表型记录
    ''' </summary>
    Public Class PhenotypeModelIndex

        Public Property trait_name As String
        Public Property data_type As String
        Public Property unit As String
        Public Property group_1_category As String
        Public Property group_2_subcategory As String
        ''' <summary>模型状态：trained / skipped</summary>
        Public Property status As String
        ''' <summary>参与训练的样本数量</summary>
        Public Property sampleCount As Integer
        ''' <summary>交叉验证得分</summary>
        Public Property cvScore As Double
        ''' <summary>模型所使用的惩罚系数 C</summary>
        Public Property c As Double
        ''' <summary>模型所使用的核参数 gamma</summary>
        Public Property gamma As Double
        ''' <summary>被跳过（或失败）的原因</summary>
        Public Property errorMessage As String
        ''' <summary>该表型模型所对应的 json 文件名，skipped 时为空</summary>
        Public Property modelFile As String
        ''' <summary>模型家族：svm / ensemble</summary>
        Public Property model_family As String
        ''' <summary>集成模式（voting）</summary>
        Public Property ensembleMode As String
        ''' <summary>基模型数量</summary>
        Public Property baseModelCount As Integer
        ''' <summary>归一化之后的集成权重</summary>
        Public Property weights As Double()
        ''' <summary>集成模型的类别标签值</summary>
        Public Property classes As Double()
        ''' <summary>集成模型的类别文本</summary>
        Public Property classLabels As String()
        ''' <summary>集成模型 DTO 文件名</summary>
        Public Property ensembleFile As String
        ''' <summary>该表型的关键 Pfam 特征（加载时还原）</summary>
        Public Property keyFeatures As Modules.KeyFeature()

        Public Overrides Function ToString() As String
            Return $"[{data_type}] {trait_name} as {unit} #{ensembleFile}"
        End Function

    End Class

End Namespace