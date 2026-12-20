Imports System.IO
Imports Microsoft.VisualBasic.Net.Protocols.ContentTypes

Namespace Http

    ''' <summary>
    ''' Resolves browser-facing static resources inside wwwroot. Only paths whose
    ''' normalized target stays under wwwroot are accepted; directory requests map to
    ''' their index.html file.
    ''' </summary>
    Public Module StaticFiles

        Public Function TryResolve(wwwroot As String, urlPath As String, ByRef fullPath As String, ByRef contentType As String) As Boolean
            fullPath = Nothing
            contentType = Nothing
            If String.IsNullOrWhiteSpace(wwwroot) Then Return False

            Dim root = Path.GetFullPath(wwwroot)
            Dim decoded As String
            Try
                decoded = Uri.UnescapeDataString(If(urlPath, ""))
            Catch
                Return False
            End Try

            ' Colons could address NTFS alternate data streams on Windows.
            If decoded.IndexOf(ChrW(0)) >= 0 OrElse decoded.IndexOf(":"c) >= 0 Then Return False

            Dim normalized = decoded.Replace("\"c, "/"c).TrimStart("/"c)
            Dim wantsDirectory = normalized.Length = 0 OrElse decoded.EndsWith("/", StringComparison.Ordinal)
            Dim relative = normalized.Replace("/"c, Path.DirectorySeparatorChar)
            If wantsDirectory Then relative = Path.Combine(relative, "index.html")

            Dim full = Path.GetFullPath(Path.Combine(root, relative))
            If Not isInside(root, full) Then Return False

            If Directory.Exists(full) Then
                full = Path.GetFullPath(Path.Combine(full, "index.html"))
                If Not isInside(root, full) Then Return False
            End If

            If Not File.Exists(full) Then Return False

            fullPath = full
            Dim mime = full.FileMimeType().MIMEType
            contentType = If(String.IsNullOrEmpty(mime), "application/octet-stream", mime)
            Return True
        End Function

        Private Function isInside(root As String, full As String) As Boolean
            Dim cleanRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            Dim boundary = cleanRoot & Path.DirectorySeparatorChar
            Return String.Equals(full, cleanRoot, StringComparison.OrdinalIgnoreCase) OrElse
                   full.StartsWith(boundary, StringComparison.OrdinalIgnoreCase)
        End Function

    End Module

End Namespace
