''' <summary>
''' Workflow for run virtual cell experiment based on the Illumina CellularAI method
''' </summary>
''' <remarks>
''' <para>
''' 与具体生物学语境解耦的虚拟细胞建模 / 虚拟扰动流程。算法的语义只依赖四类中性概念：
''' </para>
''' <list type="number">
''' <item><description><b>样本单元</b>：一条训练记录由元数据的某一列（<c>group_field</c>）决定；</description></item>
''' <item><description><b>参考组</b>：由调用方给出的选择器（<c>reference</c>）显式声明，算法不推断；</description></item>
''' <item><description><b>对比组</b>：由调用方声明的 <c>case &gt; control</c> 对（<c>contrasts</c>）；</description></item>
''' <item><description><b>应答分层</b>：可选的"按目标基因表达量分层"面板（<c>response_targets</c>）。</description></item>
''' </list>
''' <para>
''' 因此同一套代码可以处理任何单细胞数据集——只要元数据里有一列能标识记录、
''' 有一列能挑出对照，以及（可选的）若干列能表达对比与分组。
''' 分期、病种、给药、时间点、批次等含义全部停留在脚本层，不下沉到算法层。
''' </para>
''' </remarks>
Module NamespaceDoc
End Module
