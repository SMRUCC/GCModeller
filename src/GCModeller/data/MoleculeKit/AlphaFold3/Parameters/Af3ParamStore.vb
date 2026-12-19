Imports System.IO
Imports System.Linq
Imports System.Text

Namespace Parameters

    ''' <summary>
    ''' Store of decoded AF3 model parameters keyed by Haiku scope and parameter name.
    ''' </summary>
    Public NotInheritable Class Af3ParamStore

        Private ReadOnly m_scopes As New Dictionary(Of String, Dictionary(Of String, Af3Param))(StringComparer.Ordinal)

        Public Property ModelName As String

        ''' <summary>
        ''' Model identifier recorded in <c>__meta__:__identifier__</c>, or empty when unavailable.
        ''' </summary>
        Public ReadOnly Property ModelIdentifier As String
            Get
                Dim p As Af3Param = GetParamOrNothing("__meta__", "__identifier__")
                If p Is Nothing OrElse p.RawBytes Is Nothing Then Return ""
                Return Encoding.ASCII.GetString(p.RawBytes).TrimEnd(ChrW(0))
            End Get
        End Property

        Public ReadOnly Property ModelIdentifierBytes As Byte()
            Get
                Dim p As Af3Param = GetParamOrNothing("__meta__", "__identifier__")
                Return If(p?.RawBytes, Array.Empty(Of Byte)())
            End Get
        End Property

        Public ReadOnly Property RecordCount As Integer
            Get
                Dim n As Integer = 0
                For Each bucket In m_scopes.Values
                    n += bucket.Count
                Next
                Return n
            End Get
        End Property

        Public ReadOnly Property ScopeCount As Integer
            Get
                Return m_scopes.Count
            End Get
        End Property

        Public Sub Add(param As Af3Param)
            If param Is Nothing Then Throw New ArgumentNullException(NameOf(param))

            Dim bucket As Dictionary(Of String, Af3Param) = Nothing
            If Not m_scopes.TryGetValue(param.Scope, bucket) Then
                bucket = New Dictionary(Of String, Af3Param)(StringComparer.Ordinal)
                m_scopes(param.Scope) = bucket
            End If
            bucket(param.Name) = param
        End Sub

        Public Function Contains(scope As String, name As String) As Boolean
            Dim bucket As Dictionary(Of String, Af3Param) = Nothing
            Return m_scopes.TryGetValue(scope, bucket) AndAlso bucket.ContainsKey(name)
        End Function

        Public Function GetParamOrNothing(scope As String, name As String) As Af3Param
            Dim bucket As Dictionary(Of String, Af3Param) = Nothing
            If Not m_scopes.TryGetValue(scope, bucket) Then Return Nothing
            Dim param As Af3Param = Nothing
            If Not bucket.TryGetValue(name, param) Then Return Nothing
            Return param
        End Function

        ''' <summary>
        ''' Gets a parameter or throws a descriptive error listing the qualified name.
        ''' </summary>
        Public Function GetParam(scope As String, name As String) As Af3Param
            Dim p As Af3Param = GetParamOrNothing(scope, name)
            If p Is Nothing Then
                Throw New KeyNotFoundException($"AF3 parameter not found: {scope}:{name}")
            End If
            Return p
        End Function

        ''' <summary>
        ''' Returns floating point weight data, optionally slicing stacked leading layers.
        ''' </summary>
        Public Function GetSingle(scope As String, name As String, ParamArray leading As Integer()) As Single()
            Dim p As Af3Param = GetParam(scope, name)
            If leading.Length = 0 Then
                If p.Data Is Nothing Then
                    Throw New InvalidOperationException($"parameter {p.QualifiedName} is not floating point")
                End If
                Return p.Data
            End If
            Return p.SliceSingle(leading)
        End Function

        Public Function GetShape(scope As String, name As String) As Integer()
            Return GetParam(scope, name).Shape
        End Function

        ''' <summary>
        ''' Enumerates all parameters in loaded order grouped by scope.
        ''' </summary>
        Public Function EnumerateAll() As IEnumerable(Of Af3Param)
            Return m_scopes.Values.SelectMany(Function(bucket) bucket.Values)
        End Function

        ''' <summary>
        ''' Validates a few well-known structural invariants used by the AF3 inference code.
        ''' </summary>
        Public Sub ValidateCoreSchema()
            If Not Contains("__meta__", "__identifier__") Then
                Throw New InvalidDataException("AF3 parameter store is missing __meta__:__identifier__")
            End If

            Dim identifier As Af3Param = GetParam("__meta__", "__identifier__")
            If identifier.RawBytes Is Nothing OrElse identifier.RawBytes.Length = 0 Then
                Throw New InvalidDataException("AF3 model identifier is empty")
            End If
            If identifier.RawBytes.Length <> 64 Then
                Throw New InvalidDataException($"unexpected AF3 model identifier length: {identifier.RawBytes.Length} (expected 64)")
            End If
        End Sub

    End Class

End Namespace
