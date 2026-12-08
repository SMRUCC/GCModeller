' ============================================================================
' StrainResourceProfile.vb
'
' 单个菌株的资源交换画像：从表型预测报告（ReportJSON）中提取
' 「能够提供哪些资源」与「需要哪些资源」，并保留原始的表型名作为证据。
' ============================================================================

Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.Analysis.metaTraits.Traitar

Namespace CrossFeed

    ''' <summary>
    ''' 单个菌株的资源交换画像
    ''' </summary>
    Public Class StrainResourceProfile

        ''' <summary>
        ''' 菌株名称（已经剥离文件扩展名）
        ''' </summary>
        Public Property strain As String

        ''' <summary>
        ''' 该菌株能够处理或者释放的资源，value 为预测置信度
        ''' </summary>
        Public Property provides As Dictionary(Of String, Double)

        ''' <summary>
        ''' 该菌株需要或者能够利用的资源，value 为预测置信度
        ''' </summary>
        Public Property consumes As Dictionary(Of String, Double)

        ''' <summary>
        ''' 资源名称到原始表型名的映射，用于回溯边的证据
        ''' </summary>
        Public Property evidence As Dictionary(Of String, String())

        ''' <summary>
        ''' 从一份表型预测报告构建资源画像
        ''' </summary>
        ''' <param name="strain">菌株名称</param>
        ''' <param name="report">该菌株的全部表型预测结果</param>
        ''' <param name="rules">判定规则集</param>
        ''' <param name="expandProducts">是否按照水解 / 降解底物的产物表扩展提供方能力</param>
        Public Shared Function FromReport(strain As String,
                                          report As ReportJSON(),
                                          rules As CrossFeedRules,
                                          Optional expandProducts As Boolean = True) As StrainResourceProfile

            Dim provides As New Dictionary(Of String, Double)
            Dim consumes As New Dictionary(Of String, Double)
            Dim evidence As New Dictionary(Of String, List(Of String))

            For Each trait As ReportJSON In report.SafeQuery
                If trait Is Nothing OrElse Not isPresent(trait) Then
                    Continue For
                End If

                Dim id As String = trait.phenotypeId

                If String.IsNullOrWhiteSpace(id) Then
                    Continue For
                End If

                Dim idx As Integer = id.IndexOf(":"c)

                If idx <= 0 Then
                    Continue For
                End If

                Dim prefix As String = id.Substring(0, idx).Trim.ToLower
                Dim substrate As String = CrossFeedRules.Normalize(id.Substring(idx + 1))

                If String.IsNullOrEmpty(substrate) Then
                    Continue For
                End If

                Dim r As CrossFeedRule = rules.GetRule(prefix)

                If r.role = TraitRole.Provider OrElse r.role = TraitRole.Both Then
                    Call addResource(provides, substrate, trait.confidence)
                    Call addEvidence(evidence, substrate, id)

                    If expandProducts AndAlso r.expandProducts Then
                        For Each product As String In rules.GetProducts(substrate)
                            Call addResource(provides, product, trait.confidence)
                            Call addEvidence(evidence, product, id)
                        Next
                    End If
                End If

                If r.role = TraitRole.Consumer OrElse r.role = TraitRole.Both Then
                    Call addResource(consumes, substrate, trait.confidence)
                    Call addEvidence(evidence, substrate, id)
                End If
            Next

            Return New StrainResourceProfile With {
                .strain = CleanName(strain),
                .provides = provides,
                .consumes = consumes,
                .evidence = evidence.ToDictionary(Function(a) a.Key, Function(a) a.Value.Distinct.ToArray)
            }
        End Function

        ''' <summary>
        ''' 剥离 ``lapply(basename(files), ...)`` 所产生的文件扩展名
        ''' </summary>
        Public Shared Function CleanName(name As String) As String
            If String.IsNullOrWhiteSpace(name) Then
                Return ""
            End If

            Dim s As String = name.Trim

            For Each ext As String In {".jsonl", ".json", ".csv", ".tsv", ".txt"}
                If s.EndsWith(ext, StringComparison.OrdinalIgnoreCase) Then
                    Return s.Substring(0, s.Length - ext.Length)
                End If
            Next

            Return s
        End Function

        ''' <summary>
        ''' 表型是否被预测为阳性：只认 ``true``，其余（false / 类别标签 / 数值）一律忽略
        ''' </summary>
        Private Shared Function isPresent(trait As ReportJSON) As Boolean
            If Not String.IsNullOrWhiteSpace(trait.predict) Then
                Return trait.predict.Trim.Equals("true", StringComparison.OrdinalIgnoreCase)
            End If

            Return trait.result = PredictionResults.TRUE
        End Function

        Private Shared Sub addResource(table As Dictionary(Of String, Double), key As String, confidence As Double)
            If table.ContainsKey(key) Then
                If confidence > table(key) Then
                    table(key) = confidence
                End If
            Else
                table(key) = confidence
            End If
        End Sub

        Private Shared Sub addEvidence(table As Dictionary(Of String, List(Of String)), key As String, traitName As String)
            If Not table.ContainsKey(key) Then
                table(key) = New List(Of String)
            End If

            Call table(key).Add(traitName)
        End Sub

        Public Overrides Function ToString() As String
            Return $"{strain}: provides={provides.Count}, consumes={consumes.Count}"
        End Function

    End Class

End Namespace
