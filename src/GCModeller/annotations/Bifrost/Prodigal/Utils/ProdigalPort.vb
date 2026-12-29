Imports System.IO
Imports System.Text
Imports SMRUCC.genomics.SequenceModel.FASTA

''' <summary>
''' 基于原始 Prodigal 2.6.3 移植流程的训练与预测入口。
''' </summary>
Friend Module ProdigalPort

    Private ReadOnly SdMotifStrings As String() = {
        "None",
        "GGA/GAG/AGG",
        "3Base/5BMM",
        "4Base/6BMM",
        "AGxAG",
        "AGxAG",
        "GGA/GAG/AGG",
        "GGxGG",
        "GGxGG",
        "AGxAG",
        "AGGAG(G)/GGAGG",
        "AGGA/GGAG/GAGG",
        "AGGA/GGAG/GAGG",
        "GGA/GAG/AGG",
        "GGxGG",
        "AGGA",
        "GGAG/GAGG",
        "AGxAGG/AGGxGG",
        "AGxAGG/AGGxGG",
        "AGxAGG/AGGxGG",
        "AGGAG/GGAGG",
        "AGGAG",
        "AGGAG",
        "GGAGG",
        "GGAGG",
        "AGGAGG",
        "AGGAGG",
        "AGGAGG"
    }

    Private ReadOnly SdSpacerStrings As String() = {
        "None",
        "3-4bp",
        "13-15bp",
        "13-15bp",
        "11-12bp",
        "3-4bp",
        "11-12bp",
        "11-12bp",
        "3-4bp",
        "5-10bp",
        "13-15bp",
        "3-4bp",
        "11-12bp",
        "5-10bp",
        "5-10bp",
        "5-10bp",
        "5-10bp",
        "11-12bp",
        "3-4bp",
        "5-10bp",
        "11-12bp",
        "3-4bp",
        "5-10bp",
        "3-4bp",
        "5-10bp",
        "11-12bp",
        "3-4bp",
        "5-10bp"
    }

    Private Function SpacerToInt(spacer As String) As Integer
        Select Case spacer
            Case "3-4bp" : Return 4
            Case "5-10bp" : Return 7
            Case "11-12bp" : Return 11
            Case "13-15bp" : Return 14
            Case Else : Return 0
        End Select
    End Function

    Private Function CalculateConfidence(score As Double, startWeight As Double) As Double
        Dim conf As Double
        If score / startWeight < 41.0 Then
            conf = Math.Exp(score / startWeight)
            conf = (conf / (conf + 1.0)) * 100.0
        Else
            conf = 99.99
        End If
        If conf <= 50.0 Then conf = 50.0
        Return conf
    End Function

    ''' <summary>
    ''' 使用原始 Prodigal 训练流程从输入序列训练模型。
    ''' 输入的多条序列将按原始单基因组训练方式拼接（序列之间加入分隔序列）。
    ''' </summary>
    Friend Function TrainFromSequences(sequences As IEnumerable(Of FastaSeq)) As TrainingModel
        Console.WriteLine("开始无监督训练 (Prodigal 算法)...")

        Dim seqList As New List(Of FastaSeq)
        For Each s As FastaSeq In sequences
            If s IsNot Nothing AndAlso Not String.IsNullOrEmpty(s.SequenceData) Then
                seqList.Add(s)
            End If
        Next
        If seqList.Count = 0 Then
            Throw New InvalidDataException("错误：输入文件中没有有效序列")
        End If

        ' 拼接序列。原始 read_seq_training 在记录之间插入 12bp 的 TTAA 重复序列
        Dim sb As New StringBuilder()
        For Each s As FastaSeq In seqList
            If sb.Length > 0 Then sb.Append("TTAATTAATTAA")
            sb.Append(s.SequenceData.ToUpperInvariant())
        Next
        Dim seq As String = sb.ToString()
        Dim slen As Integer = seq.Length
        Dim rseq As String = SequenceUtils.ReverseComplement(seq)

        Dim tinf As New TrainingModel()
        tinf.StWeight = 4.35
        tinf.TransTable = 11

        ' GC 含量
        Dim gcCount As Integer = 0
        For i As Integer = 0 To slen - 1
            gcCount += IsGcBaseForTraining(seq, i)
        Next
        tinf.GcContent = If(slen > 0, gcCount / CDbl(slen), 0.5)
        Console.WriteLine($"  GC含量: {tinf.GcContent:P1}, 训练序列长度: {slen:N0} bp")

        ' 1. 构建节点并排序
        Dim nodeList As List(Of ProdigalNode) = AddNodes(seq, rseq, slen, closed:=False)
        Dim nodes As ProdigalNode() = nodeList.ToArray()
        Dim nn As Integer = nodes.Length
        Console.WriteLine($"  候选节点数: {nn}")

        ' 2. GC frame plot 与初始 DP (flag=0)
        Dim gcFrame As Integer() = CalcMostGcFrame(seq, slen)
        RecordGcBias(gcFrame, nodes, tinf)
        Console.WriteLine($"  GC frame bias: {tinf.Bias(0):F2} {tinf.Bias(1):F2} {tinf.Bias(2):F2}")

        RecordOverlappingStarts(nodes, nn, tinf, 0)
        Dim ipath As Integer = DProg(nodes, nn, tinf, 0)

        ' 3. 初始基因集训练编码模型
        CalcDicodonGene(tinf, seq, rseq, slen, nodes, ipath)
        RawCodingScore(seq, rseq, slen, nodes, nn, tinf)

        ' 4. RBS 与起始位点模型训练
        RbsScore(seq, rseq, slen, nodes, nn, tinf)
        TrainStartsSd(seq, rseq, slen, nodes, nn, tinf)
        DetermineSdUsage(tinf)
        ' 本实现只使用 SD 模型进行打分
        tinf.UsesSD = True

        ' 5. 训练集基因统计
        Dim trainGenes As List(Of ProdigalGene) = AddGenes(nodes, ipath)
        Dim ng As Integer = trainGenes.Count
        Dim totalLen As Long = 0
        Dim codonCounts(2) As Integer
        Dim typeTotal As Integer = 0
        For Each g As ProdigalGene In trainGenes
            If g.[end] >= g.begin Then
                totalLen += (g.[end] - g.begin + 1)
            End If
            If g.start_ndx >= 0 AndAlso g.start_ndx < nn Then
                Dim st As Integer = nodes(g.start_ndx).type
                If st >= 0 AndAlso st <= 2 Then
                    codonCounts(st) += 1
                    typeTotal += 1
                End If
            End If
        Next

        tinf.AvgGeneLength = If(ng > 0, totalLen / CDbl(ng), 0)
        tinf.TrainingGeneCount = ng
        tinf.IterationCount = 10
        tinf.Trained = True

        ' 兼容旧模型摘要字段
        tinf.StartCodonFreq.Clear()
        tinf.StartCodonFreq("ATG") = If(typeTotal > 0, codonCounts(0) / CDbl(typeTotal), 0.75)
        tinf.StartCodonFreq("GTG") = If(typeTotal > 0, codonCounts(1) / CDbl(typeTotal), 0.15)
        tinf.StartCodonFreq("TTG") = If(typeTotal > 0, codonCounts(2) / CDbl(typeTotal), 0.1)
        If tinf.GeneDC IsNot Nothing Then
            tinf.HexamerScores = DirectCast(tinf.GeneDC.Clone(), Double())
        End If

        Console.WriteLine($"训练完成！初始训练基因数: {ng}, 平均长度: {tinf.AvgGeneLength:F0} bp")
        Return tinf
    End Function

    Private Function IsGcBaseForTraining(seq As String, i As Integer) As Integer
        Dim c As Char = seq(i)
        If c = "G"c OrElse c = "C"c OrElse c = "g"c OrElse c = "c"c Then Return 1
        Return 0
    End Function

    ''' <summary>
    ''' 使用训练好的模型对单条序列进行基因预测。
    ''' </summary>
    Friend Function PredictSequence(fastaSeq As FastaSeq, model As TrainingModel, Optional minOrfLength As Integer = 90) As PredictionResult
        Dim seq As String = If(fastaSeq.SequenceData, "").ToUpperInvariant()
        Dim slen As Integer = seq.Length
        Dim result As New PredictionResult With {
            .SeqId = fastaSeq.locus_tag,
            .SeqLength = slen,
            .Model = model
        }

        If slen < MIN_EDGE_GENE Then Return result
        If model Is Nothing Then
            Throw New ArgumentNullException(NameOf(model))
        End If

        Dim rseq As String = SequenceUtils.ReverseComplement(seq)

        Dim nodeList As List(Of ProdigalNode) = AddNodes(seq, rseq, slen, closed:=False)
        Dim nodes As ProdigalNode() = nodeList.ToArray()
        Dim nn As Integer = nodes.Length
        If nn = 0 Then Return result

        ScoreNodes(seq, rseq, slen, nodes, nn, model, closed:=False)
        RecordOverlappingStarts(nodes, nn, model, 1)
        Dim ipath As Integer = DProg(nodes, nn, model, 1)
        EliminateBadGenes(nodes, ipath, model)
        Dim genes As List(Of ProdigalGene) = AddGenes(nodes, ipath)
        TweakFinalStarts(genes, nodes, nn, model)

        Dim geneIndex As Integer = 1
        For Each g As ProdigalGene In genes
            Dim startNode As ProdigalNode = nodes(g.start_ndx)
            Dim stopNode As ProdigalNode = nodes(g.stop_ndx)

            Dim geneBegin As Integer = g.begin
            Dim geneEnd As Integer = g.[end]
            If geneBegin < 1 Then geneBegin = 1
            If geneEnd > slen Then geneEnd = slen
            If geneEnd < geneBegin Then Continue For

            Dim geneLength As Integer = geneEnd - geneBegin + 1
            If minOrfLength > MIN_GENE AndAlso geneLength < minOrfLength Then Continue For

            Dim isForward As Boolean = startNode.strand = 1
            Dim ntSeq As String
            If isForward Then
                ntSeq = seq.Substring(geneBegin - 1, geneLength)
            Else
                ntSeq = SequenceUtils.ReverseComplement(seq.Substring(geneBegin - 1, geneLength))
            End If

            Dim aaSeq As String = SequenceUtils.Translate(ntSeq).TrimEnd("*"c)

            Dim startCodon As String
            If startNode.edge = 1 Then
                startCodon = "Edge"
            Else
                Select Case startNode.type
                    Case ATG_TYPE : startCodon = "ATG"
                    Case GTG_TYPE : startCodon = "GTG"
                    Case TTG_TYPE : startCodon = "TTG"
                    Case Else : startCodon = "ATG"
                End Select
            End If

            Dim stopCodon As String = "---"
            If stopNode.edge = 0 AndAlso ntSeq.Length >= 3 Then
                stopCodon = ntSeq.Substring(ntSeq.Length - 3, 3)
            End If

            Dim rbsIndex As Integer
            Dim rbs1 As Double = model.RbsWt(startNode.rbs(0)) * model.StWeight
            Dim rbs2 As Double = model.RbsWt(startNode.rbs(1)) * model.StWeight
            If rbs1 > rbs2 Then rbsIndex = startNode.rbs(0) Else rbsIndex = startNode.rbs(1)
            If rbsIndex < 0 OrElse rbsIndex >= SdMotifStrings.Length Then rbsIndex = 0

            Dim partialParts As New List(Of String)
            If startNode.edge = 1 Then partialParts.Add("5'")
            If stopNode.edge = 1 Then partialParts.Add("3'")
            Dim partialType As String = String.Join(";", partialParts)

            Dim totalScore As Double = startNode.cscore + startNode.sscore

            Dim gene As New PredictedGene With {
                .SeqId = result.SeqId,
                .Start = geneBegin,
                .[End] = geneEnd,
                .Strand = If(isForward, "+"c, "-"c),
                .Frame = If(isForward, (geneBegin - 1) Mod 3, (slen - geneEnd) Mod 3),
                .StartCodon = startCodon,
                .StopCodon = stopCodon,
                .Length = geneLength,
                .CodingScore = startNode.cscore,
                .StartScore = startNode.sscore,
                .RbsScore = startNode.rscore,
                .UpstreamScore = startNode.uscore,
                .TypeScore = startNode.tscore,
                .TotalScore = totalScore,
                .AaSequence = aaSeq,
                .NtSequence = ntSeq,
                .RbsMotif = SdMotifStrings(rbsIndex),
                .RbsSpacing = SpacerToInt(SdSpacerStrings(rbsIndex)),
                .GeneIndex = geneIndex,
                .PartialType = partialType,
                .RawStart = geneBegin - 1,
                .RawEnd = geneEnd - 1,
                .Selected = True,
                .Confidence = CalculateConfidence(totalScore, model.StWeight) / 100.0
            }

            result.Genes.Add(gene)
            geneIndex += 1
        Next

        ' 按基因组坐标排序，与原始 Prodigal 输出顺序保持一致
        result.Genes.Sort(Function(a, b) a.Start.CompareTo(b.Start))
        For i As Integer = 0 To result.Genes.Count - 1
            result.Genes(i).GeneIndex = i + 1
        Next

        Return result
    End Function

End Module
