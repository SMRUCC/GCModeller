Imports System.Collections.Concurrent
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports Flute.SessionManager
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Sessions

    Public NotInheritable Class SessionData
        Public ReadOnly Values As New Dictionary(Of String, String)(StringComparer.Ordinal)

        Public Function GetValue(name As String) As String
            Dim value As String = Nothing
            Values.TryGetValue(name, value)
            Return value
        End Function

        Public Sub SetValue(name As String, json As String)
            Values(name) = json
        End Sub
    End Class

    ''' <summary>
    ''' Persistent key/value session storage. A lease keeps one session locked from
    ''' the first read until the response is ready, so concurrent requests for the same
    ''' session cannot overwrite each other's changes.
    ''' </summary>
    Public NotInheritable Class SessionStore

        Private Shared ReadOnly validId As New Regex("^[A-Za-z0-9_-]{16,128}$", RegexOptions.Compiled)
        Private ReadOnly store As SessionFile
        Private ReadOnly gates As New ConcurrentDictionary(Of String, SemaphoreSlim)(StringComparer.Ordinal)
        Private ReadOnly logError As Action(Of String)

        Public Sub New(directoryPath As String, logError As Action(Of String))
            Me.logError = logError
            Dim full = System.IO.Path.GetFullPath(directoryPath)
            System.IO.Directory.CreateDirectory(full)
            store = New SessionFile(System.IO.Path.Combine(full, "sessions.key"), System.IO.Path.Combine(full, "sessions.data"))
        End Sub

        Public Shared Function IsValidId(id As String) As Boolean
            Return Not String.IsNullOrEmpty(id) AndAlso validId.IsMatch(id)
        End Function

        Public Shared Function NewId() As String
            Return Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant()
        End Function

        Public Function Acquire(id As String, isNew As Boolean) As SessionLease
            Dim gate = gates.GetOrAdd(id, Function(k) New SemaphoreSlim(1, 1))
            gate.Wait()
            Try
                Dim data As New SessionData()
                If Not isNew Then
                    Dim raw = store.OpenKeyString(id)
                    If Not String.IsNullOrEmpty(raw) Then
                        Try
                            Dim loaded = raw.LoadJSON(Of Dictionary(Of String, String))()
                            If loaded IsNot Nothing Then
                                For Each item In loaded
                                    data.Values(item.Key) = item.Value
                                Next
                            End If
                        Catch ex As Exception
                            logError($"session {id}: cannot parse stored data; starting with an empty session: {ex.Message}")
                        End Try
                    End If
                End If
                Return New SessionLease(Me, id, data, gate, isNew)
            Catch
                gate.Release()
                Throw
            End Try
        End Function

        Friend Sub Save(lease As SessionLease)
            Dim json = lease.Data.Values.GetJson(indent:=False)
            If Not store.SaveKey(lease.Id, json) Then
                Throw New IOException("session store rejected the update")
            End If
        End Sub

    End Class

    Public NotInheritable Class SessionLease
        Implements IDisposable

        Private ReadOnly owner As SessionStore
        Private ReadOnly gate As SemaphoreSlim
        Private disposed As Boolean

        Public ReadOnly Id As String
        Public ReadOnly Data As SessionData
        Public ReadOnly IsNew As Boolean
        Public Property Dirty As Boolean

        Friend Sub New(owner As SessionStore, id As String, data As SessionData, gate As SemaphoreSlim, isNew As Boolean)
            Me.owner = owner
            Me.Id = id
            Me.Data = data
            Me.gate = gate
            Me.IsNew = isNew
        End Sub

        Public Sub SetValue(name As String, json As String)
            Data.SetValue(name, json)
            Dirty = True
        End Sub

        Public Sub Persist()
            If Dirty Then
                owner.Save(Me)
                Dirty = False
            End If
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            If disposed Then Return
            disposed = True
            gate.Release()
        End Sub
    End Class

End Namespace
