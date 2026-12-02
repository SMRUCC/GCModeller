Namespace Traitar

    ''' <summary>
    ''' 表型的数据类型，决定该表型所对应的 SVM 模型的种类
    ''' </summary>
    Public Enum TraitDataType
        ''' <summary>无法识别的数据类型，该表型不会被训练</summary>
        Unknown = 0
        ''' <summary>boolean 型表型，二分类问题</summary>
        [Boolean] = 1
        ''' <summary>categorical 型表型（factor），多分类问题</summary>
        Categorical = 2
        ''' <summary>numeric (continuous) 型表型，回归问题</summary>
        Numeric = 3
    End Enum
End Namespace