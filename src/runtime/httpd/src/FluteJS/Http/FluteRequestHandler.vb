Imports System.IO
Imports System.Text
Imports Flute.Http.Core.Message
Imports Flute.Http.Core

Namespace Http

    ''' <summary>
    ''' Flute application handler: route lookup, session lease, script execution and
    ''' the single final write to the HTTP response.
    ''' </summary>
    Public NotInheritable Class FluteRequestHandler
        Implements IAppHandler

        Private ReadOnly catalog As Scripts.CatalogManager
        Private ReadOnly pool As Runtime.ScriptWorkerPool
        Private ReadOnly sessionStore As Sessions.SessionStore
        Private ReadOnly log As ServerLog
        Private ReadOnly wwwRoot As String
        Private ReadOnly sessionCookieName As String
        Private ReadOnly secureSessionCookie As Boolean

        Public Sub New(catalog As Scripts.CatalogManager, pool As Runtime.ScriptWorkerPool,
                       sessionStore As Sessions.SessionStore, log As ServerLog, wwwRoot As String,
                       Optional sessionCookieName As String = "session_id",
                       Optional secureSessionCookie As Boolean = False)
            Me.catalog = catalog
            Me.pool = pool
            Me.sessionStore = sessionStore
            Me.log = log
            Me.wwwRoot = wwwRoot
            Me.sessionCookieName = sessionCookieName
            Me.secureSessionCookie = secureSessionCookie
        End Sub

        Public Sub AppHandler(request As HttpRequest, response As HttpResponse) Implements IAppHandler.AppHandler
            Dim snapshot = catalog.Current
            Dim path = If(request.URL IsNot Nothing, request.URL.path, "")
            Dim action = snapshot.Find(request.HTTPMethod, path)

            If action Is Nothing Then
                Dim allowed = snapshot.AllowedMethods(path)
                Dim staticPath As String = Nothing
                Dim staticType As String = Nothing
                Dim hasStatic = StaticFiles.TryResolve(wwwRoot, path, staticPath, staticType)

                If hasStatic AndAlso request.HTTPMethod = "GET" Then
                    Dim filePlan As New ResponsePlan
                    filePlan.SetFile(staticPath, staticType)
                    writePlan(response, filePlan, Nothing)
                    Return
                End If

                ' A static resource claimed by wwwroot still advertises GET on other methods.
                If hasStatic AndAlso Not allowed.Contains("GET") Then allowed.Add("GET")

                Dim missing As ResponsePlan
                If allowed.Count > 0 Then
                    missing = ResponsePlan.Error(405, "405 Method Not Allowed")
                    missing.ExtraHeaders("Allow") = String.Join(", ", allowed)
                Else
                    missing = ResponsePlan.Error(404, "404 Not Found")
                End If
                writePlan(response, missing, Nothing)
                Return
            End If

            Dim worker = pool.Take()
            Dim context As New RequestContext(request)
            Dim lease As Sessions.SessionLease = Nothing
            Dim plan As ResponsePlan = ResponsePlan.Error(500, "500 Internal Server Error")
            Dim cookies As List(Of String) = Nothing

            Try
                Dim incoming = context.Cookies.GetValue(sessionCookieName)
                Dim isNew = Not Sessions.SessionStore.IsValidId(incoming)
                Dim sessionId = If(isNew, Sessions.SessionStore.NewId(), incoming)

                Try
                    lease = sessionStore.Acquire(sessionId, isNew)
                Catch ex As Exception
                    log.Exception($"cannot load session for {request.HTTPMethod} {path}", ex)
                End Try

                If lease IsNot Nothing Then
                    context.Session = lease
                    context.SessionCookieName = sessionCookieName
                    context.SecureSessionCookie = secureSessionCookie

                    Try
                        plan = worker.Execute(action, context, snapshot)
                    Catch ex As Exception
                        log.Exception($"worker failed for {request.HTTPMethod} {path}", ex)
                        plan = ResponsePlan.Error(500, "500 Internal Server Error")
                    End Try

                    Dim changed = lease.Dirty
                    Dim saved = False
                    If changed Then
                        Try
                            lease.Persist()
                            saved = True
                        Catch ex As Exception
                            log.Exception($"cannot save session {lease.Id}", ex)
                            plan = ResponsePlan.Error(500, "500 Internal Server Error")
                        End Try
                    End If

                    If saved AndAlso lease.IsNew Then
                        context.Cookies.SetValue(sessionCookieName, lease.Id, "", "/", "", True, secureSessionCookie, "Lax")
                    End If

                    If plan.StatusCode < 500 Then
                        cookies = context.Cookies.BuildHeaders().ToList()
                    End If
                End If
            Finally
                lease?.Dispose()
                pool.Release(worker)
            End Try

            writePlan(response, plan, cookies)
        End Sub

        Private Sub writePlan(response As HttpResponse, plan As ResponsePlan, cookies As IEnumerable(Of String))
            Dim body As Byte()
            Dim contentType As String = plan.ContentType

            Try
                Select Case plan.Kind
                    Case ResponseKind.Json
                        body = Encoding.UTF8.GetBytes(plan.SerializeJson())
                        contentType = "application/json; charset=utf-8"
                    Case ResponseKind.Text
                        body = Encoding.UTF8.GetBytes(If(plan.TextBody, ""))
                        contentType = If(contentType, "text/html; charset=utf-8")
                    Case ResponseKind.Bytes
                        body = If(plan.Bytes, New Byte() {})
                        contentType = If(contentType, "application/octet-stream")
                    Case ResponseKind.File
                        body = File.ReadAllBytes(plan.FilePath)
                        contentType = If(contentType, "application/octet-stream")
                    Case Else
                        plan = ResponsePlan.Error(500, "500 Internal Server Error")
                        body = Encoding.UTF8.GetBytes(plan.TextBody)
                        contentType = plan.ContentType
                        cookies = Nothing
                End Select
            Catch ex As Exception
                log.Exception("cannot materialize http response", ex)
                plan = ResponsePlan.Error(500, "500 Internal Server Error")
                body = Encoding.UTF8.GetBytes(plan.TextBody)
                contentType = plan.ContentType
                cookies = Nothing
            End Try

            For Each header In plan.ExtraHeaders
                response.AddCustomHttpHeader(header.Key, header.Value)
            Next
            response.WriteResponse(plan.StatusCode, contentType, body, cookies)
        End Sub

    End Class

End Namespace
