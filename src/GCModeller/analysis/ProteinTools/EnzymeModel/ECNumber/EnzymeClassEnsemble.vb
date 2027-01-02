#Region "Microsoft.VisualBasic::ec-level1-ensemble, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\EnzymeClassEnsemble.vb"

' Level-1 one-vs-rest OOF stacking ensemble over the 8 EnzymeClass labels (0=non-enzyme, 1-7).
' Each binary ensemble emits a sigmoid-like P(c|x) used for multi-label soft / top-k routing.

Imports System.Globalization
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.Persistence

Namespace ECNumber

    ''' <summary>
    ''' Eight binary stacking ensembles (one per EnzymeClass label) trained on level-1 gapped
    ''' k-mer count vectors. Stacking uses stratified K-fold out-of-fold predictions for its
    ''' meta-learner, avoiding in-sample leakage.
    ''' </summary>
    Public Class EnzymeClassEnsemble

        ''' <summary>Number of level-1 labels (0 = non-enzyme, 1..7 = enzyme classes).</summary>
        Public Const ClassCount As Integer = 8

        Private ReadOnly models(ClassCount - 1) As StackingClassifier
        Private ReadOnly oofAccuracy(ClassCount - 1) As Double

        ''' <summary>Out-of-fold accuracy of each binary ensemble (NaN if the class was absent).</summary>
        Public ReadOnly Property OOFAccuracies As Double()
            Get
                Return CType(oofAccuracy.Clone(), Double())
            End Get
        End Property

        ''' <summary>Indices of classes that have a fitted ensemble.</summary>
        Public ReadOnly Property FittedClasses As Integer()
            Get
                Return Enumerable.Range(0, ClassCount).Where(Function(c) models(c) IsNot Nothing).ToArray
            End Get
        End Property

        ''' <summary>
        ''' Fits all one-vs-rest ensembles. Samples are encoded on demand (count vectors are never
        ''' materialized for the whole dataset), subsets are capped per class, and the eight binary
        ''' fits run in parallel on independent worker threads.
        ''' </summary>
        ''' <param name="samples">Training samples with their primary EnzymeClass label.</param>
        ''' <param name="encoder">Thread-safe sequence -&gt; level-1 count vector encoder.</param>
        Public Function Fit(samples As ECSample(),
                            encoder As Func(Of String, Double()),
                            options As ECNumberOptions,
                            Optional log As Action(Of String) = Nothing) As EnzymeClassEnsemble
            If samples Is Nothing OrElse samples.Length = 0 Then
                Throw New ArgumentException("training data is empty", NameOf(samples))
            End If
            If encoder Is Nothing Then
                Throw New ArgumentNullException(NameOf(encoder))
            End If

            Dim indexes As Integer() = Enumerable.Range(0, samples.Length).ToArray()
            Dim lock As New Object

            Call Enumerable.Range(0, ClassCount).AsParallel().ForAll(
                Sub(c)
                    Try
                        Call FitOneClass(c, samples, indexes, encoder, options, log)
                    Catch ex As Exception
                        SyncLock lock
                            Call log?.Invoke($"[level-1] class {c}: FAILED - {ex.Message}")
                        End SyncLock
                    End Try
                End Sub)

            Return Me
        End Function

        Private Sub FitOneClass(c As Integer,
                                samples As ECSample(),
                                indexes As Integer(),
                                encoder As Func(Of String, Double()),
                                options As ECNumberOptions,
                                log As Action(Of String))
            Dim random As New Random(options.Seed + c * 7919)
            Dim positives As New List(Of Integer)
            Dim negatives As New List(Of Integer)

            For Each i As Integer In indexes
                If samples(i).PrimaryClass = c Then
                    Call positives.Add(i)
                Else
                    Call negatives.Add(i)
                End If
            Next

            oofAccuracy(c) = Double.NaN

            If positives.Count < 2 OrElse negatives.Count < 2 Then
                SyncLock log
                    Call log?.Invoke($"[level-1] class {c}: skipped (pos={positives.Count}, neg={negatives.Count})")
                End SyncLock
                Return
            End If

            Dim cap As Integer = If(options.Level1MaxPerClass > 0, options.Level1MaxPerClass, positives.Count)
            Dim posUsed As List(Of Integer) = positives

            If positives.Count > cap Then
                posUsed = positives.OrderBy(Function(idx) random.Next()).Take(cap).ToList
            End If

            Dim targetNeg As Integer = CInt(Math.Round(posUsed.Count * Math.Max(0.25, options.NegativeRatio)))
            targetNeg = Math.Min(negatives.Count, Math.Max(targetNeg, 4))
            Dim negShuffled As Integer() = negatives.OrderBy(Function(idx) random.Next()).Take(targetNeg).ToArray
            Dim order As Integer() = posUsed.Concat(negShuffled).OrderBy(Function(idx) random.Next()).ToArray
            Dim folds As Integer = Math.Min(options.StackFolds, Math.Min(posUsed.Count, negShuffled.Length) \ 2)

            If folds < 2 Then
                SyncLock log
                    Call log?.Invoke($"[level-1] class {c}: skipped (not enough samples for {options.StackFolds}-fold OOF stacking)")
                End SyncLock
                Return
            End If

            ' encode the (capped) subset on demand, in parallel
            Dim x As Double()() = order.AsParallel().Select(Function(idx) encoder(samples(idx).Sequence)).ToArray()
            Dim y As Double() = New Double(order.Length - 1) {}

            For i As Integer = 0 To order.Length - 1
                y(i) = If(samples(order(i)).PrimaryClass = c, 1.0R, 0.0R)
            Next

            Dim learners As New List(Of IClassifierLearner)

            If order.Length <= options.Level1SvmLimit Then
                Call learners.Add(New SvmClassifierLearner())
            End If

            Call learners.Add(New NaiveBayesClassifierLearner())
            Call learners.Add(New LogisticClassifierLearner With {
                .Iterations = If(order.Length > 10000, 300, 2000)
            })

            If options.UseXGBoost Then
                Call learners.Add(New XGBoostClassifierLearner With {.Seed = options.Seed})
            End If

            Dim stack As New StackingClassifier(learners, New LogisticClassifierLearner(), folds, options.Seed) With {
                .Parallel = True
            }

            Call stack.Train(x, y)

            models(c) = stack
            oofAccuracy(c) = stack.OofAccuracy

            SyncLock log
                Call log?.Invoke($"[level-1] class {c}: n={order.Length} (pos={posUsed.Count}, neg={negShuffled.Length}) " &
                                 $"learners=[{String.Join(",", learners.Select(Function(l) l.Name))}] oof={stack.OofAccuracy:F3}")
            End SyncLock
        End Sub

        ''' <summary>Predicts the 8-dimensional multi-label probability vector P(EnzymeClass | x).</summary>
        Public Function PredictProbabilities(x As Double()) As Double()
            Dim prob As Double() = New Double(ClassCount - 1) {}

            For c As Integer = 0 To ClassCount - 1
                If models(c) Is Nothing Then Continue For

                Dim p As Double() = models(c).PredictProbability(x)
                Dim classes As Double() = models(c).Classes
                Dim positive As Integer = Array.IndexOf(classes, 1.0R)

                If positive >= 0 AndAlso positive < p.Length Then
                    prob(c) = p(positive)
                End If
            Next

            Return prob
        End Function

        ''' <summary>Persists each fitted binary stacking ensemble in a sub-directory.</summary>
        Public Sub Save(directory As String)
            Call IO.Directory.CreateDirectory(directory)
            Dim lines As New List(Of String)

            For c As Integer = 0 To ClassCount - 1
                If models(c) Is Nothing Then Continue For

                Call models(c).Save(IO.Path.Combine(directory, $"class_{c}"))
                Call lines.Add($"{c}={oofAccuracy(c).ToString("R", CultureInfo.InvariantCulture)}")
            Next

            Call IO.File.WriteAllLines(IO.Path.Combine(directory, "classes.txt"), lines)
        End Sub

        ''' <summary>Restores the ensembles written by <see cref="Save"/>.</summary>
        Public Shared Function Load(directory As String) As EnzymeClassEnsemble
            Dim result As New EnzymeClassEnsemble
            Dim manifest As String = IO.Path.Combine(directory, "classes.txt")

            If Not IO.File.Exists(manifest) Then
                Throw New IO.FileNotFoundException("level-1 ensemble manifest not found", manifest)
            End If

            For Each line As String In IO.File.ReadAllLines(manifest)
                Dim eq As Integer = line.IndexOf("="c)

                If eq <= 0 Then Continue For

                Dim c As Integer = Integer.Parse(line.Substring(0, eq))

                If c < 0 OrElse c >= ClassCount Then Continue For

                result.models(c) = DirectCast(EnsembleModelStore.LoadClassifier(IO.Path.Combine(directory, $"class_{c}")), StackingClassifier)
                result.oofAccuracy(c) = Double.Parse(line.Substring(eq + 1), CultureInfo.InvariantCulture)
            Next

            Return result
        End Function
    End Class

End Namespace

#End Region
