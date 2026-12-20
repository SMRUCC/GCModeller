Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging.Logging

''' <summary>
''' Thread-safe server log over the sciBASIC# LogFile writer.
''' </summary>
Public NotInheritable Class ServerLog
    Implements IDisposable

    Private ReadOnly file As LogFile
    Private ReadOnly gate As New Object()
    Private disposed As Boolean

    Public Sub New(path As String, Optional echoToConsole As Boolean = True)
        Me.EchoToConsole = echoToConsole
        Dim full = IO.Path.GetFullPath(path)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(full))
        file = LogFile.Open(full, append:=True)
    End Sub

    Public Property EchoToConsole As Boolean

    Public Sub Info(message As String)
        write("INFO", message)
    End Sub

    Public Sub Warn(message As String)
        write("WARN", message)
    End Sub

    Public Sub [Error](message As String)
        write("ERROR", message)
    End Sub

    Public Sub Exception(context As String, ex As Exception)
        Dim message = If(ex Is Nothing, context, context & ": " & ex.ToString())
        write("ERROR", message)
    End Sub

    Private Sub write(level As String, message As String)
        Dim line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}"
        SyncLock gate
            If disposed Then Return
            Try
                file.WriteLine(line)
            Catch
            End Try
            If EchoToConsole Then Console.WriteLine(line)
        End SyncLock
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        SyncLock gate
            If disposed Then Return
            disposed = True
            Try
                file.Dispose()
            Catch
            End Try
        End SyncLock
    End Sub

End Class
