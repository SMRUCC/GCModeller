Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.VM.JavaScript.Runtime
Imports Microsoft.VisualBasic.Net.Protocols.ContentTypes

''' <summary>
''' The CLR side of the JS globals installed by the prelude. It reads and mutates
''' the current request context and throws a host termination signal after staging
''' a response so script <c>try/catch/finally</c> cannot continue the controller.
''' </summary>
Public NotInheritable Class HostBridge

    Public Property Current As Http.RequestContext

    Public Property BaseDirectory As String
    Public Property ConfigPort As Integer = -1
    Public Property ScriptRoot As String
    Public Property WwwRoot As String
    Public Property Configured As Boolean

    Public Sub setConfig(port As Integer, scriptPath As String, wwwRootPath As String)
        If Configured Then
            Throw New InvalidOperationException("http.run may only be called once")
        End If
        If port < 0 OrElse port > 65535 Then Throw New ArgumentOutOfRangeException(NameOf(port))
        If String.IsNullOrWhiteSpace(scriptPath) Then Throw New ArgumentException("script folder cannot be empty", NameOf(scriptPath))
        If String.IsNullOrWhiteSpace(wwwRootPath) Then Throw New ArgumentException("wwwroot cannot be empty", NameOf(wwwRootPath))
        Dim baseDir = If(String.IsNullOrEmpty(BaseDirectory), Environment.CurrentDirectory, BaseDirectory)
        ConfigPort = port
        Me.ScriptRoot = Path.GetFullPath(scriptPath, baseDir)
        Me.WwwRoot = Path.GetFullPath(wwwRootPath, baseDir)
        Configured = True
    End Sub

    Private Function ctx() As Http.RequestContext
        Dim c = Current
        If c Is Nothing Then Throw New InvalidOperationException("no active http request")
        Return c
    End Function

    Public Function requestUa() As String
        Return ctx().UserAgent()
    End Function

    Public Function requestIp() As String
        Return ctx().ClientIp()
    End Function

    Public Function requestUrl() As String
        Return ctx().Url()
    End Function

    Public Function requestQuery(name As String) As String
        Return ctx().QueryValue(name)
    End Function

    Public Function requestPost(name As String) As String
        Return ctx().PostValue(name)
    End Function

    Public Sub success(json As String)
        Dim c = ctx()
        Dim normalized = validateJson(json)
        c.Response.SetJson(0, normalized)
        Throw New HostTerminationSignal()
    End Sub

    Public Sub [error](json As String, code As Integer)
        Dim c = ctx()
        Dim normalized = validateJson(json)
        c.Response.SetJson(code, normalized)
        Throw New HostTerminationSignal()
    End Sub

    Public Sub text(text As String, code As Integer)
        Dim c = ctx()
        requireStatus(code)
        c.Response.SetText(text, code)
        Throw New HostTerminationSignal()
    End Sub

    Public Sub dataPath(path As String)
        Dim c = ctx()
        Dim full = resolveDataPath(path)
        Dim mime = full.FileMimeType().MIMEType
        c.Response.SetFile(full, If(String.IsNullOrEmpty(mime), "application/octet-stream", mime))
        Throw New HostTerminationSignal()
    End Sub

    Public Sub dataBase64(base64 As String)
        Dim c = ctx()
        Dim bytes As Byte()
        Try
            bytes = Convert.FromBase64String(If(base64, ""))
        Catch ex As FormatException
            Throw New ArgumentException("response.data received invalid binary data")
        End Try
        c.Response.SetBytes(bytes)
        Throw New HostTerminationSignal()
    End Sub

    Public Function sessionId() As String
        Return ctx().Session.Id
    End Function

    Public Function sessionGet(name As String) As String
        Return ctx().Session.Data.GetValue(name)
    End Function

    Public Sub sessionSet(name As String, json As String)
        If String.IsNullOrEmpty(name) Then Throw New ArgumentException("session key cannot be empty")
        ctx().Session.SetValue(name, validateJson(json))
    End Sub

    Public Function cookieGet(name As String) As String
        Return ctx().Cookies.GetValue(name)
    End Function

    Public Sub cookieSet(name As String, value As String, domain As String, path As String, expires As String,
                         httpOnly As Boolean, secure As Boolean, sameSite As String)
        ctx().Cookies.SetValue(name, value, domain, path, expires, httpOnly, secure, sameSite)
    End Sub

    Private Shared Function validateJson(json As String) As String
        Dim text = If(json, "null")
        JsonHelpers.ParseAny(text)
        Return text
    End Function

    Private Shared Sub requireStatus(code As Integer)
        If code < 100 OrElse code > 599 Then
            Throw New ArgumentOutOfRangeException(NameOf(code), "http status code must be between 100 and 599")
        End If
    End Sub

    Private Function resolveDataPath(input As String) As String
        If String.IsNullOrWhiteSpace(input) Then Throw New ArgumentException("response.data file path cannot be empty")
        Dim rootPath = If(Configured, Me.WwwRoot, Nothing)
        If String.IsNullOrEmpty(rootPath) Then Throw New InvalidOperationException("wwwroot is not configured")
        rootPath = Path.GetFullPath(rootPath)

        Dim trimmed = input.TrimStart("/"c, "\"c)
        Dim isDriveAbsolute = input.Length >= 3 AndAlso Char.IsLetter(input(0)) AndAlso input(1) = ":"c
        Dim full = If(isDriveAbsolute, Path.GetFullPath(input), Path.GetFullPath(Path.Combine(rootPath, trimmed)))

        Dim rootBoundary = rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) & Path.DirectorySeparatorChar
        Dim inside = String.Equals(full, rootPath, StringComparison.OrdinalIgnoreCase) OrElse
                     full.StartsWith(rootBoundary, StringComparison.OrdinalIgnoreCase)
        If Not inside Then
            Throw New UnauthorizedAccessException("response.data cannot read a file outside wwwroot")
        End If
        If Not File.Exists(full) Then Throw New FileNotFoundException("response.data file was not found", input)
        Return full
    End Function

End Class
