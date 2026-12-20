Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.VM.JavaScript

Namespace Scripts

    Public NotInheritable Class RouteAction
        Public Property Method As String
        Public Property Route As String
        Public Property ModuleKey As String
        Public Property ModulePath As String
        Public Property FunctionName As String
        Public Property Access As String
        Public Property Parameters As String()

        Public Function IsPostBodyMethod() As Boolean
            Return Method = "POST" OrElse Method = "PUT"
        End Function
    End Class

    Public NotInheritable Class ScriptModuleInfo
        Public Property Key As String
        Public Property Path As String
        Public Property SourceText As String
        Public Property Program As Program
        Public ReadOnly Actions As New List(Of RouteAction)
    End Class

    Public NotInheritable Class ModuleCompileResult
        Public Property ModuleInfo As ScriptModuleInfo
        Public ReadOnly Messages As New List(Of String)

        Public ReadOnly Property Success As Boolean
            Get
                Return ModuleInfo IsNot Nothing
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Parses a controller file once and pairs its leading JSDoc route metadata with
    ''' the real top-level function declarations produced by LiteJs.
    ''' </summary>
    Public Module ControllerCompiler

        Public Function Compile(path As String, scriptRoot As String, Optional source As String = Nothing) As ModuleCompileResult
            Dim result As New ModuleCompileResult()

            If source Is Nothing Then
                Try
                    source = System.IO.File.ReadAllText(path)
                Catch ex As Exception
                    result.Messages.Add($"{path}: cannot read script: {ex.Message}")
                    Return result
                End Try
            End If

            Dim program As Program
            Try
                program = Parser.Parse(source)
            Catch ex As ParseException
                Dim where = If(ex.HasPosition, $" at line {ex.Line}, column {ex.Column}", "")
                result.Messages.Add($"{path}{where}: {ex.Message}")
                Return result
            Catch ex As Exception
                result.Messages.Add($"{path}: parser failure: {ex.Message}")
                Return result
            End Try

            Dim funcs As New Dictionary(Of String, FuncDeclStmt)(StringComparer.Ordinal)
            For Each statement In program.Body
                Dim fn = TryCast(statement, FuncDeclStmt)
                If fn IsNot Nothing Then funcs(fn.Name) = fn
            Next

            Dim key = moduleKey(path, scriptRoot)
            If key Is Nothing Then
                result.Messages.Add($"{path}: script is outside the server script folder")
                Return result
            End If

            Dim moduleInfo As New ScriptModuleInfo With {
                .Key = key,
                .Path = System.IO.Path.GetFullPath(path),
                .SourceText = source,
                .Program = program
            }

            For Each doc In JsDocScanner.Extract(source)
                If doc.Methods.Count = 0 Then Continue For

                Dim fn As FuncDeclStmt = Nothing
                If Not funcs.TryGetValue(doc.FunctionName, fn) Then
                    result.Messages.Add($"{path}: JSDoc controller '{doc.FunctionName}' has no matching top-level function declaration")
                    Continue For
                End If

                If String.IsNullOrWhiteSpace(doc.Access) Then
                    result.Messages.Add($"{path}: controller '{doc.FunctionName}' has no @access tag; route disabled")
                    Continue For
                End If

                If fn.IsGenerator Then
                    result.Messages.Add($"{path}: generator function '{doc.FunctionName}' cannot be an http controller")
                    Continue For
                End If

                For Each method In doc.Methods
                    moduleInfo.Actions.Add(New RouteAction With {
                        .Method = method,
                        .Route = "/" & key & "/" & doc.FunctionName,
                        .ModuleKey = key,
                        .ModulePath = moduleInfo.Path,
                        .FunctionName = doc.FunctionName,
                        .Access = doc.Access.Trim(),
                        .Parameters = fn.Parameters.ToArray()
                    })
                Next
            Next

            result.ModuleInfo = moduleInfo
            Return result
        End Function

        Private Function moduleKey(path As String, scriptRoot As String) As String
            Dim rel = System.IO.Path.GetRelativePath(scriptRoot, path).Replace("\"c, "/"c)
            If rel.StartsWith("../", StringComparison.Ordinal) OrElse rel = ".." OrElse System.IO.Path.IsPathRooted(rel) Then
                Return Nothing
            End If
            If rel.EndsWith(".js", StringComparison.OrdinalIgnoreCase) Then
                rel = rel.Substring(0, rel.Length - 3)
            End If
            Return rel.Trim("/"c)
        End Function

    End Module

End Namespace
