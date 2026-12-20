Imports System.IO
Imports System.Threading

Module CliProgram

    Function Main(args As String()) As Integer
        Dim configPath = Path.Combine(Environment.CurrentDirectory, "config.js")
        Dim workers = 0
        Dim logPath As String = Nothing
        Dim sessionPath As String = Nothing
        Dim secureSession = False

        Dim i = 0
        While i < args.Length
            Select Case args(i).ToLowerInvariant()
                Case "--help", "-h"
                    printUsage()
                    Return 0
                Case "--workers"
                    If Not nextValue(args, i, workers) Then Return 2
                    i += 1
                Case "--log"
                    If i + 1 >= args.Length Then Return usageError("--log needs a file path")
                    logPath = args(i + 1)
                    i += 1
                Case "--sessions"
                    If i + 1 >= args.Length Then Return usageError("--sessions needs a directory path")
                    sessionPath = args(i + 1)
                    i += 1
                Case "--secure-session"
                    secureSession = True
                Case Else
                    If args(i).StartsWith("-", StringComparison.Ordinal) Then Return usageError($"unknown option '{args(i)}'")
                    configPath = args(i)
            End Select
            i += 1
        End While

        Using host As New FluteHost(configPath, workers, logPath, sessionPath, secureSession)
            Try
                host.Start()
            Catch ex As Exception
                Console.Error.WriteLine("FluteJS failed to start: " & ex.Message)
                Return 1
            End Try

            Console.WriteLine($"FluteJS listening on http://127.0.0.1:{host.Port}/ (script: {host.ScriptRoot}; wwwroot: {host.WwwRoot})")
            Using wait As New ManualResetEventSlim(False)
                AddHandler Console.CancelKeyPress,
                    Sub(sender, e)
                        e.Cancel = True
                        wait.Set()
                    End Sub
                wait.Wait()
            End Using
            host.Stop()
        End Using

        Return 0
    End Function

    Private Function nextValue(args As String(), ByRef i As Integer, ByRef value As Integer) As Boolean
        If i + 1 >= args.Length OrElse Not Integer.TryParse(args(i + 1), value) OrElse value <= 0 Then
            Console.Error.WriteLine("--workers needs a positive integer")
            Return False
        End If
        Return True
    End Function

    Private Function usageError(message As String) As Integer
        Console.Error.WriteLine(message)
        printUsage()
        Return 2
    End Function

    Private Sub printUsage()
        Console.WriteLine("FluteJS - JavaScript controllers on the Flute HTTP server")
        Console.WriteLine("usage: FluteJS [config.js] [--workers N] [--sessions DIR] [--log FILE] [--secure-session]")
    End Sub

End Module
