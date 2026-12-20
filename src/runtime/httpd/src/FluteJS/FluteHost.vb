Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports Flute.Http.Core
Imports Flute.Http.Configurations

''' <summary>
''' Owns the Flute listener and all FluteJS subsystems for one config.js.
''' </summary>
Public NotInheritable Class FluteHost
    Implements IDisposable

    Private ReadOnly configPath As String
    Private ReadOnly workerCount As Integer
    Private ReadOnly logPath As String
    Private ReadOnly sessionPath As String
    Private ReadOnly secureSessionCookie As Boolean

    Private log As ServerLog
    Private pool As Runtime.ScriptWorkerPool
    Private catalog As Scripts.CatalogManager
    Private sessions As Sessions.SessionStore
    Private handler As Http.FluteRequestHandler
    Private socket As HttpSocket
    Private serverTask As Task(Of Integer)
    Private running As Boolean

    Public Property Port As Integer
    Public Property ScriptRoot As String
    Public Property WwwRoot As String

    Public Sub New(configPath As String, Optional workerCount As Integer = 0,
                   Optional logPath As String = Nothing, Optional sessionPath As String = Nothing,
                   Optional secureSessionCookie As Boolean = False)
        Me.configPath = Path.GetFullPath(configPath)
        Me.workerCount = If(workerCount > 0, workerCount, Math.Max(1, Math.Min(4, Environment.ProcessorCount)))
        Dim base = Path.GetDirectoryName(Me.configPath)
        Me.logPath = If(String.IsNullOrWhiteSpace(logPath), Path.Combine(base, "flutejs.log"), Path.GetFullPath(logPath))
        Me.sessionPath = If(String.IsNullOrWhiteSpace(sessionPath), Path.Combine(base, ".sessions"), Path.GetFullPath(sessionPath))
        Me.secureSessionCookie = secureSessionCookie
    End Sub

    Public Sub Start()
        If running Then Throw New InvalidOperationException("host is already running")
        If Not File.Exists(configPath) Then Throw New FileNotFoundException("config.js was not found", configPath)

        log = New ServerLog(logPath)
        Try
            pool = New Runtime.ScriptWorkerPool(configPath, workerCount, log)
            Port = pool.Port
            ScriptRoot = pool.ScriptRoot
            WwwRoot = pool.WwwRoot
            If Not Directory.Exists(ScriptRoot) Then
                Throw New DirectoryNotFoundException($"the server script folder configured by http.run does not exist: {ScriptRoot}")
            End If
            Directory.CreateDirectory(WwwRoot)

            catalog = New Scripts.CatalogManager(ScriptRoot, log)
            catalog.StartWatching()
            sessions = New Sessions.SessionStore(sessionPath, AddressOf log.Error)
            handler = New Http.FluteRequestHandler(catalog, pool, sessions, log, WwwRoot)

            Dim settings As New Configuration With {
                .silent = True,
                .session = New Flute.Http.Configurations.Session With {.session_enable = False}
            }
            socket = New HttpSocket(handler, Port, configs:=settings, jsonParser:=AddressOf JsonHelpers.ParseObject)

            serverTask = Task.Factory.StartNew(
                Function()
                    Try
                        Return socket.Run()
                    Catch ex As Exception
                        log.Exception("http listener stopped unexpectedly", ex)
                        Return 500
                    End Try
                End Function,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default)

            Dim deadline = DateTime.UtcNow.AddSeconds(5)
            While Not socket.isRunning AndAlso Not serverTask.IsCompleted AndAlso DateTime.UtcNow < deadline
                Thread.Sleep(20)
            End While

            If Not socket.isRunning Then
                Dim detail = If(serverTask.IsCompleted, $"listener exited with code {serverTask.Result}", "listener did not start in time")
                Throw New InvalidOperationException($"cannot start http listener on port {Port}: {detail}")
            End If

            running = True
            log.Info($"FluteJS listening on port {Port}, script='{ScriptRoot}', wwwroot='{WwwRoot}', workers={pool.Count}, generation={catalog.Current.Generation}")
        Catch
            StopComponents()
            Throw
        End Try
    End Sub

    Public Sub [Stop]()
        If Not running Then
            StopComponents()
            Return
        End If
        running = False
        StopComponents()
    End Sub

    Private Sub StopComponents()
        Try
            socket?.Shutdown()
        Catch ex As Exception
            log?.Exception("shutdown failed", ex)
        End Try
        Try
            If serverTask IsNot Nothing Then
                Try
                    serverTask.Wait(3000)
                Catch
                End Try
            End If
        Finally
            Try
                catalog?.Dispose()
            Catch
            End Try
            Try
                pool?.Dispose()
            Catch
            End Try
            socket = Nothing
            serverTask = Nothing
            catalog = Nothing
            pool = Nothing
            Try
                log?.Dispose()
            Catch
            End Try
            log = Nothing
        End Try
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        [Stop]()
    End Sub

End Class
