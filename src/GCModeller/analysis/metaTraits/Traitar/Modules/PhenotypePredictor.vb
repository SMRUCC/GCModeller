' ============================================================================
' PhenotypePredictor.vb
'
' 预测引擎（替代旧的 EnsembleVoting.vb）：
' 重构之后每一种表型只对应一个 SVM 模型实例，因此不再需要「多个 C 参数的
' 子模型投票委员会」，直接逐表型调用各自模型的 Prediction.Predict 即可。
' ============================================================================

Imports Microsoft.VisualBasic.ApplicationServices.Terminal.ProgressBar.Tqdm
Imports Microsoft.VisualBasic.MachineLearning
Imports SMRUCC.genomics.ProteinModel

Namespace Traitar.Modules

    ''' <summary>
    ''' 基因组表型预测器
    ''' </summary>
    Public Class PhenotypePredictor

        ''' <summary>模型仓库（含 Pfam 词表与编码配置）</summary>
        Public Property Loader As ModelLoader

        Sub New(loader As ModelLoader)
            Me.Loader = loader
        End Sub

        ''' <summary>
        ''' 从一个基因组的蛋白质组 Pfam 注释出发预测其全部表型
        ''' </summary>
        ''' <param name="proteins">该基因组所预测出来的蛋白质组 Pfam 注释</param>
        ''' <returns>每一种表型所对应的预测结果</returns>
        Public Iterator Function PredictGenome(proteins As IEnumerable(Of PfamString)) As IEnumerable(Of TraitPrediction)
            If Loader Is Nothing OrElse Loader.Embedding Is Nothing Then
                Return
            End If

            Dim profile As Dictionary(Of String, Double) = Loader.Embedding.EmbedProteins(proteins)

            For Each pred As TraitPrediction In PredictGenome(profile)
                Yield pred
            Next
        End Function

        ''' <summary>
        ''' 使用已经归一化之后的 Pfam 丰度向量预测其全部表型
        ''' </summary>
        ''' <param name="profile">Pfam 编号 -> 归一化丰度值</param>
        Public Iterator Function PredictGenome(profile As IDictionary(Of String, Double)) As IEnumerable(Of TraitPrediction)
            If Loader Is Nothing OrElse Loader.Embedding Is Nothing Then
                Return
            End If

            For Each pred As TraitPrediction In PredictAll(profile)
                Yield pred
            Next
        End Function

        ''' <summary>
        ''' 预测全部表型（默认按表型维并行）。
        ''' </summary>
        ''' <param name="profile">Pfam 编号 -> 归一化丰度值</param>
        ''' <param name="parallel">是否并行预测；默认开启</param>
        ''' <remarks>
        ''' 懒加载（<see cref="ModelLoader.Lazy"/>）模式下逐个从磁盘读出模型、预测之后
        ''' 立即丢弃，因此只适合单个基因组；批量基因组请使用 <see cref="PredictMany"/>。
        ''' </remarks>
        Public Function PredictAll(profile As IDictionary(Of String, Double),
                                   Optional parallel As Boolean = True) As TraitPrediction()

            If Loader Is Nothing OrElse Loader.Embedding Is Nothing Then
                Return New TraitPrediction() {}
            End If

            Dim nodes As SVM.Node() = Loader.Embedding.ToNodes(profile)

            If Loader.Lazy Then
                Dim names As String() = Loader.ModelNames()
                Dim lazily As TraitPrediction() = New TraitPrediction(names.Length - 1) {}
                Dim bar As ProgressBar = Nothing

                Call "predict with lazy model loader.".debug

                For Each i As Integer In TqdmWrapper.Range(0, names.Length, bar:=bar)
                    Dim model As Models.PhenotypeModel = Loader.GetModel(names(i))

                    If model IsNot Nothing Then
                        lazily(i) = model.Predict(nodes)
                    End If

                    Call bar.SetLabel(names(i))
                Next

                Return lazily
            Else
                Dim models As Models.PhenotypeModel() = Loader.Models.Values.ToArray()
                Dim results As TraitPrediction() = New TraitPrediction(models.Length - 1) {}

                If parallel AndAlso models.Length > 1 Then
                    Call "make trait prediction with parallel threads.".debug
                    Call System.Threading.Tasks.Parallel.For(0, models.Length,
                        Sub(i)
                            results(i) = models(i).Predict(nodes)
                        End Sub)
                Else
                    Dim bar As ProgressBar = Nothing

                    Call "make phenotype trait prediction:".debug

                    For i As Integer = 0 To models.Length - 1
                        If models(i).Trait IsNot Nothing Then
                            Call bar.SetLabel(models(i).Trait.ToString)
                        End If

                        results(i) = models(i).Predict(nodes)
                    Next
                End If

                Return results
            End If
        End Function

        ''' <summary>
        ''' 批量预测多个基因组：**外层循环走模型、内层循环走基因组**。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 如果按「基因组外层」循环，每预测一个基因组都需要把全部表型模型载入内存
        ''' （2652 个模型约 20GB）；翻转循环之后，同一时刻内存里只有一个模型，
        ''' 峰值与表型总数无关。前提是 <see cref="ModelLoader.Lazy"/> 为 True，
        ''' 或者调用方自行保证模型数量可控。
        ''' </para>
        ''' <para>
        ''' 全部基因组的特征节点会常驻内存（每个基因组约 维度 × 16 字节），
        ''' 1195 个基因组 × 8000 维约 150MB，属于可接受的开销。
        ''' </para>
        ''' </remarks>
        ''' <param name="profiles">基因组名 -> Pfam 归一化丰度向量</param>
        ''' <param name="parallel">是否按基因组并行预测</param>
        ''' <param name="traitFilter">
        ''' 只预测这些表型（按名字精确匹配）；为 <c>Nothing</c> 或空集合时预测全部。
        ''' 被过滤掉的表型不会被 <see cref="ModelLoader.GetModel"/> 读取，
        ''' 因此模型包数量从「全部表型」降到「筛选后的表型数」。
        ''' </param>
        ''' <returns>基因组名 -> 该基因组的全部表型预测结果（顺序与模型索引一致）</returns>
        Public Function PredictMany(profiles As IDictionary(Of String, IDictionary(Of String, Double)),
                                    Optional parallel As Boolean = True,
                                    Optional traitFilter As String() = Nothing) As Dictionary(Of String, TraitPrediction())

            Dim output As New Dictionary(Of String, TraitPrediction())(StringComparer.Ordinal)

            If Loader Is Nothing OrElse Loader.Embedding Is Nothing OrElse profiles Is Nothing Then
                Return output
            End If

            Dim names As String() = profiles.Keys.ToArray()

            If names.Length = 0 Then
                Return output
            End If

            Dim nodes As Microsoft.VisualBasic.MachineLearning.SVM.Node()() = New Microsoft.VisualBasic.MachineLearning.SVM.Node(names.Length - 1)() {}

            ' 稀疏/稠密节点展开是纯 CPU 操作（每个基因组 × 词表维度），按基因组并行
            If parallel AndAlso names.Length > 1 Then
                Call System.Threading.Tasks.Parallel.For(0, names.Length,
                    Sub(i)
                        nodes(i) = Loader.Embedding.ToNodes(profiles(names(i)))
                    End Sub)
            Else
                For i As Integer = 0 To names.Length - 1
                    nodes(i) = Loader.Embedding.ToNodes(profiles(names(i)))
                Next
            End If

            Dim traits As String() = Loader.ModelNames()

            If traitFilter IsNot Nothing AndAlso traitFilter.Length > 0 Then
                ' 只保留指定的表型：后面按名字逐个 GetModel，未选中的模型包不会被读盘
                Dim wanted As New HashSet(Of String)(traitFilter, StringComparer.Ordinal)

                traits = traits.Where(Function(name) wanted.Contains(name)).ToArray()
            End If

            Dim slots As New Dictionary(Of String, Integer)(StringComparer.Ordinal)
            Dim results As TraitPrediction()() = New TraitPrediction(names.Length - 1)() {}

            For i As Integer = 0 To names.Length - 1
                results(i) = New TraitPrediction(traits.Length - 1) {}
            Next

            For i As Integer = 0 To traits.Length - 1
                slots(traits(i)) = i
            Next

            Dim bar As ProgressBar = Nothing

            ' 模型外层：按名字逐个读取（懒加载模式用完即弃），同一时刻内存里只有一个模型。
            ' 未训练成功的表型同样产出结果（status = skipped），
            ' 否则下游按「模型数量」对齐时会读到空槽位
            For Each trait_name As String In TqdmWrapper.Wrap(traits, bar:=bar)
                Dim model As Models.PhenotypeModel = Loader.GetModel(trait_name)

                Call bar.SetLabel(trait_name)

                If model Is Nothing OrElse model.Trait Is Nothing Then
                    Continue For
                End If

                Dim slot As Integer = slots(trait_name)

                If parallel AndAlso names.Length > 1 Then
                    Call System.Threading.Tasks.Parallel.For(0, names.Length,
                        Sub(i)
                            results(i)(slot) = model.Predict(nodes(i))
                        End Sub)
                Else
                    For i As Integer = 0 To names.Length - 1
                        results(i)(slot) = model.Predict(nodes(i))
                    Next
                End If
            Next

            For i As Integer = 0 To names.Length - 1
                output(names(i)) = results(i)
            Next

            Return output
        End Function

        ''' <summary>
        ''' 只预测某一种指定的表型
        ''' </summary>
        Public Function PredictTrait(trait_name As String, profile As IDictionary(Of String, Double)) As TraitPrediction
            Dim model As Models.PhenotypeModel = Loader.GetModel(trait_name)

            If model Is Nothing Then
                Return Nothing
            End If
            If Loader.Embedding Is Nothing Then
                Return Nothing
            End If

            Return model.Predict(profile, Loader.Embedding)
        End Function

        ''' <summary>
        ''' 只预测某一种指定的表型（直接传入蛋白质组 Pfam 注释）
        ''' </summary>
        Public Function PredictTrait(trait_name As String,
                                     proteins As IEnumerable(Of PfamString)) As TraitPrediction

            If Loader Is Nothing OrElse Loader.Embedding Is Nothing Then
                Return Nothing
            End If

            Return PredictTrait(trait_name, Loader.Embedding.EmbedProteins(proteins))
        End Function

        ''' <summary>
        ''' 预测全部表型，并按照置信度从高到低排序（回归模型排在最后）
        ''' </summary>
        Public Function PredictSorted(profile As IDictionary(Of String, Double)) As TraitPrediction()
            Dim list As List(Of TraitPrediction) = PredictAll(profile).ToList

            list.Sort(Function(a, b)
                          If a Is Nothing Then Return 1
                          If b Is Nothing Then Return -1

                          Dim ra As Integer = If(a.IsRegression(), 1, 0)
                          Dim rb As Integer = If(b.IsRegression(), 1, 0)

                          If ra <> rb Then
                              Return ra.CompareTo(rb)
                          End If

                          Return -a.confidence.CompareTo(b.confidence)
                      End Function)

            Return list.ToArray
        End Function

    End Class
End Namespace
