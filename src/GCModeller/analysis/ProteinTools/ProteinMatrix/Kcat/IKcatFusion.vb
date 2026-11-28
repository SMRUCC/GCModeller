Namespace Kcat

    ''' <summary>
    ''' kcat 融合回归后端的统一契约：输入为蛋白嵌入与代谢物嵌入拼接之后的特征矩阵。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 该契约同时承担两件事：把两路特征映射到三个动力学参数，以及把训练好的参数持久化到目录。
    ''' 两种内置实现分别为 <see cref="MlpFusion"/>（一次输出三维）与
    ''' <see cref="XGBoostFusion"/>（每个目标一个梯度提升树）。
    ''' </para>
    ''' <para>
    ''' 所有输入输出均工作在目标变换空间（log10 + z-score）之下，
    ''' 逆变换由 <see cref="KcatTargetTransform"/> 在编排层统一完成。
    ''' </para>
    ''' </remarks>
    Public Interface IKcatFusion

        ''' <summary>后端名称，用于日志与模型元数据。</summary>
        ReadOnly Property Name As String

        ''' <summary>是否已经完成训练（或从磁盘装载）。</summary>
        ReadOnly Property IsFitted As Boolean

        ''' <summary>
        ''' 在特征矩阵与目标矩阵上训练融合头。
        ''' </summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的拼接特征矩阵。</param>
        ''' <param name="y">形状为 [样本数, 3] 的目标矩阵（变换空间）。</param>
        Sub Fit(x As Double()(), y As Double()())

        ''' <summary>
        ''' 预测样本的融合输出。
        ''' </summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的拼接特征矩阵。</param>
        ''' <returns>形状为 [样本数, 3] 的预测矩阵（变换空间）。</returns>
        Function Predict(x As Double()()) As Double()()

        ''' <summary>
        ''' 把训练好的参数保存到指定目录。
        ''' </summary>
        ''' <param name="directory">模型目录，不存在时会被创建。</param>
        Sub Save(directory As String)

        ''' <summary>
        ''' 从指定目录装载参数。
        ''' </summary>
        ''' <param name="directory">模型目录。</param>
        Sub Load(directory As String)

    End Interface

End Namespace
