Imports System.Globalization
Imports Flute.Http.Core.Message
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Http

    ''' <summary>
    ''' Per-request values copied from Flute's request object and the state objects
    ''' exposed to the controller as <c>request</c>, <c>response</c>, <c>session</c>
    ''' and <c>cookie</c>.
    ''' </summary>
    Public NotInheritable Class RequestContext

        Public ReadOnly Request As HttpRequest
        Public ReadOnly PostRequest As HttpPOSTRequest
        Public ReadOnly Query As Dictionary(Of String, String)
        Public ReadOnly Post As Dictionary(Of String, String)
        Public ReadOnly Response As New ResponsePlan()
        Public ReadOnly Cookies As CookieJar
        Public Property Session As Sessions.SessionLease
        Public Property SessionCookieName As String = "session_id"
        Public Property SecureSessionCookie As Boolean

        Public Sub New(request As HttpRequest)
            Me.Request = request
            PostRequest = TryCast(request, HttpPOSTRequest)

            Query = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            If request.URL IsNot Nothing AndAlso request.URL.query IsNot Nothing Then
                For Each item In request.URL.query
                    Dim first = If(item.Value Is Nothing OrElse item.Value.Length = 0, "", item.Value(0))
                    Query(item.Key) = If(first, "")
                Next
            End If

            Post = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            If PostRequest IsNot Nothing AndAlso PostRequest.POSTData IsNot Nothing Then
                Dim postData = PostRequest.POSTData
                If postData.Form IsNot Nothing Then
                    For Each key As String In postData.Form.AllKeys
                        If key IsNot Nothing Then Post(key) = If(postData.Form(key), "")
                    Next
                End If
                If postData.Objects IsNot Nothing Then
                    For Each item In postData.Objects
                        Post(item.Key) = valueText(item.Value)
                    Next
                End If
            End If

            Cookies = New CookieJar(request.GetCookies())
        End Sub

        Private Shared Function valueText(value As Object) As String
            If value Is Nothing Then Return "null"
            If TypeOf value Is String Then Return DirectCast(value, String)
            If TypeOf value Is Double OrElse TypeOf value Is Single OrElse TypeOf value Is Decimal Then
                Return Convert.ToString(value, CultureInfo.InvariantCulture)
            End If
            If TypeOf value Is Boolean OrElse value.GetType().IsPrimitive Then
                Return Convert.ToString(value, CultureInfo.InvariantCulture)
            End If
            Return value.ToString()
        End Function

        Public Function QueryValue(name As String) As String
            Dim value As String = Nothing
            Query.TryGetValue(name, value)
            Return value
        End Function

        Public Function PostValue(name As String) As String
            Dim value As String = Nothing
            Post.TryGetValue(name, value)
            Return value
        End Function

        Public Function BindValue(name As String, preferPost As Boolean) As String
            Dim first = If(preferPost, PostValue(name), QueryValue(name))
            If first IsNot Nothing Then Return first
            Return If(preferPost, QueryValue(name), PostValue(name))
        End Function

        Public Function Url() As String
            Dim path = If(Request.URL?.path, "").TrimStart("/"c)
            Dim query = Request.URL?.UrlQueryString()
            Return "/" & path & If(String.IsNullOrEmpty(query), "", "?" & query)
        End Function

        Public Function UserAgent() As String
            Dim value As String = Nothing
            If Request.HttpHeaders IsNot Nothing AndAlso Request.HttpHeaders.TryGetValue("User-Agent", value) Then
                Return If(value, "")
            End If
            Return ""
        End Function

        Public Function ClientIp() As String
            Return If(Request.Remote, "")
        End Function

    End Class

End Namespace
