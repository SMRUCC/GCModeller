Imports System.Text
Imports Flute.Http.Core.Message

''' <summary>
''' Request cookies plus the cookies staged for the current response. A value staged
''' with <c>null</c> deletes the browser cookie with an expired Set-Cookie header.
''' </summary>
Public NotInheritable Class CookieJar

    Private NotInheritable Class PendingCookie
        Public Name As String
        Public Value As String
        Public Domain As String
        Public Path As String = "/"
        Public Expires As String
        Public HttpOnly As Boolean
        Public Secure As Boolean
        Public SameSite As String
        Public Delete As Boolean

        Public Function Format() As String
            Dim sb As New StringBuilder()
            sb.Append(Name).Append("=").Append(If(Delete, "", Value))

            If Delete Then
                sb.Append("; Expires=Thu, 01 Jan 1970 00:00:00 GMT; Max-Age=0")
            Else
                If Not String.IsNullOrEmpty(Expires) Then sb.Append("; Expires=").Append(Expires)
                If Domain <> "" Then sb.Append("; Domain=").Append(Domain)
            End If

            If Not String.IsNullOrEmpty(Path) Then sb.Append("; Path=").Append(Path)
            If HttpOnly Then sb.Append("; HttpOnly")
            If Secure Then sb.Append("; Secure")
            If Not String.IsNullOrEmpty(SameSite) Then sb.Append("; SameSite=").Append(SameSite)
            Return sb.ToString()
        End Function
    End Class

    Private ReadOnly incoming As Cookies
    Private ReadOnly staged As New Dictionary(Of String, PendingCookie)(StringComparer.Ordinal)

    Public Sub New(cookies As Cookies)
        incoming = If(cookies, New Cookies)
    End Sub

    ''' <summary>Read a cookie value; staged values win over the incoming request header.</summary>
    Public Function GetValue(name As String) As String
        validateName(name)
        Dim pending As PendingCookie = Nothing
        If staged.TryGetValue(name, pending) Then
            Return If(pending.Delete, Nothing, pending.Value)
        End If
        If incoming.CheckCookie(name) Then Return incoming.GetCookie(name)
        Return Nothing
    End Function

    ''' <summary>Stage a cookie; a null value deletes it in the browser.</summary>
    Public Sub SetValue(name As String, value As String, domain As String, path As String, expires As String,
                        httpOnly As Boolean, secure As Boolean, sameSite As String)
        validateName(name)
        If value IsNot Nothing Then validateValue(value)
        If path = "" Then path = "/"
        validateValue(path)
        If Not String.IsNullOrEmpty(domain) Then validateValue(domain)
        If Not String.IsNullOrEmpty(expires) Then validateValue(expires)

        sameSite = If(sameSite, "").Trim()
        If sameSite <> "" Then
            Select Case sameSite.ToLowerInvariant()
                Case "lax" : sameSite = "Lax"
                Case "strict" : sameSite = "Strict"
                Case "none" : sameSite = "None"
                Case Else : Throw New ArgumentException("SameSite must be Lax, Strict or None")
            End Select
        End If

        staged(name) = New PendingCookie With {
            .Name = name,
            .Value = If(value, ""),
            .Domain = If(domain, ""),
            .Path = path,
            .Expires = If(expires, ""),
            .HttpOnly = httpOnly,
            .Secure = secure,
            .SameSite = sameSite,
            .Delete = value Is Nothing
        }
    End Sub

    Public Function HasPending(name As String) As Boolean
        Return staged.ContainsKey(name)
    End Function

    Public Function BuildHeaders() As IEnumerable(Of String)
        Return staged.Values.Select(Function(c) c.Format()).ToArray()
    End Function

    Private Shared Sub validateName(name As String)
        If String.IsNullOrEmpty(name) Then Throw New ArgumentException("cookie name cannot be empty")
        For Each ch As Char In name
            Dim ok = (ch >= "a"c AndAlso ch <= "z"c) OrElse
                     (ch >= "A"c AndAlso ch <= "Z"c) OrElse
                     (ch >= "0"c AndAlso ch <= "9"c) OrElse
                     "!#$%&'*+-.^_`|~".IndexOf(ch) >= 0
            If Not ok Then Throw New ArgumentException($"invalid cookie name: {name}")
        Next
    End Sub

    Private Shared Sub validateValue(value As String)
        For Each ch As Char In value
            If ch = ControlChars.Cr OrElse ch = ControlChars.Lf OrElse ch = ";"c OrElse AscW(ch) < 32 Then
                Throw New ArgumentException("cookie text contains an invalid character")
            End If
        Next
    End Sub

End Class
