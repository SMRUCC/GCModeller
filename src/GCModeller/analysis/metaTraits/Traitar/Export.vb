' ============================================================================
' Export.vb
'
' 把表型预测结果导出为 JSON 报告表。
' ============================================================================

Imports System.Runtime.CompilerServices

Namespace Traitar

    Public Module Export

        ''' <summary>
        ''' 把表型预测结果合并上模型的元数据，生成最终的报告表
        ''' </summary>
        ''' <param name="predictions">表型预测结果</param>
        ''' <param name="models">模型仓库，用于补充交叉验证得分与关键特征</param>
        <Extension>
        Public Iterator Function ResultTable(predictions As IEnumerable(Of TraitPrediction),
                                             models As ModelLoader) As IEnumerable(Of ReportJSON)

            For Each pred As TraitPrediction In predictions
                ' 懒加载/流式预测时可能残留空槽位，直接跳过而不是抛出空引用
                If pred Is Nothing Then
                    Continue For
                End If

                Yield ToReport(pred, models)
            Next
        End Function

        ''' <summary>
        ''' 把单条表型预测结果转换为报告记录
        ''' </summary>
        ''' <param name="prediction">单条表型预测结果</param>
        ''' <param name="models">模型仓库，用于补充交叉验证得分与关键特征</param>
        Public Function ToReport(prediction As TraitPrediction, models As ModelLoader) As ReportJSON
            If prediction Is Nothing Then
                Return Nothing
            End If

            Dim report As ReportJSON = createReport(prediction)

            If models IsNot Nothing Then
                Dim model As Models.PhenotypeModel = models.GetModel(prediction.trait_name)

                If model IsNot Nothing Then
                    report.cvScore = model.CVScore
                    report.sampleCount = model.SampleCount
                    report.KeyFeatures = model.KeyFeatures
                End If
            End If

            Return report
        End Function

        ''' <summary>
        ''' 把单条表型预测结果转换为报告记录，元数据取自 index.json 的索引记录。
        ''' </summary>
        ''' <param name="prediction">单条表型预测结果</param>
        ''' <param name="item">
        ''' 该表型的索引记录（包含 cvScore / sampleCount / keyFeatures）。
        ''' 走索引而不是 <see cref="ModelLoader.GetModel"/>，可以避免批量预测时
        ''' 每处理一条预测就重新读一次模型包。
        ''' </param>
        Public Function ToReport(prediction As TraitPrediction, item As PhenotypeModelIndex) As ReportJSON
            If prediction Is Nothing Then
                Return Nothing
            End If

            Dim report As ReportJSON = createReport(prediction)

            If item IsNot Nothing Then
                report.cvScore = item.cvScore
                report.sampleCount = item.sampleCount
                report.KeyFeatures = item.keyFeatures
            End If

            Return report
        End Function

        ''' <summary>只由预测结果本身构成的报告记录（不含模型元数据）</summary>
        Private Function createReport(prediction As TraitPrediction) As ReportJSON
            Return New ReportJSON With {
                .phenotypeId = prediction.trait_name,
                .accession = prediction.trait_name,
                .category = $"{prediction.group_1}/{prediction.group_2}",
                .unit = prediction.unit,
                .data_type = prediction.data_type,
                .predict = prediction.predict,
                .result = prediction.GetBooleanResult(),
                .confidence = prediction.confidence,
                .score = prediction.score,
                .votes = prediction.votes,
                .status = prediction.status
            }
        End Function

    End Module
End Namespace
