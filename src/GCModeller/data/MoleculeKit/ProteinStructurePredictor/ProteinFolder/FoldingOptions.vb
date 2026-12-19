Namespace ProteinStructure

    ''' <summary>Controls the two stage folding protocol.</summary>
    Public NotInheritable Class FoldingOptions

        ''' <summary>Number of simulated annealing moves per restart.</summary>
        Public Property SaIterations As Integer = 6000

        ''' <summary>Initial Metropolis temperature in energy units.</summary>
        Public Property SaInitialTemperature As Double = 8.0

        ''' <summary>Geometric cooling factor.</summary>
        Public Property SaCoolingRate As Double = 0.9985

        ''' <summary>Maximum L-BFGS-B iterations of the refinement stage.</summary>
        Public Property LbfgsIterations As Integer = 600

        ''' <summary>Number of independent annealing / refinement runs.</summary>
        Public Property Restarts As Integer = 2

        ''' <summary>Random seed for reproducible models.</summary>
        Public Property RandomSeed As Integer = 42

        ''' <summary>Optional external distance restraints (one based tabular file).</summary>
        Public Property DistanceRestraintFile As String

        ''' <summary>Optional trained distance predictor.</summary>
        Public Property Predictor As IDistancePredictor

        ''' <summary>Enable the trRosetta distogram spline potential.</summary>
        Public Property UseTrRosetta As Boolean = True

        ''' <summary>Probability cutoffs sampled in the trRosetta constraint protocol.</summary>
        Public Property TrRosettaCutoffs As Double() = {0.05, 0.15, 0.25}

        ''' <summary>Sequence separation stages: 1 short, 2 medium, 3 all.</summary>
        Public Property TrRosettaStages As Integer() = {1, 2, 3}

        ''' <summary>Global weight of the AtomPair spline constraints in centroid mode.</summary>
        Public Property TrRosettaWeight As Double = 5.0

        ''' <summary>Distogram from a trained network [L,L,37]. A physics prior is used when absent.</summary>
        Public Property Distogram As Distogram
    End Class

End Namespace