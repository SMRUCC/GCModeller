Imports Microsoft.VisualBasic.Data.Framework
Imports Microsoft.VisualBasic.Linq
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner

Namespace Data

    ''' <summary>
    ''' 细胞级元数据：barcode → 任意列。列名与取值<b>完全由数据集决定</b>。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 元数据表用 <see cref="SampleInfo"/> 承载（与 ExperimentDesigner 的模板一致），
    ''' 通过 <c>LoadCsv(Of SampleInfo)</c> 反序列化：<c>ID</c>/<c>sample_name</c>/<c>sample_info</c>
    ''' 落到强类型属性，其余列（什么名字都可以）由读取器自动收进
    ''' <see cref="SampleInfo.metadata"/> 字典。
    ''' </para>
    ''' <para>
    ''' <b>本类型不认识任何具体列名</b>：不假设"分期"、"组织类型"、"患者"、"批次"的存在，
    ''' 也不做任何"哪一组算对照"的推断。要挑细胞，就由调用方给出
    ''' <see cref="Selection"/>；要统计，就由调用方给出列名。
    ''' </para>
    ''' <para>
    ''' <b>为什么保留原始 <see cref="SampleInfo"/> 而不是先拍平成 POCO</b>：不同数据集的列并不统一，
    ''' 拍平会丢掉未知列；保留下字典之后，<see cref="ValueOf"/> 可以按名字取任意列，
    ''' 而强类型字段（ID / sample_name）仍然可用。
    ''' </para>
    ''' </remarks>
    Public Class CellMetadata

        ''' <summary>元数据表的原始记录（顺序与 CSV 行序一致）。</summary>
        Public Property Samples As SampleInfo()

        ''' <summary>barcode → 记录下标。</summary>
        Dim m_index As Dictionary(Of String, Integer)

        ''' <summary>列名（惰性构建并缓存）。</summary>
        Dim m_columns As String()

        ''' <summary>记录数。</summary>
        Public ReadOnly Property Count As Integer
            Get
                Return If(Samples Is Nothing, 0, Samples.Length)
            End Get
        End Property

        Sub New()
        End Sub

        Sub New(metadata As IEnumerable(Of SampleInfo))
            Samples = metadata.SafeQuery.ToArray
            Call BuildIndex()
        End Sub

        ''' <summary>从 CSV 反序列化元数据表。</summary>
        ''' <param name="path">元数据 CSV 路径（首行为表头）</param>
        Public Shared Function Load(path As String) As CellMetadata
            If String.IsNullOrWhiteSpace(path) Then
                Throw New ArgumentException("the metadata path is empty", NameOf(path))
            End If

            Dim records As List(Of SampleInfo) = path.LoadCsv(Of SampleInfo)(mute:=True)
            Dim metadata As New CellMetadata With {
                .Samples = records.ToArray
            }

            metadata.BuildIndex()

            Return metadata
        End Function

        ''' <summary>从 CSV 文本解析（模型包内部条目复用它，避免写临时文件）。</summary>
        ''' <param name="csv">带表头的 CSV 文本</param>
        Public Shared Function Parse(csv As String) As CellMetadata
            If csv Is Nothing Then
                Throw New ArgumentNullException(NameOf(csv))
            End If

            Dim lines As String() = csv.Split({ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
            Dim records As SampleInfo() = lines.LoadStream(Of SampleInfo)().ToArray
            Dim metadata As New CellMetadata With {
                .Samples = records
            }

            metadata.BuildIndex()

            Return metadata
        End Function

        Private Sub BuildIndex()
            m_index = New Dictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To Count - 1
                Dim key As String = Samples(i).ID

                If String.IsNullOrEmpty(key) Then
                    Continue For
                End If
                If Not m_index.ContainsKey(key) Then
                    m_index(key) = i
                End If
            Next
        End Sub

        ''' <summary>按 barcode 查记录；找不到返回 <c>Nothing</c>。</summary>
        Public Function Find(barcode As String) As SampleInfo
            Dim i As Integer = -1

            If barcode Is Nothing OrElse m_index Is Nothing Then
                Return Nothing
            End If
            If Not m_index.TryGetValue(barcode, i) Then
                Return Nothing
            End If

            Return Samples(i)
        End Function

        ''' <summary>
        ''' 全部列名（<c>ID</c> / <c>sample_name</c> / <c>sample_info</c> + 有值的强类型附加列 +
        ''' 元数据字典的键，按首次出现顺序去重）。
        ''' </summary>
        ''' <remarks>
        ''' <para>
        ''' 模型包按这份列集写 <c>cells.csv</c>，因此未知列不会在 save/load 往返中丢失。
        ''' </para>
        ''' <para>
        ''' <c>SampleInfo</c> 自身的强类型列（<c>batch</c> / <c>injectionOrder</c> / <c>color</c> /
        ''' <c>shape</c>）与元数据字典同名时，只会以强类型列的形式出现一次——
        ''' 否则 CSV 读取器会把它们吸收进属性，往返之后列集就不对称了。
        ''' </para>
        ''' </remarks>
        Public ReadOnly Property Columns As String()
            Get
                If m_columns Is Nothing Then
                    Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                    Dim names As New List(Of String)

                    For Each name As String In {"ID", "sample_name", "sample_info"}
                        Call seen.Add(name)
                        Call names.Add(name)
                    Next

                    ' 强类型附加列：只在真的有值的时候出现
                    Dim extras As New List(Of String)

                    For i As Integer = 0 To Count - 1
                        Dim info As SampleInfo = Samples(i)

                        If info Is Nothing Then
                            Continue For
                        End If

                        If info.batch <> 0 AndAlso extras.IndexOf("batch") < 0 Then
                            Call extras.Add("batch")
                        End If
                        If info.injectionOrder <> 0 AndAlso extras.IndexOf("injectionOrder") < 0 Then
                            Call extras.Add("injectionOrder")
                        End If
                        If Not String.IsNullOrEmpty(info.color) AndAlso extras.IndexOf("color") < 0 Then
                            Call extras.Add("color")
                        End If
                        If Not String.IsNullOrEmpty(info.shape) AndAlso extras.IndexOf("shape") < 0 Then
                            Call extras.Add("shape")
                        End If
                    Next

                    For Each name As String In extras
                        If seen.Add(name) Then
                            Call names.Add(name)
                        End If
                    Next

                    For i As Integer = 0 To Count - 1
                        Dim info As SampleInfo = Samples(i)

                        If info?.metadata Is Nothing Then
                            Continue For
                        End If

                        For Each key As String In info.metadata.Keys
                            If String.IsNullOrEmpty(key) OrElse IsTypedColumn(key) Then
                                Continue For
                            End If
                            If seen.Add(key) Then
                                Call names.Add(key)
                            End If
                        Next
                    Next

                    m_columns = names.ToArray
                End If

                Return DirectCast(m_columns.Clone(), String())
            End Get
        End Property

        ''' <summary>该列名是否由 <see cref="SampleInfo"/> 的强类型属性承载。</summary>
        Public Shared Function IsTypedColumn(name As String) As Boolean
            Select Case If(name, "").ToLowerInvariant()
                Case "id", "sample_name", "sample_info", "batch", "injectionorder", "color", "shape"
                    Return True
                Case Else
                    Return False
            End Select
        End Function

        ''' <summary>取某条记录的某个字段（先查强类型，再查 <c>metadata</c>）。</summary>
        Public Shared Function ValueOf(info As SampleInfo, name As String) As String
            If info Is Nothing OrElse String.IsNullOrEmpty(name) Then
                Return Nothing
            End If

            Select Case name.ToLowerInvariant()
                Case "id"
                    Return info.ID
                Case "sample_name"
                    Return info.sample_name
                Case "sample_info"
                    Return info.sample_info
                Case "batch"
                    Return CStr(info.batch)
                Case "injectionorder"
                    Return CStr(info.injectionOrder)
                Case "color"
                    Return info.color
                Case "shape"
                    Return info.shape
            End Select

            Dim value As String = Nothing

            If info.metadata IsNot Nothing Then
                If info.metadata.TryGetValue(name, value) Then
                    Return value
                End If

                ' CSV 读取器不一定保证列名大小写一致，这里做一次大小写不敏感的回退查找
                For Each key As String In info.metadata.Keys
                    If String.Equals(key, name, StringComparison.OrdinalIgnoreCase) Then
                        Return info.metadata(key)
                    End If
                Next
            End If

            Return Nothing
        End Function

        ''' <summary>某个 barcode 的字段值。</summary>
        Public Function Field(barcode As String, name As String) As String
            Return ValueOf(Find(barcode), name)
        End Function

        ''' <summary>某列的取值是否等价于"未标注"。</summary>
        ''' <remarks>
        ''' 观察性数据里未标注的写法五花八门，这里统一成一个白名单；
        ''' 它是<b>数据清洗约定</b>，与具体列的含义无关（任何列都可以用）。
        ''' </remarks>
        Public Shared Function IsMissingValue(value As String) As Boolean
            If String.IsNullOrWhiteSpace(value) Then
                Return True
            End If

            Select Case value.Trim().ToUpperInvariant()
                Case "NA", "N/A", "NAN", "NULL", "UNKNOWN", "-"
                    Return True
                Case Else
                    Return False
            End Select
        End Function

        ''' <summary>某列的取值去重（保持首次出现顺序，空值丢弃）。</summary>
        ''' <param name="field">列名</param>
        Public Function DistinctValues(field As String) As String()
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim values As New List(Of String)

            For i As Integer = 0 To Count - 1
                Dim value As String = If(ValueOf(Samples(i), field), "").Trim()

                If value.Length > 0 AndAlso seen.Add(value) Then
                    Call values.Add(value)
                End If
            Next

            Return values.ToArray
        End Function

        ''' <summary>某列取值 → barcode 列表（缺失的取值归入空串键；保持表内顺序）。</summary>
        Public Function GroupMembers(field As String) As Dictionary(Of String, String())
            Dim groups As New Dictionary(Of String, List(Of String))(StringComparer.OrdinalIgnoreCase)

            For i As Integer = 0 To Count - 1
                Dim value As String = If(ValueOf(Samples(i), field), "").Trim()
                Dim members As List(Of String) = Nothing

                If Not groups.TryGetValue(value, members) Then
                    members = New List(Of String)
                    groups(value) = members
                End If

                Call members.Add(Samples(i).ID)
            Next

            Dim result As New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)

            For Each pair As KeyValuePair(Of String, List(Of String)) In groups
                result(pair.Key) = pair.Value.ToArray
            Next

            Return result
        End Function

        ''' <summary>命中选择器的全部 barcode（保持表内顺序）。</summary>
        Public Function BarcodesWhere(selection As Selection) As String()
            If selection Is Nothing Then
                Throw New ArgumentNullException(NameOf(selection))
            End If

            Dim result As New List(Of String)

            For i As Integer = 0 To Count - 1
                Dim barcode As String = Samples(i).ID

                If String.IsNullOrEmpty(barcode) Then
                    Continue For
                End If
                If selection.Matches(ValueOf(Samples(i), selection.Field)) Then
                    Call result.Add(barcode)
                End If
            Next

            Return result.ToArray
        End Function

        ''' <summary>同时命中选择器集合的 barcode（逻辑与，保持表内顺序）。</summary>
        Public Function BarcodesWhere(selections As Selection()) As String()
            Dim filters As Selection() = If(selections, New Selection() {})

            If filters.Length = 0 Then
                Dim all As New List(Of String)

                For i As Integer = 0 To Count - 1
                    Call all.Add(Samples(i).ID)
                Next

                Return all.ToArray
            End If
            If filters.Length = 1 Then
                Return BarcodesWhere(filters(0))
            End If

            Dim result As New List(Of String)

            For i As Integer = 0 To Count - 1
                Dim barcode As String = Samples(i).ID

                If String.IsNullOrEmpty(barcode) Then
                    Continue For
                End If

                Dim hit As Boolean = True

                For Each filter As Selection In filters
                    If Not filter.Matches(ValueOf(Samples(i), filter.Field)) Then
                        hit = False
                        Exit For
                    End If
                Next

                If hit Then
                    Call result.Add(barcode)
                End If
            Next

            Return result.ToArray
        End Function

        ''' <summary>按选择器集合过滤给定的 barcode 列表（保持输入顺序）。</summary>
        ''' <param name="cells">候选 barcode</param>
        ''' <param name="selections">选择器集合；空表示不过滤</param>
        Public Function Filter(cells As String(), selections As Selection()) As String()
            Dim filters As Selection() = If(selections, New Selection() {})

            If filters.Length = 0 Then
                Return If(cells, New String() {})
            End If

            Dim result As New List(Of String)

            For Each barcode As String In If(cells, New String() {})
                Dim info As SampleInfo = Find(barcode)

                If info Is Nothing Then
                    Continue For
                End If

                Dim hit As Boolean = True

                For Each selection As Selection In filters
                    If Not selection.Matches(ValueOf(info, selection.Field)) Then
                        hit = False
                        Exit For
                    End If
                Next

                If hit Then
                    Call result.Add(barcode)
                End If
            Next

            Return result.ToArray
        End Function

        ''' <summary>
        ''' 交叉统计：给定列的组合 → 细胞数（TSV，首行为表头）。
        ''' </summary>
        ''' <param name="fields">参与交叉的列名（调用方决定，几个都可以）</param>
        ''' <exception cref="ArgumentException">没有给出列名</exception>
        Public Function CrossTab(fields As String()) As String
            Dim names As String() = If(fields, New String() {})

            If names.Length = 0 Then
                Throw New ArgumentException("at least one metadata column is required", NameOf(fields))
            End If

            Dim table As New SortedDictionary(Of String, Integer)(StringComparer.Ordinal)

            For i As Integer = 0 To Count - 1
                Dim info As SampleInfo = Samples(i)
                Dim parts(names.Length - 1) As String

                For k As Integer = 0 To names.Length - 1
                    parts(k) = If(ValueOf(info, names(k)), "")
                Next

                Dim key As String = String.Join(vbTab, parts)

                table(key) = 1 + CountOf(table, key)
            Next

            Dim lines As New List(Of String) From {String.Join(vbTab, names) & vbTab & "cells"}

            For Each pair As KeyValuePair(Of String, Integer) In table
                Call lines.Add($"{pair.Key}{vbTab}{pair.Value}")
            Next

            Return String.Join(Environment.NewLine, lines)
        End Function

        ''' <summary>字典取值，缺失返回 0（VB 的 <c>TryGetValue</c> 需要 <c>ByRef</c> 目标，不能直接参与算术）。</summary>
        Private Shared Function CountOf(table As IDictionary(Of String, Integer), key As String) As Integer
            Dim value As Integer = 0

            Call table.TryGetValue(key, value)

            Return value
        End Function

        ''' <summary>缺失元数据的 barcode（按细胞轴核对时使用）。</summary>
        Public Function MissingBarcodes(cells As IEnumerable(Of String)) As String()
            Dim result As New List(Of String)

            For Each barcode As String In cells
                If Find(barcode) Is Nothing Then
                    Call result.Add(barcode)
                End If
            Next

            Return result.ToArray
        End Function

    End Class
End Namespace
