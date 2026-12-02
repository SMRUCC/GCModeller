Imports Microsoft.VisualBasic.MachineLearning.SVM

Namespace Traitar

    ''' <summary>
    ''' phenotype_traits_and_types.csv 之中的一行记录：定义了一种生物表型
    ''' 及其数据类型。每一种表型在重构之后的 Traitar 模块之中可能会对应着
    ''' 一个具体的 SVM 模型实例。
    ''' </summary>
    Public Class PhenotypeTrait

        ''' <summary>表型名称，同时是训练数据表之中的 trait_name 字段</summary>
        Public Property trait_name As String
        ''' <summary>
        ''' 原始的数据类型字符串：``boolean`` / ``categorical`` / 
        ''' ``numeric (continuous)``
        ''' </summary>
        Public Property data_type As String
        ''' <summary>计量单位，例如 ``%``, ``boolean``, ``factor``</summary>
        Public Property unit As String
        ''' <summary>主分类</summary>
        Public Property group_1_category As String
        ''' <summary>次分类</summary>
        Public Property group_2_subcategory As String

        Public Overrides Function ToString() As String
            Return $"[{data_type}] {trait_name}"
        End Function

        ''' <summary>
        ''' 解析得到该表型的数据类型枚举值
        ''' </summary>
        Public Function GetDataType() As TraitDataType
            Return PhenotypeTraits.ParseDataType(data_type)
        End Function

        ''' <summary>
        ''' 该表型所对应的 LibSVM 模型类型：数值型做回归，其余做分类
        ''' </summary>
        Public Function GetSvmType() As SvmType
            If GetDataType() = TraitDataType.Numeric Then
                Return SvmType.EPSILON_SVR
            Else
                Return SvmType.C_SVC
            End If
        End Function

        ''' <summary>该表型是否是一个回归问题（numeric 型）</summary>
        Public Function IsRegression() As Boolean
            Return GetDataType() = TraitDataType.Numeric
        End Function

        ''' <summary>
        ''' 创建用于训练该表型模型的 LibSVM 参数对象
        ''' </summary>
        ''' <param name="dimensions">
        ''' 特征维度数量（Pfam 词表长度），用于计算 RBF 核的 gamma 参数；
        ''' 小于等于 0 时使用默认的 0.5。
        ''' </param>
        ''' <param name="kernel">核函数类型，默认为 RBF</param>
        Public Function CreateParameter(Optional dimensions As Integer = 0,
                                        Optional kernel As KernelType = KernelType.RBF) As Parameter
            Return PhenotypeTraits.CreateParameter(Me, dimensions, kernel)
        End Function

    End Class

End Namespace