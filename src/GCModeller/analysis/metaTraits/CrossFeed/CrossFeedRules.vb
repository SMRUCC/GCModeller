' ============================================================================
' CrossFeedRules.vb
'
' 交叉喂养网络的判定规则：把 MetaTraits 的表型词汇表（``<动作>: <底物>``）
' 映射为「能够处理/释放底物」与「需要/利用底物」两种角色，并提供
' 水解、降解类底物到其产物的内置展开表。
'
' 规则只依赖表型名前缀，因此当模型重训、表型数量增加时不需要修改算法。
' ============================================================================

Imports System.Text
Imports Microsoft.VisualBasic.Linq

Namespace CrossFeed

    ''' <summary>
    ''' 一个表型在资源交换网络中所扮演的角色
    ''' </summary>
    Public Enum TraitRole

        ''' <summary>
        ''' 与资源交换无关的表型
        ''' </summary>
        Ignored = 0

        ''' <summary>
        ''' 能够处理、水解、降解或者释放该底物
        ''' </summary>
        Provider = 1

        ''' <summary>
        ''' 需要、能够生长于或者同化该底物
        ''' </summary>
        Consumer = 2

        ''' <summary>
        ''' 既能够处理也能够利用该底物，例如 ``fermentation: glucose``
        ''' </summary>
        Both = 3

    End Enum

    ''' <summary>
    ''' 一条表型前缀规则
    ''' </summary>
    Public Class CrossFeedRule

        ''' <summary>
        ''' 表型名称中冒号之前的部分，全部为小写
        ''' </summary>
        Public Property prefix As String

        ''' <summary>
        ''' 该前缀所对应的角色
        ''' </summary>
        Public Property role As TraitRole

        ''' <summary>
        ''' 是否将该前缀的底物按照 <see cref="CrossFeedRules.products"/> 展开为产物
        ''' </summary>
        Public Property expandProducts As Boolean

        Public Overrides Function ToString() As String
            Return $"{prefix} => {role}"
        End Function

    End Class

    ''' <summary>
    ''' 交叉喂养的判定规则集
    ''' </summary>
    Public Class CrossFeedRules

        ''' <summary>
        ''' 底物名称归一化时使用的同义名称，与默认规则集相互独立以避免静态初始化递归
        ''' </summary>
        Private Shared ReadOnly __synonyms As Dictionary(Of String, String) = createSynonyms()

        Private Shared ReadOnly __default As New Lazy(Of CrossFeedRules)(AddressOf createDefault)

        ''' <summary>
        ''' 全部前缀规则
        ''' </summary>
        Public Property rules As CrossFeedRule()

        ''' <summary>
        ''' 底物到其降解产物的映射，key 为归一化之后的底物名称
        ''' </summary>
        Public Property products As Dictionary(Of String, String())

        ''' <summary>
        ''' 默认规则集：只覆盖当前 MetaTraits 词汇表中与资源交换相关的表型前缀
        ''' </summary>
        Public Shared ReadOnly Property [Default] As CrossFeedRules
            Get
                Return __default.Value
            End Get
        End Property

        Private Shared Function createDefault() As CrossFeedRules
            Dim rules As CrossFeedRule() = {
                rule("produces", TraitRole.Provider),
                rule("hydrolysis", TraitRole.Provider, expands:=True),
                rule("degradation", TraitRole.Provider, expands:=True),
                rule("builds acid from", TraitRole.Provider),
                rule("fermentation", TraitRole.Both),
                rule("utilizes", TraitRole.Consumer),
                rule("carbon source", TraitRole.Consumer),
                rule("assimilation", TraitRole.Consumer),
                rule("growth", TraitRole.Consumer),
                rule("nitrogen source", TraitRole.Consumer),
                rule("sulfur source", TraitRole.Consumer),
                rule("energy source", TraitRole.Consumer),
                rule("electron donor", TraitRole.Consumer),
                rule("electron acceptor", TraitRole.Consumer),
                rule("oxidation", TraitRole.Consumer),
                rule("reduction", TraitRole.Consumer),
                rule("respiration", TraitRole.Consumer),
                rule("aerobic growth", TraitRole.Consumer),
                rule("anaerobic growth", TraitRole.Consumer),
                rule("aerobic catabolization", TraitRole.Consumer),
                rule("anaerobic catabolization", TraitRole.Consumer)
            }

            Return New CrossFeedRules With {
                .rules = rules,
                .products = createProducts()
            }
        End Function

        Private Shared Function rule(prefix As String,
                                     role As TraitRole,
                                     Optional expands As Boolean = False) As CrossFeedRule
            Return New CrossFeedRule With {
                .prefix = prefix,
                .role = role,
                .expandProducts = expands
            }
        End Function

        ''' <summary>
        ''' 水解与降解底物的产物表。
        '''
        ''' 该表只覆盖当前模型实际训练到的高分子底物，属于生化先验知识，
        ''' 可以通过 ``expandProducts = FALSE`` 完全关闭，或者在 R# 脚本中覆盖。
        ''' </summary>
        Private Shared Function createProducts() As Dictionary(Of String, String())
            Dim table As New Dictionary(Of String, String()) From {
                {"starch", New String() {"maltose", "glucose"}},
                {"cellulose", New String() {"cellobiose", "glucose"}},
                {"carboxymethylcellulose", New String() {"cellobiose", "glucose"}},
                {"xylan", New String() {"xylose", "arabinose"}},
                {"cellobiose", New String() {"glucose"}},
                {"lactose", New String() {"glucose", "galactose"}},
                {"maltose", New String() {"glucose"}},
                {"glycogen", New String() {"maltose", "glucose"}},
                {"chitin", New String() {"n-acetylglucosamine"}},
                {"esculin", New String() {"glucose", "esculetin"}},
                {"gelatin", New String() {"glycine", "proline"}},
                {"casein", New String() {"glycine", "proline", "leucine"}},
                {"hippurate", New String() {"benzoate", "glycine"}},
                {"urea", New String() {"ammonia", "carbon dioxide"}},
                {"arginine", New String() {"ornithine", "ammonia"}},
                {"4-nitrophenyl beta-d-galactopyranoside", New String() {"galactose"}},
                {"lignin", New String() {"vanillate", "benzoate"}},
                {"alginate", New String() {"glucuronate"}}
            }

            Return table _
                .ToDictionary(Function(a) Normalize(a.Key),
                              Function(a) a.Value.Select(AddressOf Normalize).ToArray)
        End Function

        ''' <summary>
        ''' 归一化之后的同义名称表，主要处理 ``xxxic acid`` 与 ``xxxate`` 两种写法
        ''' </summary>
        Private Shared Function createSynonyms() As Dictionary(Of String, String)
            Return New Dictionary(Of String, String) From {
                {"acetic acid", "acetate"},
                {"lactic acid", "lactate"},
                {"formic acid", "formate"},
                {"propionic acid", "propionate"},
                {"butyric acid", "butyrate"},
                {"succinic acid", "succinate"},
                {"pyruvic acid", "pyruvate"},
                {"citric acid", "citrate"},
                {"fumaric acid", "fumarate"},
                {"malic acid", "malate"},
                {"oxalic acid", "oxalate"},
                {"uric acid", "urate"},
                {"h2s", "hydrogen sulfide"}
            }
        End Function

        ''' <summary>
        ''' 查找某一种表型前缀所对应的规则
        ''' </summary>
        ''' <param name="prefix">表型名称中冒号之前的部分，大小写不敏感</param>
        ''' <returns>找不到的时候返回 <see cref="TraitRole.Ignored"/> 的规则</returns>
        Public Function GetRule(prefix As String) As CrossFeedRule
            Dim key As String = If(prefix, "").Trim.ToLower

            For Each r As CrossFeedRule In rules.SafeQuery
                If r.prefix = key Then
                    Return r
                End If
            Next

            Return New CrossFeedRule With {
                .prefix = key,
                .role = TraitRole.Ignored,
                .expandProducts = False
            }
        End Function

        ''' <summary>
        ''' 取得某一个底物的降解产物；没有对应项的时候返回空数组
        ''' </summary>
        Public Function GetProducts(substrate As String) As String()
            Dim key As String = Normalize(substrate)

            If products.IsNullOrEmpty OrElse Not products.ContainsKey(key) Then
                Return New String() {}
            End If

            Return products(key)
        End Function

        ''' <summary>
        ''' 用脚本传入的映射覆盖内置规则
        ''' </summary>
        ''' <param name="productMap">底物到产物的映射，可以为空</param>
        ''' <param name="roleMap">前缀到角色名称的映射，可以为空</param>
        Public Sub Apply(productMap As Dictionary(Of String, String()),
                         roleMap As Dictionary(Of String, String))

            If Not productMap.IsNullOrEmpty Then
                If products Is Nothing Then
                    products = New Dictionary(Of String, String())
                End If

                For Each item As KeyValuePair(Of String, String()) In productMap
                    products(Normalize(item.Key)) = item.Value _
                        .SafeQuery _
                        .Select(AddressOf Normalize) _
                        .ToArray
                Next
            End If

            If roleMap.IsNullOrEmpty Then
                Return
            End If

            Dim list As New List(Of CrossFeedRule)(rules.SafeQuery)

            For Each item As KeyValuePair(Of String, String) In roleMap
                Dim key As String = If(item.Key, "").Trim.ToLower
                Dim role As TraitRole

                If Not [Enum].TryParse(Of TraitRole)(item.Value, ignoreCase:=True, result:=role) Then
                    role = TraitRole.Ignored
                End If

                Call list.RemoveAll(Function(r) r.prefix = key)
                Call list.Add(New CrossFeedRule With {
                    .prefix = key,
                    .role = role,
                    .expandProducts = False
                })
            Next

            rules = list.ToArray
        End Sub

        ''' <summary>
        ''' 深拷贝一份规则集，便于在不影响内置默认值的前提下覆盖
        ''' </summary>
        Public Function Clone() As CrossFeedRules
            Dim copy As Dictionary(Of String, String()) = Nothing

            If Not products.IsNullOrEmpty Then
                copy = New Dictionary(Of String, String())(products)
            End If

            Return New CrossFeedRules With {
                .rules = rules _
                    .SafeQuery _
                    .Select(Function(r)
                                Return New CrossFeedRule With {
                                    .prefix = r.prefix,
                                    .role = r.role,
                                    .expandProducts = r.expandProducts
                                }
                            End Function) _
                    .ToArray,
                .products = copy
            }
        End Function

        ''' <summary>
        ''' 底物名称归一化：小写、折叠空白、剥离立体化学前缀，并展开常见同义名称。
        '''
        ''' 这一步是必需的，否则 ``produces: cellulose`` 无法与 ``utilizes: cellulose`` 匹配，
        ''' ``D-glucose`` 也无法与 ``glucose`` 匹配。
        ''' </summary>
        ''' <param name="substrate">表型名称中冒号之后的底物名称</param>
        Public Shared Function Normalize(substrate As String) As String
            If String.IsNullOrWhiteSpace(substrate) Then
                Return ""
            End If

            Dim s As String = substrate.Trim.ToLower
            Dim buffer As New StringBuilder(s.Length)
            Dim lastSpace As Boolean = False

            For Each c As Char In s
                If Char.IsWhiteSpace(c) Then
                    If Not lastSpace Then
                        Call buffer.Append(" "c)
                    End If

                    lastSpace = True
                Else
                    Call buffer.Append(c)
                    lastSpace = False
                End If
            Next

            s = stripStereoPrefix(buffer.ToString.Trim)
            s = stripIsomerPrefix(s)

            If __synonyms.ContainsKey(s) Then
                s = __synonyms(s)
            End If

            Return s
        End Function

        ''' <summary>
        ''' 剥离 ``(±)-``、``(+)-``、``(-)-``、``(r)-``、``(s)-``、``(2)-``、``(e)-`` 这类前缀
        ''' </summary>
        Private Shared Function stripStereoPrefix(s As String) As String
            Do
                If Not s.StartsWith("("c) Then
                    Return s
                End If

                Dim close As Integer = s.IndexOf(")"c)

                If close <= 0 Then
                    Return s
                End If

                Dim token As String = s.Substring(1, close - 1)
                Dim next_ As Integer = close + 1

                If next_ < s.Length AndAlso s(next_) = "-"c Then
                    next_ += 1
                End If

                Select Case token
                    Case "±", "+", "-", "r", "s", "2", "e"
                        s = s.Substring(next_)
                    Case Else
                        Return s
                End Select
            Loop
        End Function

        ''' <summary>
        ''' 剥离 ``dl-``、``d-``、``l-`` 以及 ``alpha-``、``beta-``、``gamma-`` 前缀
        ''' </summary>
        Private Shared Function stripIsomerPrefix(s As String) As String
            For Each prefix As String In {"dl-", "d-", "l-", "alpha-", "beta-", "gamma-"}
                If s.StartsWith(prefix) AndAlso s.Length > prefix.Length Then
                    Return s.Substring(prefix.Length)
                End If
            Next

            Return s
        End Function

    End Class

End Namespace
