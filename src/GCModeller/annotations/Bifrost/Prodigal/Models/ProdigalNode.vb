''' <summary>
''' 原始 Prodigal 算法中的节点对象：对应 C 源码中的 struct _node。
''' </summary>
Friend Class ProdigalNode
    ''' <summary>0=ATG, 1=GTG, 2=TTG, 3=STOP</summary>
    Public type As Integer
    Public edge As Integer
    ''' <summary>序列坐标（0-based，具体参考原始 add_nodes 的定义）</summary>
    Public ndx As Integer
    ''' <summary>1=正向链, -1=反向链</summary>
    Public strand As Integer
    Public stop_val As Integer
    Public star_ptr As Integer() = {-1, -1, -1}
    Public gc_bias As Integer
    Public gc_score As Double() = {0.0, 0.0, 0.0}
    Public cscore As Double
    Public gc_cont As Double
    Public rbs As Integer() = {0, 0}
    Public uscore As Double
    Public tscore As Double
    Public rscore As Double
    Public sscore As Double
    Public traceb As Integer = -1
    Public tracef As Integer = -1
    Public ov_mark As Integer = -1
    Public score As Double
    Public elim As Integer
End Class

Friend Class ProdigalGene
    Public begin As Integer
    Public [end] As Integer
    Public start_ndx As Integer
    Public stop_ndx As Integer
End Class
