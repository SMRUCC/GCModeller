' ============================================================
' ReactionKinetics.vb - 逐反应动力学参数/公式上下文
' ============================================================
' 将 GCMarkup XML 中 enzyme.catalysis 的 formula/parameter
' （kcat、Km、Vmax、kcat_Km 等）编译为可求值的反应动力学规格。
' 该文件只依赖 Metaboliq 自身与 Math 表达式库，供 Cella/CellaLoader 引用。
' ============================================================

Imports System.Globalization
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Math.Scripting
Imports Microsoft.VisualBasic.Math.Scripting.MathExpression
Imports SMRUCC.genomics.MetabolicModel
Imports ScriptExpression = Microsoft.VisualBasic.Math.Scripting.MathExpression.Impl.Expression

    ''' <summary>混合机理通量/状态耦合模式</summary>
    Public Enum KineticsHybridMode
        ''' <summary>不启用动力学混合，保持既有 LTC 行为</summary>
        Off = 0
        ''' <summary>仅通量读取头使用机理+神经混合</summary>
        FluxReadout = 1
        ''' <summary>通量读取头 + 状态质量平衡漂移均耦合机理方程</summary>
        StateCoupled = 2
    End Enum

    ''' <summary>XML 中单个动力学参数的原始定义</summary>
    Public Class KineticParameterDefinition

        Public Property Name As String
        Public Property Value As Double
        Public Property Target As String
        Public Property IsModifier As Boolean

    End Class

    ''' <summary>由 XML enzyme.catalysis 解析出来的反应动力学定义（数据层 DTO）</summary>
    Public Class ReactionKineticDefinition

        Public Property ReactionId As String
        Public Property Formula As String
        Public Property ParameterNames As String()
        Public Property Parameters As New List(Of KineticParameterDefinition)
        Public Property EnzymeProteinId As String
        Public Property Source As String
        Public Property Direction As String
        Public Property Warnings As New List(Of String)

    End Class

    Public Enum KineticBindingKind
        Constant = 0
        Metabolite = 1
        Enzyme = 2
    End Enum

    ''' <summary>公式中单个符号的绑定信息</summary>
    Public Class KineticBinding

        Public Property Name As String
        Public Property Kind As KineticBindingKind
        Public Property ConstantValue As Double
        Public Property MetaboliteIndex As Integer = -1
        Public Property MetaboliteId As String

    End Class

    ''' <summary>强类型动力学求值委托：直接消费物理浓度数组与酶水平，避免 DynamicInvoke 装箱</summary>
    Public Delegate Function FastKineticEvaluator(physicalConcentrations As Double(), enzymeLevel As Double) As Double

    ''' <summary>编译后的单反应动力学规格</summary>
    Public Class CompiledKineticSpec

        Public Property ReactionId As String
        Public Property ReactionIndex As Integer
        Public Property Source As String
        Public Property Direction As String
        Public Property EnzymeProteinId As String
        Public Property ReferenceFlux As Double = 1.0
        Public Property ParameterNames As String()
        Public Property Bindings As KineticBinding()
        Public Property Formula As String
        Public Property Warnings As New List(Of String)

        Private _hasEnzymeBinding As Boolean
        Private _boundIndices As Integer() = {}

        ''' <summary>公式中是否已经显式包含酶浓度符号 E（否则由调用方乘酶容量系数）</summary>
        Public ReadOnly Property HasEnzymeBinding As Boolean
            Get
                Return _hasEnzymeBinding
            End Get
        End Property

        ''' <summary>公式中出现过的代谢物在 graph.MetaboliteIds 中的索引（去重）</summary>
        Public ReadOnly Property BoundMetaboliteIndices As Integer()
            Get
                Return _boundIndices
            End Get
        End Property

        Friend _handler As [Delegate]
        Friend _fastHandler As FastKineticEvaluator
        Friend _paramCount As Integer

        ''' <summary>
        ''' 按当前物理浓度（graph.MetaboliteIds 顺序）与反应酶水平评估原始物理通量。
        ''' 失败时返回 NaN，由调用方按无效反应处理。
        ''' </summary>
        Public Function Evaluate(physicalConcentrations As Double(), enzymeLevel As Double) As Double
            Try
                If _fastHandler IsNot Nothing Then
                    Dim fastValue As Double = _fastHandler(physicalConcentrations, enzymeLevel)

                    If Double.IsNaN(fastValue) OrElse Double.IsInfinity(fastValue) Then
                        Return Double.NaN
                    End If

                    Return fastValue
                End If

                Dim args(_paramCount - 1) As Object

                For i As Integer = 0 To _paramCount - 1
                    Dim b As KineticBinding = Bindings(i)

                    Select Case b.Kind
                        Case KineticBindingKind.Constant
                            args(i) = b.ConstantValue
                        Case KineticBindingKind.Enzyme
                            args(i) = enzymeLevel
                        Case KineticBindingKind.Metabolite
                            If b.MetaboliteIndex >= 0 AndAlso b.MetaboliteIndex < physicalConcentrations.Length Then
                                args(i) = physicalConcentrations(b.MetaboliteIndex)
                            Else
                                args(i) = 0.0
                            End If
                        Case Else
                            args(i) = 0.0
                    End Select
                Next

                Dim value As Object = _handler.DynamicInvoke(args)

                If value Is Nothing Then
                    Return Double.NaN
                End If

                Return Convert.ToDouble(value, CultureInfo.InvariantCulture)
            Catch
                Return Double.NaN
            End Try
        End Function

        Friend Sub BindMetadata(bindings As KineticBinding())
            _hasEnzymeBinding = bindings.Any(Function(b) b.Kind = KineticBindingKind.Enzyme)
            _boundIndices = bindings _
                .Where(Function(b) b.Kind = KineticBindingKind.Metabolite AndAlso b.MetaboliteIndex >= 0) _
                .Select(Function(b) b.MetaboliteIndex) _
                .Distinct() _
                .ToArray()
        End Sub

        Public Overrides Function ToString() As String
            Return $"[{ReactionId}] {Formula} (ref={ReferenceFlux:G4})"
        End Function

    End Class

    ''' <summary>
    ''' 逐反应动力学上下文：保存编译后的规格、反归一化统计量与求值入口。
    ''' </summary>
    Public Class ReactionKineticsContext

        Public Property Specs As CompiledKineticSpec()
        Public Property Warnings As New List(Of String)

        ' 反归一化统计量（log1p+zscore）；为 Nothing 时按恒等映射处理
        Public Property InternalMeans As Double()
        Public Property InternalStds As Double()
        Public Property BoundaryMeans As Double()
        Public Property BoundaryStds As Double()

        Public ReadOnly Property HasActiveSpecs As Boolean
            Get
                Return Specs IsNot Nothing AndAlso Specs.Any(Function(s) s IsNot Nothing)
            End Get
        End Property

        Public ReadOnly Property ActiveCount As Integer
            Get
                Return If(Specs Is Nothing, 0, Specs.Count(Function(s) s IsNot Nothing))
            End Get
        End Property

        Public Function IsActive(reactionIndex As Integer) As Boolean
            Return Specs IsNot Nothing AndAlso reactionIndex >= 0 AndAlso
                   reactionIndex < Specs.Length AndAlso Specs(reactionIndex) IsNot Nothing
        End Function

        Public Function GetSpec(reactionIndex As Integer) As CompiledKineticSpec
            If Specs Is Nothing OrElse reactionIndex < 0 OrElse reactionIndex >= Specs.Length Then
                Return Nothing
            End If

            Return Specs(reactionIndex)
        End Function

        ''' <summary>从 GCMarkup 数据层定义构建并编译上下文</summary>
        Public Shared Function Build(graph As MetabolicNetworkGraph,
                                     definitions As IEnumerable(Of ReactionKineticDefinition)) As ReactionKineticsContext

            If graph Is Nothing Then Throw New ArgumentNullException(NameOf(graph))

            Dim result As New ReactionKineticsContext With {
                .Specs = New CompiledKineticSpec(graph.ReactionCount - 1) {}
            }

            Dim groups As Dictionary(Of String, List(Of ReactionKineticDefinition)) = definitions _
                .SafeQuery _
                .Where(Function(d) d IsNot Nothing AndAlso Not d.ReactionId.StringEmpty(, True)) _
                .GroupBy(Function(d) d.ReactionId, StringComparer.OrdinalIgnoreCase) _
                .ToDictionary(Function(g) g.Key,
                              Function(g) g.ToList(),
                              StringComparer.OrdinalIgnoreCase)

            ' 化合物查找表/探针数组在所有公式间共享；此前每个反应重复构建
            ' （2936 个定义 × 13626 个代谢物）是 blueprint.model 阶段的主要瓶颈。
            Dim exactIds As HashSet(Of String) = Nothing
            Dim normalizedIds As Dictionary(Of String, String) = Nothing
            Call BuildCompoundLookup(graph, exactIds, normalizedIds)

            Dim probe(graph.MetaboliteIds.Length - 1) As Double

            For i As Integer = 0 To probe.Length - 1
                probe(i) = 1.0
            Next

            Dim items As KeyValuePair(Of String, List(Of ReactionKineticDefinition))() = groups.ToArray()

            If items.Length = 0 Then
                Return result
            End If

            Dim compiledSpecs(items.Length - 1) As CompiledKineticSpec
            Dim groupWarnings(items.Length - 1) As List(Of String)

            ' 每个反应相互独立：并行编译动力学公式（表达式解析 + Expression.Compile）
            System.Threading.Tasks.Parallel.For(0, items.Length,
                Sub(idx As Integer)
                    Dim item As KeyValuePair(Of String, List(Of ReactionKineticDefinition)) = items(idx)
                    Dim localWarnings As New List(Of String)
                    Dim reactionIndex As Integer = graph.IndexOfReaction(item.Key)

                    If reactionIndex < 0 Then
                        Call localWarnings.Add($"动力学定义引用了不存在的反应：{item.Key}")
                    Else
                        compiledSpecs(idx) = CompileDefinition(
                            graph, reactionIndex, item.Key, item.Value, localWarnings,
                            exactIds, normalizedIds, probe)
                    End If

                    groupWarnings(idx) = localWarnings
                End Sub)

            ' 顺序合并以保持 warnings / specs 的确定性
            For idx As Integer = 0 To items.Length - 1
                If groupWarnings(idx) IsNot Nothing Then
                    Call result.Warnings.AddRange(groupWarnings(idx))
                End If

                Dim compiled As CompiledKineticSpec = compiledSpecs(idx)

                If compiled IsNot Nothing Then
                    Dim reactionIndex As Integer = graph.IndexOfReaction(items(idx).Key)
                    result.Specs(reactionIndex) = compiled
                End If
            Next

            Return result
        End Function

        Private Shared Function CompileDefinition(graph As MetabolicNetworkGraph,
                                                  reactionIndex As Integer,
                                                  reactionId As String,
                                                  definitions As List(Of ReactionKineticDefinition),
                                                  contextWarnings As List(Of String),
                                                  exactIds As HashSet(Of String),
                                                  normalizedIds As Dictionary(Of String, String),
                                                  probe As Double()) As CompiledKineticSpec

            Dim warnings As New List(Of String)
            Dim compiled As CompiledKineticSpec = Nothing

            For Each definition As ReactionKineticDefinition In definitions
                Dim candidate As CompiledKineticSpec = CompileSingle(
                    graph, reactionIndex, reactionId, definition, warnings,
                    exactIds, normalizedIds, probe)

                If candidate IsNot Nothing Then
                    If compiled Is Nothing Then
                        compiled = candidate
                    Else
                        Call warnings.Add($"反应 {reactionId} 存在多条有效动力学 catalysis，采用第一条（{compiled.Source}）")
                    End If
                End If
            Next

            If compiled Is Nothing Then
                For Each warning As String In warnings
                    Call contextWarnings.Add(warning)
                Next
            Else
                Call compiled.Warnings.AddRange(warnings)
            End If

            Return compiled
        End Function

        Private Shared Function CompileSingle(graph As MetabolicNetworkGraph,
                                              reactionIndex As Integer,
                                              reactionId As String,
                                              definition As ReactionKineticDefinition,
                                              warnings As List(Of String),
                                              exactIds As HashSet(Of String),
                                              normalizedIds As Dictionary(Of String, String),
                                              probe As Double()) As CompiledKineticSpec

            If definition Is Nothing OrElse definition.Formula.StringEmpty(, True) Then
                Call warnings.Add($"反应 {reactionId} 的动力学公式为空，跳过")
                Return Nothing
            End If

            Dim formulaText As String = definition.Formula.Trim()
            Dim parameterNames As String() = definition.ParameterNames _
                .SafeQuery _
                .Where(Function(n) Not n.StringEmpty(, True)) _
                .Select(Function(n) n.Trim()) _
                .Distinct(StringComparer.OrdinalIgnoreCase) _
                .ToArray()

            If parameterNames.Length = 0 Then
                Call warnings.Add($"反应 {reactionId} 的动力学公式没有声明参数名：{formulaText}")
                Return Nothing
            End If

            Try
                Dim ast As ScriptExpression = ScriptEngine.ParseExpression(formulaText)
                Dim lambda As System.Linq.Expressions.LambdaExpression = ExpressionCompiler.CreateLambda(parameterNames, ast)
                Dim handler As [Delegate] = lambda.Compile()

                Dim bindings(parameterNames.Length - 1) As KineticBinding
                Dim constants As New Dictionary(Of String, Double)(StringComparer.OrdinalIgnoreCase)
                Dim graphIds As HashSet(Of String) = exactIds
                Dim reaction As MetabolicReaction = graph.Reactions(reactionIndex)

                For i As Integer = 0 To parameterNames.Length - 1
                    Dim symbol As String = parameterNames(i)
                    Dim paramDef As KineticParameterDefinition = FindParameter(definition, symbol)
                    Dim binding As KineticBinding = ResolveBinding(
                        graph, reaction, symbol, paramDef, graphIds, normalizedIds, warnings)

                    If binding Is Nothing Then
                        Call warnings.Add($"反应 {reactionId} 的公式参数 {symbol} 无法绑定到代谢物/酶/常数，跳过")
                        Return Nothing
                    End If

                    bindings(i) = binding

                    If binding.Kind = KineticBindingKind.Constant Then
                        constants(binding.Name) = binding.ConstantValue
                    End If
                Next

                Dim referenceFlux As Double = ResolveReferenceFlux(constants)

                If Double.IsNaN(referenceFlux) OrElse Double.IsInfinity(referenceFlux) OrElse referenceFlux <= 0.0 Then
                    referenceFlux = 1.0
                End If

                Dim compiled As New CompiledKineticSpec With {
                    .ReactionId = reactionId,
                    .ReactionIndex = reactionIndex,
                    .Source = definition.Source,
                    .Direction = definition.Direction,
                    .EnzymeProteinId = definition.EnzymeProteinId,
                    .Formula = formulaText,
                    .ParameterNames = parameterNames,
                    .Bindings = bindings,
                    .ReferenceFlux = referenceFlux,
                    .Warnings = New List(Of String)(definition.Warnings.SafeQuery)
                }

                compiled._handler = handler
                compiled._paramCount = parameterNames.Length
                Call compiled.BindMetadata(bindings)
                compiled._fastHandler = BuildFastEvaluator(lambda, bindings)

                ' 用一组非零占位值做编译期健康检查（只检查数值有限性，不强求物理准确）
                Dim testValue As Double = compiled.Evaluate(probe, 1.0)

                If Double.IsNaN(testValue) OrElse Double.IsInfinity(testValue) Then
                    Call warnings.Add($"反应 {reactionId} 的动力学公式求值失败（NaN/Inf）：{formulaText}")
                    Return Nothing
                End If

                Return compiled
            Catch ex As Exception
                Call warnings.Add($"反应 {reactionId} 的动力学公式解析/编译失败：{ex.Message}")
                Return Nothing
            End Try
        End Function

        ''' <summary>
        ''' 把参数表达式替换为直接读取物理浓度数组 / 酶标量的强类型委托，
        ''' 避免每次求值构造 Object() 参数并走 DynamicInvoke 反射。
        ''' </summary>
        Private Shared Function BuildFastEvaluator(lambda As System.Linq.Expressions.LambdaExpression,
                                                  bindings As KineticBinding()) As FastKineticEvaluator
            Try
                Dim physicalParam As System.Linq.Expressions.ParameterExpression =
                    System.Linq.Expressions.Expression.Parameter(GetType(Double()), "physical")
                Dim enzymeParam As System.Linq.Expressions.ParameterExpression =
                    System.Linq.Expressions.Expression.Parameter(GetType(Double), "enzyme")
                Dim replacements As New Dictionary(Of System.Linq.Expressions.ParameterExpression, System.Linq.Expressions.Expression)()

                For i As Integer = 0 To bindings.Length - 1
                    Dim bindingItem As KineticBinding = bindings(i)
                    Dim original As System.Linq.Expressions.ParameterExpression = Nothing

                    For Each p As System.Linq.Expressions.ParameterExpression In lambda.Parameters
                        If String.Equals(p.Name, bindingItem.Name, StringComparison.OrdinalIgnoreCase) Then
                            original = p
                            Exit For
                        End If
                    Next

                    If original Is Nothing Then
                        Continue For
                    End If

                    Dim replacement As System.Linq.Expressions.Expression

                    Select Case bindingItem.Kind
                        Case KineticBindingKind.Constant
                            replacement = System.Linq.Expressions.Expression.Constant(bindingItem.ConstantValue, GetType(Double))
                        Case KineticBindingKind.Enzyme
                            replacement = enzymeParam
                        Case KineticBindingKind.Metabolite
                            If bindingItem.MetaboliteIndex >= 0 Then
                                replacement = System.Linq.Expressions.Expression.ArrayIndex(
                                    physicalParam,
                                    System.Linq.Expressions.Expression.Constant(bindingItem.MetaboliteIndex))
                            Else
                                replacement = System.Linq.Expressions.Expression.Constant(0.0, GetType(Double))
                            End If
                        Case Else
                            replacement = System.Linq.Expressions.Expression.Constant(0.0, GetType(Double))
                    End Select

                    replacements(original) = replacement
                Next

                Dim visitor As New KineticParameterReplacer(replacements)
                Dim body As System.Linq.Expressions.Expression = visitor.Visit(lambda.Body)

                If body.Type <> GetType(Double) Then
                    body = System.Linq.Expressions.Expression.Convert(body, GetType(Double))
                End If

                Dim fastLambda As System.Linq.Expressions.Expression(Of FastKineticEvaluator) =
                    System.Linq.Expressions.Expression.Lambda(Of FastKineticEvaluator)(
                        body,
                        New System.Linq.Expressions.ParameterExpression() {physicalParam, enzymeParam})

                Return fastLambda.Compile()
            Catch
                Return Nothing
            End Try
        End Function

        Private NotInheritable Class KineticParameterReplacer
            Inherits System.Linq.Expressions.ExpressionVisitor

            Private ReadOnly _map As Dictionary(Of System.Linq.Expressions.ParameterExpression, System.Linq.Expressions.Expression)

            Public Sub New(map As Dictionary(Of System.Linq.Expressions.ParameterExpression, System.Linq.Expressions.Expression))
                _map = map
            End Sub

            Protected Overrides Function VisitParameter(node As System.Linq.Expressions.ParameterExpression) As System.Linq.Expressions.Expression
                Dim replacement As System.Linq.Expressions.Expression = Nothing

                If node IsNot Nothing AndAlso _map.TryGetValue(node, replacement) Then
                    Return replacement
                End If

                Return MyBase.VisitParameter(node)
            End Function

        End Class

        Private Shared Function FindParameter(definition As ReactionKineticDefinition, symbol As String) As KineticParameterDefinition
            Return definition.Parameters.SafeQuery.FirstOrDefault(
                Function(p) p IsNot Nothing AndAlso String.Equals(p.Name, symbol, StringComparison.OrdinalIgnoreCase))
        End Function

        Private Shared Sub BuildCompoundLookup(graph As MetabolicNetworkGraph,
                                              ByRef exact As HashSet(Of String),
                                              ByRef normalized As Dictionary(Of String, String))
            exact = New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            normalized = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

            For Each id As String In graph.MetaboliteIds.SafeQuery
                If id.StringEmpty(, True) Then Continue For

                Call exact.Add(id)

                Dim key As String = NormalizeId(id)

                If key.Length > 0 AndAlso Not normalized.ContainsKey(key) Then
                    normalized(key) = id
                End If
            Next
        End Sub

        Private Shared Function ResolveBinding(graph As MetabolicNetworkGraph,
                                               reaction As MetabolicReaction,
                                               symbol As String,
                                               paramDef As KineticParameterDefinition,
                                               exact As HashSet(Of String),
                                               normalized As Dictionary(Of String, String),
                                               warnings As List(Of String)) As KineticBinding

            Dim target As String = If(paramDef Is Nothing, Nothing, paramDef.Target)
            Dim value As Double = If(paramDef Is Nothing, 0.0, paramDef.Value)

            ' 酶符号：E 或 target 以 enzyme 开头，或 isModifier 且指向 enzyme
            If String.Equals(symbol, "E", StringComparison.OrdinalIgnoreCase) OrElse
               (Not target.StringEmpty(, True) AndAlso target.StartsWith("enzyme", StringComparison.OrdinalIgnoreCase)) Then
                Return New KineticBinding With {
                    .Name = symbol,
                    .Kind = KineticBindingKind.Enzyme
                }
            End If

            ' 带 target 的参数：优先解析为代谢物；value=0 且 target 非空时视为引用浓度
            If Not target.StringEmpty(, True) Then
                Dim metaboliteId As String = ResolveMetaboliteId(target, exact, normalized)

                If Not metaboliteId.StringEmpty(, True) Then
                    Dim idx As Integer = graph.IndexOfMetabolite(metaboliteId)

                    If idx >= 0 Then
                        Return New KineticBinding With {
                            .Name = symbol,
                            .Kind = KineticBindingKind.Metabolite,
                            .MetaboliteIndex = idx,
                            .MetaboliteId = metaboliteId
                        }
                    End If
                End If

                ' target 存在但无法映射：若同时有非零数值，仍可作为常数使用
                If Not paramDef Is Nothing AndAlso Not Double.IsNaN(value) AndAlso Not Double.IsInfinity(value) AndAlso value <> 0.0 Then
                    Return New KineticBinding With {
                        .Name = symbol,
                        .Kind = KineticBindingKind.Constant,
                        .ConstantValue = value
                    }
                End If

                ' 常见底物符号回退到反应第一个底物/产物（XML target 命名不总是与模型 id 一致）
                If String.Equals(symbol, "S", StringComparison.OrdinalIgnoreCase) OrElse
                   String.Equals(symbol, "A", StringComparison.OrdinalIgnoreCase) Then
                    Dim fallbackId As String = FirstMetaboliteOf(reaction)
                    Dim idx As Integer = If(fallbackId.StringEmpty(, True), -1, graph.IndexOfMetabolite(fallbackId))

                    If idx >= 0 Then
                        Call warnings.Add($"反应 {reaction.ID} 参数 {symbol} 的 target '{target}' 未能解析，回退到 {fallbackId}")
                        Return New KineticBinding With {
                            .Name = symbol,
                            .Kind = KineticBindingKind.Metabolite,
                            .MetaboliteIndex = idx,
                            .MetaboliteId = fallbackId
                        }
                    End If
                End If

                Return Nothing
            End If

            ' target 为空：若符号是 E 已处理；常见底物符号回退；否则使用数值常数
            If String.Equals(symbol, "S", StringComparison.OrdinalIgnoreCase) OrElse
               String.Equals(symbol, "A", StringComparison.OrdinalIgnoreCase) Then
                Dim fallbackId As String = FirstMetaboliteOf(reaction)
                Dim idx As Integer = If(fallbackId.StringEmpty(, True), -1, graph.IndexOfMetabolite(fallbackId))

                If idx >= 0 Then
                    Return New KineticBinding With {
                        .Name = symbol,
                        .Kind = KineticBindingKind.Metabolite,
                        .MetaboliteIndex = idx,
                        .MetaboliteId = fallbackId
                    }
                End If
            End If

            If paramDef IsNot Nothing Then
                Return New KineticBinding With {
                    .Name = symbol,
                    .Kind = KineticBindingKind.Constant,
                    .ConstantValue = value
                }
            End If

            Return Nothing
        End Function

        Private Shared Function ResolveMetaboliteId(target As String,
                                                    exact As HashSet(Of String),
                                                    normalized As Dictionary(Of String, String)) As String
            Dim text As String = target.Trim()

            If exact.Contains(text) Then
                Return text
            End If

            ' 形如 "12974 - L-Aspartate 4-semialdehyde" 的目标：尝试破折号后的名称
            Dim dash As Integer = text.IndexOf(" - ", StringComparison.Ordinal)

            If dash >= 0 Then
                Dim tail As String = text.Substring(dash + 3).Trim()

                If exact.Contains(tail) Then
                    Return tail
                End If

                Dim keyTail As String = NormalizeId(tail)

                If normalized.ContainsKey(keyTail) Then
                    Return normalized(keyTail)
                End If
            End If

            Dim key As String = NormalizeId(text)

            If normalized.ContainsKey(key) Then
                Return normalized(key)
            End If

            Return Nothing
        End Function

        Private Shared Function NormalizeId(text As String) As String
            If text.StringEmpty(, True) Then
                Return ""
            End If

            Dim chars As New List(Of Char)

            For Each c As Char In text.Trim().ToLowerInvariant()
                If Char.IsLetterOrDigit(c) Then
                    Call chars.Add(c)
                End If
            Next

            Return New String(chars.ToArray())
        End Function

        Private Shared Function FirstMetaboliteOf(reaction As MetabolicReaction) As String
            If reaction Is Nothing Then
                Return Nothing
            End If

            If reaction.left IsNot Nothing Then
                For Each item In reaction.left
                    If Not item Is Nothing AndAlso Not item.ID.StringEmpty(, True) Then
                        Return item.ID
                    End If
                Next
            End If

            If reaction.right IsNot Nothing Then
                For Each item In reaction.right
                    If Not item Is Nothing AndAlso Not item.ID.StringEmpty(, True) Then
                        Return item.ID
                    End If
                Next
            End If

            Return Nothing
        End Function

        Private Shared Function ResolveReferenceFlux(constants As Dictionary(Of String, Double)) As Double
            Dim value As Double

            If constants.TryGetValue("Vmax", value) AndAlso Not Double.IsNaN(value) AndAlso Not Double.IsInfinity(value) AndAlso System.Math.Abs(value) > 0.000000001 Then
                Return System.Math.Abs(value)
            End If

            If constants.TryGetValue("kcat", value) AndAlso Not Double.IsNaN(value) AndAlso Not Double.IsInfinity(value) AndAlso System.Math.Abs(value) > 0.000000001 Then
                Return System.Math.Abs(value)
            End If

            Return 1.0
        End Function

        ''' <summary>克隆上下文（用于把训练归一化统计量保存在独立 trainer 实例中）</summary>
        Public Function Clone() As ReactionKineticsContext
            Return New ReactionKineticsContext With {
                .Specs = If(Specs Is Nothing, Nothing, Specs.ToArray()),
                .Warnings = New List(Of String)(Warnings.SafeQuery),
                .InternalMeans = If(InternalMeans Is Nothing, Nothing, InternalMeans.ToArray()),
                .InternalStds = If(InternalStds Is Nothing, Nothing, InternalStds.ToArray()),
                .BoundaryMeans = If(BoundaryMeans Is Nothing, Nothing, BoundaryMeans.ToArray()),
                .BoundaryStds = If(BoundaryStds Is Nothing, Nothing, BoundaryStds.ToArray())
            }
        End Function

        ''' <summary>
        ''' 设置反归一化统计量；为 Nothing 时按恒等映射（直接使用模型输出值）。
        ''' </summary>
        Public Sub SetNormalization(internalMeans As Double(), internalStds As Double(),
                                    boundaryMeans As Double(), boundaryStds As Double())
            Me.InternalMeans = internalMeans
            Me.InternalStds = internalStds
            Me.BoundaryMeans = boundaryMeans
            Me.BoundaryStds = boundaryStds
        End Sub

        ''' <summary>把模型归一化输出转换为物理浓度（按 graph.MetaboliteIds 顺序）</summary>
        Public Function ToPhysicalConcentrations(outNorm As Double(), boundaryNorm As Double(),
                                                  nInternal As Integer, nBoundary As Integer,
                                                  internalToAll As Integer(), boundaryToAll As Integer()) As Double()

            Dim nAll As Integer = internalToAll.Length + boundaryToAll.Length
            If nAll = 0 Then Return New Double() {}

            Dim maxAll As Integer = 0
            For Each idx In internalToAll
                If idx >= maxAll Then maxAll = idx + 1
            Next
            For Each idx In boundaryToAll
                If idx >= maxAll Then maxAll = idx + 1
            Next

            Dim physical(Math.Max(nAll, maxAll) - 1) As Double

            For i As Integer = 0 To internalToAll.Length - 1
                Dim value As Double = If(outNorm IsNot Nothing AndAlso i < outNorm.Length, outNorm(i), 0.0)
                value = Denormalize(value, InternalMeans, InternalStds, i)
                physical(internalToAll(i)) = value
            Next

            For k As Integer = 0 To boundaryToAll.Length - 1
                Dim value As Double = If(boundaryNorm IsNot Nothing AndAlso k < boundaryNorm.Length, boundaryNorm(k), 0.0)
                value = Denormalize(value, BoundaryMeans, BoundaryStds, k)
                physical(boundaryToAll(k)) = value
            Next

            Return physical
        End Function

        Private Function Denormalize(value As Double, means As Double(), stds As Double(), index As Integer) As Double
            If means Is Nothing OrElse stds Is Nothing OrElse
               index >= means.Length OrElse index >= stds.Length Then
                Return SafeConcentration(value)
            End If

            Dim u As Double = value * stds(index) + means(index)
            If u > 50.0 Then u = 50.0
            If u < -50.0 Then u = -50.0

            Dim c As Double = System.Math.Exp(u) - 1.0

            Return SafeConcentration(c)
        End Function

        Private Shared Function SafeConcentration(value As Double) As Double
            If Double.IsNaN(value) OrElse Double.IsInfinity(value) Then
                Return 0.0
            End If

            If value < 1.0E-9 Then
                Return 1.0E-9
            End If

            Return value
        End Function

        ''' <summary>反归一化链式因子 d(c_phys)/d(x_norm)，用于动力学梯度回传到输出空间</summary>
        Public Function DenormalizationChain(means As Double(), stds As Double(), index As Integer, valueNorm As Double) As Double
            If means Is Nothing OrElse stds Is Nothing OrElse
               index >= means.Length OrElse index >= stds.Length Then
                Return 1.0
            End If

            Dim c As Double = Denormalize(valueNorm, means, stds, index)

            Return stds(index) * (c + 1.0)
        End Function

    End Class
