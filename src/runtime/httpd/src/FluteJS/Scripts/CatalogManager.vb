Imports System.IO
Imports System.Threading

Namespace Scripts

    Public NotInheritable Class CatalogSnapshot
        Public Property Generation As Long
        Public Property Modules As New Dictionary(Of String, ScriptModuleInfo)(StringComparer.OrdinalIgnoreCase)
        Public Property Routes As New Dictionary(Of String, RouteAction)(StringComparer.OrdinalIgnoreCase)

        Public Function Find(method As String, path As String) As RouteAction
            Dim action As RouteAction = Nothing
            Routes.TryGetValue(routeKey(method, path), action)
            Return action
        End Function

        Public Function AllowedMethods(path As String) As List(Of String)
            Dim normalized = "/" & If(path, "").Trim("/"c)
            Dim methods As New List(Of String)
            For Each action In Routes.Values
                If String.Equals(action.Route, normalized, StringComparison.OrdinalIgnoreCase) AndAlso
                   Not methods.Contains(action.Method) Then
                    methods.Add(action.Method)
                End If
            Next
            methods.Sort()
            Return methods
        End Function

        Public Shared Function routeKey(method As String, path As String) As String
            Return If(method, "GET").Trim().ToUpperInvariant & " /" & If(path, "").Trim("/"c)
        End Function
    End Class

    ''' <summary>
    ''' Owns the immutable controller snapshot and watches the server script folder.
    ''' Parse failures keep the previous module; a successful scan publishes a new
    ''' generation that workers pick up between requests.
    ''' </summary>
    Public NotInheritable Class CatalogManager
        Implements IDisposable

        Private ReadOnly _root As String
        Private ReadOnly log As ServerLog
        Private ReadOnly gate As New Object()
        Private ReadOnly modules As New Dictionary(Of String, ScriptModuleInfo)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly failedSources As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Private _current As New CatalogSnapshot With {.Generation = 0}
        Private watcher As FileSystemWatcher
        Private debounce As Timer
        Private disposed As Boolean

        Public Sub New(scriptRoot As String, log As ServerLog)
            _root = IO.Path.GetFullPath(scriptRoot)
            Me.log = log
            Directory.CreateDirectory(_root)
            _current = scan()
        End Sub

        Public ReadOnly Property Root As String
            Get
                Return _root
            End Get
        End Property

        Public ReadOnly Property Current As CatalogSnapshot
            Get
                SyncLock gate
                    Return _current
                End SyncLock
            End Get
        End Property

        Public Sub StartWatching()
            SyncLock gate
                If disposed OrElse watcher IsNot Nothing Then Return
                debounce = New Timer(AddressOf onDebounce, Nothing, Timeout.Infinite, Timeout.Infinite)
                watcher = New FileSystemWatcher(_root, "*.js") With {
                    .IncludeSubdirectories = True,
                    .NotifyFilter = NotifyFilters.FileName Or NotifyFilters.DirectoryName Or NotifyFilters.LastWrite Or NotifyFilters.Size
                }
                AddHandler watcher.Changed, AddressOf onFileEvent
                AddHandler watcher.Created, AddressOf onFileEvent
                AddHandler watcher.Deleted, AddressOf onFileEvent
                AddHandler watcher.Renamed, AddressOf onRenamed
                AddHandler watcher.Error, AddressOf onWatcherError
                watcher.EnableRaisingEvents = True
            End SyncLock
        End Sub

        ''' <summary>Force a rescan now; useful for tests and diagnostics.</summary>
        Public Function Rescan() As CatalogSnapshot
            SyncLock gate
                If disposed Then Return _current
                _current = scan()
                Return _current
            End SyncLock
        End Function

        Private Sub onFileEvent(sender As Object, e As FileSystemEventArgs)
            schedule()
        End Sub

        Private Sub onRenamed(sender As Object, e As RenamedEventArgs)
            schedule()
        End Sub

        Private Sub onWatcherError(sender As Object, e As ErrorEventArgs)
            log.Warn("script watcher error; scheduling a full rescan: " & If(e.GetException()?.Message, "unknown"))
            schedule()
        End Sub

        Private Sub schedule()
            SyncLock gate
                If disposed OrElse debounce Is Nothing Then Return
                debounce.Change(150, Timeout.Infinite)
            End SyncLock
        End Sub

        Private Sub onDebounce(state As Object)
            Try
                Rescan()
            Catch ex As Exception
                log.Exception("script rescan failed", ex)
            End Try
        End Sub

        Private Function scan() As CatalogSnapshot
            Dim files As New List(Of String)
            Try
                files.AddRange(Directory.EnumerateFiles(_root, "*.js", SearchOption.AllDirectories))
            Catch ex As Exception
                log.Exception("cannot enumerate server script folder", ex)
            End Try
            files.Sort(StringComparer.OrdinalIgnoreCase)

            Dim nextModules As New Dictionary(Of String, ScriptModuleInfo)(StringComparer.OrdinalIgnoreCase)
            Dim changed = False

            For Each file In files
                Dim full = IO.Path.GetFullPath(file)
                Dim existing As ScriptModuleInfo = Nothing
                modules.TryGetValue(full, existing)

                Dim source As String = Nothing
                Try
                    source = IO.File.ReadAllText(full)
                Catch ex As Exception
                    log.Warn($"{full}: cannot read script; keeping previous version if available: {ex.Message}")
                    If existing IsNot Nothing Then nextModules(existing.Path) = existing
                    Continue For
                End Try

                If existing IsNot Nothing AndAlso String.Equals(existing.SourceText, source, StringComparison.Ordinal) Then
                    nextModules(existing.Path) = existing
                    Continue For
                End If

                Dim compiled = ControllerCompiler.Compile(full, _root, source)
                If compiled.Success Then
                    failedSources.Remove(full)
                    nextModules(compiled.ModuleInfo.Path) = compiled.ModuleInfo
                    changed = True
                    If existing Is Nothing Then
                        log.Info($"loaded controller module '{compiled.ModuleInfo.Key}' ({compiled.ModuleInfo.Actions.Count} route(s))")
                    Else
                        log.Info($"updated controller module '{compiled.ModuleInfo.Key}'")
                    End If

                    Dim warnings = compiled.Messages
                    For index = 0 To warnings.Count - 1
                        log.Warn(warnings(index))
                    Next
                Else
                    Dim alreadyLogged = False
                    Dim previousFailed As String = Nothing
                    If failedSources.TryGetValue(full, previousFailed) AndAlso String.Equals(previousFailed, source, StringComparison.Ordinal) Then
                        alreadyLogged = True
                    End If
                    failedSources(full) = source

                    If Not alreadyLogged Then
                        Dim failures = compiled.Messages
                        For index = 0 To failures.Count - 1
                            log.Error(failures(index))
                        Next
                    End If
                    If existing IsNot Nothing Then
                        nextModules(existing.Path) = existing
                        If Not alreadyLogged Then
                            log.Warn($"keeping the previous version of '{existing.Key}' after a failed update")
                        End If
                    End If
                End If
            Next

            For Each pair In modules
                If Not nextModules.ContainsKey(pair.Key) Then
                    changed = True
                    failedSources.Remove(pair.Key)
                    log.Info($"removed controller module '{pair.Value.Key}'")
                End If
            Next

            Dim routes As New Dictionary(Of String, RouteAction)(StringComparer.OrdinalIgnoreCase)
            For Each moduleInfo In nextModules.Values.OrderBy(Function(m) m.Key, StringComparer.OrdinalIgnoreCase)
                For Each action In moduleInfo.Actions
                    Dim key = CatalogSnapshot.routeKey(action.Method, action.Route)
                    If routes.ContainsKey(key) Then
                        log.Error($"duplicate controller route {action.Method} {action.Route} in '{moduleInfo.Path}' ignored")
                    Else
                        routes(key) = action
                    End If
                Next
            Next

            modules.Clear()
            For Each pair In nextModules
                modules(pair.Key) = pair.Value
            Next

            Dim snapshot As New CatalogSnapshot With {
                .Generation = If(changed, _current.Generation + 1, _current.Generation),
                .Modules = nextModules,
                .Routes = routes
            }
            Return snapshot
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            SyncLock gate
                If disposed Then Return
                disposed = True
                If watcher IsNot Nothing Then
                    watcher.EnableRaisingEvents = False
                    RemoveHandler watcher.Changed, AddressOf onFileEvent
                    RemoveHandler watcher.Created, AddressOf onFileEvent
                    RemoveHandler watcher.Deleted, AddressOf onFileEvent
                    RemoveHandler watcher.Renamed, AddressOf onRenamed
                    RemoveHandler watcher.Error, AddressOf onWatcherError
                    watcher.Dispose()
                    watcher = Nothing
                End If
                If debounce IsNot Nothing Then
                    debounce.Dispose()
                    debounce = Nothing
                End If
            End SyncLock
        End Sub

    End Class

End Namespace
