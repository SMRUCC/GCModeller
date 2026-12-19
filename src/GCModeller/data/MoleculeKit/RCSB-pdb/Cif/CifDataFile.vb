Imports System.IO
Imports System.Text

Namespace Cif

    ''' <summary>
    ''' One <c>data_</c> block of a CIF/mmCIF document: mapping from tag name to its value array.
    ''' Loop columns are stored as arrays of equal length; single tags have length one.
    ''' </summary>
    Public NotInheritable Class CifDataBlock

        Public Property Name As String
        Public Property Fields As Dictionary(Of String, String())

        Public Sub New(name As String)
            Me.Name = name
            Me.Fields = New Dictionary(Of String, String())(StringComparer.OrdinalIgnoreCase)
        End Sub

        Public Function ContainsTag(tag As String) As Boolean
            Return Not String.IsNullOrEmpty(tag) AndAlso Fields.ContainsKey(tag)
        End Function

        Public Function TryGetValues(tag As String, ByRef values As String()) As Boolean
            If String.IsNullOrEmpty(tag) Then
                values = Nothing
                Return False
            End If
            Return Fields.TryGetValue(tag, values)
        End Function

        Public Function GetValues(tag As String) As String()
            Dim values As String() = Nothing
            If Not TryGetValues(tag, values) Then
                Throw New KeyNotFoundException($"CIF tag '{tag}' was not found in data block '{Name}'")
            End If
            Return values
        End Function

        Public Function GetValue(tag As String, Optional defaultValue As String = Nothing) As String
            Dim values As String() = Nothing
            If TryGetValues(tag, values) AndAlso values IsNot Nothing AndAlso values.Length > 0 Then
                Return values(0)
            End If
            Return defaultValue
        End Function

        Public ReadOnly Property Tags As IEnumerable(Of String)
            Get
                Return Fields.Keys
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Parsed CIF/mmCIF document (one or more <c>data_</c> blocks), following the mmCIF lexical
    ''' rules needed by the Chemical Component Dictionary: comments, quoted values, semicolon
    ''' text fields and <c>loop_</c> tables.
    ''' </summary>
    Public NotInheritable Class CifDataFile

        Public Property Blocks As Dictionary(Of String, CifDataBlock)

        Public Sub New()
            Me.Blocks = New Dictionary(Of String, CifDataBlock)(StringComparer.OrdinalIgnoreCase)
        End Sub

        Public Shared Function Parse(text As String) As CifDataFile
            If text Is Nothing Then Throw New ArgumentNullException(NameOf(text))
            Return New CifParser(text).Parse()
        End Function

        Public Shared Function Load(path As String) As CifDataFile
            If String.IsNullOrEmpty(path) Then Throw New ArgumentNullException(NameOf(path))
            If Not File.Exists(path) Then
                Throw New FileNotFoundException($"CIF file not found: '{path}'", path)
            End If
            Return Parse(File.ReadAllText(path))
        End Function

        Public Function TryGetBlock(name As String, ByRef block As CifDataBlock) As Boolean
            If String.IsNullOrEmpty(name) Then
                block = Nothing
                Return False
            End If
            If name.StartsWith("data_", StringComparison.OrdinalIgnoreCase) Then
                name = name.Substring(5)
            End If
            Return Blocks.TryGetValue(name, block)
        End Function

        Public Function GetBlock(name As String) As CifDataBlock
            Dim block As CifDataBlock = Nothing
            If Not TryGetBlock(name, block) Then
                Throw New KeyNotFoundException($"CIF data block '{name}' was not found")
            End If
            Return block
        End Function

    End Class

    Friend Enum CifTokenKind
        Value = 0
        Tag = 1
        LoopHeader = 2
        DataBlock = 3
        SaveFrame = 4
        StopMarker = 5
        GlobalBlock = 6
    End Enum

    Friend Structure CifToken
        Public Text As String
        Public Kind As CifTokenKind
        Public Line As Integer
        Public Quoted As Boolean
    End Structure

    ''' <summary>Streaming lexical reader for the CIF/mmCIF grammar used by CCD files.</summary>
    Friend NotInheritable Class CifTokenReader

        Private ReadOnly m_text As String
        Private m_pos As Integer
        Private m_line As Integer = 1
        Private m_lineStart As Boolean = True

        Public Sub New(text As String)
            Me.m_text = text
        End Sub

        Public Function NextToken(ByRef token As CifToken) As Boolean
            SkipWhitespaceAndComments()
            If m_pos >= m_text.Length Then Return False

            Dim startLine As Integer = m_line
            Dim atLineStart As Boolean = m_lineStart
            Dim ch As Char = m_text.Chars(m_pos)

            Dim textValue As String
            Dim quoted As Boolean = False

            If ch = ";"c AndAlso atLineStart Then
                textValue = ReadSemicolonTextField()
                quoted = True
            ElseIf ch = "'"c OrElse ch = """"c Then
                textValue = ReadQuotedString(ch)
                quoted = True
            Else
                textValue = ReadUnquotedToken()
            End If

            token = New CifToken With {
                .Text = textValue,
                .Quoted = quoted,
                .Line = startLine,
                .Kind = ClassifyToken(textValue, quoted)
            }
            Return True
        End Function

        Private Sub SkipWhitespaceAndComments()
            While m_pos < m_text.Length
                Dim ch As Char = m_text.Chars(m_pos)
                If IsWhitespace(ch) Then
                    Advance()
                    Continue While
                End If
                If ch = "#"c Then
                    While m_pos < m_text.Length
                        Dim c As Char = m_text.Chars(m_pos)
                        If c = ControlChars.Lf OrElse c = ControlChars.Cr Then Exit While
                        Advance()
                    End While
                    Continue While
                End If
                Exit While
            End While
        End Sub

        Private Function ReadUnquotedToken() As String
            Dim start As Integer = m_pos
            While m_pos < m_text.Length
                Dim ch As Char = m_text.Chars(m_pos)
                If IsWhitespace(ch) Then Exit While
                Advance()
            End While
            Return m_text.Substring(start, m_pos - start)
        End Function

        Private Function ReadQuotedString(quote As Char) As String
            Dim startLine As Integer = m_line
            Advance() ' opening quote
            Dim sb As New StringBuilder()

            While m_pos < m_text.Length
                Dim ch As Char = m_text.Chars(m_pos)
                If ch = quote Then
                    Dim nextIdx As Integer = m_pos + 1
                    Dim atDelimiter As Boolean = nextIdx >= m_text.Length OrElse IsWhitespace(m_text.Chars(nextIdx))
                    If atDelimiter Then
                        Advance() ' closing quote
                        Return sb.ToString()
                    End If
                End If
                Call sb.Append(ch)
                Advance()
            End While

            Throw New InvalidDataException($"unterminated quoted CIF value starting at line {startLine}")
        End Function

        Private Function ReadSemicolonTextField() As String
            Dim startLine As Integer = m_line
            Advance() ' opening semicolon at column 1
            Dim sb As New StringBuilder()

            ' Rest of the opening line is the first line of the text field.
            While m_pos < m_text.Length
                Dim ch As Char = m_text.Chars(m_pos)
                If ch = ControlChars.Lf OrElse ch = ControlChars.Cr Then Exit While
                Call sb.Append(ch)
                Advance()
            End While

            While m_pos < m_text.Length
                ConsumeNewline()
                If m_pos >= m_text.Length Then Exit While

                If m_text.Chars(m_pos) = ";"c AndAlso m_lineStart Then
                    ' Closing delimiter at column 1; ignore any trailing characters on its line.
                    Advance()
                    While m_pos < m_text.Length
                        Dim ch As Char = m_text.Chars(m_pos)
                        If ch = ControlChars.Lf OrElse ch = ControlChars.Cr Then Exit While
                        Advance()
                    End While
                    Return sb.ToString()
                End If

                Call sb.Append(ControlChars.Lf)
                While m_pos < m_text.Length
                    Dim ch As Char = m_text.Chars(m_pos)
                    If ch = ControlChars.Lf OrElse ch = ControlChars.Cr Then Exit While
                    Call sb.Append(ch)
                    Advance()
                End While
            End While

            Throw New InvalidDataException($"unterminated semicolon CIF text field starting at line {startLine}")
        End Function

        Private Sub ConsumeNewline()
            If m_pos < m_text.Length AndAlso m_text.Chars(m_pos) = ControlChars.Cr Then
                Advance()
                If m_pos < m_text.Length AndAlso m_text.Chars(m_pos) = ControlChars.Lf Then
                    Advance()
                End If
            ElseIf m_pos < m_text.Length AndAlso m_text.Chars(m_pos) = ControlChars.Lf Then
                Advance()
            End If
        End Sub

        Private Sub Advance()
            Dim ch As Char = m_text.Chars(m_pos)
            m_pos += 1
            If ch = ControlChars.Lf Then
                m_line += 1
                m_lineStart = True
            ElseIf ch = ControlChars.Cr Then
                ' CRLF: line counter increments on LF; lone CR also starts a new line.
                m_lineStart = True
            Else
                m_lineStart = False
            End If
        End Sub

        Private Shared Function IsWhitespace(ch As Char) As Boolean
            Return ch = " "c OrElse ch = ControlChars.Tab OrElse ch = ControlChars.Lf OrElse ch = ControlChars.Cr
        End Function

        Private Shared Function ClassifyToken(text As String, quoted As Boolean) As CifTokenKind
            If quoted Then Return CifTokenKind.Value
            Dim lower As String = text.ToLowerInvariant()
            If lower.StartsWith("data_") Then Return CifTokenKind.DataBlock
            If lower = "loop_" Then Return CifTokenKind.LoopHeader
            If lower.StartsWith("save_") Then Return CifTokenKind.SaveFrame
            If lower = "stop_" Then Return CifTokenKind.StopMarker
            If lower = "global_" Then Return CifTokenKind.GlobalBlock
            If text.StartsWith("_") Then Return CifTokenKind.Tag
            Return CifTokenKind.Value
        End Function

    End Class

    Friend NotInheritable Class CifParser

        Private ReadOnly m_reader As CifTokenReader
        Private m_hasPushed As Boolean
        Private m_pushed As CifToken

        Public Sub New(text As String)
            m_reader = New CifTokenReader(text)
        End Sub

        Public Function Parse() As CifDataFile
            Dim file As New CifDataFile()
            Dim block As CifDataBlock = Nothing
            Dim token As New CifToken()

            While NextToken(token)
                Select Case token.Kind
                    Case CifTokenKind.DataBlock
                        Dim name As String = token.Text.Substring(5).Trim()
                        If name.Length = 0 Then
                            Throw New InvalidDataException($"empty data_ block name at line {token.Line}")
                        End If
                        block = New CifDataBlock(name)
                        file.Blocks(name) = block
                    Case CifTokenKind.LoopHeader
                        If block Is Nothing Then
                            Throw New InvalidDataException($"loop_ encountered before any data_ block at line {token.Line}")
                        End If
                        ParseLoop(block, token.Line)
                    Case CifTokenKind.Tag
                        If block Is Nothing Then
                            Throw New InvalidDataException($"tag '{token.Text}' encountered before any data_ block at line {token.Line}")
                        End If
                        Dim valueToken As New CifToken
                        If Not NextToken(valueToken) Then
                            Throw New InvalidDataException($"missing value for CIF tag '{token.Text}' at line {token.Line}")
                        End If
                        If valueToken.Kind <> CifTokenKind.Value Then
                            Throw New InvalidDataException(
                                $"invalid value for CIF tag '{token.Text}' at line {token.Line}: got '{valueToken.Text}'")
                        End If
                        block.Fields(token.Text) = {valueToken.Text}
                    Case CifTokenKind.SaveFrame, CifTokenKind.StopMarker, CifTokenKind.GlobalBlock
                        ' Save frames / stop_ are not needed by CCD extraction.
                    Case Else
                        ' Ignore stray value tokens outside loops/tags.
                End Select
            End While

            Return file
        End Function

        Private Sub ParseLoop(block As CifDataBlock, loopLine As Integer)
            Dim tags As New List(Of String)()
            Dim token As New CifToken()

            While True
                If Not NextToken(token) Then Exit While
                If token.Kind = CifTokenKind.Tag Then
                    Call tags.Add(token.Text)
                Else
                    PushBack(token)
                    Exit While
                End If
            End While

            If tags.Count = 0 Then
                Throw New InvalidDataException($"loop_ without column tags at line {loopLine}")
            End If

            Dim columns(tags.Count - 1) As List(Of String)
            For i As Integer = 0 To columns.Length - 1
                columns(i) = New List(Of String)()
            Next

            Dim col As Integer = 0
            While NextToken(token)
                If token.Kind <> CifTokenKind.Value Then
                    If col <> 0 Then
                        Throw New InvalidDataException(
                            $"incomplete loop row near line {token.Line}: expected {tags.Count} columns, got {col}")
                    End If
                    PushBack(token)
                    Exit While
                End If

                Call columns(col).Add(token.Text)
                col = (col + 1) Mod tags.Count
            End While

            If col <> 0 Then
                Throw New InvalidDataException($"incomplete loop row in block '{block.Name}': expected {tags.Count} columns, got {col}")
            End If

            For i As Integer = 0 To tags.Count - 1
                block.Fields(tags(i)) = columns(i).ToArray()
            Next
        End Sub

        Private Function NextToken(ByRef token As CifToken) As Boolean
            If m_hasPushed Then
                token = m_pushed
                m_hasPushed = False
                Return True
            End If
            Return m_reader.NextToken(token)
        End Function

        Private Sub PushBack(token As CifToken)
            m_pushed = token
            m_hasPushed = True
        End Sub

    End Class

End Namespace
