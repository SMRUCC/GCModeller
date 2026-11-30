Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Brenda

    ''' <summary>
    ''' kcat 训练数据导出的选项。
    ''' </summary>
    Public Class BrendaKcatOptions

        ''' <summary>
        ''' 是否按（EC、登录号、底物）把多条条件差异记录折叠为中位数，默认开启。
        ''' </summary>
        ''' <remarks>
        ''' 训练表需要「一行一条可用样本」；同一蛋白同一底物在 BRENDA 里往往有 pH、温度、
        ''' 突变体等多条测量，折叠之后才不会让模型被重复样本带偏。
        ''' </remarks>
        Public Property Aggregate As Boolean = True

        ''' <summary>是否只保留带 UniProt 登录号的记录，默认开启（后续要靠登录号拼序列）。</summary>
        Public Property RequireAccession As Boolean = True

        ''' <summary>最多保留多少条告警，避免报告被刷屏。</summary>
        Public Property MaxWarnings As Integer = 200

    End Class

    ''' <summary>
    ''' 导出结果：富信息测量表 + KcatSample 兼容训练表。
    ''' </summary>
    Public Class BrendaKcatDataset

        ''' <summary>富信息测量表的行。</summary>
        Public Property Measurements As BrendaKcatMeasurementRow() = New BrendaKcatMeasurementRow() {}

        ''' <summary>与 <c>KcatSample</c> 列名一致的训练表行。</summary>
        Public Property Samples As BrendaKcatSampleRow() = New BrendaKcatSampleRow() {}

        ''' <summary>导出过程中的告警。</summary>
        Public Property Warnings As String() = New String() {}

        ''' <summary>因为缺少 UniProt 登录号而被跳过的测量数量。</summary>
        Public Property SkippedWithoutAccession As Integer

        ''' <summary>富信息测量表的文件默认名。</summary>
        Public Const MeasurementFileName As String = "brenda-kcat-measurements.csv"

        ''' <summary>训练表的文件默认名。</summary>
        Public Const SampleFileName As String = "brenda-kcat-samples.csv"

        ''' <summary>
        ''' 把两张表写入指定目录。
        ''' </summary>
        ''' <param name="outputDir">输出目录，不存在时会创建。</param>
        ''' <param name="measurementPath">实际写出的测量表路径。</param>
        ''' <param name="samplePath">实际写出的训练表路径。</param>
        Public Sub ExportTo(outputDir As String, ByRef measurementPath As String, ByRef samplePath As String)
            If String.IsNullOrWhiteSpace(outputDir) Then
                Throw New ArgumentException("输出目录不能为空", NameOf(outputDir))
            End If

            Call Directory.CreateDirectory(outputDir)

            measurementPath = Path.Combine(outputDir, MeasurementFileName)
            samplePath = Path.Combine(outputDir, SampleFileName)

            Call writeTable(Measurements, measurementPath)
            Call writeTable(Samples, samplePath)
        End Sub

        Private Shared Sub writeTable(Of T)(rows As IEnumerable(Of T), path As String)
            Dim list As List(Of T) = If(rows, New List(Of T)).ToList()

            If list.Count = 0 Then
                Call File.WriteAllText(path, "")
                Return
            End If

            Call Microsoft.VisualBasic.Data.Framework.Write_csv.SaveTo(list, path, tsv:=False, silent:=True)
        End Sub

        ''' <summary>返回导出结果的摘要。</summary>
        ''' <returns>包含两张表行数的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"measurements={Measurements.Length} samples={Samples.Length} " &
                   $"skipped(no accession)={SkippedWithoutAccession}"
        End Function

    End Class

    ''' <summary>
    ''' 把 BRENDA 的酶记录投影成 kcat 训练数据表。
    ''' </summary>
    ''' <remarks>
    ''' 本模块只做「模型 → 表格」的投影，不回头读文件；测序与 SMILES 补齐留给下游步骤。
    ''' </remarks>
    Public Module BrendaKcatDatasetBuilder

        ''' <summary>
        ''' 由酶记录构建两张导出表。
        ''' </summary>
        ''' <param name="records">BRENDA 酶记录。</param>
        ''' <param name="options">导出选项；为空时使用默认值。</param>
        ''' <returns>导出结果。</returns>
        Public Function Build(records As IEnumerable(Of BrendaEnzymeRecord),
                              Optional options As BrendaKcatOptions = Nothing) As BrendaKcatDataset
            If records Is Nothing Then Throw New ArgumentNullException(NameOf(records))

            Dim opt As BrendaKcatOptions = If(options, New BrendaKcatOptions())
            Dim rows As New List(Of BrendaKcatMeasurementRow)
            Dim warnings As New List(Of String)
            Dim skipped As Integer = 0

            For Each record As BrendaEnzymeRecord In records
                If record Is Nothing Then Continue For

                Dim proteinIds As String() = proteinIdsOf(record)

                If proteinIds.Length = 0 Then Continue For

                For Each kcat As BrendaMeasurement In record.MeasurementsOf(BrendaMeasurementKind.TurnoverNumber)
                    Dim owners As String() = If(kcat.ProteinIds Is Nothing OrElse kcat.ProteinIds.Length = 0,
                                                proteinIds,
                                                kcat.ProteinIds)

                    For Each proteinId As String In owners
                        Dim accession As String = record.AccessionOf(proteinId)

                        If opt.RequireAccession AndAlso String.IsNullOrWhiteSpace(accession) Then
                            skipped += 1
                            Continue For
                        End If

                        Call rows.Add(createRow(record, proteinId, accession, kcat, warnings))
                    Next
                Next
            Next

            Dim ordered As BrendaKcatMeasurementRow() = rows _
                .OrderBy(Function(row) row.EcNumber, StringComparer.Ordinal) _
                .ThenBy(Function(row) row.Uniprot, StringComparer.Ordinal) _
                .ThenBy(Function(row) row.Substrate, StringComparer.Ordinal) _
                .ThenBy(Function(row) row.ID, StringComparer.Ordinal) _
                .ToArray()

            Dim samples As BrendaKcatSampleRow()

            If opt.Aggregate Then
                samples = aggregate(ordered)
            Else
                samples = ordered.Select(AddressOf toSample).ToArray()
            End If

            Return New BrendaKcatDataset With {
                .Measurements = ordered,
                .Samples = samples,
                .SkippedWithoutAccession = skipped,
                .Warnings = warnings.Take(Math.Max(1, opt.MaxWarnings)).ToArray()
            }
        End Function

        ''' <summary>把一条测量表行转换为训练表行。</summary>
        Private Function toSample(row As BrendaKcatMeasurementRow) As BrendaKcatSampleRow
            Return New BrendaKcatSampleRow With {
                .ID = $"{row.EcNumber}|{row.Uniprot}|{row.Substrate}",
                .ProteinId = row.Uniprot,
                .Sequence = "",
                .Smiles = "",
                .ProductSmiles = "",
                .Direction = row.Direction,
                .EcNumber = row.EcNumber,
                .Kcat = row.Kcat,
                .Vmax = row.Vmax,
                .Km = row.Km
            }
        End Function

        ''' <summary>
        ''' 按（EC、登录号、底物）折叠多条测量：数值取中位数，方向按「不可逆优先」聚合。
        ''' </summary>
        Private Function aggregate(rows As BrendaKcatMeasurementRow()) As BrendaKcatSampleRow()
            Dim result As New List(Of BrendaKcatSampleRow)

            For Each bucket In rows.GroupBy(Function(row) (row.EcNumber, row.Uniprot, row.Substrate))
                Dim items As List(Of BrendaKcatMeasurementRow) = bucket.ToList()

                result.Add(New BrendaKcatSampleRow With {
                    .ID = $"{bucket.Key.EcNumber}|{bucket.Key.Uniprot}|{bucket.Key.Substrate}",
                    .ProteinId = bucket.Key.Uniprot,
                    .Sequence = "",
                    .Smiles = "",
                    .ProductSmiles = "",
                    .Direction = aggregateDirection(items),
                    .EcNumber = bucket.Key.EcNumber,
                    .Kcat = median(items.Select(Function(row) row.Kcat)),
                    .Vmax = median(items.Select(Function(row) row.Vmax)),
                    .Km = median(items.Select(Function(row) row.Km))
                })
            Next

            Return result.ToArray()
        End Function

        Private Function aggregateDirection(items As List(Of BrendaKcatMeasurementRow)) As Integer
            If items.Any(Function(row) row.Direction = 1) Then Return 1
            If items.Any(Function(row) row.Direction = 0) Then Return 0

            Return -1
        End Function

        ''' <summary>计算中位数，忽略缺失值；全部缺失时返回 <see cref="Double.NaN"/>。</summary>
        Private Function median(values As IEnumerable(Of Double)) As Double
            Dim list As List(Of Double) = values.Where(Function(v) Not Double.IsNaN(v) AndAlso
                                                                Not Double.IsInfinity(v) AndAlso v > 0) _
                .OrderBy(Function(v) v) _
                .ToList()

            If list.Count = 0 Then Return Double.NaN
            If list.Count Mod 2 = 1 Then Return list(list.Count \ 2)

            Return (list(list.Count \ 2 - 1) + list(list.Count \ 2)) / 2
        End Function

        ''' <summary>收集一条测量的全部关联蛋白质编号。</summary>
        Private Function proteinIdsOf(record As BrendaEnzymeRecord) As String()
            If record.Proteins Is Nothing Then Return New String() {}

            Return record.Proteins.Where(Function(p) p IsNot Nothing AndAlso Not String.IsNullOrEmpty(p.Id)) _
                .Select(Function(p) p.Id) _
                .ToArray()
        End Function

        ''' <summary>由一条 kcat 测量构造测量表行。</summary>
        Private Function createRow(record As BrendaEnzymeRecord, proteinId As String, accession As String,
                                   kcat As BrendaMeasurement, warnings As List(Of String)) As BrendaKcatMeasurementRow
            Dim substrate As String = If(kcat.Substrate, "")
            Dim reaction As BrendaReactionEntry = record.FindReactionBySubstrate(substrate)
            Dim products As String() = If(reaction Is Nothing, New String() {}, reaction.Products)

            ' 没有逐底物记录时不臆造产物：留空并在告警里说明，避免给训练集写入错误标签
            If reaction Is Nothing Then
                Call addWarning(warnings, $"EC {record.Id} protein #{proteinId}: no reaction matched for substrate '{substrate}'")
            End If
            Dim kmMatch As BrendaMeasurement = matchKm(record, proteinId, substrate)
            Dim molecularWeight As Double = record.MolecularWeightOf(proteinId)
            Dim specificActivity As Double = record.SpecificActivityOf(proteinId)
            Dim vmax As Double = BrendaValueSyntax.SpecificActivityToKcat(specificActivity, molecularWeight)
            Dim vmaxSource As String = ""

            If Not Double.IsNaN(vmax) Then
                vmaxSource = "specific-activity"
            ElseIf Not Double.IsNaN(specificActivity) Then
                vmaxSource = "specific-activity (no molecular weight)"
                Call addWarning(warnings, $"EC {record.Id} protein #{proteinId}: specific activity without molecular weight")
            End If

            Dim direction As Integer = record.DirectionOf(proteinId)

            If direction < 0 Then
                Call addWarning(warnings, $"EC {record.Id} protein #{proteinId}: reaction direction is unknown")
            End If

            Dim km As Double = If(kmMatch Is Nothing, Double.NaN, kmMatch.Value)

            If kmMatch Is Nothing Then
                Call addWarning(warnings, $"EC {record.Id} protein #{proteinId}: no Km matched for substrate '{substrate}'")
            End If

            If Not String.IsNullOrEmpty(kcat.Warning) Then
                Call addWarning(warnings, $"EC {record.Id} kcat: {kcat.Warning}")
            End If

            Return New BrendaKcatMeasurementRow With {
                .ID = $"{record.Id}|{accession}|{substrate}|{proteinId}",
                .EcNumber = record.Id,
                .ProteinIndex = proteinId,
                .Uniprot = accession,
                .Organism = If(record.GetProtein(proteinId)?.Organism, ""),
                .Substrate = substrate,
                .Products = String.Join(";", products),
                .Reaction = If(reaction?.Equation, ""),
                .Direction = direction,
                .Kcat = kcat.Value,
                .KcatUnit = kcat.Unit,
                .KcatRaw = kcat.RawValue,
                .Km = km,
                .KmUnit = If(kmMatch Is Nothing, BrendaValueSyntax.KmUnit, kmMatch.Unit),
                .KmRaw = If(kmMatch Is Nothing, "", kmMatch.RawValue),
                .Vmax = vmax,
                .VmaxSource = vmaxSource,
                .SpecificActivity = specificActivity,
                .MolecularWeight = molecularWeight,
                .ReferenceIds = String.Join(";", If(kcat.References, New String() {})),
                .Comment = kcat.Comment,
                .Warning = kcat.Warning
            }
        End Function

        ''' <summary>
        ''' 为指定蛋白质与底物匹配 Km 测量：优先同名底物，其次通用条目。
        ''' </summary>
        Private Function matchKm(record As BrendaEnzymeRecord, proteinId As String,
                                 substrate As String) As BrendaMeasurement
            Dim candidates As List(Of BrendaMeasurement) = record.MeasurementsOf(BrendaMeasurementKind.Km) _
                .Where(Function(item) item.AppliesTo(proteinId)) _
                .ToList()

            If candidates.Count = 0 Then Return Nothing

            Dim exact As List(Of BrendaMeasurement) = candidates _
                .Where(Function(item) String.Equals(If(item.Substrate, ""), If(substrate, ""),
                                                    StringComparison.OrdinalIgnoreCase)) _
                .ToList()

            If exact.Count > 0 Then
                Return exact.OrderByDescending(Function(item) item.Value).First()
            End If

            Dim generic As List(Of BrendaMeasurement) = candidates _
                .Where(Function(item) String.IsNullOrWhiteSpace(item.Substrate)) _
                .ToList()

            If generic.Count > 0 Then Return generic.First()

            Return Nothing
        End Function

        Private Sub addWarning(warnings As List(Of String), warning As String)
            If String.IsNullOrEmpty(warning) Then Return
            If warnings.Contains(warning) Then Return

            Call warnings.Add(warning)
        End Sub

    End Module

End Namespace
