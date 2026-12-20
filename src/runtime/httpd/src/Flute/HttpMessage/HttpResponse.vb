#Region "Microsoft.VisualBasic::7826a2182bfa0f518dd2c22c30607ed2, src\Flute\HttpMessage\HttpResponse.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 600
    '    Code Lines: 243 (40.50%)
    ' Comment Lines: 277 (46.17%)
    '    - Xml Docs: 41.52%
    ' 
    '   Blank Lines: 80 (13.33%)
    '     File Size: 24.65 KB


    '     Delegate Sub
    ' 
    ' 
    '     Class HttpResponse
    ' 
    '         Properties: AccessControlAllowOrigin
    ' 
    '         Constructor: (+2 Overloads) Sub New
    ' 
    '         Function: FlushAsync, (+3 Overloads) WriteAsync, WriteHttp, (+4 Overloads) WriteLineAsync, writeSuccess
    ' 
    '         Sub: AddCustomHttpHeader, Close, (+2 Overloads) Dispose, Flush, Redirect
    '              SendData, SendFile, (+2 Overloads) SetCookies, (+6 Overloads) Write, WriteError
    '              WriteHeader, (+3 Overloads) WriteHTML, WriteHttp, WriteJSON, WriteLine
    '              WriteXML
    ' 
    '         Operators: <=, >=
    ' 
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO
Imports System.IO.Compression
Imports System.Runtime.CompilerServices
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports Flute.Http.Configurations
Imports Flute.Http.Core.Message.HttpHeader
Imports Microsoft.VisualBasic.ApplicationServices
Imports Microsoft.VisualBasic.ComponentModel
Imports Microsoft.VisualBasic.Language.C
Imports Microsoft.VisualBasic.Net.Http
Imports Microsoft.VisualBasic.Net.Protocols.ContentTypes
Imports Microsoft.VisualBasic.Serialization.JSON
Imports Microsoft.VisualBasic.Text

Namespace Core.Message

    Public Delegate Sub HttpError(code As HTTP_RFC, msg As String)

    Public Class HttpResponse : Inherits ITextWriter
        Implements IDisposable

        Friend ReadOnly response As StreamWriter
        Friend ReadOnly writeFailed As HttpError
        Friend ReadOnly settings As Configuration

        ''' <summary>
        ''' reference to the request headers so that <see cref="WriteHttp(Content)"/>
        ''' can honour the client's Connection header (keep-alive vs close).
        ''' </summary>
        Friend m_requestHeaders As IReadOnlyDictionary(Of String, String)

        Dim m_writeHTML As Boolean = False
        Dim m_writeData As Boolean = False
        Dim m_customHeaders As New Dictionary(Of String, String)

        ''' <summary>
        ''' the value written to the <c>Access-Control-Allow-Origin</c> response
        ''' header; when empty the header is omitted. used to enable CORS.
        ''' </summary>
        Public Property AccessControlAllowOrigin As String

        ''' <summary>
        ''' create a response bound to the given output stream, failure callback
        ''' and server configuration.
        ''' </summary>
        ''' <param name="rep">the stream writer that writes the response to the client.</param>
        ''' <param name="error">the callback used to render error pages.</param>
        ''' <param name="config">the server wide configuration instance.</param>
        Sub New(rep As StreamWriter, [error] As HttpError, config As Configuration)
            response = rep
            writeFailed = [error]
            settings = config
        End Sub

        ''' <summary>
        ''' create a response from an <see cref="HttpProcessor"/>, reusing its
        ''' output stream and failure writer, and capturing its request headers.
        ''' </summary>
        ''' <param name="p">the http processor that owns this response.</param>
        Sub New(p As HttpProcessor)
            Call Me.New(p.outputStream, AddressOf p.writeFailure, p._settings)
            m_requestHeaders = p.httpHeaders
        End Sub

        ''' <summary>
        ''' 在这里只需要将错误消息放进来就行了，页面使用自定义的模板
        ''' </summary>
        ''' <param name="message"></param>
        ''' <remarks>
        ''' calling <see cref="writeFailed"/> function to show error message to the browser
        ''' </remarks>
        ''' 
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub WriteError(code As HTTP_RFC, message$)
            Call writeFailed(code, message)
        End Sub

        ''' <summary>
        ''' send an HTTP 302 redirect response that points the client to the given url.
        ''' </summary>
        ''' <param name="url">the absolute or relative url to redirect the client to.</param>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub Redirect(url As String)
            Call response.WriteLine("HTTP/1.1 302 Found")
            Call response.WriteLine($"Location: {url}")
            Call response.WriteLine("Date: " & DateTime.UtcNow.ToString("R"))

            ' this terminates the HTTP headers.. everything after this is HTTP body..
            Call response.WriteLine()
            Call response.Flush()
        End Sub

        ''' <summary>
        ''' send the HTTP response headers with the given mime type and content length.
        ''' </summary>
        ''' <param name="MIMEType">the mime type of the response body.</param>
        ''' <param name="contentLength">the byte length of the response body.</param>
        Public Sub WriteHeader(MIMEType As String, contentLength As Integer)
            Call WriteHttp(New Content With {.length = contentLength, .type = MIMEType})
        End Sub

        ''' <summary>
        ''' stream a local file to the client as a binary response, using its
        ''' detected mime type.
        ''' </summary>
        ''' <param name="path">the path of the local file to send.</param>
        Public Sub SendFile(path As String)
            Call path.TransferBinary(path.FileMimeType.MIMEType, Me)
        End Sub

        ''' <summary>
        ''' the function <see cref="WriteHttp(Content)"/> should 
        ''' be called before this function to send data payload.
        ''' </summary>
        ''' <param name="data"></param>
        Public Sub SendData(data As Byte())
            Using buffer As New MemoryStream(data)
                Call buffer.CopyTo(
                    destination:=response.BaseStream
                )
                Call response.Flush()
            End Using
        End Sub

        ''' <summary>
        ''' the fallback of the <see cref="Configuration.gzip_min_size"/> server
        ''' option, used when no configuration instance is available.
        ''' </summary>
        Const DEFAULT_GZIP_MIN_SIZE As Integer = 1024

        ''' <summary>
        ''' write a complete response body in one shot: the payload is gzip
        ''' compressed when the client has announced that it accepts the gzip
        ''' encoding and the mime type is compressible, so that the
        ''' <c>Content-Length</c> header always describes the bytes which are
        ''' actually written to the client.
        ''' </summary>
        ''' <param name="data">the raw response body.</param>
        ''' <param name="mimeType">the mime type of the response body, e.g. ``application/json``.</param>
        ''' <remarks>
        ''' the <c>Content-Encoding</c> and the <c>Vary</c> response headers are
        ''' registered when (and only when) the payload was compressed.
        ''' </remarks>
        Public Sub WriteContent(data As Byte(), mimeType As String)
            Dim body As Byte() = compress(data, mimeType)

            m_writeData = True
            m_writeHTML = True

            Call WriteHttp(New Content With {.length = body.Length, .type = mimeType})
            Call response.BaseStream.Write(body, Scan0, body.Length)
            Call response.Flush()
        End Sub

        ''' <summary>
        ''' compress the given response body with gzip when it is worth it, and
        ''' register the <c>Content-Encoding</c> / <c>Vary</c> response headers
        ''' on success.
        ''' </summary>
        ''' <param name="data">the raw response body.</param>
        ''' <param name="mime">the mime type of the response body.</param>
        ''' <returns>
        ''' the gzip compressed payload, or the untouched <paramref name="data"/>
        ''' when the compression is disabled, was not negotiated by the client,
        ''' does not apply to the mime type or does not shrink the payload.
        ''' </returns>
        ''' <remarks>
        ''' this function must be called before <see cref="WriteHttp(Content)"/>,
        ''' as the custom headers are flushed together with the http header
        ''' block.
        ''' </remarks>
        Private Function compress(data As Byte(), mime As String) As Byte()
            If data Is Nothing OrElse data.Length = 0 Then
                Return data
            End If
            If settings Is Nothing OrElse Not settings.gzip_enabled Then
                Return data
            End If
            If data.Length < minGZipSize Then
                Return data
            End If
            If Not acceptGZip() OrElse Not isCompressible(mime) Then
                Return data
            End If

            Dim packed As Byte()

            Using buffer As New MemoryStream()
                Using gzip As New GZipStream(buffer, CompressionMode.Compress, leaveOpen:=True)
                    Call gzip.Write(data, Scan0, data.Length)
                End Using

                packed = buffer.ToArray()
            End Using

            ' never send a payload which is larger than the original one
            If packed.Length >= data.Length Then
                Return data
            End If

            Call AddCustomHttpHeader(Flute.Http.Core.Message.HttpHeader.ResponseHeaders.ContentEncoding, "gzip")
            Call AddCustomHttpHeader(Flute.Http.Core.Message.HttpHeader.ResponseHeaders.Vary, RequestHeaders.AcceptEncoding)

            Return packed
        End Function

        ''' <summary>
        ''' the smallest response body size in bytes that is worth a gzip
        ''' compression, taken from the server configuration.
        ''' </summary>
        ''' <returns>the size threshold in bytes.</returns>
        Private ReadOnly Property minGZipSize As Integer
            Get
                If settings Is Nothing OrElse settings.gzip_min_size <= 0 Then
                    Return DEFAULT_GZIP_MIN_SIZE
                Else
                    Return settings.gzip_min_size
                End If
            End Get
        End Property

        ''' <summary>
        ''' test whether the client has announced that it is able to decode a
        ''' gzip compressed response body.
        ''' </summary>
        ''' <returns><c>True</c> when the ``Accept-Encoding`` request header contains gzip.</returns>
        Private Function acceptGZip() As Boolean
            Dim encoding As String = Nothing

            If m_requestHeaders Is Nothing Then
                Return False
            End If
            If Not m_requestHeaders.TryGetValue(RequestHeaders.AcceptEncoding, encoding) Then
                Return False
            End If
            If encoding.StringEmpty Then
                Return False
            End If

            ' an explicit ``gzip;q=0`` means that the client refuses gzip
            If encoding.IndexOf("gzip;q=0", StringComparison.OrdinalIgnoreCase) >= 0 Then
                Return False
            End If

            Return encoding.IndexOf("gzip", StringComparison.OrdinalIgnoreCase) >= 0
        End Function

        ''' <summary>
        ''' test whether the given mime type is worth a gzip compression: the
        ''' text based payloads are compressed, the already compressed binaries
        ''' (images, fonts, zip like packages) are not.
        ''' </summary>
        ''' <param name="mime">the mime type of the response body, the optional
        ''' parameters (e.g. ``; charset=utf-8``) are ignored.</param>
        ''' <returns><c>True</c> when the payload of this mime type should be compressed.</returns>
        Private Shared Function isCompressible(mime As String) As Boolean
            If mime.StringEmpty Then
                Return False
            End If

            mime = mime.ToLowerInvariant()

            ' strip the parameters, e.g. "text/html; charset=utf-8"
            Dim i As Integer = mime.IndexOf(";"c)

            If i > 0 Then
                mime = mime.Substring(0, i).Trim()
            End If

            If mime.StartsWith("text/") Then
                Return True
            End If

            Select Case mime
                Case "application/json",
                     "application/xml",
                     "application/xhtml+xml",
                     "application/javascript",
                     "application/x-javascript",
                     "application/xslt+xml",
                     "application/xsl",
                     "image/svg+xml"
                    Return True
                Case Else
                    Return mime.EndsWith("+json") OrElse
                           mime.EndsWith("+xml") OrElse
                           mime.Contains("javascript")
            End Select
        End Function

        ''' <summary>
        ''' write an html string to the response, emitting the http header
        ''' automatically when nothing has been written yet.
        ''' </summary>
        ''' <param name="html">the html content to write.</param>
        Public Sub WriteHTML(html As String)
            ' 如果writeData是True，则说明在这之前已经写了其他数据，就不写http头部了
            If Not m_writeHTML AndAlso Not m_writeData Then
                m_writeHTML = writeSuccess()
            End If

            Call response.WriteLine(html)
        End Sub

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub WriteHTML(html As StringBuilder)
            Call WriteHTML(html.ToString)
        End Sub

        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Private Function writeSuccess() As Boolean
            Try
                Call WriteHttp(New Content With {.type = "text/html"})
            Catch ex As Exception
                Call App.LogException(ex)
            End Try

            Return True
        End Function

        ''' <summary>
        ''' register a custom response header that will be written when the http
        ''' header block is emitted.
        ''' </summary>
        ''' <param name="header">the custom header name.</param>
        ''' <param name="value">the custom header value.</param>
        Public Sub AddCustomHttpHeader(header As String, value As String)
            m_customHeaders(header) = value
        End Sub

        Shared ReadOnly SetCookie As String = HeaderToString(HttpHeaderName.SetCookie)

        ''' <summary>
        ''' 将需要保存到浏览器的数据通过response header的形式返回
        ''' </summary>
        ''' <param name="cookies"></param>
        ''' 
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub SetCookies(cookies As Dictionary(Of String, String))
            m_customHeaders(SetCookie) = (
                From data As KeyValuePair(Of String, String)
                In cookies
                Select $"{data.Key}={data.Value}"
            ).JoinBy("; ")
        End Sub

        ''' <summary>
        ''' append a single name/value pair to the <c>Set-Cookie</c> response header.
        ''' </summary>
        ''' <param name="name">the cookie name.</param>
        ''' <param name="value">the cookie value.</param>
        Public Sub SetCookies(name As String, value As String)
            If m_customHeaders.ContainsKey(SetCookie) Then
                m_customHeaders(SetCookie) &= $"; {name}={value}"
            Else
                m_customHeaders.Add(SetCookie, $"{name}={value}")
            End If
        End Sub

        ''' <summary>
        ''' send the http response headers using the given content type and length.
        ''' </summary>
        ''' <param name="contentType">the mime type of the response body.</param>
        ''' <param name="contentLength">the byte length of the response body.</param>
        Public Sub WriteHttp(contentType As String, contentLength As Integer)
            Call WriteHttp(New Content With {.type = contentType, .length = contentLength})
        End Sub

        ''' <summary>
        ''' write http headers
        ''' </summary>
        ''' <param name="content"></param>
        ''' <remarks>
        ''' this function will terminates the http header and 
        ''' anything after this function calls should be the 
        ''' data payload to the browser.
        ''' </remarks>
        Public Function WriteHttp(content As Content) As HttpResponse
            Call writeHttpCore(content, 200, Nothing)
            Return Me
        End Function

        ''' <summary>
        ''' write a complete response with an explicit http status code, content type,
        ''' raw body and any number of independent <c>Set-Cookie</c> header values.
        ''' </summary>
        ''' <param name="statusCode">the http status code, from 100 to 999.</param>
        ''' <param name="contentType">the mime type of <paramref name="body"/>.</param>
        ''' <param name="body">the response body; an empty body is allowed.</param>
        ''' <param name="setCookies">fully formatted <c>Set-Cookie</c> header values.</param>
        Public Sub WriteResponse(statusCode As Integer, contentType As String, body As Byte(), Optional setCookies As IEnumerable(Of String) = Nothing)
            ReturnStatus(statusCode)

            If String.IsNullOrWhiteSpace(contentType) Then
                contentType = "application/octet-stream"
            End If

            If body Is Nothing Then
                body = {}
            End If

            body = compress(body, contentType)
            m_writeData = True
            m_writeHTML = True

            Call writeHttpCore(New Content With {.length = body.Length, .type = contentType}, statusCode, setCookies)

            If body.Length > 0 Then
                Call response.BaseStream.Write(body, Scan0, body.Length)
                Call response.BaseStream.Flush()
            End If
        End Sub

        Private Shared Sub ReturnStatus(statusCode As Integer)
            If statusCode < 100 OrElse statusCode > 999 Then
                Throw New ArgumentOutOfRangeException(NameOf(statusCode), "http status code must be between 100 and 999")
            End If
        End Sub

        Private Shared Function statusText(code As Integer) As String
            Select Case code
                Case 200 : Return "OK"
                Case 201 : Return "Created"
                Case 202 : Return "Accepted"
                Case 204 : Return "No Content"
                Case 206 : Return "Partial Content"
                Case 301 : Return "Moved Permanently"
                Case 302 : Return "Found"
                Case 304 : Return "Not Modified"
                Case 400 : Return "Bad Request"
                Case 401 : Return "Unauthorized"
                Case 403 : Return "Forbidden"
                Case 404 : Return "Not Found"
                Case 405 : Return "Method Not Allowed"
                Case 409 : Return "Conflict"
                Case 413 : Return "Payload Too Large"
                Case 415 : Return "Unsupported Media Type"
                Case 418 : Return "I'm a Teapot"
                Case 422 : Return "Unprocessable Entity"
                Case 429 : Return "Too Many Requests"
                Case 500 : Return "Internal Server Error"
                Case 501 : Return "Not Implemented"
                Case 502 : Return "Bad Gateway"
                Case 503 : Return "Service Unavailable"
                Case 504 : Return "Gateway Timeout"
                Case Else : Return "Status"
            End Select
        End Function

        Private Sub writeHttpCore(content As Content, statusCode As Integer, setCookies As IEnumerable(Of String))
            ' HTTP/1.1 keeps the connection alive by default unless the client
            ' explicitly asked to close it. The Connection header is handled
            ' case-insensitively per RFC 7230.
            Dim connValue As String = Nothing
            Dim keepAlive As Boolean = True

            If m_requestHeaders IsNot Nothing AndAlso m_requestHeaders.TryGetValue("Connection", connValue) Then
                keepAlive = Not String.Equals(connValue, "close", StringComparison.OrdinalIgnoreCase)
            End If

            response.WriteLine($"HTTP/1.1 {statusCode} {statusText(statusCode)}")
            ' these are the HTTP headers...          
            response.WriteLine("Content-Type: " & content.type)
            response.WriteLine("Connection: " & If(keepAlive, "keep-alive", "close"))
            response.WriteLine("Date: " & DateTime.UtcNow.ToString("R"))
            response.WriteLine("Server: " & HttpProcessor.VBS_platform)

            ' ..add your own headers here if you like

            If Not AccessControlAllowOrigin.StringEmpty Then
                response.WriteLine("Access-Control-Allow-Origin: " & AccessControlAllowOrigin)
            End If

            Call content.WriteHeader(response)

            response.WriteLine(HttpProcessor.XPoweredBy & settings.x_powered_by)

            For Each header As KeyValuePair(Of String, String) In m_customHeaders
                response.WriteLine($"{header.Key}: {header.Value}")
            Next

            If setCookies IsNot Nothing Then
                For Each value As String In setCookies
                    If value Is Nothing OrElse value.IndexOfAny({ControlChars.Cr, ControlChars.Lf}) >= 0 Then
                        Throw New ArgumentException("invalid Set-Cookie header value", NameOf(setCookies))
                    End If

                    response.WriteLine("Set-Cookie: " & value)
                Next
            End If

            ' this terminates the HTTP headers.. everything after this is HTTP body..
            response.WriteLine()
            response.Flush()
        End Sub

        ''' <summary>
        ''' %s %d, etc
        ''' </summary>
        ''' <param name="html">C language like printf function format usage.</param>
        ''' <param name="args"></param>
        ''' 
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub WriteHTML(html As XElement, ParamArray args As Object())
            Call WriteHTML(sprintf(html.ToString, args))
        End Sub

        ''' <summary>
        ''' 如果还没有添加header的话，这个函数会自动的添加http header
        ''' </summary>
        ''' <typeparam name="T"></typeparam>
        ''' <param name="obj"></param>
        Public Sub WriteJSON(Of T)(obj As T, Optional indent As Boolean = False)
            Dim json As String = obj.GetJson(indent:=indent)
            Dim bytes As Byte() = TextEncodings.UTF8WithoutBOM.GetBytes(json)

            If Not m_writeData Then
                m_writeData = True
                bytes = compress(bytes, MIME.Json)
                Call WriteHttp(New Content With {.length = bytes.Length, .type = MIME.Json})
            End If

            Call response.BaseStream.Write(bytes, Scan0, bytes.Length)
            Call response.BaseStream.Flush()
        End Sub

        ''' <summary>
        ''' serialize the given object as xml and write it to the response body.
        ''' </summary>
        ''' <typeparam name="T">the type of the object to serialize.</typeparam>
        ''' <param name="obj">the object to write as xml.</param>
        Public Sub WriteXML(Of T)(obj As T)
            m_writeData = True
            Call response.WriteLine(obj.GetXml)
        End Sub

        ''' <summary>
        ''' write raw bytes to the response body.
        ''' </summary>
        ''' <param name="byts">the bytes to write.</param>
        Public Overloads Sub Write(byts As Byte())
            m_writeData = True
            Call response.BaseStream.Write(byts, offset:=Scan0, count:=byts.Length)
        End Sub

        ''' <summary>
        ''' write a slice of the given byte array to the response body.
        ''' </summary>
        ''' <param name="byts">the source byte array.</param>
        ''' <param name="offset">the start offset within the array.</param>
        ''' <param name="count">the number of bytes to write.</param>
        Public Overloads Sub Write(byts As Byte(), offset As Integer, count As Integer)
            m_writeData = True
            Call response.BaseStream.Write(byts, offset, count)
        End Sub

        ' Exceptions:
        '   T:System.Text.EncoderFallbackException:
        '     The current encoding does not support displaying half of a Unicode surrogate
        '     pair.

        ''' <summary>
        ''' Closes the current StreamWriter object and the underlying stream.
        ''' </summary>
        Public Sub Close()
            Call response.Close()
            Call response.Dispose()
        End Sub

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The current writer is closed.
        '
        '   T:System.IO.IOException:
        '     An I/O error has occurred.
        '
        '   T:System.Text.EncoderFallbackException:
        '     The current encoding does not support displaying half of a Unicode surrogate
        '     pair.

        ''' <summary>
        ''' Clears all buffers for the current writer and causes any buffered data to be
        ''' written to the underlying stream.
        ''' </summary>
        ''' 
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Sub Flush()
            Call response.Flush()
        End Sub

        ' Exceptions:
        '   T:System.IO.IOException:
        '     An I/O error occurs.
        '
        '   T:System.ObjectDisposedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and current writer is closed.
        '
        '   T:System.NotSupportedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and the contents of the buffer cannot be written to the underlying fixed
        '     size stream because the System.IO.StreamWriter is at the end the stream.

        ''' <summary>
        ''' Writes a character to the stream.
        ''' </summary>
        ''' <param name="value">The character to write to the stream.</param>
        Public Overloads Sub Write(value As Char)
            m_writeData = True
            Call response.Write(value)
        End Sub

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and current writer is closed.
        '
        '   T:System.NotSupportedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and the contents of the buffer cannot be written to the underlying fixed
        '     size stream because the System.IO.StreamWriter is at the end the stream.
        '
        '   T:System.IO.IOException:
        '     An I/O error occurs.

        ''' <summary>
        ''' Writes a string to the stream.
        ''' </summary>
        ''' <param name="value">The string to write to the stream. If value is null, nothing is written.</param>
        Public Overrides Sub Write(value As String)
            Dim bytes As Byte() = Encoding.UTF8.GetBytes(value)

            If Not m_writeData Then
                m_writeData = True
                bytes = compress(bytes, MIME.Html)
                Call WriteHttp(New Content With {.length = bytes.Length, .type = MIME.Html})
            End If

            ' write the already-encoded bytes directly to avoid a second UTF8 encoding pass
            Call response.BaseStream.Write(bytes, Scan0, bytes.Length)
        End Sub

        ''' <summary>
        ''' write a line of text to the response, appending the platform new-line.
        ''' </summary>
        ''' <param name="s">the text line to write.</param>
        <MethodImpl(MethodImplOptions.AggressiveInlining)>
        Public Overrides Sub WriteLine(s As String)
            Call Write(value:=s & vbCrLf)
        End Sub

        ' Exceptions:
        '   T:System.IO.IOException:
        '     An I/O error occurs.
        '
        '   T:System.ObjectDisposedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and current writer is closed.
        '
        '   T:System.NotSupportedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and the contents of the buffer cannot be written to the underlying fixed
        '     size stream because the System.IO.StreamWriter is at the end the stream.

        ''' <summary>
        ''' Writes a character array to the stream.
        ''' </summary>
        ''' <param name="buffer">A character array containing the data to write. If buffer is null, nothing is
        ''' written.</param>
        Public Overloads Sub Write(buffer() As Char)
            m_writeData = True
            Call response.Write(buffer)
        End Sub

        ' Exceptions:
        '   T:System.ArgumentNullException:
        '     buffer is null.
        '
        '   T:System.ArgumentException:
        '     The buffer length minus index is less than count.
        '
        '   T:System.ArgumentOutOfRangeException:
        '     index or count is negative.
        '
        '   T:System.IO.IOException:
        '     An I/O error occurs.
        '
        '   T:System.ObjectDisposedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and current writer is closed.
        '
        '   T:System.NotSupportedException:
        '     System.IO.StreamWriter.AutoFlush is true or the System.IO.StreamWriter buffer
        '     is full, and the contents of the buffer cannot be written to the underlying fixed
        '     size stream because the System.IO.StreamWriter is at the end the stream.

        ''' <summary>
        ''' Writes a subarray of characters to the stream.
        ''' </summary>
        ''' <param name="buffer">A character array that contains the data to write.</param>
        ''' <param name="index">The character position in the buffer at which to start reading data.</param>
        ''' <param name="count">The maximum number of characters to write.</param>
        Public Overloads Sub Write(buffer() As Char, index As Integer, count As Integer)
            m_writeData = True
            Call response.Write(buffer, index, count)
        End Sub

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The stream has been disposed.

        ''' <summary>
        ''' Clears all buffers for this stream asynchronously and causes any buffered data
        ''' to be written to the underlying device.
        ''' </summary>
        ''' <returns>A task that represents the asynchronous flush operation.</returns>
        <ComVisible(False)>
        Public Function FlushAsync() As Tasks.Task
            Return response.FlushAsync
        End Function

        '
        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.

        ''' <summary>
        ''' Writes a character to the stream asynchronously.
        ''' </summary>
        ''' <param name="value">The character to write to the stream.</param>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteAsync(value As Char) As Tasks.Task
            m_writeData = True
            Return response.WriteAsync(value)
        End Function

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.

        ''' <summary>
        ''' Writes a string to the stream asynchronously.
        ''' </summary>
        ''' <param name="value">The string to write to the stream. If value is null, nothing is written.</param>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteAsync(value As String) As Tasks.Task
            m_writeData = True
            Return response.WriteAsync(value)
        End Function

        ' Exceptions:
        '   T:System.ArgumentNullException:
        '     buffer is null.
        '
        '   T:System.ArgumentException:
        '     The index plus count is greater than the buffer length.
        '
        '   T:System.ArgumentOutOfRangeException:
        '     index or count is negative.
        '
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.

        ''' <summary>
        ''' Writes a subarray of characters to the stream asynchronously.
        ''' </summary>
        ''' <param name="buffer">A character array that contains the data to write.</param>
        ''' <param name="index">The character position in the buffer at which to begin reading data.</param>
        ''' <param name="count">The maximum number of characters to write.</param>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteAsync(buffer() As Char, index As Integer, count As Integer) As Tasks.Task
            m_writeData = True
            Return response.WriteAsync(buffer, index, count)
        End Function

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.

        ''' <summary>
        ''' Writes a line terminator asynchronously to the stream.
        ''' </summary>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteLineAsync() As Tasks.Task
            m_writeData = True
            Return response.WriteLineAsync
        End Function

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.

        ''' <summary>
        ''' Writes a character followed by a line terminator asynchronously to the stream.
        ''' </summary>
        ''' <param name="value">The character to write to the stream.</param>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteLineAsync(value As Char) As Tasks.Task
            m_writeData = True
            Return response.WriteLineAsync(value)
        End Function

        ' Exceptions:
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.
        ''' <summary>
        ''' Writes a string followed by a line terminator asynchronously to the stream.
        ''' </summary>
        ''' <param name="value">The string to write. If the value is null, only a line terminator is written.</param>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteLineAsync(value As String) As Tasks.Task
            m_writeData = True
            Return response.WriteLineAsync(value)
        End Function

        ' Exceptions:
        '   T:System.ArgumentNullException:
        '     buffer is null.
        '
        '   T:System.ArgumentException:
        '     The index plus count is greater than the buffer length.
        '
        '   T:System.ArgumentOutOfRangeException:
        '     index or count is negative.
        '
        '   T:System.ObjectDisposedException:
        '     The stream writer is disposed.
        '
        '   T:System.InvalidOperationException:
        '     The stream writer is currently in use by a previous write operation.

        ''' <summary>
        ''' Writes a subarray of characters followed by a line terminator asynchronously
        ''' to the stream.
        ''' </summary>
        ''' <param name="buffer">The character array to write data from.</param>
        ''' <param name="index">The character position in the buffer at which to start reading data.</param>
        ''' <param name="count">The maximum number of characters to write.</param>
        ''' <returns>A task that represents the asynchronous write operation.</returns>
        <ComVisible(False)>
        Public Function WriteLineAsync(buffer() As Char, index As Integer, count As Integer) As Tasks.Task
            m_writeData = True
            Return response.WriteLineAsync(buffer, index, count)
        End Function

        ''' <summary>
        ''' url重定向跳转操作
        ''' </summary>
        ''' <param name="rep"></param>
        ''' <param name="url"></param>
        ''' <returns></returns>
        Public Shared Operator <=(rep As HttpResponse, url As String) As Boolean
            Call rep.Redirect(url)
            Return True
        End Operator

        Public Shared Operator >=(rep As HttpResponse, url As String) As Boolean
            Throw New NotSupportedException
        End Operator

#Region "IDisposable Support"
        Private disposedValue As Boolean ' To detect redundant calls

        ' IDisposable
        Protected Overridable Sub Dispose(disposing As Boolean)
            If Not disposedValue Then
                If disposing Then
                    ' TODO: dispose managed state (managed objects).
                End If

                ' TODO: free unmanaged resources (unmanaged objects) and override Finalize() below.
                ' TODO: set large fields to null.
            End If
            disposedValue = True
        End Sub

        ' TODO: override Finalize() only if Dispose(disposing As Boolean) above has code to free unmanaged resources.
        'Protected Overrides Sub Finalize()
        '    ' Do not change this code.  Put cleanup code in Dispose(disposing As Boolean) above.
        '    Dispose(False)
        '    MyBase.Finalize()
        'End Sub

        ' This code added by Visual Basic to correctly implement the disposable pattern.
        Public Sub Dispose() Implements IDisposable.Dispose
            ' Do not change this code.  Put cleanup code in Dispose(disposing As Boolean) above.
            Dispose(True)
            ' TODO: uncomment the following line if Finalize() is overridden above.
            ' GC.SuppressFinalize(Me)
        End Sub
#End Region

    End Class
End Namespace
