Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports Microsoft.VisualBasic.ApplicationServices.Debugging

Module TestProgram

    Private ReadOnly reportPath As String = Path.Combine(
        FindWorkspace(), ".tmp", "FluteJS.IntegrationTests", "report.json")

    Function Main(args As String()) As Integer
        Dim failures As Integer
        Using suite As New TestSuite()
            suite.RunAll()
            failures = suite.Failures
            DebugAudit.Mark($"FluteJS integration tests: {suite.Passed} passed, {failures} failed")
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath))
            DebugAudit.SaveReport(reportPath)
            Console.WriteLine($"Report: {reportPath}")
            Console.WriteLine($"Result: {suite.Passed} passed, {failures} failed")
        End Using
        Return If(failures = 0, 0, 1)
    End Function

    Private Function FindWorkspace() As String
        Dim dir = New DirectoryInfo(AppContext.BaseDirectory)
        While dir IsNot Nothing
            If File.Exists(Path.Combine(dir.FullName, "docs", "js_design.md")) Then Return dir.FullName
            dir = dir.Parent
        End While
        Return Environment.CurrentDirectory
    End Function

End Module

Public NotInheritable Class Reply
    Public Property Status As HttpStatusCode
    Public Property Bytes As Byte()
    Public Property Text As String
    Public Property Headers As HttpResponseHeaders
    Public Property BodyHeaders As HttpContentHeaders

    Public Function HeaderValues(name As String) As String()
        Dim values As IEnumerable(Of String) = Nothing
        If Headers IsNot Nothing AndAlso Headers.TryGetValues(name, values) Then Return values.ToArray()
        If BodyHeaders IsNot Nothing AndAlso BodyHeaders.TryGetValues(name, values) Then Return values.ToArray()
        Return Array.Empty(Of String)()
    End Function
End Class

Public NotInheritable Class TestSuite
    Implements IDisposable

    Private ReadOnly root As String
    Private ReadOnly scripts As String
    Private ReadOnly wwwroot As String
    Private ReadOnly logPath As String
    Private ReadOnly baseUrl As String
    Private ReadOnly host As FluteHost
    Private ReadOnly client As HttpClient

    Public Property Passed As Integer
    Public Property Failures As Integer

    Public Sub New()
        root = Path.Combine(Path.GetTempPath(), "FluteJS-tests-" & Guid.NewGuid().ToString("N"))
        scripts = Path.Combine(root, "scripts")
        wwwroot = Path.Combine(root, "wwwroot")
        logPath = Path.Combine(root, "server.log")
        Directory.CreateDirectory(Path.Combine(scripts, "platform"))
        Directory.CreateDirectory(Path.Combine(wwwroot, "files"))
        Directory.CreateDirectory(Path.Combine(wwwroot, "assets"))
        File.WriteAllBytes(Path.Combine(root, "secret.txt"), Encoding.UTF8.GetBytes("TOP-SECRET"))
        File.WriteAllBytes(Path.Combine(wwwroot, "files", "a.txt"), Encoding.UTF8.GetBytes("hello-file"))
        File.WriteAllText(Path.Combine(wwwroot, "index.html"), "<h1>static home</h1>", Encoding.UTF8)
        File.WriteAllText(Path.Combine(wwwroot, "assets", "app.css"), "body { color: teal; }", Encoding.UTF8)
        File.WriteAllText(Path.Combine(wwwroot, "browser.js"), browserScriptSource(), Encoding.UTF8)

        Dim port = freePort()
        baseUrl = $"http://127.0.0.1:{port}"
        writeFixture(port)

        host = New FluteHost(Path.Combine(root, "config.js"), workerCount:=2, logPath:=logPath, sessionPath:=Path.Combine(root, ".sessions"))
        host.Start()
        client = New HttpClient(New HttpClientHandler With {.UseCookies = False})
        client.Timeout = TimeSpan.FromSeconds(15)
    End Sub

    Public Sub RunAll()
        run("routes, query binding and JSON success", AddressOf testRoutesAndJson)
        run("static resources come from wwwroot, not the script folder", AddressOf testStaticFiles)
        run("POST JSON binding and application error codes", AddressOf testPostAndErrors)
        run("custom status, file response, binary response and path containment", AddressOf testResponsesAndBinary)
        run("response termination is immediate and uncatchable", AddressOf testTermination)
        run("ordinary script errors remain catchable", AddressOf testCatchableErrors)
        run("access control denial and failure", AddressOf testAccessControl)
        run("cookies, session persistence and missing access security", AddressOf testSessionAndCookies)
        run("parallel updates to one session are not lost", AddressOf testSessionConcurrency)
        run("worker isolation and parallel execution", AddressOf testWorkerIsolation)
        run("hot reload, parse failure fallback and deletion", AddressOf testHotReload)
        run("404 and 405 responses", AddressOf testRoutingErrors)
    End Sub

    Private Sub run(name As String, body As Action)
        Dim before = Passed + Failures
        Try
            body()
            DebugAudit.Mark("finished: " & name)
        Catch ex As Exception
            Failures += 1
            Try
                DebugAudit.Require(False, name & " threw " & ex.ToString())
            Catch
            End Try
        End Try
        Console.WriteLine($"{If(Passed + Failures > before, "done", "empty")}: {name}")
    End Sub

    Private Sub check(condition As Boolean, message As String)
        If condition Then
            Passed += 1
        Else
            Failures += 1
            Try
                DebugAudit.Require(False, message)
            Catch
            End Try
        End If
    End Sub

    Private Sub equal(expected As String, actual As String, message As String)
        check(String.Equals(expected, actual, StringComparison.Ordinal), $"{message}: expected '{expected}', got '{actual}'")
    End Sub

    Private Sub testRoutesAndJson()
        Dim reply = send("GET", "/user/hello?name=world")
        equal("200", CInt(reply.Status).ToString(), "hello status")
        check(reply.Text.Contains("""message"":""hello world""") AndAlso reply.Text.Contains("""code"":0"), "hello payload: " & reply.Text)
        check(reply.Text.Contains("""url"":""/user/hello?name=world"""), "request.url: " & reply.Text)
        check(reply.Text.Contains("""ua"":""FluteJS-tests"""), "request.ua: " & reply.Text)

        Dim nested = send("GET", "/platform/data/text418")
        equal("418", CInt(nested.Status).ToString(), "nested route and custom text status")
        equal("tea", nested.Text, "custom text body")

        Dim imported = send("GET", "/importer/hi?name=js")
        check(imported.Status = HttpStatusCode.OK AndAlso imported.Text.Contains("""info"":""js!"""), "controller relative import: " & imported.Text)
    End Sub

    Private Sub testStaticFiles()
        Dim home = send("GET", "/")
        check(home.Status = HttpStatusCode.OK AndAlso home.Text.Contains("<h1>static home</h1>"), "root index fallback: " & home.Text)
        check(home.BodyHeaders.ContentType.MediaType = "text/html", "index content type")

        Dim browser = send("GET", "/browser.js")
        check(browser.Status = HttpStatusCode.OK AndAlso browser.Text.Contains("browserOnly"), "browser script should be served as a resource")
        check(browser.BodyHeaders.ContentType.MediaType.Contains("javascript"), "browser script content type: " & browser.BodyHeaders.ContentType.MediaType)

        Dim css = send("GET", "/assets/app.css")
        check(css.Status = HttpStatusCode.OK AndAlso css.Text.Contains("teal"), "nested static css")
        check(css.BodyHeaders.ContentType.MediaType = "text/css", "css content type: " & css.BodyHeaders.ContentType.MediaType)

        Dim notController = send("GET", "/browser/browserOnly")
        check(notController.Status = HttpStatusCode.NotFound, "browser-side javascript must not become a controller")

        Dim notStatic = send("GET", "/user.js")
        check(notStatic.Status = HttpStatusCode.NotFound, "server-side script must not be served from wwwroot")

        Dim traversal = send("GET", "/%2e%2e/secret.txt")
        check(traversal.Status = HttpStatusCode.NotFound, "encoded static traversal should be rejected")
        check(Not traversal.Text.Contains("TOP-SECRET"), "static traversal must not leak files")

        Dim wrongMethod = send("POST", "/index.html")
        check(wrongMethod.Status = HttpStatusCode.MethodNotAllowed, "static resource only accepts GET")
        check(wrongMethod.HeaderValues("Allow").Any(Function(v) v.Contains("GET")), "static 405 should include Allow: GET")
    End Sub

    Private Sub testPostAndErrors()
        Dim json = send("POST", "/user/echo?x=q1", "{""account"":""bob"",""password"":""secret""}", "application/json")
        check(json.Status = HttpStatusCode.OK AndAlso json.Text.Contains("""account"":""bob""") AndAlso json.Text.Contains("""password"":""secret"""), "json post binding: " & json.Text)
        check(json.Text.Contains("""post"":""bob""") AndAlso json.Text.Contains("""q"":""q1"""), "request.post/query: " & json.Text)

        Dim form = send("POST", "/user/echo", "account=alice&password=pw", "application/x-www-form-urlencoded")
        check(form.Text.Contains("""account"":""alice""") AndAlso form.Text.Contains("""password"":""pw"""), "form post binding: " & form.Text)

        Dim err = send("GET", "/user/apiError")
        check(err.Status = HttpStatusCode.OK AndAlso err.Text.Contains("""code"":123") AndAlso err.Text.Contains("""info"":""bad request"""), "response.error: " & err.Text)
        Dim defaultErr = send("GET", "/user/apiErrorDefault")
        check(defaultErr.Text.Contains("""code"":500") AndAlso defaultErr.Text.Contains("""why"":""bad"""), "default error code: " & defaultErr.Text)
    End Sub

    Private Sub testResponsesAndBinary()
        Dim file = send("GET", "/platform/data/file")
        check(file.Status = HttpStatusCode.OK AndAlso Encoding.UTF8.GetString(file.Bytes) = "hello-file", "file body")
        check(file.HeaderValues("Content-Type").Single().StartsWith("text/plain"), "file mime type")

        Dim bytes = send("GET", "/platform/data/bytes")
        equal("ABCD", Encoding.ASCII.GetString(bytes.Bytes), "Uint8Array backed by ArrayBuffer")

        Dim rawBuffer = send("GET", "/platform/data/bytesBuffer")
        equal("XYZ", Encoding.ASCII.GetString(rawBuffer.Bytes), "ArrayBuffer accepted directly")

        Dim escaped = send("GET", "/platform/data/escape")
        check(escaped.Status = HttpStatusCode.InternalServerError, "path traversal must fail")
        check(Not escaped.Text.Contains("TOP-SECRET"), "path traversal must not leak the file")
    End Sub

    Private Sub testTermination()
        Dim session = loginAs("tester")
        Dim reply = send("GET", "/user/stopTest", cookies:=session.Cookie)
        check(reply.Status = HttpStatusCode.OK AndAlso reply.Text.Contains("""info"":""done"""), "stage success before termination: " & reply.Text)

        Dim stateReply = send("GET", "/user/me", cookies:=session.Cookie)
        check(stateReply.Text.Contains("""after"":false"), "code after response must not run: " & stateReply.Text)
        check(Not stateReply.Text.Contains("""finallyRan"""), "script finally must not run: " & stateReply.Text)
        check(Not stateReply.Text.Contains("""after2"""), "code after finally must not run: " & stateReply.Text)
    End Sub

    Private Sub testCatchableErrors()
        Dim reply = send("GET", "/user/caught")
        check(reply.Status = HttpStatusCode.OK AndAlso reply.Text.Contains("""info"":""caught"""), "script catch should handle its own error: " & reply.Text)
        Dim uncaught = send("GET", "/user/fail")
        check(uncaught.Status = HttpStatusCode.InternalServerError, "uncaught error should be 500")
        check(Not uncaught.Text.Contains("boom"), "internal error details must not leak")
    End Sub

    Private Sub testAccessControl()
        Dim denied = send("GET", "/user/adminOnly")
        check(denied.Status = HttpStatusCode.Forbidden, "anonymous admin access must be 403")

        Dim admin = loginAs("admin")
        Dim allowed = send("GET", "/user/adminOnly", cookies:=admin.Cookie)
        check(allowed.Status = HttpStatusCode.OK AndAlso allowed.Text.Contains("""admin"""), "admin session should pass: " & allowed.Text)

        Dim exploded = send("GET", "/user/aclBoom", cookies:=admin.Cookie)
        check(exploded.Status = HttpStatusCode.InternalServerError, "access controller exception must fail closed with 500")
        Dim stateReply = send("GET", "/user/me", cookies:=admin.Cookie)
        check(Not stateReply.Text.Contains("""boomRan"""), "controller must not run when access check throws: " & stateReply.Text)
    End Sub

    Private Sub testSessionAndCookies()
        Dim login = send("POST", "/user/jsonLogin", "{""role"":""user""}", "application/json")
        check(login.Status = HttpStatusCode.OK, "login status")
        Dim setCookies = login.HeaderValues("Set-Cookie")
        check(setCookies.Length = 2, "login should emit one header per cookie")
        check(setCookies.Any(Function(s) s.StartsWith("theme=dark; Path=/; HttpOnly; SameSite=Lax")), "cookie options formatting")
        check(setCookies.Any(Function(s) s.StartsWith("session_id=") AndAlso s.Contains("HttpOnly") AndAlso s.Contains("SameSite=Lax")), "session cookie formatting")
        Dim sessionCookie = setCookies.Single(Function(s) s.StartsWith("session_id=")).Split(";"c)(0)

        Dim browserCookies = sessionCookie & "; theme=dark"
        Dim stateReply = send("GET", "/user/me", cookies:=browserCookies)
        check(stateReply.Text.Contains("""role"":""user""") AndAlso stateReply.Text.Contains("""theme"":""dark"""), "session and cookie read back: " & stateReply.Text)

        Dim delete = send("GET", "/user/deleteTheme", cookies:=browserCookies)
        Dim deleted = delete.HeaderValues("Set-Cookie").SingleOrDefault(Function(s) s.StartsWith("theme="))
        check(deleted IsNot Nothing AndAlso deleted.Contains("Max-Age=0") AndAlso deleted.Contains("Expires=Thu, 01 Jan 1970"), "cookie deletion header: " & If(deleted, "<none>"))

        Dim missing = send("GET", "/security/missingAccess")
        check(missing.Status = HttpStatusCode.NotFound, "controller without @access must be disabled")
        Dim healthy = send("GET", "/security/healthy")
        check(healthy.Status = HttpStatusCode.OK, "valid controller in the same file should still work")
    End Sub

    Private Sub testSessionConcurrency()
        Dim session = loginAs("counter")
        Dim tasks = Enumerable.Range(0, 24).Select(Function(i)
                                                       Return Task.Run(Function() send("GET", "/counter/inc", cookies:=session.Cookie))
                                                   End Function).ToArray()
        Task.WaitAll(tasks)
        For Each t In tasks
            check(t.Result.Status = HttpStatusCode.OK, "counter request status " & t.Result.Text)
        Next
        Dim values = tasks.Select(Function(t)
                                      Dim marker = """info"":"
                                      Dim text = t.Result.Text
                                      Dim start = text.IndexOf(marker, StringComparison.Ordinal) + marker.Length
                                      Dim finish = text.IndexOf("}"c, start)
                                      Return Integer.Parse(text.Substring(start, finish - start))
                                  End Function).OrderBy(Function(n) n).ToArray()
        Dim expected = Enumerable.Range(1, tasks.Length).ToArray()
        check(values.SequenceEqual(expected), "all increments must be preserved; got " & String.Join(",", values))
    End Sub

    Private Sub testWorkerIsolation()
        Dim watch = Stopwatch.StartNew()
        Dim first = Task.Run(Function() send("GET", "/state/slow"))
        Dim second = Task.Run(Function() send("GET", "/state/slow"))
        Task.WaitAll(first, second)
        watch.Stop()

        check(first.Result.Text.Contains("""info"":1") AndAlso second.Result.Text.Contains("""info"":1"), $"module state must be per worker: {first.Result.Text} / {second.Result.Text}")
        check(watch.ElapsedMilliseconds < 620, $"two 350ms controllers should overlap on two workers; elapsed {watch.ElapsedMilliseconds}ms")
    End Sub

    Private Sub testHotReload()
        Dim reloadPath = Path.Combine(scripts, "reload.js")
        waitFor(AddressOf reloadIsV1, "initial reload route")

        File.WriteAllText(reloadPath, reloadSource("v2"), Encoding.UTF8)
        waitFor(AddressOf reloadIsV2, "valid edit should publish v2 to every worker")
        Dim stable = True
        For i = 1 To 6
            Dim r = send("GET", "/reload/version")
            If Not r.Text.Contains("""info"":""v2""") Then stable = False
        Next
        check(stable, "all workers should remain on v2")

        File.WriteAllText(reloadPath, reloadSource("v3") & vbLf & "function broken( {", Encoding.UTF8)
        Thread.Sleep(500)
        For i = 1 To 6
            Dim r = send("GET", "/reload/version")
            check(r.Status = HttpStatusCode.OK AndAlso r.Text.Contains("""info"":""v2"""), "parse failure must keep v2: " & r.Text)
        Next

        File.WriteAllText(reloadPath, reloadSource("v4"), Encoding.UTF8)
        waitFor(AddressOf reloadIsV4, "fixed script should publish v4")
        Thread.Sleep(100)
        Dim logText = readLog()
        check(logText.Contains("keeping the previous version of 'reload'"), "parse failure should be logged with fallback")

        File.Delete(reloadPath)
        waitFor(Function()
                    Dim r = send("GET", "/reload/version")
                    Return r.Status = HttpStatusCode.NotFound
                End Function, "deleted controller file should remove its routes")
    End Sub

    Private Sub testRoutingErrors()
        Dim missing = send("GET", "/no/such/route")
        check(missing.Status = HttpStatusCode.NotFound, "unknown route should be 404")
        Dim wrong = send("POST", "/user/hello")
        check(wrong.Status = HttpStatusCode.MethodNotAllowed, "wrong method should be 405")
        check(wrong.HeaderValues("Allow").Any(Function(v) v.Contains("GET")), "405 should include Allow: GET")
        Dim source = send("GET", "/user.js")
        check(source.Status = HttpStatusCode.NotFound, "controller source must not be served as a static file")
    End Sub

    Private Function loginAs(role As String) As (Cookie As String, Body As String)
        Dim reply = send("POST", "/user/login", "{""role"":""" & role & """}", "application/json")
        Dim setCookie = reply.HeaderValues("Set-Cookie").Single(Function(s) s.StartsWith("session_id="))
        Return (setCookie.Split(";"c)(0), reply.Text)
    End Function

    Private Function send(method As String, path As String, Optional body As String = Nothing,
                           Optional contentType As String = Nothing, Optional cookies As String = Nothing) As Reply
        Dim message As New HttpRequestMessage(New HttpMethod(method), baseUrl & path)
        message.Headers.TryAddWithoutValidation("User-Agent", "FluteJS-tests")
        If cookies IsNot Nothing Then message.Headers.TryAddWithoutValidation("Cookie", cookies)
        If body IsNot Nothing Then
            message.Content = New StringContent(body, Encoding.UTF8, If(contentType, "text/plain"))
        End If
        Dim response = client.SendAsync(message).GetAwaiter().GetResult()
        Dim bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
        Dim reply As New Reply With {
            .Status = response.StatusCode,
            .Bytes = bytes,
            .Text = Encoding.UTF8.GetString(bytes),
            .Headers = response.Headers,
            .BodyHeaders = response.Content.Headers
        }
        response.Dispose()
        message.Dispose()
        Return reply
    End Function

    Private Function reloadIsV1() As Boolean
        Return send("GET", "/reload/version").Text.Contains("""info"":""v1""")
    End Function

    Private Function reloadIsV2() As Boolean
        Return send("GET", "/reload/version").Text.Contains("""info"":""v2""")
    End Function

    Private Function reloadIsV4() As Boolean
        Return send("GET", "/reload/version").Text.Contains("""info"":""v4""")
    End Function

    Private Sub waitFor(condition As Func(Of Boolean), description As String)
        Dim deadline = DateTime.UtcNow.AddSeconds(8)
        While DateTime.UtcNow < deadline
            Try
                If condition() Then
                    check(True, description)
                    Return
                End If
            Catch
            End Try
            Thread.Sleep(100)
        End While
        check(False, "timed out waiting for: " & description)
    End Sub

    Private Function readLog() As String
        If Not File.Exists(logPath) Then Return ""
        Using stream As New FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
            Using reader As New StreamReader(stream, Encoding.UTF8)
                Return reader.ReadToEnd()
            End Using
        End Using
    End Function

    Private Shared Function freePort() As Integer
        Dim listener As New TcpListener(IPAddress.Loopback, 0)
        listener.Start()
        Dim port = DirectCast(listener.LocalEndpoint, IPEndPoint).Port
        listener.Stop()
        Return port
    End Function

    Private Sub writeFixture(port As Integer)
        File.WriteAllText(Path.Combine(root, "config.js"), configSource(port), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "user.js"), userSource(), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "counter.js"), counterSource(), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "state.js"), stateSource(), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "security.js"), securitySource(), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "helper.js"), helperSource(), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "importer.js"), importerSource(), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "reload.js"), reloadSource("v1"), Encoding.UTF8)
        File.WriteAllText(Path.Combine(scripts, "platform", "data.js"), dataSource(), Encoding.UTF8)
    End Sub

    Private Shared Function configSource(port As Integer) As String
        Return <js><![CDATA[
class accessController extends AccessController {
    checkAccess(access) {
        if (access === "*") return true;
        if (access === "explode") throw new Error("acl exploded");
        return session.get("role") === access;
    }
}
http.run(PORT, new accessController(), "./scripts", "./wwwroot");
]]></js>.Value.Replace("PORT", port.ToString())
    End Function

    Private Shared Function browserScriptSource() As String
        Return <js><![CDATA[
// This documentation looks like a controller, but the file lives in wwwroot.
/** @get @access * */
function browserOnly() { return "client-side only"; }
]]></js>.Value
    End Function

    Private Shared Function userSource() As String
        Return <js><![CDATA[
/**
 * @get
 * @access *
 */
function hello(name) {
    response.success({ message: "hello " + name, ua: request.ua(), url: request.url() });
}
/** @post @access * */
function echo(account, password) {
    response.success({ account: account, password: password, post: request.post("account"), q: request.query("x") });
}
/** @post @access * */
function login(role) {
    session.set("role", role);
    session.set("count", 0);
    cookie.set("theme", "dark", { path: "/", httpOnly: true, sameSite: "Lax" });
    response.success({ id: session.id(), role: role });
}
/** @post @access * */
function jsonLogin(role) {
    session.set("role", role);
    cookie.set("theme", "dark", { path: "/", httpOnly: true, sameSite: "Lax" });
    response.success({ id: session.id(), role: role });
}
/** @get @access * */
function me() {
    response.success({
        role: session.get("role"), count: session.get("count"), theme: cookie.get("theme"),
        after: session.get("after"), finallyRan: session.get("finallyRan"), after2: session.get("after2"),
        boomRan: session.get("boomRan")
    });
}
/** @get @access * */
function deleteTheme() {
    cookie.set("theme", null, { path: "/" });
    response.success("deleted");
}
/** @get @access admin */
function adminOnly() {
    session.set("adminRan", true);
    response.success("admin");
}
/** @get @access explode */
function aclBoom() {
    session.set("boomRan", true);
    response.success("should not run");
}
/** @get @access * */
function apiError() { response.error("bad request", 123); }
/** @get @access * */
function apiErrorDefault() { response.error({ why: "bad" }); }
/** @get @access * */
function stopTest() {
    session.set("after", false);
    try {
        response.success("done");
    } catch (e) {
        session.set("after", true);
    } finally {
        session.set("finallyRan", true);
    }
    session.set("after2", true);
}
/** @get @access * */
function caught() {
    try { throw new Error("handled"); } catch (e) { response.success("caught"); }
}
/** @get @access * */
function fail() { throw new Error("boom"); }
]]></js>.Value
    End Function

    Private Shared Function dataSource() As String
        Return <js><![CDATA[
/** @get @access * */
function text418() { response.text("tea", 418); }
/** @get @access * */
function file() { response.data("files/a.txt"); }
/** @get @access * */
function bytes() {
    var b = new ArrayBuffer(4);
    var v = new Uint8Array(b);
    v[0] = 65; v[1] = 66; v[2] = 67; v[3] = 68;
    response.data(v);
}
/** @get @access * */
function bytesBuffer() {
    var b = new ArrayBuffer(3);
    var v = new Uint8Array(b);
    v[0] = 88; v[1] = 89; v[2] = 90;
    response.data(b);
}
/** @get @access * */
function escape() { response.data("../secret.txt"); }
]]></js>.Value
    End Function

    Private Shared Function counterSource() As String
        Return <js><![CDATA[
/** @get @access * */
function inc() {
    var n = session.get("n") || 0;
    n = n + 1;
    session.set("n", n);
    response.success(n);
}
]]></js>.Value
    End Function

    Private Shared Function stateSource() As String
        Return <js><![CDATA[
var hits = 0;
/** @get @access * */
function slow() {
    var until = Date.now() + 350;
    while (Date.now() < until) {}
    hits = hits + 1;
    response.success(hits);
}
]]></js>.Value
    End Function

    Private Shared Function securitySource() As String
        Return <js><![CDATA[
/** @get */
function missingAccess() { response.success("must not be exposed"); }
/** @get @access * */
function healthy() { response.success("ok"); }
]]></js>.Value
    End Function

    Private Shared Function helperSource() As String
        Return <js><![CDATA[
function shout(text) { return text + "!"; }
]]></js>.Value
    End Function

    Private Shared Function importerSource() As String
        Return <js><![CDATA[
import helper from './helper.js';
/** @get @access * */
function hi(name) { response.success(helper.shout(name)); }
]]></js>.Value
    End Function

    Private Shared Function reloadSource(version As String) As String
        Return <js><![CDATA[
/** @get @access * */
function version() { response.success("VERSION"); }
]]></js>.Value.Replace("VERSION", version)
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        client?.Dispose()
        Try
            host?.Dispose()
        Finally
            Try
                If Directory.Exists(root) Then Directory.Delete(root, recursive:=True)
            Catch
            End Try
        End Try
    End Sub

End Class
