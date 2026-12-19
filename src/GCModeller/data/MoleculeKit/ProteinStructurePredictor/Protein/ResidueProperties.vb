Imports SMRUCC.genomics.SequenceModel.Polypeptides

Namespace ProteinStructure

    ''' <summary>
    ''' Residue level physico-chemical properties required by the energy function
    ''' and by the distance restraint predictor.
    ''' </summary>
    Public Module ResidueProperties

        ' Kyte-Doolittle hydropathy scale.
        Private ReadOnly hydropathy As New Dictionary(Of Char, Double) From {
            {"A"c, 1.8}, {"R"c, -4.5}, {"N"c, -3.5}, {"D"c, -3.5},
            {"C"c, 2.5}, {"Q"c, -3.5}, {"E"c, -3.5}, {"G"c, -0.4},
            {"H"c, -3.2}, {"I"c, 4.5}, {"L"c, 3.8}, {"K"c, -3.9},
            {"M"c, 1.9}, {"F"c, 2.8}, {"P"c, -1.6}, {"S"c, -0.8},
            {"T"c, -0.7}, {"W"c, -0.9}, {"Y"c, -1.3}, {"V"c, 4.2}
        }

        ' Chou-Fasman alpha helix propensity P(a).
        Private ReadOnly helixTable As New Dictionary(Of Char, Double) From {
            {"A"c, 1.42}, {"R"c, 0.98}, {"N"c, 0.67}, {"D"c, 1.01},
            {"C"c, 0.7}, {"Q"c, 1.11}, {"E"c, 1.51}, {"G"c, 0.57},
            {"H"c, 1.0}, {"I"c, 1.08}, {"L"c, 1.21}, {"K"c, 1.16},
            {"M"c, 1.45}, {"F"c, 1.13}, {"P"c, 0.57}, {"S"c, 0.77},
            {"T"c, 0.83}, {"W"c, 1.08}, {"Y"c, 0.69}, {"V"c, 1.06}
        }

        ' Chou-Fasman beta strand propensity P(b).
        Private ReadOnly strandTable As New Dictionary(Of Char, Double) From {
            {"A"c, 0.83}, {"R"c, 0.93}, {"N"c, 0.89}, {"D"c, 0.54},
            {"C"c, 1.19}, {"Q"c, 1.1}, {"E"c, 0.26}, {"G"c, 0.75},
            {"H"c, 0.87}, {"I"c, 1.6}, {"L"c, 1.3}, {"K"c, 0.74},
            {"M"c, 1.05}, {"F"c, 1.38}, {"P"c, 0.55}, {"S"c, 0.75},
            {"T"c, 1.19}, {"W"c, 1.37}, {"Y"c, 1.47}, {"V"c, 1.7}
        }

        Private ReadOnly chargeTable As New Dictionary(Of Char, Double) From {
            {"D"c, -1.0}, {"E"c, -1.0}, {"K"c, 1.0}, {"R"c, 1.0}, {"H"c, 0.35}
        }

        Public Function Hydrophobicity(aa As Char) As Double
            Dim value As Double = 0.0

            If hydropathy.TryGetValue(aa, value) Then
                Return value
            Else
                Return 0.0
            End If
        End Function

        Public Function Charge(aa As Char) As Double
            Dim value As Double = 0.0

            If chargeTable.TryGetValue(aa, value) Then
                Return value
            Else
                Return 0.0
            End If
        End Function

        Public Function Mass(aa As Char) As Double
            Dim value As Double = 0.0

            If AminoAcidObjUtility.OneChar2Mass.TryGetValue(aa, value) Then
                Return value
            Else
                Return 110.0
            End If
        End Function

        ''' <summary>Smoothed (five residues) helix propensity.</summary>
        Public Function HelixPropensity(sequence As ProteinSequence, index As Integer) As Double
            Dim total As Double = 0
            Dim count As Integer = 0

            For k As Integer = Math.Max(0, index - 2) To Math.Min(sequence.Length - 1, index + 2)
                Dim value As Double = 0.0

                If helixTable.TryGetValue(sequence.Residues(k), value) Then
                    total += value
                    count += 1
                End If
            Next

            Return If(count = 0, 1.0, total / count)
        End Function

        ''' <summary>Smoothed (five residues) strand propensity.</summary>
        Public Function StrandPropensity(sequence As ProteinSequence, index As Integer) As Double
            Dim total As Double = 0
            Dim count As Integer = 0

            For k As Integer = Math.Max(0, index - 2) To Math.Min(sequence.Length - 1, index + 2)
                Dim value As Double = 0.0

                If strandTable.TryGetValue(sequence.Residues(k), value) Then
                    total += value
                    count += 1
                End If
            Next

            Return If(count = 0, 1.0, total / count)
        End Function

        ''' <summary>Predicted secondary structure: 1 = helix, -1 = strand, 0 = coil.</summary>
        Public Function SecondaryStructure(sequence As ProteinSequence, index As Integer) As Integer
            Dim pa As Double = HelixPropensity(sequence, index)
            Dim pb As Double = StrandPropensity(sequence, index)

            If pa > 1.02 AndAlso pa > pb Then
                Return 1
            ElseIf pb > 1.02 AndAlso pb > pa Then
                Return -1
            Else
                Return 0
            End If
        End Function

        ''' <summary>Target CA(i-1)-CA(i)-CA(i+1) bond angle implied by local secondary structure.</summary>
        Public Function TargetBondAngle(sequence As ProteinSequence, index As Integer) As Double
            Select Case SecondaryStructure(sequence, index)
                Case 1
                    Return 91.0 * Math.PI / 180.0
                Case -1
                    Return 120.0 * Math.PI / 180.0
                Case Else
                    Return 110.0 * Math.PI / 180.0
            End Select
        End Function
    End Module
End Namespace