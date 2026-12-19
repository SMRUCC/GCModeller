Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging

''' <summary>
''' AlphaFold3 inference test console. Records results with DebugAudit per the GCModeller console test rule.
''' </summary>
Friend Module Program

    Private Sub Capture(name As String, value As Object)
        Call DebugAudit.Capture(name, value)
    End Sub

    Public Function Main(args As String()) As Integer
        Call DebugAudit.Reset()

        Dim workspace As String = GetArgument(args, "-workspace", Path.Combine(AppContext.BaseDirectory, "working"))
        Call Directory.CreateDirectory(workspace)
        Call Capture("workspace", workspace)
        Call Capture("stage", "scaffold")

        Try
            TestSequenceValidation()
            TestOptionsDefaults()
        Catch ex As Exception
            Call Capture("exception", ex.ToString())
            Call DebugAudit.Test(False, "scaffold tests failed: " & ex.Message)
        End Try

        Dim report As String = Path.Combine(workspace, "debug-audit.json")
        Dim table As String = Path.Combine(workspace, "debug-audit.txt")

        Call File.WriteAllText(report, DebugAudit.ToJson())
        Call File.WriteAllText(table, DebugAudit.Dump())
        Call Console.WriteLine(DebugAudit.Dump())
        Call Console.WriteLine($"test report: {report}")

        Return If(DebugAudit.FailureCount = 0, 0, 1)
    End Function

    Private Sub TestSequenceValidation()
        Dim seq As New Af3Sequence("acde  fghik", "demo")
        Call Capture("sequence", seq.Sequence)
        Call Capture("title", seq.Title)
        Call Capture("length", seq.Length)
        Call Capture("threeLetter", String.Join(",", seq.ToThreeLetterNames()))

        Call DebugAudit.Test(seq.Length = 10, "sequence accepts standard residues, removes whitespace and upper-cases")
        Call DebugAudit.Test(seq.Sequence = "ACDEFGHIK", "sequence content is normalised")
        Call DebugAudit.Test(Af3Sequence.ThreeLetterName("W"c) = "TRP", "one-letter to three-letter mapping works")
        Call DebugAudit.Test(Af3Sequence.FromFastaText(">demo" & vbLf & "ACD" & vbLf & "EFG" & vbCrLf).Sequence = "ACDEFG",
            "FASTA text parser joins wrapped lines")

        Dim rejected As Boolean = False
        Try
            Dim invalid As New Af3Sequence("ACDX")
        Catch ex As ArgumentException
            rejected = True
            Call Capture("rejectedMessage", ex.Message)
        End Try

        Call DebugAudit.Test(rejected, "non-standard residue is rejected")
    End Sub

    Private Sub TestOptionsDefaults()
        Dim options As New Af3Options With {.WeightsPath = "af3.bin.zst"}
        Call Capture("numRecycles", options.NumRecycles)
        Call Capture("numSamples", options.NumSamples)
        Call Capture("diffusionSteps", options.DiffusionSteps)

        Call DebugAudit.Test(options.NumRecycles = 10, "default recycle count matches official AF3")
        Call DebugAudit.Test(options.NumSamples = 5, "default sample count matches official AF3")
        Call DebugAudit.Test(options.DiffusionSteps = 200, "default diffusion steps match official AF3")
    End Sub

    Private Function GetArgument(args As String(), name As String, fallback As String) As String
        If args Is Nothing Then Return fallback

        For i As Integer = 0 To args.Length - 1
            If String.Equals(args(i), name, StringComparison.OrdinalIgnoreCase) Then
                If i + 1 < args.Length Then Return args(i + 1)
            End If
        Next

        Return fallback
    End Function

End Module
