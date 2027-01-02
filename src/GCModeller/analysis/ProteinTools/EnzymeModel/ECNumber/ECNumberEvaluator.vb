#Region "Microsoft.VisualBasic::ec-evaluator, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\ECNumberEvaluator.vb"

' End-to-end evaluation: level-1 top-1/top-2, routing confusion, per-branch conditional
' accuracy, hierarchical micro-F1 and hard-vs-soft routing ablation.

Imports SMRUCC.genomics.Model.ProteinLanguage.Kmer

Namespace ECNumber

    ''' <summary>End-to-end metrics of the two-level EC prediction pipeline.</summary>
    Public Class ECMetrics

        Public Property EvaluatedCount As Integer
        Public Property Level1Top1 As Double
        Public Property Level1Top2 As Double
        Public Property SoftRoutingAccuracy As Double
        Public Property HardRoutingAccuracy As Double
        Public Property Level2MicroF1 As Double
        Public Property Level3MicroF1 As Double
        Public Property Level4MicroF1 As Double
        Public Property BranchConditionalAccuracy As New Dictionary(Of Integer, Double)
        Public Property RoutingConfusion As String

        ''' <summary>Renders the metrics as a flat array of (name, value) rows for reporting.</summary>
        Public Function ToRows() As List(Of KeyValuePair(Of String, Double))
            Dim rows As New List(Of KeyValuePair(Of String, Double)) From {
                New KeyValuePair(Of String, Double)("evaluated", EvaluatedCount),
                New KeyValuePair(Of String, Double)("level1_top1", Level1Top1),
                New KeyValuePair(Of String, Double)("level1_top2", Level1Top2),
                New KeyValuePair(Of String, Double)("soft_routing_accuracy", SoftRoutingAccuracy),
                New KeyValuePair(Of String, Double)("hard_routing_accuracy", HardRoutingAccuracy),
                New KeyValuePair(Of String, Double)("level2_micro_f1", Level2MicroF1),
                New KeyValuePair(Of String, Double)("level3_micro_f1", Level3MicroF1),
                New KeyValuePair(Of String, Double)("level4_micro_f1", Level4MicroF1)
            }

            For Each kv In BranchConditionalAccuracy.OrderBy(Function(x) x.Key)
                Call rows.Add(New KeyValuePair(Of String, Double)($"branch_ec{kv.Key}_accuracy", kv.Value))
            Next

            Return rows
        End Function
    End Class

    ''' <summary>Computes end-to-end and hierarchical metrics on an annotated sample set.</summary>
    Public Module ECNumberEvaluator

        Public Function Evaluate(model As ECNumberPredictor, samples As IEnumerable(Of ECSample)) As ECMetrics
            Dim arr As ECSample() = samples.ToArray()
            Dim metrics As New ECMetrics

            If arr.Length = 0 Then Return metrics

            ' cap the evaluation workload on production-sized datasets (stratified by class)
            Dim cap As Integer = model.Options.MaxEvalSamples

            If cap > 0 AndAlso arr.Length > cap Then
                Dim random As New Random(model.Options.Seed)
                Dim picked As New List(Of ECSample)

                For Each group As System.Linq.IGrouping(Of Integer, ECSample) In arr.GroupBy(Function(s) s.PrimaryClass).OrderBy(Function(g) g.Key)
                    Dim gArr As ECSample() = group.ToArray()
                    Dim nTake As Integer = Math.Max(1, CInt(Math.Round(gArr.Length * cap / CDbl(arr.Length))))

                    Call picked.AddRange(gArr.OrderBy(Function(x) random.Next()).Take(nTake))
                Next

                arr = picked.Take(cap).ToArray
            End If

            metrics.EvaluatedCount = arr.Length

            ' per-sample predictions are independent -> evaluate in parallel
            Dim records As EvalRecord() = arr.AsParallel() _
                .Select(Function(s) EvaluateOne(model, s)) _
                .ToArray()

            Dim top1 As Integer = records.Count(Function(r) r.Top1)
            Dim top2 As Integer = records.Count(Function(r) r.Top2)
            Dim softHit As Integer = records.Count(Function(r) r.SoftHit)
            Dim hardHit As Integer = records.Count(Function(r) r.HardHit)
            Dim confusion As Integer(,) = New Integer(7, 7) {}
            Dim branchHit As Integer() = New Integer(7) {}
            Dim branchTotal As Integer() = New Integer(7) {}
            Dim tp As Integer() = New Integer(3) {}
            Dim fp As Integer() = New Integer(3) {}
            Dim fn As Integer() = New Integer(3) {}

            For Each rec As EvalRecord In records
                confusion(rec.Truth, rec.Routed) += 1

                If rec.Truth >= 1 AndAlso rec.Truth <= 7 Then
                    branchTotal(rec.Truth) += 1
                    If rec.ExactHit Then branchHit(rec.Truth) += 1
                End If

                For level As Integer = 2 To 4
                    Dim truthKey As String = LevelPrefix(rec.PrimaryLabel, level)
                    Dim predKey As String = LevelPrefix(rec.PredictedEC, level)

                    If truthKey Is Nothing Then Continue For

                    If predKey = truthKey Then
                        tp(level - 2) += 1
                    Else
                        fn(level - 2) += 1
                        If predKey IsNot Nothing Then fp(level - 2) += 1
                    End If
                Next
            Next

            metrics.Level1Top1 = top1 / CDbl(arr.Length)
            metrics.Level1Top2 = top2 / CDbl(arr.Length)
            metrics.SoftRoutingAccuracy = softHit / CDbl(arr.Length)
            metrics.HardRoutingAccuracy = hardHit / CDbl(arr.Length)
            metrics.Level2MicroF1 = MicroF1(tp(0), fp(0), fn(0))
            metrics.Level3MicroF1 = MicroF1(tp(1), fp(1), fn(1))
            metrics.Level4MicroF1 = MicroF1(tp(2), fp(2), fn(2))

            For c As Integer = 1 To 7
                If branchTotal(c) > 0 Then
                    metrics.BranchConditionalAccuracy(c) = branchHit(c) / CDbl(branchTotal(c))
                End If
            Next

            Dim lines As New List(Of String) From {"true\routed,0,1,2,3,4,5,6,7"}

            For c As Integer = 0 To 7
                Dim cells As New List(Of String) From {c.ToString}

                For r As Integer = 0 To 7
                    Call cells.Add(confusion(c, r).ToString)
                Next

                Call lines.Add(String.Join(",", cells))
            Next

            metrics.RoutingConfusion = String.Join(vbLf, lines)
            Return metrics
        End Function

        Private Class EvalRecord
            Public Property Truth As Integer
            Public Property PrimaryLabel As ECLabel
            Public Property Routed As Integer
            Public Property PredictedEC As String
            Public Property Top1 As Boolean
            Public Property Top2 As Boolean
            Public Property SoftHit As Boolean
            Public Property HardHit As Boolean
            Public Property ExactHit As Boolean
        End Class

        Private Function EvaluateOne(model As ECNumberPredictor, sample As ECSample) As EvalRecord
            Dim count As Double() = ECNumberDatasetBuilder.CountVector(sample.Sequence, model.Options)
            Dim prob As Double() = model.Level1.PredictProbabilities(count)
            Dim truth As Integer = sample.PrimaryClass
            Dim ranked As Integer() = Enumerable.Range(0, 8).OrderByDescending(Function(c) prob(c)).ToArray
            Dim softPred As ECPrediction = model.Predict(sample.Sequence, sample.Id, forceHardRouting:=False)
            Dim hardPred As ECPrediction = model.Predict(sample.Sequence, sample.Id, forceHardRouting:=True)
            Dim routed As Integer = If(softPred.RoutedClasses IsNot Nothing AndAlso softPred.RoutedClasses.Length > 0,
                                       softPred.RoutedClasses(0), 0)

            Return New EvalRecord With {
                .Truth = truth,
                .PrimaryLabel = sample.PrimaryLabel,
                .Routed = routed,
                .PredictedEC = softPred.PredictedEC,
                .Top1 = ranked(0) = truth,
                .Top2 = ranked(0) = truth OrElse ranked(1) = truth,
                .SoftHit = HierarchicalMatch(truth, sample.PrimaryLabel, softPred.PredictedEC),
                .HardHit = HierarchicalMatch(truth, sample.PrimaryLabel, hardPred.PredictedEC),
                .ExactHit = ExactMatch(sample.PrimaryLabel, softPred.PredictedEC)
            }
        End Function

        Private Function MicroF1(tp As Integer, fp As Integer, fn As Integer) As Double
            Dim denom As Double = 2.0 * tp + fp + fn
            Return If(denom > 0, 2.0 * tp / denom, 0.0R)
        End Function

        ''' <summary>Exact EC string match (case/format normalized).</summary>
        Private Function ExactMatch(label As ECLabel, predicted As String) As Boolean
            If label Is Nothing OrElse label.ClassIndex = 0 Then
                Return String.IsNullOrWhiteSpace(predicted) OrElse predicted = "0.-.-.-" OrElse predicted = "unknown"
            End If

            Return String.Equals(label.ECString, predicted, StringComparison.Ordinal)
        End Function

        ''' <summary>Hierarchical match up to the deepest level annotated in the ground truth.</summary>
        Private Function HierarchicalMatch(truthClass As Integer, label As ECLabel, predicted As String) As Boolean
            If truthClass = 0 Then
                Return String.IsNullOrWhiteSpace(predicted) OrElse predicted = "0.-.-.-" OrElse predicted = "unknown"
            End If

            If label Is Nothing OrElse String.IsNullOrWhiteSpace(predicted) OrElse predicted = "unknown" Then Return False

            Dim depth As Integer = 1

            If label.Level2 > 0 Then depth = 2
            If label.Level3 > 0 Then depth = 3
            If label.Level4 > 0 Then depth = 4

            Dim truthKey As String = LevelPrefix(label, depth)
            Dim predKey As String = LevelPrefix(predicted, depth)

            Return truthKey IsNot Nothing AndAlso String.Equals(truthKey, predKey, StringComparison.Ordinal)
        End Function

        ''' <summary>Returns the first <paramref name="level"/> tokens of an EC string, or Nothing if unknown.</summary>
        Private Function LevelPrefix(label As ECLabel, level As Integer) As String
            If label Is Nothing Then Return Nothing
            Return LevelPrefix(label.ECString, level)
        End Function

        Private Function LevelPrefix(ec As String, level As Integer) As String
            If String.IsNullOrWhiteSpace(ec) OrElse ec = "unknown" Then Return Nothing

            Dim parts As String() = ec.Split("."c)

            If parts.Length < level Then Return Nothing
            If parts.Take(level).Any(Function(p) p = "-") Then Return Nothing

            Return String.Join(".", parts.Take(level))
        End Function
    End Module

End Namespace

#End Region
