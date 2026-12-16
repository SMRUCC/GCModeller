Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.WebServices
Imports SMRUCC.genomics.MoleculeKit.ProteinStructure

Namespace ProteinStructurePredictor.Test

    ''' <summary>
    ''' End-to-end test: download a small protein from RCSB, fold its sequence and
    ''' compare the predicted C-alpha trace against the experimental structure.
    ''' Results are recorded with DebugAudit per the GCModeller console test rule.
    ''' </summary>
    Friend Module Program

        Private Const EntryId As String = "1CRN"

        ''' <summary>Avoid the overloaded Capture(name, value) / Capture(value, name) ambiguity.</summary>
        Private Sub Capture(name As String, value As Object)
            Call DebugAudit.Capture(name, value)
        End Sub

        Public Function Main(args As String()) As Integer
            Call DebugAudit.Reset()

            Dim workspace As String = If(args IsNot Nothing AndAlso args.Length > 0,
                args(0), Path.Combine(AppContext.BaseDirectory, "working"))

            Call Directory.CreateDirectory(workspace)
            Call Capture("workspace", workspace)
            Call Capture("pdbEntry", EntryId)

            Try
                Dim pdbFile As String
                Dim fastaFile As String
                Dim metadata As String

                Using DebugAudit.Watch("RCSB web api download")
                    pdbFile = PDBEntry.DownloadPDBStructure(EntryId, workspace)
                    fastaFile = PDBEntry.DownloadRCSBFasta(EntryId, workspace)
                    metadata = PDBEntry.GetRCSBEntryMetadata(EntryId)
                End Using

                Call DebugAudit.Test(System.IO.File.Exists(pdbFile) AndAlso New FileInfo(pdbFile).Length > 0,
                    "RCSB PDB file was downloaded")
                Call DebugAudit.Test(System.IO.File.Exists(fastaFile) AndAlso New FileInfo(fastaFile).Length > 0,
                    "RCSB FASTA file was downloaded")
                Call DebugAudit.Test(Not String.IsNullOrEmpty(metadata) AndAlso
                    metadata.IndexOf(EntryId, StringComparison.OrdinalIgnoreCase) >= 0,
                    "RCSB REST entry metadata was retrieved")

                Dim native As PDB = PDB.Load(pdbFile)
                Dim nativeCa As Double() = StructureMetrics.CaCoordinates(native, "A")
                Dim nativeSequence As String = StructureMetrics.SequenceFromPdb(native, "A")
                Dim downloadedFasta As SMRUCC.genomics.SequenceModel.FASTA.FastaFile =
                    SMRUCC.genomics.SequenceModel.FASTA.FastaFile.Read(fastaFile)
                Dim fastaSequence As String = downloadedFasta(0).SequenceData.Replace(" ", "").Replace(vbLf, "").Replace(vbCr, "")

                Call Capture("nativeChainLength", nativeCa.Length \ 3)
                Call Capture("fastaLength", fastaSequence.Length)
                Call Capture("nativeSequence", nativeSequence)
                Call Capture("downloadedFastaSequence", fastaSequence)
                Call DebugAudit.Test(fastaSequence = nativeSequence,
                    "FASTA sequence agrees with the ATOM records of chain A")

                Dim probe(Distogram.DistanceBins - 1) As Double

                For k As Integer = 0 To Distogram.DistanceBins - 1
                    probe(k) = Math.Cos(k * 0.3)
                Next

                Dim spline As New SplinePotential(probe)
                Dim knotEnergy As Double = 0.0
                Dim knotSlope As Double = 0.0

                Call spline.Evaluate(Distogram.BinCenter(10), knotEnergy, knotSlope)
                Call Capture("splineKnotError", Math.Abs(knotEnergy - probe(10)))
                Call DebugAudit.Test(Math.Abs(knotEnergy - probe(10)) < 0.000001,
                    "cubic spline reproduces the discrete score at a bin centre")

                Dim options As New FoldingOptions With {
                    .SaIterations = 500,
                    .Restarts = 1,
                    .LbfgsIterations = 300,
                    .RandomSeed = 42,
                    .UseTrRosetta = True,
                    .TrRosettaWeight = 5.0,
                    .TrRosettaCutoffs = New Double() {0.05, 0.25},
                    .TrRosettaStages = New Integer() {1, 2, 3}
                }
                Dim model As FoldingResult

                Using DebugAudit.Watch("sequence to structure folding")
                    model = ProteinFolder.Fold(fastaSequence, options)
                End Using

                Dim predictedPdb As String = model.SavePdb(Path.Combine(workspace, EntryId & ".predicted.pdb"))
                Dim predictedCa As Double() = model.Coordinates
                Dim rmsd As Double = StructureMetrics.SuperimposedRmsd(predictedCa, nativeCa)
                Dim distanceRmsd As Double = StructureMetrics.DistanceMatrixRmsd(predictedCa, nativeCa)

                Call Capture("predictedAtomCount", model.Model.Atoms.Count)
                Call Capture("predictedBondCount", model.Model.Bonds.Count)
                Call Capture("distanceRestraints", model.Restraints.Length)
                Call Capture("finalEnergy", model.Energy)
                Call Capture("energyBond", model.Breakdown(EnergyFunction.BondTerm))
                Call Capture("energyAngle", model.Breakdown(EnergyFunction.AngleTerm))
                Call Capture("energyRestraint", model.Breakdown(EnergyFunction.RestraintTerm))
                Call Capture("energyRepulsion", model.Breakdown(EnergyFunction.RepulsionTerm))
                Call Capture("energyElectrostatic", model.Breakdown(EnergyFunction.ElectrostaticTerm))
                Call Capture("energyCompactness", model.Breakdown(EnergyFunction.CompactnessTerm))
                Call Capture("energyTrRosetta", model.Breakdown(EnergyFunction.TrRosettaTerm))
                Call Capture("distogramChannels", Distogram.Channels)
                Call Capture("distogramLength", model.Distogram.Length)
                Call Capture("trRosettaCutoff", model.ProbabilityCutoff)
                Call Capture("trRosettaStage", model.Stage)
                Call Capture("trRosettaConstraints", model.TrRosettaConstraints)
                Call Capture("trRosettaEnergy", model.TrRosettaEnergy)
                Call Capture("saEvaluations", model.SaEvaluations)
                Call Capture("elapsedSeconds", model.ElapsedSeconds)
                Call Capture("gpuAvailable", model.GpuAvailable)
                Call Capture("superimposedCaRmsd", rmsd)
                Call Capture("distanceMatrixRmsd", distanceRmsd)
                Call Capture("predictedPdb", predictedPdb)

                Dim reloaded As PDB = PDB.Load(predictedPdb)

                Call DebugAudit.Test(System.IO.File.Exists(predictedPdb),
                    "predicted PDB file was written by RCSB-PDB PdbDocumentWriter")
                Call DebugAudit.Test(StructureMetrics.CaCoordinates(reloaded, "A").Length = predictedCa.Length,
                    "predicted PDB file can be read back by the RCSB-PDB parser")
                Call DebugAudit.Test(predictedCa.Length = nativeCa.Length,
                    "predicted model has the same number of C-alpha atoms as the native chain")
                Call DebugAudit.Test(Double.IsFinite(model.Energy),
                    "final energy is a finite number")
                Call DebugAudit.Test(Double.IsFinite(rmsd),
                    "Kabsch superposition RMSD is a finite number")
                Call DebugAudit.Test(Double.IsFinite(distanceRmsd),
                    "distance matrix RMSD is a finite number")
                Call DebugAudit.Test(model.Distogram IsNot Nothing AndAlso model.Distogram.Length = nativeCa.Length \ 3,
                    "trRosetta distogram dimensions match the target sequence")
                Call DebugAudit.Test(model.TrRosettaConstraints > 0,
                    "trRosetta spline constraints were generated above the probability cutoff")
                Call DebugAudit.Test(Double.IsFinite(model.TrRosettaEnergy),
                    "trRosetta spline energy is a finite number")

                Call DebugAudit.Mark("folding completed",
                    $"E={model.Energy:F3}, trRosetta={model.TrRosettaConstraints} pairs, cutoff={model.ProbabilityCutoff:F2}, stage={model.Stage}, RMSD={rmsd:F2} A")
            Catch ex As Exception
                Call Capture("exception", ex.ToString())
                Call DebugAudit.Test(False, "end to end folding failed: " & ex.Message)
            End Try

            Dim report As String = Path.Combine(workspace, "debug-audit.json")
            Dim table As String = Path.Combine(workspace, "debug-audit.txt")

            Call System.IO.File.WriteAllText(report, DebugAudit.ToJson())
            Call System.IO.File.WriteAllText(table, DebugAudit.Dump())
            Call Console.WriteLine(DebugAudit.Dump())
            Call Console.WriteLine($"test report: {report}")

            Return If(DebugAudit.FailureCount = 0, 0, 1)
        End Function
    End Module
End Namespace
