Imports Flute.Http.AppEngine
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace Http

    Public Enum ResponseKind
        Empty
        Json
        Text
        File
        Bytes
    End Enum

    ''' <summary>
    ''' The response collected while a request is running. Nothing is sent to the socket
    ''' until the controller has unwound and any changed session has been persisted.
    ''' </summary>
    Public NotInheritable Class ResponsePlan

        Public Property Kind As ResponseKind = ResponseKind.Empty
        Public Property StatusCode As Integer = 200
        Public Property ContentType As String
        Public Property TextBody As String
        Public Property Bytes As Byte()
        Public Property FilePath As String
        Public Property AppCode As Integer
        Public Property InfoJson As String

        Public ReadOnly Property Cookies As New List(Of String)
        Public ReadOnly Property ExtraHeaders As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

        Public ReadOnly Property IsCommitted As Boolean
            Get
                Return Kind <> ResponseKind.Empty
            End Get
        End Property

        Private Sub ensureOpen()
            If IsCommitted Then
                Throw New InvalidOperationException("a response has already been produced for this request")
            End If
        End Sub

        Public Sub SetJson(appCode As Integer, infoJson As String)
            ensureOpen()
            Me.Kind = ResponseKind.Json
            Me.StatusCode = 200
            Me.AppCode = appCode
            Me.InfoJson = If(infoJson, "null")
        End Sub

        Public Sub SetText(text As String, statusCode As Integer)
            ensureOpen()
            Me.Kind = ResponseKind.Text
            Me.StatusCode = statusCode
            Me.ContentType = "text/html; charset=utf-8"
            Me.TextBody = If(text, "")
        End Sub

        Public Sub SetBytes(bytes As Byte(), Optional contentType As String = "application/octet-stream")
            ensureOpen()
            Me.Kind = ResponseKind.Bytes
            Me.StatusCode = 200
            Me.ContentType = contentType
            Me.Bytes = If(bytes, New Byte() {})
        End Sub

        Public Sub SetFile(path As String, contentType As String)
            ensureOpen()
            Me.Kind = ResponseKind.File
            Me.StatusCode = 200
            Me.FilePath = path
            Me.ContentType = contentType
        End Sub

        Public Shared Function [Error](statusCode As Integer, message As String) As ResponsePlan
            Dim plan As New ResponsePlan With {
                .Kind = ResponseKind.Text,
                .StatusCode = statusCode,
                .ContentType = "text/plain; charset=utf-8",
                .TextBody = If(message, "")
            }
            Return plan
        End Function

        Public Function SerializeJson() As String
            Dim info = JsonHelpers.ParseAny(If(InfoJson, "null"))
            Return New JsonResponse(Of Object) With {
                .code = AppCode,
                .info = info
            }.GetJson(indent:=False)
        End Function

    End Class

End Namespace
