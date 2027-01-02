#Region "Microsoft.VisualBasic::ec-level1-ensemble, GCModeller\analysis\ProteinTools\EnzymeModel\ECNumber\EnzymeClassEnsemble.vb"

' Level-1 one-vs-rest OOF stacking ensemble over the 8 EnzymeClass labels (0=non-enzyme, 1-7).
' Each binary ensemble emits a sigmoid-like P(c|x) used for multi-label soft / top-k routing.

Imports System.Globalization
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble
Imports Microsoft.VisualBasic.MachineLearning.Bootstrapping.Ensemble.Persistence

Namespace SMRUCC.genomics.Model.EnzymeModel.ECNumber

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

        ''' <summary>Fits all one-vs-rest ensembles.</summary>
        Public Function Fit(countVectors As Double()(),
                            primaryClasses As Integer(),
                            options As ECNumberOptions,
                            Optional log As Action(Of String) = Nothing) As EnzymeClassEnsemble
            If countVectors Is Nothing OrElse primaryClasses Is Nothing OrElse countVectors.Length <> primaryClasses.Length Then
                Throw New ArgumentException("feature matrix and label vector must have the same length")
            End If
            If countVectors.Length = 0 Then
                Throw New ArgumentException("training data is empty")
            End If

            Dim random As New Random(options.Seed)

            For c As Integer = 0 To ClassCount - 1
                Dim positives As New List(Of Integer)
                Dim negatives As New List(Of Integer)

                For i As Integer = 0 To primaryClasses.Length - 1
                    If primaryClasses(i) = c Then
                        Call positives.Add(i)
                    Else
                        Call negatives.Add(i)
                    End If
                Next

                oofAccuracy(c) = Double.NaN

                If positives.Count < 2 OrElse negatives.Count < 2 Then
                    Call log?.Invoke($"[level-1] class {c}: skipped (pos={positives.Count}, neg={negatives.Count})")
                    Continue For
                End If

                Dim targetNeg As Integer = CInt(Math.Round(positives.Count * Math.Max(0.25, options.NegativeRatio)))
                targetNeg = Math.Min(negatives.Count, Math.Max(targetNeg, 4))
                Dim negShuffled As Integer() = negatives.OrderBy(Function(x) random.Next()).Take(targetNeg).ToArray
                Dim order As Integer() = positives.Concat(negShuffled).OrderBy(Function(x) random.Next()).ToArray
                Dim x As Double()() = New Double(order.Length - 1)() {}
                Dim y As Double() = New Double(order.Length - 1) {}

                For i As Integer = 0 To order.Length - 1
                    x(i) = countVectors(order(i))
                    y(i) = If(primaryClasses(order(i)) = c, 1.0R, 0.0R)
                Next

                Dim folds As Integer = Math.Min(options.StackFolds, Math.Min(positives.Count, negShuffled.Length) \ 2)

                If folds < 2 Then
                    Call log?.Invoke($"[level-1] class {c}: skipped (not enough samples for {options.StackFolds}-fold OOF stacking)")
                    Continue For
                End If

                Dim learners As New List(Of IClassifierLearner) From {
                    New SvmClassifierLearner(),
                    New NaiveBayesClassifierLearner(),
                    New LogisticClassifierLearner()
                }

                If options.UseXGBoost Then
                    Call learners.Add(New XGBoostClassifierLearner With {.Seed = options.Seed})
                End If

                Dim stack As New StackingClassifier(learners, New LogisticClassifierLearner(), folds, options.Seed)
                Call stack.Train(x, y)

                models(c) = stack
                oofAccuracy(c) = stack.OofAccuracy

                Call log?.Invoke($"[level-1] class {c}: n={order.Length} (pos={positives.Count}, neg={negShuffled.Length}) oof={stack.OofAccuracy:F3}")
            Next

            Return Me
        End Function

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
