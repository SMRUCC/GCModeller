' ============================================================================
' EnsembleFeatureMatrix.vb
'
' Ensemble 框架只接受 0-based 稠密 Double()，而 metaTraits 的 SVM 路径使用
' 1-based 稀疏 Node()。这里提供两者之间的无损转换，并统一按照
' PfamEmbedding.dimensionNames 的顺序对齐特征。
' ============================================================================

Imports System.Linq
Imports Microsoft.VisualBasic.MachineLearning.SVM
Imports Microsoft.VisualBasic.MachineLearning.SVM.StorageProcedure

Namespace Traitar.Modules

    ''' <summary>
    ''' Pfam 特征在 Ensemble 稠密向量与 SVM 稀疏节点两种契约之间的转换
    ''' </summary>
    Public Module EnsembleFeatureMatrix

        ''' <summary>
        ''' 把多行 <see cref="SupportVector"/> 转换为 0-based 稠密矩阵，
        ''' 列顺序严格对齐 <paramref name="dimensionNames"/>。
        ''' </summary>
        ''' <param name="rows">训练样本行</param>
        ''' <param name="dimensionNames">Pfam 词表顺序</param>
        Public Function ToMatrix(rows As IEnumerable(Of SupportVector), dimensionNames As String()) As Double()()
            Dim list As SupportVector() = If(rows Is Nothing, New SupportVector() {}, rows.ToArray())
            Dim matrix As Double()() = New Double(list.Length - 1)() {}

            For i As Integer = 0 To list.Length - 1
                matrix(i) = ToVector(list(i).Properties, dimensionNames)
            Next

            Return matrix
        End Function

        ''' <summary>
        ''' 把「Pfam 编号 -&gt; 值」的稀疏字典展开为 0-based 稠密向量，
        ''' 缺失的维度填充 0。
        ''' </summary>
        ''' <param name="profile">Pfam 编号到归一化丰度值的映射</param>
        ''' <param name="dimensionNames">Pfam 词表顺序</param>
        Public Function ToVector(profile As IDictionary(Of String, Double), dimensionNames As String()) As Double()
            If dimensionNames Is Nothing Then
                Return New Double() {}
            End If

            Dim vector As Double() = New Double(dimensionNames.Length - 1) {}

            If profile Is Nothing Then
                Return vector
            End If

            For i As Integer = 0 To dimensionNames.Length - 1
                Dim value As Double = 0

                If profile.TryGetValue(dimensionNames(i), value) Then
                    vector(i) = value
                End If
            Next

            Return vector
        End Function

        ''' <summary>
        ''' 把 1-based 稀疏 <see cref="Node"/>() 转换为 0-based 稠密向量（缺失维度填 0）
        ''' </summary>
        ''' <param name="nodes">SVM 的稀疏节点</param>
        ''' <param name="dimensionCount">特征维度数量</param>
        Public Function FromNodes(nodes As Node(), dimensionCount As Integer) As Double()
            Dim vector As Double() = New Double(dimensionCount - 1) {}

            If nodes Is Nothing Then
                Return vector
            End If

            For Each node As Node In nodes
                Dim index As Integer = node.index - 1

                If index >= 0 AndAlso index < dimensionCount Then
                    vector(index) = node.value
                End If
            Next

            Return vector
        End Function

        ''' <summary>
        ''' 把 0-based 稠密向量转换为 SVM 所需的 1-based <see cref="Node"/>()，
        ''' 训练端与预测端必须使用同一个 <paramref name="offset"/>。
        ''' </summary>
        Public Function ToNodes(vector As Double(), Optional offset As Integer = 1) As Node()
            Dim nodes As Node() = New Node(vector.Length - 1) {}

            For i As Integer = 0 To vector.Length - 1
                nodes(i) = New Node(i + offset, vector(i))
            Next

            Return nodes
        End Function

        ''' <summary>
        ''' 把 0-based 稠密向量转换为**稀疏** <see cref="Node"/>()：只保留非零维度。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' libsvm 的 <c>Problem</c> 与核函数本身按稀疏节点实现（缺失维度视为 0），
        ''' 因此对于「未做 RangeTransform 缩放」的数据，剔除 0 值维度是精确等价的。
        ''' Pfam 丰度向量通常只有 20%~40% 的维度非零，稀疏化可以把训练期与模型
        ''' 常驻的节点数量减少 3~5 倍。
        ''' </para>
        ''' <para>
        ''' 注意：<see cref="Microsoft.VisualBasic.MachineLearning.SVM.Kernel"/> 的
        ''' <c>dot</c> 函数会直接读取 <c>nodes(0)</c>，所以全零向量必须保留一个
        ''' 占位节点，不能返回空数组。
        ''' </para>
        ''' </remarks>
        ''' <param name="vector">0-based 稠密特征向量</param>
        ''' <param name="offset">特征索引基，训练与预测必须一致</param>
        Public Function ToSparseNodes(vector As Double(), Optional offset As Integer = 1) As Node()
            If vector Is Nothing OrElse vector.Length = 0 Then
                Return New Node() {New Node(offset, 0.0R)}
            End If

            Dim list As New List(Of Node)()

            For i As Integer = 0 To vector.Length - 1
                If vector(i) <> 0.0R Then
                    Call list.Add(New Node(i + offset, vector(i)))
                End If
            Next

            If list.Count = 0 Then
                ' 全零向量：保留一个 0 值节点，避免下游读取 nodes(0) 时越界
                Return New Node() {New Node(offset, 0.0R)}
            End If

            Return list.ToArray
        End Function

        ''' <summary>
        ''' 从节点数组之中剔除值为 0 的维度（保持下标升序）。
        ''' </summary>
        ''' <param name="nodes">稠密或者已经稀疏的节点数组</param>
        Public Function Sparse(nodes As Node()) As Node()
            If nodes Is Nothing Then
                Return Nothing
            End If

            Dim list As New List(Of Node)(nodes.Length)

            For i As Integer = 0 To nodes.Length - 1
                If nodes(i).index > 0 AndAlso nodes(i).value <> 0.0R Then
                    Call list.Add(nodes(i))
                End If
            Next

            If list.Count = 0 Then
                Dim index As Integer = If(nodes.Length > 0 AndAlso nodes(0).index > 0, nodes(0).index, 1)

                Return New Node() {New Node(index, 0.0R)}
            End If

            Return list.ToArray
        End Function

        ''' <summary>
        ''' 建立「Pfam 编号 -&gt; 列号」索引，供稀疏行折叠使用。
        ''' </summary>
        ''' <remarks>
        ''' 训练前建立一次即可：<see cref="PfamEmbedding.Embed"/> 返回的是**稠密**
        ''' 字典（每个样本都带全部维度），逐表型现场查找列号会退化成
        ''' 「表型数 × 样本数 × 维度数」次查表，所以索引与稀疏行都只算一次。
        ''' </remarks>
        ''' <param name="dimensionNames">Pfam 词表（顺序即列号）</param>
        Public Function CreateDimensionIndex(dimensionNames As String()) As Dictionary(Of String, Integer)
            Dim index As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            If dimensionNames Is Nothing Then
                Return index
            End If

            For i As Integer = 0 To dimensionNames.Length - 1
                Dim id As String = dimensionNames(i)

                If Not String.IsNullOrEmpty(id) AndAlso Not index.ContainsKey(id) Then
                    index(id) = i
                End If
            Next

            Return index
        End Function

        ''' <summary>
        ''' 把一行「Pfam 编号 -&gt; 值」折叠成稀疏行：只保留非零维度，列号升序。
        ''' </summary>
        ''' <param name="profile">稠密或稀疏的丰度字典</param>
        ''' <param name="index">由 <see cref="CreateDimensionIndex"/> 建立的列号索引</param>
        Public Function ToSparseRow(profile As IDictionary(Of String, Double),
                                    index As Dictionary(Of String, Integer)) As Ipc.SparseFeatureRow

            If profile Is Nothing OrElse profile.Count = 0 OrElse index Is Nothing OrElse index.Count = 0 Then
                Return Ipc.SparseFeatureRow.Empty
            End If

            Dim slots As New List(Of Integer)(1024)
            Dim values As New List(Of Single)(1024)

            For Each item As KeyValuePair(Of String, Double) In profile
                If item.Value = 0.0R Then
                    Continue For
                End If

                Dim column As Integer = 0

                If Not index.TryGetValue(item.Key, column) Then
                    Continue For
                End If

                Call slots.Add(column)
                Call values.Add(CSng(item.Value))
            Next

            If slots.Count = 0 Then
                Return Ipc.SparseFeatureRow.Empty
            End If

            Dim columns As Integer() = slots.ToArray
            Dim numbers As Single() = values.ToArray

            ' 列号升序：读端可以顺序填充，也便于断言与后续压缩
            Call Array.Sort(columns, numbers)

            Return New Ipc.SparseFeatureRow With {
                .Indices = columns,
                .Values = numbers
            }
        End Function

    End Module
End Namespace
