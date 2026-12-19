Imports System.IO
Imports System.Linq
Imports System.Text.RegularExpressions

Namespace IO

    ''' <summary>
    ''' A selected group of AlphaFold3 parameter files and whether they are zstd-compressed.
    ''' </summary>
    Public NotInheritable Class Af3WeightFileSet

        Public Property Files As String()
        Public Property IsCompressed As Boolean
        Public Property ModelName As String

        Private Shared ReadOnly Patterns As (Pattern As String, Compressed As Boolean)() = {
            ("^(?<model_name>.*)\.[0-9]+\.bin\.zst$", True),
            ("^(?<model_name>.*)\.bin\.zst\.[0-9]+$", True),
            ("^(?<model_name>.*)\.[0-9]+\.bin$", False),
            ("^(?<model_name>.*)\.bin\.[0-9]+$", False),
            ("^(?<model_name>.*)\.bin\.zst$", True),
            ("^(?<model_name>.*)\.bin$", False)
        }

        Public Sub New(files As String(), isCompressed As Boolean, Optional modelName As String = Nothing)
            Me.Files = files
            Me.IsCompressed = isCompressed
            Me.ModelName = modelName
        End Sub

        ''' <summary>
        ''' Resolves a weight path (file or directory) using the same naming rules as AF3 <c>params.select_model_files</c>.
        ''' </summary>
        Public Shared Function Resolve(path As String, Optional modelName As String = Nothing) As Af3WeightFileSet
            If String.IsNullOrWhiteSpace(path) Then
                Throw New ArgumentException("weight path is empty", NameOf(path))
            End If

            If System.IO.File.Exists(path) Then
                Dim f As New FileInfo(path)
                Dim compressed As Boolean = f.Name.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)
                Return New Af3WeightFileSet({f.FullName}, compressed, modelName)
            End If

            If Not Directory.Exists(path) Then
                Throw New FileNotFoundException($"AF3 weight file or model directory not found: '{path}'", path)
            End If

            Dim files As String() = Directory.GetFiles(path)
            For Each entry In Patterns
                Dim rx As New Regex(entry.Pattern, RegexOptions.CultureInvariant)
                Dim matches As New SortedDictionary(Of String, List(Of String))(StringComparer.Ordinal)

                For Each file As String In files
                    Dim m As Match = rx.Match(System.IO.Path.GetFileName(file))
                    If Not m.Success Then Continue For

                    Dim name As String = m.Groups("model_name").Value
                    Dim list As List(Of String) = Nothing
                    If Not matches.TryGetValue(name, list) Then
                        list = New List(Of String)()
                        matches(name) = list
                    End If
                    list.Add(file)
                Next

                If matches.Count = 0 Then Continue For

                Dim selectedName As String
                If Not String.IsNullOrEmpty(modelName) Then
                    If Not matches.ContainsKey(modelName) Then Continue For
                    selectedName = modelName
                Else
                    If matches.Count > 1 Then
                        Throw New InvalidOperationException($"multiple AF3 models matched in '{path}'")
                    End If
                    selectedName = matches.Keys.First()
                End If

                Dim selected As String() = matches(selectedName).OrderBy(Function(x) x, StringComparer.Ordinal).ToArray()
                Return New Af3WeightFileSet(selected, entry.Compressed, selectedName)
            Next

            Throw New FileNotFoundException($"No AF3 parameter files matched in '{path}'", path)
        End Function

        ''' <summary>
        ''' Opens the files as a single forward-only concatenated byte stream, then wraps it with zstd decompression when needed.
        ''' </summary>
        Public Function OpenRead() As Stream
            If Files Is Nothing OrElse Files.Length = 0 Then
                Throw New InvalidOperationException("weight file set is empty")
            End If

            Dim raw As Stream = If(Files.Length = 1,
                CType(New FileStream(Files(0), FileMode.Open, FileAccess.Read, FileShare.Read), Stream),
                New ConcatenatedFileStream(Files))

            If IsCompressed Then
                Return New Microsoft.VisualBasic.Data.IO.Zstd.ZstdInputStream(raw, leaveOpen:=False)
            End If

            Return raw
        End Function

        ''' <summary>
        ''' Sequential, forward-only view over multiple raw files (equivalent to AF3 <c>_MultiFileIO</c>).
        ''' </summary>
        Private NotInheritable Class ConcatenatedFileStream
            Inherits Stream

            Private ReadOnly m_files As String()
            Private m_handles As FileStream()
            Private m_handleIndex As Integer
            Private m_offset As Long
            Private m_position As Long

            Public Sub New(files As String())
                Me.m_files = files
                Me.m_handles = New FileStream(files.Length - 1) {}
            End Sub

            Private Sub EnsureOpen()
                If m_handles(0) IsNot Nothing Then Return
                For i As Integer = 0 To m_files.Length - 1
                    m_handles(i) = New FileStream(m_files(i), FileMode.Open, FileAccess.Read, FileShare.Read)
                Next
            End Sub

            Public Overrides ReadOnly Property CanRead As Boolean = True
            Public Overrides ReadOnly Property CanSeek As Boolean = False
            Public Overrides ReadOnly Property CanWrite As Boolean = False

            Public Overrides ReadOnly Property Length As Long
                Get
                    Throw New NotSupportedException()
                End Get
            End Property

            Public Overrides Property Position As Long
                Get
                    Return m_position
                End Get
                Set(value As Long)
                    Throw New NotSupportedException()
                End Set
            End Property

            Public Overrides Function Read(buffer As Byte(), offset As Integer, count As Integer) As Integer
                If count <= 0 Then Return 0
                EnsureOpen()

                Dim written As Integer = 0

                While written < count AndAlso m_handleIndex < m_handles.Length
                    Dim h As FileStream = m_handles(m_handleIndex)
                    Dim n As Integer = h.Read(buffer, offset + written, count - written)
                    If n > 0 Then
                        written += n
                        m_offset += n
                        m_position += n
                    Else
                        m_handleIndex += 1
                        m_offset = 0
                    End If
                End While

                Return written
            End Function

            Public Overrides Sub Flush()
            End Sub

            Public Overrides Function Seek(offset As Long, origin As SeekOrigin) As Long
                Throw New NotSupportedException()
            End Function

            Public Overrides Sub SetLength(value As Long)
                Throw New NotSupportedException()
            End Sub

            Public Overrides Sub Write(buffer As Byte(), offset As Integer, count As Integer)
                Throw New NotSupportedException()
            End Sub

            Protected Overrides Sub Dispose(disposing As Boolean)
                If disposing AndAlso m_handles IsNot Nothing Then
                    For Each h In m_handles
                        h?.Dispose()
                    Next
                    m_handles = Nothing
                End If
                MyBase.Dispose(disposing)
            End Sub

        End Class

    End Class

End Namespace
