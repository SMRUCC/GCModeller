Imports System.Runtime.CompilerServices

''' <summary>
''' 按照原始 Prodigal 2.6.3 (C语言实现) 移植的核心算法函数。
''' 包含节点构建、GC frame plot、dicodon 编码模型、起始位点/RBS 模型训练、
''' 节点打分、动态规划、基因提取等。
''' </summary>
Friend Module ProdigalCore

    Friend Const ATG_TYPE As Integer = 0
    Friend Const GTG_TYPE As Integer = 1
    Friend Const TTG_TYPE As Integer = 2
    Friend Const STOP_TYPE As Integer = 3

    Friend Const MIN_GENE As Integer = 90
    Friend Const MIN_EDGE_GENE As Integer = 60
    Friend Const MAX_SAM_OVLP As Integer = 60
    Friend Const OPER_DIST As Integer = 60
    Friend Const EDGE_BONUS As Double = 0.74
    Friend Const EDGE_UPS As Double = -1.0
    Friend Const MAX_NODE_DIST As Integer = 500
    Friend Const MAX_OPP_OVLP As Integer = 200
    Friend Const WINDOW_HALF As Integer = 60

    ' ========================================================================
    ' 序列与密码子基础工具
    ' ========================================================================

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Private Function IsStopCodon(seq As String, i As Integer) As Boolean
        If i < 0 OrElse i + 2 >= seq.Length Then Return False
        Dim c0 As Char = seq(i)
        If c0 <> "T"c Then Return False
        Dim c1 As Char = seq(i + 1)
        Dim c2 As Char = seq(i + 2)
        If c1 = "A"c Then Return c2 = "A"c OrElse c2 = "G"c
        If c1 = "G"c Then Return c2 = "A"c
        Return False
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Private Function StartType(seq As String, i As Integer) As Integer
        If i < 0 OrElse i + 2 >= seq.Length Then Return -1
        Dim c1 As Char = seq(i + 1)
        Dim c2 As Char = seq(i + 2)
        If c1 <> "T"c OrElse c2 <> "G"c Then Return -1
        Select Case seq(i)
            Case "A"c : Return ATG_TYPE
            Case "G"c : Return GTG_TYPE
            Case "T"c : Return TTG_TYPE
            Case Else : Return -1
        End Select
    End Function

    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Private Function IsGCBase(seq As String, i As Integer) As Integer
        If i < 0 OrElse i >= seq.Length Then Return 0
        Dim c As Char = seq(i)
        If c = "G"c OrElse c = "g"c OrElse c = "C"c OrElse c = "c"c Then Return 1
        Return 0
    End Function

    ''' <summary>
    ''' 与原始 Prodigal 的2-bit编码等价的碱基编码：A=0, C=1, G=2, T=3。
    ''' 非 ACGT 字符在原始实现中会被编码为类似 C 的位模式。
    ''' </summary>
    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Private Function BaseCode(c As Char) As Integer
        Select Case c
            Case "A"c, "a"c : Return 0
            Case "C"c, "c"c : Return 1
            Case "G"c, "g"c : Return 2
            Case "T"c, "t"c : Return 3
            Case Else : Return 1
        End Select
    End Function

    ''' <summary>
    ''' 计算 pos 处 6-mer 的索引；越界位置按原始零填充缓冲区处理为 A。
    ''' </summary>
    <MethodImpl(MethodImplOptions.AggressiveInlining)>
    Private Function Mer6Index(seq As String, pos As Integer) As Integer
        Dim idx As Integer = 0
        Dim len As Integer = seq.Length
        For k As Integer = 0 To 5
            Dim p As Integer = pos + k
            Dim b As Integer = 0
            If p >= 0 AndAlso p < len Then
                b = BaseCode(seq(p))
            End If
            idx = idx * 4 + b
        Next
        Return idx
    End Function

    Private Function MaxFr(n1 As Integer, n2 As Integer, n3 As Integer) As Integer
        If n1 > n2 Then
            If n1 > n3 Then Return 0 Else Return 2
        Else
            If n2 > n3 Then Return 1 Else Return 2
        End If
    End Function

    Private Function DMax(x As Double, y As Double) As Double
        If x > y Then Return x Else Return y
    End Function

    Private Function DMin(x As Double, y As Double) As Double
        If x < y Then Return x Else Return y
    End Function

    Private Function IsA(seq As String, i As Integer) As Integer
        If i < 0 OrElse i >= seq.Length Then Return 0
        Dim c As Char = seq(i)
        Return If(c = "A"c OrElse c = "a"c, 1, 0)
    End Function

    Private Function IsG(seq As String, i As Integer) As Integer
        If i < 0 OrElse i >= seq.Length Then Return 0
        Dim c As Char = seq(i)
        Return If(c = "G"c OrElse c = "g"c, 1, 0)
    End Function

    ' ========================================================================
    ' add_nodes / sort
    ' ========================================================================

    Friend Function AddNodes(seq As String, rseq As String, slen As Integer, closed As Boolean) As List(Of ProdigalNode)
        Dim nodes As New List(Of ProdigalNode)()
        Dim slmod As Integer = slen Mod 3
        Dim last(2) As Integer
        Dim saw_start(2) As Integer
        Dim min_dist(2) As Integer

        For i As Integer = 0 To 2
            last((i + slmod) Mod 3) = slen + i
            saw_start(i Mod 3) = 0
            min_dist(i Mod 3) = MIN_EDGE_GENE
            If Not closed Then
                While last((i + slmod) Mod 3) + 2 > slen - 1
                    last((i + slmod) Mod 3) -= 3
                End While
            End If
        Next

        For i As Integer = slen - 3 To 0 Step -1
            Dim fr As Integer = i Mod 3

            If IsStopCodon(seq, i) Then
                If saw_start(fr) = 1 Then
                    Dim edge As Integer = If(IsStopCodon(seq, last(fr)), 0, 1)
                    nodes.Add(New ProdigalNode With {
                        .ndx = last(fr), .type = STOP_TYPE, .strand = 1, .edge = edge, .stop_val = i
                    })
                End If
                min_dist(fr) = MIN_GENE
                last(fr) = i
                saw_start(fr) = 0
                Continue For
            End If

            If last(fr) >= slen Then Continue For

            Dim st As Integer = StartType(seq, i)

            If st >= 0 AndAlso (last(fr) - i + 3) >= min_dist(fr) Then
                nodes.Add(New ProdigalNode With {
                    .ndx = i, .type = st, .strand = 1, .stop_val = last(fr), .edge = 0
                })
                saw_start(fr) = 1
            ElseIf i <= 2 AndAlso Not closed AndAlso (last(fr) - i) > MIN_EDGE_GENE Then
                nodes.Add(New ProdigalNode With {
                    .ndx = i, .type = ATG_TYPE, .strand = 1, .stop_val = last(fr), .edge = 1
                })
                saw_start(fr) = 1
            End If
        Next

        For i As Integer = 0 To 2
            If saw_start(i Mod 3) = 1 Then
                Dim edge As Integer = If(IsStopCodon(seq, last(i Mod 3)), 0, 1)
                nodes.Add(New ProdigalNode With {
                    .ndx = last(i Mod 3), .type = STOP_TYPE, .strand = 1, .edge = edge, .stop_val = i - 6
                })
            End If
        Next

        ' Reverse strand
        For i As Integer = 0 To 2
            last((i + slmod) Mod 3) = slen + i
            saw_start(i Mod 3) = 0
            min_dist(i Mod 3) = MIN_EDGE_GENE
            If Not closed Then
                While last((i + slmod) Mod 3) + 2 > slen - 1
                    last((i + slmod) Mod 3) -= 3
                End While
            End If
        Next

        For i As Integer = slen - 3 To 0 Step -1
            Dim fr As Integer = i Mod 3

            If IsStopCodon(rseq, i) Then
                If saw_start(fr) = 1 Then
                    Dim edge As Integer = If(IsStopCodon(rseq, last(fr)), 0, 1)
                    nodes.Add(New ProdigalNode With {
                        .ndx = slen - last(fr) - 1,
                        .type = STOP_TYPE,
                        .strand = -1,
                        .edge = edge,
                        .stop_val = slen - i - 1
                    })
                End If
                min_dist(fr) = MIN_GENE
                last(fr) = i
                saw_start(fr) = 0
                Continue For
            End If

            If last(fr) >= slen Then Continue For

            Dim st As Integer = StartType(rseq, i)

            If st >= 0 AndAlso (last(fr) - i + 3) >= min_dist(fr) Then
                nodes.Add(New ProdigalNode With {
                    .ndx = slen - i - 1,
                    .type = st,
                    .strand = -1,
                    .stop_val = slen - last(fr) - 1,
                    .edge = 0
                })
                saw_start(fr) = 1
            ElseIf i <= 2 AndAlso Not closed AndAlso (last(fr) - i) > MIN_EDGE_GENE Then
                nodes.Add(New ProdigalNode With {
                    .ndx = slen - i - 1,
                    .type = ATG_TYPE,
                    .strand = -1,
                    .stop_val = slen - last(fr) - 1,
                    .edge = 1
                })
                saw_start(fr) = 1
            End If
        Next

        For i As Integer = 0 To 2
            If saw_start(i Mod 3) = 1 Then
                Dim edge As Integer = If(IsStopCodon(rseq, last(i Mod 3)), 0, 1)
                nodes.Add(New ProdigalNode With {
                    .ndx = slen - last(i Mod 3) - 1,
                    .type = STOP_TYPE,
                    .strand = -1,
                    .edge = edge,
                    .stop_val = slen - i + 5
                })
            End If
        Next

        nodes.Sort(New Comparison(Of ProdigalNode)(AddressOf CompareNodes))
        Return nodes
    End Function

    Private Function CompareNodes(n1 As ProdigalNode, n2 As ProdigalNode) As Integer
        If n1.ndx < n2.ndx Then Return -1
        If n1.ndx > n2.ndx Then Return 1
        If n1.strand > n2.strand Then Return -1
        If n1.strand < n2.strand Then Return 1
        Return 0
    End Function

    ' ========================================================================
    ' GC frame plot / record_gc_bias
    ' ========================================================================

    Friend Function CalcMostGcFrame(seq As String, slen As Integer) As Integer()
        Dim isgc(slen - 1) As Integer
        For i As Integer = 0 To slen - 1
            isgc(i) = IsGCBase(seq, i)
        Next

        Dim fwd(slen - 1) As Integer
        Dim bwd(slen - 1) As Integer
        Dim tot(slen - 1) As Integer
        Dim gp(slen - 1) As Integer

        For i As Integer = 0 To slen - 1
            Dim prev As Integer = If(i >= 3, fwd(i - 3), 0)
            fwd(i) = prev + isgc(i)
        Next
        For i As Integer = slen - 1 To 0 Step -1
            Dim nxt As Integer = If(i + 3 < slen, bwd(i + 3), 0)
            bwd(i) = nxt + isgc(i)
        Next
        For i As Integer = 0 To slen - 1
            tot(i) = fwd(i) + bwd(i) - isgc(i)
            If i - WINDOW_HALF >= 0 Then tot(i) -= fwd(i - WINDOW_HALF)
            If i + WINDOW_HALF < slen Then tot(i) -= bwd(i + WINDOW_HALF)
            gp(i) = -1
        Next

        For i As Integer = 0 To slen - 1 Step 3
            Dim t0 As Integer = tot(i)
            Dim t1 As Integer = If(i + 1 < slen, tot(i + 1), t0)
            Dim t2 As Integer = If(i + 2 < slen, tot(i + 2), t0)
            Dim win As Integer = MaxFr(t0, t1, t2)
            For j As Integer = 0 To 2
                If i + j < slen Then gp(i + j) = win
            Next
        Next

        Return gp
    End Function

    Friend Sub RecordGcBias(gcFrame() As Integer, nodes() As ProdigalNode, tinf As TrainingModel)
        Dim nn As Integer = nodes.Length
        If nn = 0 Then Return

        Dim ctr(2, 2) As Integer
        Dim last(2) As Integer
        Dim len As Integer

        For i As Integer = nn - 1 To 0 Step -1
            Dim fr As Integer = nodes(i).ndx Mod 3
            Dim frmod As Integer = 3 - fr

            If nodes(i).strand = 1 AndAlso nodes(i).type = STOP_TYPE Then
                For j As Integer = 0 To 2 : ctr(fr, j) = 0 : Next
                last(fr) = nodes(i).ndx
                ctr(fr, (gcFrame(nodes(i).ndx) + frmod) Mod 3) = 1
            ElseIf nodes(i).strand = 1 Then
                For j As Integer = last(fr) - 3 To nodes(i).ndx Step -3
                    If j < 0 OrElse j >= gcFrame.Length Then Continue For
                    ctr(fr, (gcFrame(j) + frmod) Mod 3) += 1
                Next
                Dim mfr As Integer = MaxFr(ctr(fr, 0), ctr(fr, 1), ctr(fr, 2))
                nodes(i).gc_bias = mfr
                For j As Integer = 0 To 2
                    nodes(i).gc_score(j) = (3.0 * ctr(fr, j)) / (1.0 * (nodes(i).stop_val - nodes(i).ndx + 3))
                Next
                last(fr) = nodes(i).ndx
            End If
        Next

        Array.Clear(last, 0, 3)
        Array.Clear(ctr, 0, ctr.Length)

        For i As Integer = 0 To nn - 1
            Dim fr As Integer = nodes(i).ndx Mod 3
            Dim frmod As Integer = fr

            If nodes(i).strand = -1 AndAlso nodes(i).type = STOP_TYPE Then
                For j As Integer = 0 To 2 : ctr(fr, j) = 0 : Next
                last(fr) = nodes(i).ndx
                Dim idx As Integer = nodes(i).ndx
                Dim g As Integer = If(idx >= 0 AndAlso idx < gcFrame.Length, gcFrame(idx), 0)
                ctr(fr, (((3 - g) + frmod) Mod 3)) = 1
            ElseIf nodes(i).strand = -1 Then
                For j As Integer = last(fr) + 3 To nodes(i).ndx Step 3
                    If j < 0 OrElse j >= gcFrame.Length Then Continue For
                    ctr(fr, (((3 - gcFrame(j)) + frmod) Mod 3)) += 1
                Next
                Dim mfr As Integer = MaxFr(ctr(fr, 0), ctr(fr, 1), ctr(fr, 2))
                nodes(i).gc_bias = mfr
                For j As Integer = 0 To 2
                    nodes(i).gc_score(j) = (3.0 * ctr(fr, j)) / (1.0 * (nodes(i).ndx - nodes(i).stop_val + 3))
                Next
                last(fr) = nodes(i).ndx
            End If
        Next

        For i As Integer = 0 To 2
            tinf.Bias(i) = 0.0
        Next

        For i As Integer = 0 To nn - 1
            If nodes(i).type <> STOP_TYPE Then
                len = Math.Abs(nodes(i).stop_val - nodes(i).ndx) + 1
                tinf.Bias(nodes(i).gc_bias) += (nodes(i).gc_score(nodes(i).gc_bias) * len) / 1000.0
            End If
        Next

        Dim tot As Double = tinf.Bias(0) + tinf.Bias(1) + tinf.Bias(2)
        If tot <> 0 Then
            For i As Integer = 0 To 2
                tinf.Bias(i) *= (3.0 / tot)
            Next
        End If
    End Sub

    ' ========================================================================
    ' overlapping starts / intergenic_mod / DP
    ' ========================================================================

    Friend Sub RecordOverlappingStarts(nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel, flag As Integer)
        For i As Integer = 0 To nn - 1
            nodes(i).star_ptr(0) = -1
            nodes(i).star_ptr(1) = -1
            nodes(i).star_ptr(2) = -1

            If nodes(i).type <> STOP_TYPE OrElse nodes(i).edge = 1 Then Continue For

            If nodes(i).strand = 1 Then
                Dim max_sc As Double = -100.0
                For j As Integer = i + 3 To 0 Step -1
                    If j >= nn Then Continue For
                    If nodes(j).ndx > nodes(i).ndx + 2 Then Continue For
                    If nodes(j).ndx + MAX_SAM_OVLP < nodes(i).ndx Then Exit For
                    If nodes(j).strand = 1 AndAlso nodes(j).type <> STOP_TYPE Then
                        If nodes(j).stop_val <= nodes(i).ndx Then Continue For
                        Dim k As Integer = nodes(j).ndx Mod 3
                        If flag = 0 AndAlso nodes(i).star_ptr(k) = -1 Then
                            nodes(i).star_ptr(k) = j
                        ElseIf flag = 1 Then
                            Dim sc As Double = nodes(j).cscore + nodes(j).sscore + IntergenicMod(nodes(i), nodes(j), tinf)
                            If sc > max_sc Then
                                nodes(i).star_ptr(k) = j
                                max_sc = sc
                            End If
                        End If
                    End If
                Next
            Else
                Dim max_sc As Double = -100.0
                For j As Integer = i - 3 To nn - 1
                    If j < 0 Then Continue For
                    If nodes(j).ndx < nodes(i).ndx - 2 Then Continue For
                    If nodes(j).ndx - MAX_SAM_OVLP > nodes(i).ndx Then Exit For
                    If nodes(j).strand = -1 AndAlso nodes(j).type <> STOP_TYPE Then
                        If nodes(j).stop_val >= nodes(i).ndx Then Continue For
                        Dim k As Integer = nodes(j).ndx Mod 3
                        If flag = 0 AndAlso nodes(i).star_ptr(k) = -1 Then
                            nodes(i).star_ptr(k) = j
                        ElseIf flag = 1 Then
                            Dim sc As Double = nodes(j).cscore + nodes(j).sscore + IntergenicMod(nodes(j), nodes(i), tinf)
                            If sc > max_sc Then
                                nodes(i).star_ptr(k) = j
                                max_sc = sc
                            End If
                        End If
                    End If
                Next
            End If
        Next
    End Sub

    Friend Function IntergenicMod(n1 As ProdigalNode, n2 As ProdigalNode, tinf As TrainingModel) As Double
        Dim rval As Double = 0.0
        Dim ovlp As Double = 0.0

        If (n1.strand = 1 AndAlso n2.strand = 1 AndAlso
            (n1.ndx + 2 = n2.ndx OrElse n1.ndx - 1 = n2.ndx)) OrElse
           (n1.strand = -1 AndAlso n2.strand = -1 AndAlso
            (n1.ndx + 2 = n2.ndx OrElse n1.ndx - 1 = n2.ndx)) Then
            If n1.strand = 1 AndAlso n2.rscore < 0 Then rval -= n2.rscore
            If n1.strand = -1 AndAlso n1.rscore < 0 Then rval -= n1.rscore
            If n1.strand = 1 AndAlso n2.uscore < 0 Then rval -= n2.uscore
            If n1.strand = -1 AndAlso n1.uscore < 0 Then rval -= n1.uscore
        End If

        Dim dist As Integer = Math.Abs(n1.ndx - n2.ndx)

        If n1.strand = 1 AndAlso n2.strand = 1 AndAlso n1.ndx + 2 >= n2.ndx Then
            ovlp = 1
        ElseIf n1.strand = -1 AndAlso n2.strand = -1 AndAlso n1.ndx >= n2.ndx + 2 Then
            ovlp = 1
        End If

        If dist > 3 * OPER_DIST OrElse n1.strand <> n2.strand Then
            rval -= 0.15 * tinf.StWeight
        ElseIf (dist <= OPER_DIST AndAlso ovlp = 0) OrElse dist < 0.25 * OPER_DIST Then
            rval += (2.0 - CDbl(dist) / OPER_DIST) * 0.15 * tinf.StWeight
        End If

        Return rval
    End Function

    Friend Function DProg(nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel, flag As Integer) As Integer
        If nn = 0 Then Return -1

        For i As Integer = 0 To nn - 1
            nodes(i).score = 0
            nodes(i).traceb = -1
            nodes(i).tracef = -1
        Next

        For i As Integer = 0 To nn - 1
            Dim minIdx As Integer
            If i < MAX_NODE_DIST Then minIdx = 0 Else minIdx = i - MAX_NODE_DIST

            If nodes(i).strand = -1 AndAlso nodes(i).type <> STOP_TYPE AndAlso
               minIdx >= 0 AndAlso nodes(minIdx).ndx >= nodes(i).stop_val Then
                While minIdx >= 0 AndAlso nodes(minIdx).ndx <> nodes(i).stop_val
                    minIdx -= 1
                End While
            End If

            If nodes(i).strand = 1 AndAlso nodes(i).type = STOP_TYPE AndAlso
               minIdx >= 0 AndAlso nodes(minIdx).ndx >= nodes(i).stop_val Then
                While minIdx >= 0 AndAlso nodes(minIdx).ndx <> nodes(i).stop_val
                    minIdx -= 1
                End While
            End If

            If minIdx < MAX_NODE_DIST Then minIdx = 0 Else minIdx -= MAX_NODE_DIST
            If minIdx < 0 Then minIdx = 0

            For j As Integer = minIdx To i - 1
                ScoreConnection(nodes, j, i, tinf, flag)
            Next
        Next

        Dim max_ndx As Integer = -1
        Dim max_sc As Double = -1.0
        For i As Integer = nn - 1 To 0 Step -1
            If nodes(i).strand = 1 AndAlso nodes(i).type <> STOP_TYPE Then Continue For
            If nodes(i).strand = -1 AndAlso nodes(i).type = STOP_TYPE Then Continue For
            If nodes(i).score > max_sc Then
                max_sc = nodes(i).score
                max_ndx = i
            End If
        Next
        If max_ndx < 0 Then Return -1

        ' 第一遍回溯，解开三重重叠
        Dim path As Integer = max_ndx
        While path >= 0 AndAlso nodes(path).traceb <> -1
            Dim nxt As Integer = nodes(path).traceb
            If nodes(path).strand = -1 AndAlso nodes(path).type = STOP_TYPE AndAlso
               nxt >= 0 AndAlso nodes(nxt).strand = 1 AndAlso nodes(nxt).type = STOP_TYPE AndAlso
               nodes(path).ov_mark <> -1 AndAlso nodes(path).ndx > nodes(nxt).ndx Then
                Dim mark As Integer = nodes(path).ov_mark
                If mark >= 0 AndAlso mark < 3 Then
                    Dim tmp As Integer = nodes(path).star_ptr(mark)
                    If tmp >= 0 AndAlso tmp < nn Then
                        Dim ii As Integer = tmp
                        While ii >= 0 AndAlso nodes(ii).ndx <> nodes(tmp).stop_val
                            ii -= 1
                        End While
                        If ii >= 0 Then
                            nodes(path).traceb = tmp
                            nodes(tmp).traceb = ii
                            nodes(ii).ov_mark = -1
                            nodes(ii).traceb = nxt
                        End If
                    End If
                End If
            End If
            path = nodes(path).traceb
        End While

        ' 第二遍回溯，解开简单重叠
        path = max_ndx
        While path >= 0 AndAlso nodes(path).traceb <> -1
            Dim nxt As Integer = nodes(path).traceb
            If nxt < 0 Then Exit While

            If nodes(path).strand = -1 AndAlso nodes(path).type <> STOP_TYPE AndAlso
               nodes(nxt).strand = 1 AndAlso nodes(nxt).type = STOP_TYPE Then
                Dim ii As Integer = path
                While ii >= 0 AndAlso nodes(ii).ndx <> nodes(path).stop_val
                    ii -= 1
                End While
                If ii >= 0 Then
                    nodes(path).traceb = ii
                    nodes(ii).traceb = nxt
                End If
            End If

            If nodes(path).strand = 1 AndAlso nodes(path).type = STOP_TYPE AndAlso
               nodes(nxt).strand = 1 AndAlso nodes(nxt).type = STOP_TYPE Then
                Dim ptr As Integer = nodes(nxt).star_ptr(nodes(path).ndx Mod 3)
                If ptr >= 0 Then
                    nodes(path).traceb = ptr
                    nodes(ptr).traceb = nxt
                End If
            End If

            If nodes(path).strand = -1 AndAlso nodes(path).type = STOP_TYPE AndAlso
               nodes(nxt).strand = -1 AndAlso nodes(nxt).type = STOP_TYPE Then
                Dim ptr As Integer = nodes(path).star_ptr(nodes(nxt).ndx Mod 3)
                If ptr >= 0 Then
                    nodes(path).traceb = ptr
                    nodes(ptr).traceb = nxt
                End If
            End If

            path = nodes(path).traceb
        End While

        ' 标记前向指针
        path = max_ndx
        While path >= 0 AndAlso nodes(path).traceb <> -1
            nodes(nodes(path).traceb).tracef = path
            path = nodes(path).traceb
        End While

        If nodes(max_ndx).traceb = -1 Then Return -1
        Return max_ndx
    End Function

    Private Sub ScoreConnection(nodes() As ProdigalNode, p1 As Integer, p2 As Integer, tinf As TrainingModel, flag As Integer)
        Dim n1 As ProdigalNode = nodes(p1)
        Dim n2 As ProdigalNode = nodes(p2)
        Dim n3 As ProdigalNode
        Dim left As Integer = n1.ndx
        Dim right As Integer = n2.ndx
        Dim bnd As Integer
        Dim ovlp As Integer = 0
        Dim maxfr As Integer = -1
        Dim score As Double = 0.0
        Dim scr_mod As Double = 0.0
        Dim maxval As Double

        ' Invalid connections
        If n1.type <> STOP_TYPE AndAlso n2.type <> STOP_TYPE AndAlso n1.strand = n2.strand Then
            Return
        ElseIf n1.strand = 1 AndAlso n1.type <> STOP_TYPE AndAlso n2.strand = -1 Then
            Return
        ElseIf n1.strand = -1 AndAlso n1.type = STOP_TYPE AndAlso n2.strand = 1 Then
            Return
        ElseIf n1.strand = -1 AndAlso n1.type <> STOP_TYPE AndAlso n2.strand = 1 AndAlso n2.type = STOP_TYPE Then
            Return
        End If

        ' Edge artifacts
        If n1.traceb = -1 AndAlso n1.strand = 1 AndAlso n1.type = STOP_TYPE Then Return
        If n1.traceb = -1 AndAlso n1.strand = -1 AndAlso n1.type <> STOP_TYPE Then Return

        If n1.strand = n2.strand AndAlso n1.strand = 1 AndAlso n1.type <> STOP_TYPE AndAlso n2.type = STOP_TYPE Then
            ' 5'fwd -> 3'fwd
            If n2.stop_val >= n1.ndx Then Return
            If n1.ndx Mod 3 <> n2.ndx Mod 3 Then Return
            right += 2
            If flag = 0 Then
                scr_mod = tinf.Bias(0) * n1.gc_score(0) + tinf.Bias(1) * n1.gc_score(1) + tinf.Bias(2) * n1.gc_score(2)
            ElseIf flag = 1 Then
                score = n1.cscore + n1.sscore
            End If
        ElseIf n1.strand = n2.strand AndAlso n1.strand = -1 AndAlso n1.type = STOP_TYPE AndAlso n2.type <> STOP_TYPE Then
            ' 3'rev -> 5'rev
            If n1.stop_val <= n2.ndx Then Return
            If n1.ndx Mod 3 <> n2.ndx Mod 3 Then Return
            left -= 2
            If flag = 0 Then
                scr_mod = tinf.Bias(0) * n2.gc_score(0) + tinf.Bias(1) * n2.gc_score(1) + tinf.Bias(2) * n2.gc_score(2)
            ElseIf flag = 1 Then
                score = n2.cscore + n2.sscore
            End If
        ElseIf n1.strand = 1 AndAlso n1.type = STOP_TYPE AndAlso n2.strand = 1 AndAlso n2.type <> STOP_TYPE Then
            ' 3'fwd -> 5'fwd intergenic
            left += 2
            If left >= right Then Return
            If flag = 1 Then score = IntergenicMod(n1, n2, tinf)
        ElseIf n1.strand = 1 AndAlso n1.type = STOP_TYPE AndAlso n2.strand = -1 AndAlso n2.type = STOP_TYPE Then
            ' 3'fwd -> 3'rev
            left += 2
            right -= 2
            If left >= right Then Return
            maxfr = -1
            maxval = 0.0
            For i As Integer = 0 To 2
                If n2.star_ptr(i) = -1 Then Continue For
                n3 = nodes(n2.star_ptr(i))
                ovlp = left - n3.stop_val + 3
                If ovlp <= 0 OrElse ovlp >= MAX_OPP_OVLP Then Continue For
                If ovlp >= n3.ndx - left Then Continue For
                If n1.traceb = -1 Then Continue For
                If ovlp >= n3.stop_val - nodes(n1.traceb).ndx - 2 Then Continue For
                Dim val1 As Double = n3.cscore + n3.sscore + IntergenicMod(n3, n2, tinf)
                Dim val0 As Double = tinf.Bias(0) * n3.gc_score(0) + tinf.Bias(1) * n3.gc_score(1) + tinf.Bias(2) * n3.gc_score(2)
                If (flag = 1 AndAlso val1 > maxval) OrElse (flag = 0 AndAlso val0 > maxval) Then
                    maxfr = i
                    maxval = If(flag = 1, val1, val0)
                End If
            Next
            If maxfr <> -1 Then
                n3 = nodes(n2.star_ptr(maxfr))
                If flag = 0 Then
                    scr_mod = tinf.Bias(0) * n3.gc_score(0) + tinf.Bias(1) * n3.gc_score(1) + tinf.Bias(2) * n3.gc_score(2)
                ElseIf flag = 1 Then
                    score = n3.cscore + n3.sscore + IntergenicMod(n3, n2, tinf)
                End If
            ElseIf flag = 1 Then
                score = IntergenicMod(n1, n2, tinf)
            End If
        ElseIf n1.strand = -1 AndAlso n1.type <> STOP_TYPE AndAlso n2.strand = -1 AndAlso n2.type = STOP_TYPE Then
            ' 5'rev -> 3'rev
            right -= 2
            If left >= right Then Return
            If flag = 1 Then score = IntergenicMod(n1, n2, tinf)
        ElseIf n1.strand = -1 AndAlso n1.type <> STOP_TYPE AndAlso n2.strand = 1 AndAlso n2.type <> STOP_TYPE Then
            ' 5'rev -> 5'fwd
            If left >= right Then Return
            If flag = 1 Then score = IntergenicMod(n1, n2, tinf)
        ElseIf n1.strand = 1 AndAlso n2.strand = 1 AndAlso n1.type = STOP_TYPE AndAlso n2.type = STOP_TYPE Then
            ' 3'fwd -> 3'fwd operon
            If n2.stop_val >= n1.ndx Then Return
            Dim ptr As Integer = n1.star_ptr(n2.ndx Mod 3)
            If ptr = -1 Then Return
            n3 = nodes(ptr)
            left = n3.ndx
            right += 2
            If flag = 0 Then
                scr_mod = tinf.Bias(0) * n3.gc_score(0) + tinf.Bias(1) * n3.gc_score(1) + tinf.Bias(2) * n3.gc_score(2)
            ElseIf flag = 1 Then
                score = n3.cscore + n3.sscore + IntergenicMod(n1, n3, tinf)
            End If
        ElseIf n1.strand = -1 AndAlso n1.type = STOP_TYPE AndAlso n2.strand = -1 AndAlso n2.type = STOP_TYPE Then
            ' 3'rev -> 3'rev
            If n1.stop_val <= n2.ndx Then Return
            Dim ptr As Integer = n2.star_ptr(n1.ndx Mod 3)
            If ptr = -1 Then Return
            n3 = nodes(ptr)
            left -= 2
            right = n3.ndx
            If flag = 0 Then
                scr_mod = tinf.Bias(0) * n3.gc_score(0) + tinf.Bias(1) * n3.gc_score(1) + tinf.Bias(2) * n3.gc_score(2)
            ElseIf flag = 1 Then
                score = n3.cscore + n3.sscore + IntergenicMod(n3, n2, tinf)
            End If
        ElseIf n1.strand = 1 AndAlso n1.type = STOP_TYPE AndAlso n2.strand = -1 AndAlso n2.type <> STOP_TYPE Then
            ' 3'for -> 5'rev
            If n2.stop_val - 2 >= n1.ndx + 2 Then Return
            ovlp = (n1.ndx + 2) - (n2.stop_val - 2) + 1
            If ovlp >= MAX_OPP_OVLP Then Return
            If (n1.ndx + 2 - n2.stop_val - 2 + 1) >= (n2.ndx - n1.ndx + 3 + 1) Then Return
            If n1.traceb = -1 Then bnd = 0 Else bnd = nodes(n1.traceb).ndx
            If (n1.ndx + 2 - n2.stop_val - 2 + 1) >= (n2.stop_val - 3 - bnd + 1) Then Return
            left = n2.stop_val - 2
            If flag = 0 Then
                scr_mod = tinf.Bias(0) * n2.gc_score(0) + tinf.Bias(1) * n2.gc_score(1) + tinf.Bias(2) * n2.gc_score(2)
            ElseIf flag = 1 Then
                score = n2.cscore + n2.sscore - 0.15 * tinf.StWeight
            End If
        End If

        If flag = 0 Then
            score = CDbl(right - left + 1 - ovlp * 2) * scr_mod
        End If

        If n1.score + score >= n2.score Then
            n2.score = n1.score + score
            n2.traceb = p1
            n2.ov_mark = maxfr
        End If
    End Sub

    Friend Sub EliminateBadGenes(nodes() As ProdigalNode, dbeg As Integer, tinf As TrainingModel)
        If dbeg = -1 Then Return

        Dim path As Integer = dbeg
        While path >= 0 AndAlso nodes(path).traceb <> -1
            path = nodes(path).traceb
        End While

        While path >= 0 AndAlso nodes(path).tracef <> -1
            Dim nxt As Integer = nodes(path).tracef
            If nodes(path).strand = 1 AndAlso nodes(path).type = STOP_TYPE Then
                nodes(nxt).sscore += IntergenicMod(nodes(path), nodes(nxt), tinf)
            End If
            If nodes(path).strand = -1 AndAlso nodes(path).type <> STOP_TYPE Then
                nodes(path).sscore += IntergenicMod(nodes(path), nodes(nxt), tinf)
            End If
            path = nxt
        End While

        If dbeg < 0 Then Return
        path = dbeg
        While path >= 0 AndAlso nodes(path).traceb <> -1
            path = nodes(path).traceb
        End While

        While path >= 0 AndAlso nodes(path).tracef <> -1
            Dim nxt As Integer = nodes(path).tracef
            If nodes(path).strand = 1 AndAlso nodes(path).type <> STOP_TYPE AndAlso
               nodes(path).cscore + nodes(path).sscore < 0 Then
                nodes(path).elim = 1
                nodes(nxt).elim = 1
            End If
            If nodes(path).strand = -1 AndAlso nodes(path).type = STOP_TYPE AndAlso
               nodes(nxt).cscore + nodes(nxt).sscore < 0 Then
                nodes(path).elim = 1
                nodes(nxt).elim = 1
            End If
            path = nxt
        End While
    End Sub

    ' ========================================================================
    ' dicodon 模型
    ' ========================================================================

    Friend Function CalcMerBg6(seq As String, rseq As String, slen As Integer) As Double()
        Dim counts(4095) As Integer
        Dim glob As Integer = 0

        For i As Integer = 0 To slen - 6
            counts(Mer6Index(seq, i)) += 1
            counts(Mer6Index(rseq, i)) += 1
            glob += 2
        Next

        Dim bg(4095) As Double
        If glob > 0 Then
            For i As Integer = 0 To 4095
                bg(i) = counts(i) / CDbl(glob)
            Next
        End If
        Return bg
    End Function

    Friend Sub CalcDicodonGene(tinf As TrainingModel, seq As String, rseq As String, slen As Integer,
                               nodes() As ProdigalNode, dbeg As Integer)
        Dim counts(4095) As Integer
        Dim glob As Integer = 0
        Dim bg As Double() = CalcMerBg6(seq, rseq, slen)

        If dbeg < 0 Then
            For i As Integer = 0 To 4095
                tinf.GeneDC(i) = 0.0
            Next
            Return
        End If

        Dim left As Integer = -1
        Dim right As Integer = -1
        Dim in_gene As Integer = 0
        Dim path As Integer = dbeg

        While path >= 0
            If nodes(path).strand = -1 AndAlso nodes(path).type <> STOP_TYPE Then
                in_gene = -1
                left = slen - nodes(path).ndx - 1
            End If
            If nodes(path).strand = 1 AndAlso nodes(path).type = STOP_TYPE Then
                in_gene = 1
                right = nodes(path).ndx + 2
            End If
            If in_gene = -1 AndAlso nodes(path).strand = -1 AndAlso nodes(path).type = STOP_TYPE Then
                right = slen - nodes(path).ndx + 1
                For i As Integer = left To right - 6 Step 3
                    If i < 0 OrElse i + 5 >= slen Then Continue For
                    counts(Mer6Index(rseq, i)) += 1
                    glob += 1
                Next
                in_gene = 0
            End If
            If in_gene = 1 AndAlso nodes(path).strand = 1 AndAlso nodes(path).type <> STOP_TYPE Then
                left = nodes(path).ndx
                For i As Integer = left To right - 6 Step 3
                    If i < 0 OrElse i + 5 >= slen Then Continue For
                    counts(Mer6Index(seq, i)) += 1
                    glob += 1
                Next
                in_gene = 0
            End If
            path = nodes(path).traceb
        End While

        For i As Integer = 0 To 4095
            Dim prob As Double = If(glob > 0, counts(i) / CDbl(glob), 0.0)
            Dim val As Double
            If prob = 0 AndAlso bg(i) <> 0 Then
                val = -5.0
            ElseIf bg(i) = 0 Then
                val = 0.0
            Else
                val = Math.Log(prob / bg(i))
            End If
            If val > 5.0 Then val = 5.0
            If val < -5.0 Then val = -5.0
            tinf.GeneDC(i) = val
        Next
    End Sub

    ' ========================================================================
    ' ORF GC / raw coding score
    ' ========================================================================

    Friend Sub CalcOrfGc(seq As String, rseq As String, slen As Integer, nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel)
        Dim j As Integer
        Dim last(2) As Integer
        Dim fr As Integer
        Dim gc(2) As Double
        Dim gsize As Double

        For i As Integer = 0 To 2 : gc(i) = 0.0 : Next
        For i As Integer = nn - 1 To 0 Step -1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = 1 AndAlso nodes(i).type = STOP_TYPE Then
                last(fr) = nodes(i).ndx
                gc(fr) = IsGCBase(seq, nodes(i).ndx) + IsGCBase(seq, nodes(i).ndx + 1) + IsGCBase(seq, nodes(i).ndx + 2)
            ElseIf nodes(i).strand = 1 Then
                For j = last(fr) - 3 To nodes(i).ndx Step -3
                    gc(fr) += IsGCBase(seq, j) + IsGCBase(seq, j + 1) + IsGCBase(seq, j + 2)
                Next
                gsize = Math.Abs(nodes(i).stop_val - nodes(i).ndx) + 3.0
                nodes(i).gc_cont = gc(fr) / gsize
                last(fr) = nodes(i).ndx
            End If
        Next

        For i As Integer = 0 To 2 : gc(i) = 0.0 : Next
        For i As Integer = 0 To nn - 1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = -1 AndAlso nodes(i).type = STOP_TYPE Then
                last(fr) = nodes(i).ndx
                gc(fr) = IsGCBase(seq, nodes(i).ndx) + IsGCBase(seq, nodes(i).ndx - 1) + IsGCBase(seq, nodes(i).ndx - 2)
            ElseIf nodes(i).strand = -1 Then
                For j = last(fr) + 3 To nodes(i).ndx Step 3
                    gc(fr) += IsGCBase(seq, j) + IsGCBase(seq, j + 1) + IsGCBase(seq, j + 2)
                Next
                gsize = Math.Abs(nodes(i).stop_val - nodes(i).ndx) + 3.0
                nodes(i).gc_cont = gc(fr) / gsize
                last(fr) = nodes(i).ndx
            End If
        Next
    End Sub

    Friend Sub RawCodingScore(seq As String, rseq As String, slen As Integer,
                              nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel)
        Dim i As Integer
        Dim j As Integer
        Dim last(2) As Integer
        Dim fr As Integer
        Dim score(2) As Double
        Dim lfac As Double
        Dim no_stop As Double
        Dim gsize As Double

        If tinf.TransTable <> 11 Then
            no_stop = ((1 - tinf.GcContent) * (1 - tinf.GcContent) * tinf.GcContent) / 8.0
            no_stop += ((1 - tinf.GcContent) * (1 - tinf.GcContent) * (1 - tinf.GcContent)) / 8.0
            no_stop = 1 - no_stop
        Else
            no_stop = ((1 - tinf.GcContent) * (1 - tinf.GcContent) * tinf.GcContent) / 4.0
            no_stop += ((1 - tinf.GcContent) * (1 - tinf.GcContent) * (1 - tinf.GcContent)) / 8.0
            no_stop = 1 - no_stop
        End If

        ' First pass: coding potential
        For i = 0 To 2 : score(i) = 0.0 : Next
        For i = nn - 1 To 0 Step -1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = 1 AndAlso nodes(i).type = STOP_TYPE Then
                last(fr) = nodes(i).ndx
                score(fr) = 0.0
            ElseIf nodes(i).strand = 1 Then
                For j = last(fr) - 3 To nodes(i).ndx Step -3
                    score(fr) += tinf.GeneDC(Mer6Index(seq, j))
                Next
                nodes(i).cscore = score(fr)
                last(fr) = nodes(i).ndx
            End If
        Next

        For i = 0 To 2 : score(i) = 0.0 : Next
        For i = 0 To nn - 1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = -1 AndAlso nodes(i).type = STOP_TYPE Then
                last(fr) = nodes(i).ndx
                score(fr) = 0.0
            ElseIf nodes(i).strand = -1 Then
                For j = last(fr) + 3 To nodes(i).ndx Step 3
                    score(fr) += tinf.GeneDC(Mer6Index(rseq, slen - j - 1))
                Next
                nodes(i).cscore = score(fr)
                last(fr) = nodes(i).ndx
            End If
        Next

        ' Second pass: penalize start nodes with ascending coding to their left
        For i = 0 To 2 : score(i) = -10000.0 : Next
        For i = 0 To nn - 1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = 1 AndAlso nodes(i).type = STOP_TYPE Then
                score(fr) = -10000.0
            ElseIf nodes(i).strand = 1 Then
                If nodes(i).cscore > score(fr) Then
                    score(fr) = nodes(i).cscore
                Else
                    nodes(i).cscore -= (score(fr) - nodes(i).cscore)
                End If
            End If
        Next

        For i = 0 To 2 : score(i) = -10000.0 : Next
        For i = nn - 1 To 0 Step -1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = -1 AndAlso nodes(i).type = STOP_TYPE Then
                score(fr) = -10000.0
            ElseIf nodes(i).strand = -1 Then
                If nodes(i).cscore > score(fr) Then
                    score(fr) = nodes(i).cscore
                Else
                    nodes(i).cscore -= (score(fr) - nodes(i).cscore)
                End If
            End If
        Next

        ' Third pass: length-based factor
        For i = 0 To nn - 1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = 1 AndAlso nodes(i).type = STOP_TYPE Then
                score(fr) = -10000.0
            ElseIf nodes(i).strand = 1 Then
                gsize = (Math.Abs(nodes(i).stop_val - nodes(i).ndx) + 3.0) / 3.0
                If gsize > 1000.0 Then
                    lfac = Math.Log((1 - Math.Pow(no_stop, 1000.0)) / Math.Pow(no_stop, 1000.0))
                    lfac -= Math.Log((1 - Math.Pow(no_stop, 80.0)) / Math.Pow(no_stop, 80.0))
                    lfac *= (gsize - 80.0) / 920.0
                Else
                    lfac = Math.Log((1 - Math.Pow(no_stop, gsize)) / Math.Pow(no_stop, gsize))
                    lfac -= Math.Log((1 - Math.Pow(no_stop, 80.0)) / Math.Pow(no_stop, 80.0))
                End If
                If lfac > score(fr) Then
                    score(fr) = lfac
                Else
                    lfac -= DMax(DMin(score(fr) - lfac, lfac), 0.0)
                End If
                If lfac > 3.0 AndAlso nodes(i).cscore < 0.5 * lfac Then
                    nodes(i).cscore = 0.5 * lfac
                End If
                nodes(i).cscore += lfac
            End If
        Next

        For i = nn - 1 To 0 Step -1
            fr = nodes(i).ndx Mod 3
            If nodes(i).strand = -1 AndAlso nodes(i).type = STOP_TYPE Then
                score(fr) = -10000.0
            ElseIf nodes(i).strand = -1 Then
                gsize = (Math.Abs(nodes(i).stop_val - nodes(i).ndx) + 3.0) / 3.0
                If gsize > 1000.0 Then
                    lfac = Math.Log((1 - Math.Pow(no_stop, 1000.0)) / Math.Pow(no_stop, 1000.0))
                    lfac -= Math.Log((1 - Math.Pow(no_stop, 80.0)) / Math.Pow(no_stop, 80.0))
                    lfac *= (gsize - 80.0) / 920.0
                Else
                    lfac = Math.Log((1 - Math.Pow(no_stop, gsize)) / Math.Pow(no_stop, gsize))
                    lfac -= Math.Log((1 - Math.Pow(no_stop, 80.0)) / Math.Pow(no_stop, 80.0))
                End If
                If lfac > score(fr) Then
                    score(fr) = lfac
                Else
                    lfac -= DMax(DMin(score(fr) - lfac, lfac), 0.0)
                End If
                If lfac > 3.0 AndAlso nodes(i).cscore < 0.5 * lfac Then
                    nodes(i).cscore = 0.5 * lfac
                End If
                nodes(i).cscore += lfac
            End If
        Next
    End Sub

    ' ========================================================================
    ' Shine-Dalgarno RBS scoring
    ' ========================================================================

    Friend Function ShineDalgarnoExact(seq As String, pos As Integer, start As Integer, rwt() As Double) As Integer
        Dim limit As Integer = Math.Min(6, start - 4 - pos)
        Dim match(5) As Double
        For i As Integer = 0 To 5
            match(i) = -10.0
        Next

        For i As Integer = 0 To limit - 1
            If pos + i >= 0 Then
                If i Mod 3 = 0 AndAlso IsA(seq, pos + i) = 1 Then
                    match(i) = 2.0
                ElseIf i Mod 3 <> 0 AndAlso IsG(seq, pos + i) = 1 Then
                    match(i) = 3.0
                End If
            End If
        Next

        Dim max_val As Integer = 0
        For i As Integer = limit To 3 Step -1
            For j As Integer = 0 To limit - i
                Dim cur_ctr As Double = -2.0
                Dim mism As Integer = 0
                For k As Integer = j To j + i - 1
                    cur_ctr += match(k)
                    If match(k) < 0.0 Then mism += 1
                Next
                If mism > 0 Then Continue For

                Dim rdis As Integer = start - (pos + j + i)
                Dim dis_flag As Double
                If rdis < 5 AndAlso i < 5 Then
                    dis_flag = 2
                ElseIf rdis < 5 AndAlso i >= 5 Then
                    dis_flag = 1
                ElseIf rdis > 10 AndAlso rdis <= 12 AndAlso i < 5 Then
                    dis_flag = 1
                ElseIf rdis > 10 AndAlso rdis <= 12 AndAlso i >= 5 Then
                    dis_flag = 2
                ElseIf rdis >= 13 Then
                    dis_flag = 3
                Else
                    dis_flag = 0
                End If
                If rdis > 15 OrElse cur_ctr < 6.0 Then Continue For

                Dim cur_val As Integer = 0
                If cur_ctr < 6.0 Then
                    cur_val = 0
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 2 Then
                    cur_val = 1
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 3 Then
                    cur_val = 2
                ElseIf cur_ctr = 8.0 AndAlso dis_flag = 3 Then
                    cur_val = 3
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 3 Then
                    cur_val = 3
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 1 Then
                    cur_val = 6
                ElseIf cur_ctr = 11.0 AndAlso dis_flag = 3 Then
                    cur_val = 10
                ElseIf cur_ctr = 12.0 AndAlso dis_flag = 3 Then
                    cur_val = 10
                ElseIf cur_ctr = 14.0 AndAlso dis_flag = 3 Then
                    cur_val = 10
                ElseIf cur_ctr = 8.0 AndAlso dis_flag = 2 Then
                    cur_val = 11
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 2 Then
                    cur_val = 11
                ElseIf cur_ctr = 8.0 AndAlso dis_flag = 1 Then
                    cur_val = 12
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 1 Then
                    cur_val = 12
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 0 Then
                    cur_val = 13
                ElseIf cur_ctr = 8.0 AndAlso dis_flag = 0 Then
                    cur_val = 15
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 0 Then
                    cur_val = 16
                ElseIf cur_ctr = 11.0 AndAlso dis_flag = 2 Then
                    cur_val = 20
                ElseIf cur_ctr = 11.0 AndAlso dis_flag = 1 Then
                    cur_val = 21
                ElseIf cur_ctr = 11.0 AndAlso dis_flag = 0 Then
                    cur_val = 22
                ElseIf cur_ctr = 12.0 AndAlso dis_flag = 2 Then
                    cur_val = 20
                ElseIf cur_ctr = 12.0 AndAlso dis_flag = 1 Then
                    cur_val = 23
                ElseIf cur_ctr = 12.0 AndAlso dis_flag = 0 Then
                    cur_val = 24
                ElseIf cur_ctr = 14.0 AndAlso dis_flag = 2 Then
                    cur_val = 25
                ElseIf cur_ctr = 14.0 AndAlso dis_flag = 1 Then
                    cur_val = 26
                ElseIf cur_ctr = 14.0 AndAlso dis_flag = 0 Then
                    cur_val = 27
                End If

                If rwt(cur_val) < rwt(max_val) Then Continue For
                If rwt(cur_val) = rwt(max_val) AndAlso cur_val < max_val Then Continue For
                max_val = cur_val
            Next
        Next
        Return max_val
    End Function

    Friend Function ShineDalgarnoMm(seq As String, pos As Integer, start As Integer, rwt() As Double) As Integer
        Dim limit As Integer = Math.Min(6, start - 4 - pos)
        Dim match(5) As Double
        For i As Integer = 0 To 5
            match(i) = -10.0
        Next

        For i As Integer = 0 To limit - 1
            If pos + i >= 0 Then
                If i Mod 3 = 0 Then
                    If IsA(seq, pos + i) = 1 Then match(i) = 2.0 Else match(i) = -3.0
                Else
                    If IsG(seq, pos + i) = 1 Then match(i) = 3.0 Else match(i) = -2.0
                End If
            End If
        Next

        Dim max_val As Integer = 0
        For i As Integer = limit To 5 Step -1
            For j As Integer = 0 To limit - i
                Dim cur_ctr As Double = -2.0
                Dim mism As Integer = 0
                For k As Integer = j To j + i - 1
                    cur_ctr += match(k)
                    If match(k) < 0.0 Then mism += 1
                    If match(k) < 0.0 AndAlso (k <= j + 1 OrElse k >= j + i - 2) Then cur_ctr -= 10.0
                Next
                If mism <> 1 Then Continue For

                Dim rdis As Integer = start - (pos + j + i)
                Dim dis_flag As Double
                If rdis < 5 Then
                    dis_flag = 1
                ElseIf rdis > 10 AndAlso rdis <= 12 Then
                    dis_flag = 2
                ElseIf rdis >= 13 Then
                    dis_flag = 3
                Else
                    dis_flag = 0
                End If
                If rdis > 15 OrElse cur_ctr < 6.0 Then Continue For

                Dim cur_val As Integer = 0
                If cur_ctr < 6.0 Then
                    cur_val = 0
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 3 Then
                    cur_val = 2
                ElseIf cur_ctr = 7.0 AndAlso dis_flag = 3 Then
                    cur_val = 2
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 3 Then
                    cur_val = 3
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 2 Then
                    cur_val = 4
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 1 Then
                    cur_val = 5
                ElseIf cur_ctr = 6.0 AndAlso dis_flag = 0 Then
                    cur_val = 9
                ElseIf cur_ctr = 7.0 AndAlso dis_flag = 2 Then
                    cur_val = 7
                ElseIf cur_ctr = 7.0 AndAlso dis_flag = 1 Then
                    cur_val = 8
                ElseIf cur_ctr = 7.0 AndAlso dis_flag = 0 Then
                    cur_val = 14
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 2 Then
                    cur_val = 17
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 1 Then
                    cur_val = 18
                ElseIf cur_ctr = 9.0 AndAlso dis_flag = 0 Then
                    cur_val = 19
                End If

                If rwt(cur_val) < rwt(max_val) Then Continue For
                If rwt(cur_val) = rwt(max_val) AndAlso cur_val < max_val Then Continue For
                max_val = cur_val
            Next
        Next
        Return max_val
    End Function

    Friend Sub RbsScore(seq As String, rseq As String, slen As Integer,
                        nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel)
        For i As Integer = 0 To nn - 1
            If nodes(i).type = STOP_TYPE OrElse nodes(i).edge = 1 Then Continue For

            nodes(i).rbs(0) = 0
            nodes(i).rbs(1) = 0

            If nodes(i).strand = 1 Then
                For j As Integer = nodes(i).ndx - 20 To nodes(i).ndx - 6
                    If j < 0 Then Continue For
                    Dim cur0 As Integer = ShineDalgarnoExact(seq, j, nodes(i).ndx, tinf.RbsWt)
                    Dim cur1 As Integer = ShineDalgarnoMm(seq, j, nodes(i).ndx, tinf.RbsWt)
                    If cur0 > nodes(i).rbs(0) Then nodes(i).rbs(0) = cur0
                    If cur1 > nodes(i).rbs(1) Then nodes(i).rbs(1) = cur1
                Next
            ElseIf nodes(i).strand = -1 Then
                For j As Integer = slen - nodes(i).ndx - 21 To slen - nodes(i).ndx - 7
                    If j > slen - 1 Then Continue For
                    Dim cur0 As Integer = ShineDalgarnoExact(rseq, j, slen - 1 - nodes(i).ndx, tinf.RbsWt)
                    Dim cur1 As Integer = ShineDalgarnoMm(rseq, j, slen - 1 - nodes(i).ndx, tinf.RbsWt)
                    If cur0 > nodes(i).rbs(0) Then nodes(i).rbs(0) = cur0
                    If cur1 > nodes(i).rbs(1) Then nodes(i).rbs(1) = cur1
                Next
            End If
        Next
    End Sub

    Private Function GetMaxRb(nod As ProdigalNode, tinf As TrainingModel) As Integer
        Dim r0 As Integer = nod.rbs(0)
        Dim r1 As Integer = nod.rbs(1)

        If tinf.RbsWt(r0) > tinf.RbsWt(r1) + 1.0 OrElse r1 = 0 Then
            Return r0
        ElseIf tinf.RbsWt(r0) < tinf.RbsWt(r1) - 1.0 OrElse r0 = 0 Then
            Return r1
        Else
            Return Math.Max(r0, r1)
        End If
    End Function

    ' ========================================================================
    ' 起始位点 / 上游序列模型训练
    ' ========================================================================

    Friend Sub CountUpstreamComposition(seq As String, slen As Integer, strand As Integer, pos As Integer, tinf As TrainingModel)
        Dim start As Integer
        If strand = 1 Then
            start = pos
        Else
            start = slen - 1 - pos
        End If

        Dim count As Integer = 0
        For i As Integer = 1 To 44
            If i > 2 AndAlso i < 15 Then Continue For
            If start - i >= 0 Then
                tinf.UpsComp(count, BaseCode(seq(start - i))) += 1
            End If
            count += 1
        Next
    End Sub

    Friend Sub ScoreUpstreamComposition(seq As String, slen As Integer, nod As ProdigalNode, tinf As TrainingModel)
        Dim start As Integer
        If nod.strand = 1 Then
            start = nod.ndx
        Else
            start = slen - 1 - nod.ndx
        End If

        nod.uscore = 0.0
        Dim count As Integer = 0
        For i As Integer = 1 To 44
            If i > 2 AndAlso i < 15 Then Continue For
            If start - i < 0 Then Continue For
            nod.uscore += 0.4 * tinf.StWeight * tinf.UpsComp(count, BaseCode(seq(start - i)))
            count += 1
        Next
    End Sub

    Friend Sub TrainStartsSd(seq As String, rseq As String, slen As Integer,
                             nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel)
        Dim i As Integer, j As Integer, fr As Integer
        Dim rbs(2) As Integer, typ(2) As Integer, bndx(2) As Integer
        Dim max_rb As Integer
        Dim sum As Double, wt As Double
        Dim rbg(27) As Double, rreal(27) As Double
        Dim best(2) As Double
        Dim sthresh As Double = 35.0
        Dim tbg(2) As Double, treal(2) As Double

        wt = tinf.StWeight
        For j = 0 To 2
            tinf.TypeWt(j) = 0.0
        Next
        For j = 0 To 27
            tinf.RbsWt(j) = 0.0
        Next
        For i = 0 To 31
            For j = 0 To 3
                tinf.UpsComp(i, j) = 0.0
            Next
        Next

        ' Background of random start types
        For i = 0 To 2
            tbg(i) = 0.0
        Next
        For i = 0 To nn - 1
            If nodes(i).type = STOP_TYPE Then Continue For
            tbg(nodes(i).type) += 1.0
        Next
        sum = 0.0
        For i = 0 To 2
            sum += tbg(i)
        Next
        If sum <> 0 Then
            For i = 0 To 2
                tbg(i) /= sum
            Next
        End If

        For iteration As Integer = 0 To 9
            ' Recalculate RBS background
            For j = 0 To 27
                rbg(j) = 0.0
            Next
            For j = 0 To nn - 1
                If nodes(j).type = STOP_TYPE OrElse nodes(j).edge = 1 Then Continue For
                max_rb = GetMaxRb(nodes(j), tinf)
                rbg(max_rb) += 1.0
            Next
            sum = 0.0
            For j = 0 To 27
                sum += rbg(j)
            Next
            If sum <> 0 Then
                For j = 0 To 27
                    rbg(j) /= sum
                Next
            End If

            For j = 0 To 27
                rreal(j) = 0.0
            Next
            For j = 0 To 2
                treal(j) = 0.0
            Next

            ' Forward strand pass
            For j = 0 To 2
                best(j) = 0.0 : bndx(j) = -1 : rbs(j) = 0 : typ(j) = 0
            Next
            For j = 0 To nn - 1
                If nodes(j).type <> STOP_TYPE AndAlso nodes(j).edge = 1 Then Continue For
                fr = nodes(j).ndx Mod 3
                If nodes(j).type = STOP_TYPE AndAlso nodes(j).strand = 1 Then
                    If best(fr) >= sthresh AndAlso bndx(fr) >= 0 AndAlso (nodes(bndx(fr)).ndx Mod 3) = fr Then
                        rreal(rbs(fr)) += 1.0
                        treal(typ(fr)) += 1.0
                        If iteration = 9 Then
                            Call CountUpstreamComposition(seq, slen, 1, nodes(bndx(fr)).ndx, tinf)
                        End If
                    End If
                    best(fr) = 0.0 : bndx(fr) = -1 : rbs(fr) = 0 : typ(fr) = 0
                ElseIf nodes(j).strand = 1 Then
                    max_rb = GetMaxRb(nodes(j), tinf)
                    Dim sc As Double = nodes(j).cscore + wt * tinf.RbsWt(max_rb) + wt * tinf.TypeWt(nodes(j).type)
                    If sc >= best(fr) Then
                        best(fr) = nodes(j).cscore + wt * tinf.RbsWt(max_rb)
                        best(fr) += wt * tinf.TypeWt(nodes(j).type)
                        bndx(fr) = j
                        typ(fr) = nodes(j).type
                        rbs(fr) = max_rb
                    End If
                End If
            Next

            ' Reverse strand pass
            For j = 0 To 2
                best(j) = 0.0 : bndx(j) = -1 : rbs(j) = 0 : typ(j) = 0
            Next
            For j = nn - 1 To 0 Step -1
                If nodes(j).type <> STOP_TYPE AndAlso nodes(j).edge = 1 Then Continue For
                fr = nodes(j).ndx Mod 3
                If nodes(j).type = STOP_TYPE AndAlso nodes(j).strand = -1 Then
                    If best(fr) >= sthresh AndAlso bndx(fr) >= 0 AndAlso (nodes(bndx(fr)).ndx Mod 3) = fr Then
                        rreal(rbs(fr)) += 1.0
                        treal(typ(fr)) += 1.0
                        If iteration = 9 Then
                            Call CountUpstreamComposition(rseq, slen, -1, nodes(bndx(fr)).ndx, tinf)
                        End If
                    End If
                    best(fr) = 0.0 : bndx(fr) = -1 : rbs(fr) = 0 : typ(fr) = 0
                ElseIf nodes(j).strand = -1 Then
                    max_rb = GetMaxRb(nodes(j), tinf)
                    Dim sc As Double = nodes(j).cscore + wt * tinf.RbsWt(max_rb) + wt * tinf.TypeWt(nodes(j).type)
                    If sc >= best(fr) Then
                        best(fr) = nodes(j).cscore + wt * tinf.RbsWt(max_rb)
                        best(fr) += wt * tinf.TypeWt(nodes(j).type)
                        bndx(fr) = j
                        typ(fr) = nodes(j).type
                        rbs(fr) = max_rb
                    End If
                End If
            Next

            sum = 0.0
            For j = 0 To 27
                sum += rreal(j)
            Next
            If sum = 0.0 Then
                For j = 0 To 27
                    tinf.RbsWt(j) = 0.0
                Next
            Else
                For j = 0 To 27
                    rreal(j) /= sum
                    Dim val As Double
                    If rbg(j) <> 0 Then
                        val = Math.Log(rreal(j) / rbg(j))
                    Else
                        val = -4.0
                    End If
                    If val > 4.0 Then val = 4.0
                    If val < -4.0 Then val = -4.0
                    tinf.RbsWt(j) = val
                Next
            End If

            sum = 0.0
            For j = 0 To 2
                sum += treal(j)
            Next
            If sum = 0.0 Then
                For j = 0 To 2
                    tinf.TypeWt(j) = 0.0
                Next
            Else
                For j = 0 To 2
                    treal(j) /= sum
                    Dim val As Double
                    If tbg(j) <> 0 Then
                        val = Math.Log(treal(j) / tbg(j))
                    Else
                        val = -4.0
                    End If
                    If val > 4.0 Then val = 4.0
                    If val < -4.0 Then val = -4.0
                    tinf.TypeWt(j) = val
                Next
            End If

            If sum <= CDbl(nn) / 2000.0 Then
                sthresh /= 2.0
            End If
        Next

        ' Convert upstream base composition to log score
        For i = 0 To 31
            sum = 0.0
            For j = 0 To 3
                sum += tinf.UpsComp(i, j)
            Next
            If sum = 0.0 Then
                For j = 0 To 3
                    tinf.UpsComp(i, j) = 0.0
                Next
            Else
                For j = 0 To 3
                    Dim p As Double = tinf.UpsComp(i, j) / sum
                    If tinf.GcContent > 0.1 AndAlso tinf.GcContent < 0.9 Then
                        If j = 0 OrElse j = 3 Then
                            p = p * 2.0 / (1.0 - tinf.GcContent)
                        Else
                            p = p * 2.0 / tinf.GcContent
                        End If
                    ElseIf tinf.GcContent <= 0.1 Then
                        If j = 0 OrElse j = 3 Then
                            p = p * 2.0 / 0.9
                        Else
                            p = p * 2.0 / 0.1
                        End If
                    Else
                        If j = 0 OrElse j = 3 Then
                            p = p * 2.0 / 0.1
                        Else
                            p = p * 2.0 / 0.9
                        End If
                    End If
                    Dim val As Double = Math.Log(p)
                    If val > 4.0 Then val = 4.0
                    If val < -4.0 Then val = -4.0
                    tinf.UpsComp(i, j) = val
                Next
            End If
        Next
    End Sub

    Friend Sub DetermineSdUsage(tinf As TrainingModel)
        tinf.UsesSD = True
        If tinf.RbsWt(0) >= 0.0 Then tinf.UsesSD = False
        If tinf.RbsWt(16) < 1.0 AndAlso tinf.RbsWt(13) < 1.0 AndAlso tinf.RbsWt(15) < 1.0 AndAlso
           (tinf.RbsWt(0) >= -0.5 OrElse (tinf.RbsWt(22) < 2.0 AndAlso tinf.RbsWt(24) < 2.0 AndAlso tinf.RbsWt(27) < 2.0)) Then
            tinf.UsesSD = False
        End If
    End Sub

    ' ========================================================================
    ' score_nodes / add_genes / tweak_final_starts
    ' ========================================================================

    Friend Sub ScoreNodes(seq As String, rseq As String, slen As Integer,
                          nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel,
                          closed As Boolean)
        Call CalcOrfGc(seq, rseq, slen, nodes, nn, tinf)
        Call RawCodingScore(seq, rseq, slen, nodes, nn, tinf)

        ' 原始代码在 uses_sd=1 时调用 rbs_score；这里始终使用 SD 打分
        Call RbsScore(seq, rseq, slen, nodes, nn, tinf)

        For i As Integer = 0 To nn - 1
            If nodes(i).type = STOP_TYPE Then Continue For

            Dim edge_gene As Double = 0
            If nodes(i).edge = 1 Then edge_gene += 1
            If (nodes(i).strand = 1 AndAlso Not IsStopCodon(seq, nodes(i).stop_val)) OrElse
               (nodes(i).strand = -1 AndAlso Not IsStopCodon(rseq, slen - 1 - nodes(i).stop_val)) Then
                edge_gene += 1
            End If

            If nodes(i).edge = 1 Then
                nodes(i).tscore = EDGE_BONUS * tinf.StWeight / edge_gene
                nodes(i).uscore = 0.0
                nodes(i).rscore = 0.0
            Else
                nodes(i).tscore = tinf.TypeWt(nodes(i).type) * tinf.StWeight

                Dim rbs1 As Double = tinf.RbsWt(nodes(i).rbs(0))
                Dim rbs2 As Double = tinf.RbsWt(nodes(i).rbs(1))
                nodes(i).rscore = DMax(rbs1, rbs2) * tinf.StWeight

                If nodes(i).strand = 1 Then
                    Call ScoreUpstreamComposition(seq, slen, nodes(i), tinf)
                Else
                    Call ScoreUpstreamComposition(rseq, slen, nodes(i), tinf)
                End If

                If Not closed AndAlso nodes(i).ndx <= 2 AndAlso nodes(i).strand = 1 Then
                    nodes(i).uscore += EDGE_UPS * tinf.StWeight
                ElseIf Not closed AndAlso nodes(i).ndx >= slen - 3 AndAlso nodes(i).strand = -1 Then
                    nodes(i).uscore += EDGE_UPS * tinf.StWeight
                ElseIf i < 500 AndAlso nodes(i).strand = 1 Then
                    For j As Integer = i - 1 To 0 Step -1
                        If nodes(j).edge = 1 AndAlso nodes(i).stop_val = nodes(j).stop_val Then
                            nodes(i).uscore += EDGE_UPS * tinf.StWeight
                            Exit For
                        End If
                    Next
                ElseIf i >= nn - 500 AndAlso nodes(i).strand = -1 Then
                    For j As Integer = i + 1 To nn - 1
                        If nodes(j).edge = 1 AndAlso nodes(i).stop_val = nodes(j).stop_val Then
                            nodes(i).uscore += EDGE_UPS * tinf.StWeight
                            Exit For
                        End If
                    Next
                End If
            End If

            If ((nodes(i).ndx <= 2 AndAlso nodes(i).strand = 1) OrElse
                (nodes(i).ndx >= slen - 3 AndAlso nodes(i).strand = -1)) AndAlso
               nodes(i).edge = 0 AndAlso Not closed Then
                edge_gene += 1
                nodes(i).edge = 1
                nodes(i).tscore = 0.0
                nodes(i).uscore = EDGE_BONUS * tinf.StWeight / edge_gene
                nodes(i).rscore = 0.0
            End If

            If nodes(i).edge = 0 AndAlso edge_gene = 1 Then
                nodes(i).uscore -= 0.5 * EDGE_BONUS * tinf.StWeight
            End If

            If edge_gene = 0 AndAlso Math.Abs(nodes(i).ndx - nodes(i).stop_val) < 250 Then
                Dim span As Double = Math.Abs(nodes(i).ndx - nodes(i).stop_val)
                Dim negf As Double = 250.0 / span
                Dim posf As Double = span / 250.0
                If nodes(i).rscore < 0 Then nodes(i).rscore *= negf
                If nodes(i).uscore < 0 Then nodes(i).uscore *= negf
                If nodes(i).tscore < 0 Then nodes(i).tscore *= negf
                If nodes(i).rscore > 0 Then nodes(i).rscore *= posf
                If nodes(i).uscore > 0 Then nodes(i).uscore *= posf
                If nodes(i).tscore > 0 Then nodes(i).tscore *= posf
            End If

            nodes(i).sscore = nodes(i).tscore + nodes(i).rscore + nodes(i).uscore

            If nodes(i).cscore < 0.0 Then
                If edge_gene > 0 AndAlso nodes(i).edge = 0 Then
                    nodes(i).sscore -= tinf.StWeight
                Else
                    nodes(i).sscore -= 0.5
                End If
            End If
        Next
    End Sub

    Friend Function AddGenes(nodes() As ProdigalNode, dbeg As Integer) As List(Of ProdigalGene)
        Dim glist As New List(Of ProdigalGene)()
        If dbeg = -1 Then Return glist

        Dim path As Integer = dbeg
        While path >= 0 AndAlso nodes(path).traceb <> -1
            path = nodes(path).traceb
        End While

        Dim ctr As Integer = 0
        While path >= 0
            If nodes(path).elim = 1 Then
                path = nodes(path).tracef
                Continue While
            End If

            If glist.Count <= ctr Then glist.Add(New ProdigalGene())

            If nodes(path).strand = 1 AndAlso nodes(path).type <> STOP_TYPE Then
                glist(ctr).begin = nodes(path).ndx + 1
                glist(ctr).start_ndx = path
            End If
            If nodes(path).strand = -1 AndAlso nodes(path).type = STOP_TYPE Then
                glist(ctr).begin = nodes(path).ndx - 1
                glist(ctr).stop_ndx = path
            End If
            If nodes(path).strand = 1 AndAlso nodes(path).type = STOP_TYPE Then
                glist(ctr).[end] = nodes(path).ndx + 3
                glist(ctr).stop_ndx = path
                ctr += 1
            End If
            If nodes(path).strand = -1 AndAlso nodes(path).type <> STOP_TYPE Then
                glist(ctr).[end] = nodes(path).ndx + 1
                glist(ctr).start_ndx = path
                ctr += 1
            End If

            path = nodes(path).tracef
        End While

        If glist.Count > ctr Then
            glist.RemoveRange(ctr, glist.Count - ctr)
        End If

        Return glist
    End Function

    Friend Sub TweakFinalStarts(genes As List(Of ProdigalGene), nodes() As ProdigalNode, nn As Integer, tinf As TrainingModel)
        Dim ng As Integer = genes.Count
        Dim maxndx(1) As Integer
        Dim maxsc(1) As Double, maxigm(1) As Double

        For i As Integer = 0 To ng - 1
            Dim ndx As Integer = genes(i).start_ndx
            If ndx < 0 OrElse ndx >= nn Then Continue For
            Dim sc As Double = nodes(ndx).sscore + nodes(ndx).cscore
            Dim igm As Double = 0.0

            If i > 0 Then
                Dim prevStart As Integer = genes(i - 1).start_ndx
                Dim prevStop As Integer = genes(i - 1).stop_ndx
                If nodes(ndx).strand = 1 AndAlso nodes(prevStart).strand = 1 Then
                    igm = IntergenicMod(nodes(prevStop), nodes(ndx), tinf)
                ElseIf nodes(ndx).strand = 1 AndAlso nodes(prevStart).strand = -1 Then
                    igm = IntergenicMod(nodes(prevStart), nodes(ndx), tinf)
                End If
            End If
            If i < ng - 1 Then
                Dim nextStart As Integer = genes(i + 1).start_ndx
                Dim nextStop As Integer = genes(i + 1).stop_ndx
                If nodes(ndx).strand = -1 AndAlso nodes(nextStart).strand = 1 Then
                    igm = IntergenicMod(nodes(ndx), nodes(nextStart), tinf)
                ElseIf nodes(ndx).strand = -1 AndAlso nodes(nextStart).strand = -1 Then
                    igm = IntergenicMod(nodes(ndx), nodes(nextStop), tinf)
                End If
            End If

            maxndx(0) = -1 : maxndx(1) = -1
            maxsc(0) = 0.0 : maxsc(1) = 0.0
            maxigm(0) = 0.0 : maxigm(1) = 0.0

            For j As Integer = ndx - 100 To ndx + 99
                If j < 0 OrElse j >= nn OrElse j = ndx Then Continue For
                If nodes(j).type = STOP_TYPE OrElse nodes(j).stop_val <> nodes(ndx).stop_val Then Continue For

                Dim tigm As Double = 0.0
                If i > 0 Then
                    Dim prevStart As Integer = genes(i - 1).start_ndx
                    Dim prevStop As Integer = genes(i - 1).stop_ndx
                    If nodes(j).strand = 1 AndAlso nodes(prevStart).strand = 1 Then
                        If nodes(prevStop).ndx - nodes(j).ndx > MAX_SAM_OVLP Then Continue For
                        tigm = IntergenicMod(nodes(prevStop), nodes(j), tinf)
                    ElseIf nodes(j).strand = 1 AndAlso nodes(prevStart).strand = -1 Then
                        If nodes(prevStart).ndx - nodes(j).ndx >= 0 Then Continue For
                        tigm = IntergenicMod(nodes(prevStart), nodes(j), tinf)
                    End If
                End If
                If i < ng - 1 Then
                    Dim nextStart As Integer = genes(i + 1).start_ndx
                    Dim nextStop As Integer = genes(i + 1).stop_ndx
                    If nodes(j).strand = -1 AndAlso nodes(nextStart).strand = 1 Then
                        If nodes(j).ndx - nodes(nextStart).ndx >= 0 Then Continue For
                        tigm = IntergenicMod(nodes(j), nodes(nextStart), tinf)
                    ElseIf nodes(j).strand = -1 AndAlso nodes(nextStart).strand = -1 Then
                        If nodes(j).ndx - nodes(nextStop).ndx > MAX_SAM_OVLP Then Continue For
                        tigm = IntergenicMod(nodes(j), nodes(nextStop), tinf)
                    End If
                End If

                If maxndx(0) = -1 Then
                    maxndx(0) = j
                    maxsc(0) = nodes(j).cscore + nodes(j).sscore
                    maxigm(0) = tigm
                ElseIf nodes(j).cscore + nodes(j).sscore + tigm > maxsc(0) Then
                    maxndx(1) = maxndx(0) : maxsc(1) = maxsc(0) : maxigm(1) = maxigm(0)
                    maxndx(0) = j
                    maxsc(0) = nodes(j).cscore + nodes(j).sscore
                    maxigm(0) = tigm
                ElseIf maxndx(1) = -1 OrElse nodes(j).cscore + nodes(j).sscore + tigm > maxsc(1) Then
                    maxndx(1) = j
                    maxsc(1) = nodes(j).cscore + nodes(j).sscore
                    maxigm(1) = tigm
                End If
            Next

            For j As Integer = 0 To 1
                Dim mndx As Integer = maxndx(j)
                If mndx = -1 Then Continue For

                If nodes(mndx).tscore < nodes(ndx).tscore AndAlso
                   maxsc(j) - nodes(mndx).tscore >= sc - nodes(ndx).tscore + tinf.StWeight AndAlso
                   nodes(mndx).rscore > nodes(ndx).rscore AndAlso
                   nodes(mndx).uscore > nodes(ndx).uscore AndAlso
                   nodes(mndx).cscore > nodes(ndx).cscore AndAlso
                   Math.Abs(nodes(mndx).ndx - nodes(ndx).ndx) > 15 Then
                    maxsc(j) += nodes(ndx).tscore - nodes(mndx).tscore
                ElseIf Math.Abs(nodes(mndx).ndx - nodes(ndx).ndx) <= 15 AndAlso
                       nodes(mndx).rscore + nodes(mndx).tscore > nodes(ndx).rscore + nodes(ndx).tscore AndAlso
                       nodes(ndx).edge = 0 AndAlso nodes(mndx).edge = 0 Then
                    If nodes(ndx).cscore > nodes(mndx).cscore Then
                        maxsc(j) += nodes(ndx).cscore - nodes(mndx).cscore
                    End If
                    If nodes(ndx).uscore > nodes(mndx).uscore Then
                        maxsc(j) += nodes(ndx).uscore - nodes(mndx).uscore
                    End If
                    If igm > maxigm(j) Then
                        maxsc(j) += igm - maxigm(j)
                    End If
                Else
                    maxsc(j) = -1000.0
                End If
            Next

            Dim chosen As Integer = -1
            For j As Integer = 0 To 1
                If maxndx(j) = -1 Then Continue For
                If chosen = -1 AndAlso maxsc(j) + maxigm(j) > sc + igm Then
                    chosen = j
                ElseIf chosen >= 0 AndAlso maxsc(j) + maxigm(j) > maxsc(chosen) + maxigm(chosen) Then
                    chosen = j
                End If
            Next

            If chosen <> -1 Then
                If nodes(maxndx(chosen)).strand = 1 Then
                    genes(i).start_ndx = maxndx(chosen)
                    genes(i).begin = nodes(maxndx(chosen)).ndx + 1
                ElseIf nodes(maxndx(chosen)).strand = -1 Then
                    genes(i).start_ndx = maxndx(chosen)
                    genes(i).[end] = nodes(maxndx(chosen)).ndx + 1
                End If
            End If
        Next
    End Sub

End Module
