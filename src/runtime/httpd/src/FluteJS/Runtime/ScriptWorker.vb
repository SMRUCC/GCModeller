Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.VM.JavaScript
Imports Microsoft.VisualBasic.ApplicationServices.VM.JavaScript.Runtime

Namespace Runtime

    ''' <summary>
    ''' One isolated JavaScript realm. A worker executes at most one request at a time;
    ''' it owns its interpreter, config/access-controller instance and module closures.
    ''' Compiled module programs are shared read-only with the catalog.
    ''' </summary>
    Public NotInheritable Class ScriptWorker

        Private NotInheritable Class LoadedModule
            Public Property Program As Program
            Public Property Exports As Dictionary(Of String, Object)
        End Class

        Private Shared ReadOnly checkAccessProgram As Program = Parser.Parse("__checkAccess(__access_label)")

        Private ReadOnly engine As Interpreter
        Private ReadOnly bridge As HostBridge
        Private ReadOnly log As ServerLog
        Private ReadOnly loaded As New Dictionary(Of String, LoadedModule)(StringComparer.OrdinalIgnoreCase)

        Public ReadOnly Property Port As Integer
            Get
                Return bridge.ConfigPort
            End Get
        End Property

        Public ReadOnly Property ScriptRoot As String
            Get
                Return bridge.ScriptRoot
            End Get
        End Property

        Public ReadOnly Property WwwRoot As String
            Get
                Return bridge.WwwRoot
            End Get
        End Property

        Public Sub New(configPath As String, log As ServerLog)
            Me.log = log
            bridge = New HostBridge With {
                .BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(configPath))
            }
            engine = New Interpreter()
            engine.SourceFile = Path.GetFullPath(configPath)
            engine.DefineGlobal("__host", bridge)
            engine.DefineGlobal("ArrayBuffer", GetType(JsArrayBuffer))
            engine.DefineGlobal("Uint8Array", GetType(JsUint8Array))

            Dim savedBase = JsRuntime.ScriptBaseDirectory
            Dim savedFile = JsRuntime.CurrentScriptFile
            Try
                JsRuntime.ScriptBaseDirectory = bridge.BaseDirectory
                JsRuntime.CurrentScriptFile = engine.SourceFile
                engine.Evaluate(Prelude.Program)
            Finally
                JsRuntime.ScriptBaseDirectory = savedBase
                JsRuntime.CurrentScriptFile = savedFile
            End Try

            Dim source = File.ReadAllText(configPath)
            Dim program As Program
            Try
                program = Parser.Parse(source)
            Catch ex As ParseException
                Dim where = If(ex.HasPosition, $" at line {ex.Line}, column {ex.Column}", "")
                Throw New InvalidOperationException($"cannot parse {configPath}{where}: {ex.Message}", ex)
            End Try

            Try
                JsRuntime.ScriptBaseDirectory = bridge.BaseDirectory
                JsRuntime.CurrentScriptFile = engine.SourceFile
                engine.Evaluate(program)
            Finally
                JsRuntime.ScriptBaseDirectory = savedBase
                JsRuntime.CurrentScriptFile = savedFile
            End Try

            If Not bridge.Configured Then
                Throw New InvalidOperationException($"{configPath} must call http.run(port, accessController, script, wwwroot)")
            End If
        End Sub

        Public Function Execute(action As Scripts.RouteAction, context As Http.RequestContext, snapshot As Scripts.CatalogSnapshot) As Http.ResponsePlan
            bridge.Current = context
            Try
                reconcile(snapshot)

                Dim allowed As Boolean
                Try
                    engine.DefineGlobal("__access_label", action.Access)
                    Dim result = engine.Evaluate(checkAccessProgram)
                    If TypeOf result Is Boolean Then
                        allowed = CBool(result)
                    Else
                        Throw New InvalidOperationException("AccessController.checkAccess must return a boolean")
                    End If
                Catch terminated As HostTerminationSignal
                    Return If(context.Response.IsCommitted, context.Response, fail500())
                Catch ex As Exception
                    log.Exception($"access check failed for {action.Method} {action.Route}", ex)
                    Return fail500()
                End Try

                If Not allowed Then
                    Return Http.ResponsePlan.Error(403, "403 Forbidden")
                End If

                Dim moduleInstance As LoadedModule = Nothing
                If Not loaded.TryGetValue(action.ModuleKey, moduleInstance) Then
                    log.Error($"controller module '{action.ModuleKey}' is not loaded for {action.Method} {action.Route}")
                    Return fail500()
                End If

                Dim fn As Object = Nothing
                If Not moduleInstance.Exports.TryGetValue(action.FunctionName, fn) OrElse fn Is Nothing Then
                    log.Error($"controller function '{action.ModuleKey}/{action.FunctionName}' is missing")
                    Return fail500()
                End If

                Dim args(action.Parameters.Length - 1) As Object
                For i = 0 To action.Parameters.Length - 1
                    args(i) = context.BindValue(action.Parameters(i), action.IsPostBodyMethod())
                Next

                Try
                    engine.Invoke(fn, args)
                Catch terminated As HostTerminationSignal
                    If context.Response.IsCommitted Then Return context.Response
                    log.Error($"controller {action.Method} {action.Route} terminated without producing a response")
                    Return fail500()
                Catch ex As Exception
                    log.Exception($"controller {action.Method} {action.Route} failed", ex)
                    Return fail500()
                End Try

                If context.Response.IsCommitted Then Return context.Response
                log.Error($"controller {action.Method} {action.Route} returned without calling response")
                Return fail500()
            Finally
                bridge.Current = Nothing
            End Try
        End Function

        Private Shared Function fail500() As Http.ResponsePlan
            Return Http.ResponsePlan.Error(500, "500 Internal Server Error")
        End Function

        Private Sub reconcile(snapshot As Scripts.CatalogSnapshot)
            ' Drop modules whose files disappeared.
            For Each key In loaded.Keys.Where(Function(k) Not snapshot.Modules.ContainsKey(k)).ToArray()
                loaded.Remove(key)
            Next

            For Each moduleInfo In snapshot.Modules.Values
                Dim current As LoadedModule = Nothing
                If loaded.TryGetValue(moduleInfo.Key, current) AndAlso current.Program Is moduleInfo.Program Then
                    Continue For
                End If

                Try
                    Dim exports = engine.LoadModuleExports(moduleInfo.Program, moduleInfo.Path)
                    loaded(moduleInfo.Key) = New LoadedModule With {
                        .Program = moduleInfo.Program,
                        .Exports = exports
                    }
                Catch ex As Exception
                    log.Exception($"cannot instantiate controller module '{moduleInfo.Key}'; keeping previous version if available", ex)
                End Try
            Next
        End Sub

    End Class

End Namespace
