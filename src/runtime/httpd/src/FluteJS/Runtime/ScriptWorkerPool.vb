Imports System.Collections.Concurrent

Namespace Runtime

    ''' <summary>
    ''' A fixed pool of isolated script workers. Each worker handles one request at a
    ''' time and returns to the pool afterwards.
    ''' </summary>
    Public NotInheritable Class ScriptWorkerPool
        Implements IDisposable

        Private ReadOnly available As New BlockingCollection(Of ScriptWorker)()
        Private disposed As Boolean

        Public ReadOnly Property Count As Integer
        Public ReadOnly Property Port As Integer
        Public ReadOnly Property ScriptRoot As String
        Public ReadOnly Property WwwRoot As String

        Public Sub New(configPath As String, count As Integer, log As ServerLog)
            If count <= 0 Then count = Math.Max(1, Math.Min(4, Environment.ProcessorCount))
            Me.Count = count

            For i = 1 To count
                Dim worker As New ScriptWorker(configPath, log)
                If i = 1 Then
                    Port = worker.Port
                    ScriptRoot = worker.ScriptRoot
                    WwwRoot = worker.WwwRoot
                ElseIf worker.Port <> Port OrElse
                       Not String.Equals(worker.ScriptRoot, ScriptRoot, StringComparison.OrdinalIgnoreCase) OrElse
                       Not String.Equals(worker.WwwRoot, WwwRoot, StringComparison.OrdinalIgnoreCase) Then
                    Throw New InvalidOperationException("every worker must load the same http.run port, script folder and wwwroot from config.js")
                End If
                available.Add(worker)
            Next
        End Sub

        Public Function Take() As ScriptWorker
            Return available.Take()
        End Function

        Public Sub Release(worker As ScriptWorker)
            If disposed OrElse available.IsAddingCompleted Then Return
            available.Add(worker)
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            If disposed Then Return
            disposed = True
            available.CompleteAdding()
            Dim worker As ScriptWorker = Nothing
            While available.TryTake(worker)
            End While
            available.Dispose()
        End Sub

    End Class

End Namespace
