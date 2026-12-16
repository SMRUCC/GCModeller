Imports System.Globalization
Imports System.Text

Namespace ProteinStructure

    ''' <summary>
    ''' A flat-bottom distance restraint between two C-alpha atoms.
    ''' Indices are zero based. No energy is applied while the distance is inside
    ''' [Lower, Upper], which is the same convention used by trRosetta restraints.
    ''' </summary>
    Public Structure DistanceRestraint

        Public Property I As Integer
        Public Property J As Integer
        Public Property Lower As Double
        Public Property Upper As Double
        Public Property Weight As Double
        Public Property Source As String

        Public Sub New(i As Integer, j As Integer, lower As Double, upper As Double,
                       weight As Double, Optional source As String = "predictor")
            Me.I = i
            Me.J = j
            Me.Lower = lower
            Me.Upper = upper
            Me.Weight = weight
            Me.Source = If(source, "predictor")
        End Sub

        Public Overrides Function ToString() As String
            Return $"{I + 1} {J + 1} {Lower:F2} {Upper:F2} {Weight:F2} {Source}"
        End Function
    End Structure

    ''' <summary>
    ''' Produces the distance restraints that drive the folding stage. An external
    ''' trained predictor (for example a trRosetta distance network) can plug in
    ''' here by implementing this interface.
    ''' </summary>
    Public Interface IDistancePredictor

        Function Predict(sequence As ProteinSequence) As DistanceRestraint()
    End Interface

    ''' <summary>
    ''' A sequence-only distance restraint predictor. It combines local
    ''' secondary-structure restraints with long-range hydrophobic/charge contact
    ''' restraints. It is a deterministic prior and can be replaced by a trained
    ''' distance predictor through <see cref="IDistancePredictor"/>.
    ''' </summary>
    Public NotInheritable Class PhysicsDistancePredictor : Implements IDistancePredictor

        ''' <summary>Minimum sequence separation of a long range contact.</summary>
        Public Property MinSequenceSeparation As Integer = 6

        ''' <summary>Upper distance bound of a predicted hydrophobic contact.</summary>
        Public Property ContactUpperBound As Double = 9.0

        ''' <summary>Weight of a single long range contact restraint.</summary>
        Public Property ContactWeight As Double = 0.5

        ''' <summary>Maximum number of long range contacts per residue.</summary>
        Public Property MaxContactsPerResidue As Integer = 4

        Public Function Predict(sequence As ProteinSequence) As DistanceRestraint() Implements IDistancePredictor.Predict
            Dim result As New List(Of DistanceRestraint)()

            ' Local restraints encode the secondary structure of the chain.
            For i As Integer = 0 To sequence.Length - 1
                For sep As Integer = 2 To 4
                    Dim j As Integer = i + sep

                    If j >= sequence.Length Then
                        Continue For
                    End If

                    Dim target As Double = LocalTargetDistance(sequence, i, j, sep)
                    Dim rel As Double = If(sep <= 3, 0.10, 0.14)
                    Dim weight As Double = If(sep <= 3, 2.5, 1.5)

                    result.Add(New DistanceRestraint(i, j,
                        target * (1.0 - rel), target * (1.0 + rel), weight, "local"))
                Next
            Next

            ' Long range restraints favour a compact hydrophobic core.
            Dim contacts As Integer() = New Integer(sequence.Length - 1) {}

            For i As Integer = 0 To sequence.Length - 1
                For j As Integer = sequence.Length - 1 To i + MinSequenceSeparation Step -1
                    If contacts(i) >= MaxContactsPerResidue OrElse contacts(j) >= MaxContactsPerResidue Then
                        Continue For
                    End If

                    Dim hi As Double = ResidueProperties.Hydrophobicity(sequence.Residues(i))
                    Dim hj As Double = ResidueProperties.Hydrophobicity(sequence.Residues(j))
                    Dim qi As Double = ResidueProperties.Charge(sequence.Residues(i))
                    Dim qj As Double = ResidueProperties.Charge(sequence.Residues(j))
                    Dim upper As Double = 0.0
                    Dim weight As Double = 0.0
                    Dim source As String = Nothing

                    If hi > 0.8 AndAlso hj > 0.8 Then
                        upper = ContactUpperBound
                        weight = ContactWeight
                        source = "hydrophobic"
                    ElseIf qi * qj < -0.1 Then
                        upper = ContactUpperBound + 2.0
                        weight = ContactWeight * 0.5
                        source = "charge"
                    End If

                    If weight > 0 Then
                        result.Add(New DistanceRestraint(i, j, 4.5, upper, weight, source))
                        contacts(i) += 1
                        contacts(j) += 1
                    End If
                Next
            Next

            Return result.ToArray()
        End Function

        Private Shared Function LocalTargetDistance(sequence As ProteinSequence,
                                                    i As Integer, j As Integer, sep As Integer) As Double
            Dim si As Integer = ResidueProperties.SecondaryStructure(sequence, i)
            Dim sj As Integer = ResidueProperties.SecondaryStructure(sequence, j)
            Dim state As Integer = If(si = sj, si, 0)

            If state = 1 Then
                Select Case sep
                    Case 2
                        Return 5.4
                    Case 3
                        Return 5.0
                    Case Else
                        Return 6.2
                End Select
            ElseIf state = -1 Then
                Select Case sep
                    Case 2
                        Return 6.6
                    Case 3
                        Return 8.8
                    Case Else
                        Return 11.2
                End Select
            Else
                Select Case sep
                    Case 2
                        Return 6.0
                    Case 3
                        Return 7.2
                    Case Else
                        Return 8.6
                End Select
            End If
        End Function
    End Class

    ''' <summary>
    ''' Reading and writing external distance restraints. Each line is
    ''' "i j lower upper weight" using one based residue indices; text after '#'
    ''' is ignored.
    ''' </summary>
    Public Module DistanceRestraintIO

        Public Function Load(file As String) As DistanceRestraint()
            If Not System.IO.File.Exists(file) Then
                Throw New System.IO.FileNotFoundException("distance restraint file not found", file)
            End If

            Dim data As New List(Of DistanceRestraint)()

            For Each raw As String In System.IO.File.ReadAllLines(file)
                Dim line As String = raw.Trim()

                If line.Length = 0 OrElse line.StartsWith("#") Then
                    Continue For
                End If

                Dim comment As Integer = line.IndexOf("#"c)

                If comment >= 0 Then
                    line = line.Substring(0, comment).Trim()
                End If

                Dim tokens As String() = line.Split(New Char() {" "c, ControlChars.Tab}, StringSplitOptions.RemoveEmptyEntries)

                If tokens.Length < 5 Then
                    Continue For
                End If

                Dim i0 As Integer = Integer.Parse(tokens(0), CultureInfo.InvariantCulture) - 1
                Dim j0 As Integer = Integer.Parse(tokens(1), CultureInfo.InvariantCulture) - 1
                Dim lower As Double = Double.Parse(tokens(2), CultureInfo.InvariantCulture)
                Dim upper As Double = Double.Parse(tokens(3), CultureInfo.InvariantCulture)
                Dim weight As Double = Double.Parse(tokens(4), CultureInfo.InvariantCulture)
                Dim source As String = If(tokens.Length >= 6, tokens(5), "external")

                data.Add(New DistanceRestraint(i0, j0, lower, upper, weight, source))
            Next

            Return data.ToArray()
        End Function

        Public Sub Save(restraints As IEnumerable(Of DistanceRestraint), file As String)
            Dim sb As New StringBuilder()

            Call sb.AppendLine("# i j lower upper weight source  (one based residue indices)")

            For Each item As DistanceRestraint In restraints
                Call sb.AppendLine(item.ToString())
            Next

            Call System.IO.File.WriteAllText(file, sb.ToString())
        End Sub
    End Module
End Namespace
