Namespace Traitar

    ''' <summary>
    ''' 模型仓库的目录索引
    ''' </summary>
    Public Class ModelStoreIndex

        ''' <summary>模型仓库的创建时间</summary>
        Public Property createdTime As String
        ''' <summary>特征维度数量（Pfam 词表长度）</summary>
        Public Property dimensions As Integer
        ''' <summary>Pfam 编码方式</summary>
        Public Property encoding As PfamEncoding
        ''' <summary>Pfam 词表剪枝阈值</summary>
        Public Property minGenomes As Integer
        ''' <summary>样本（基因组）数量</summary>
        Public Property sampleCount As Integer
        ''' <summary>全部表型的索引记录</summary>
        Public Property models As PhenotypeModelIndex()

    End Class
End Namespace