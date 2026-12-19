Imports System.IO

Namespace Parameters

    ''' <summary>
    ''' Parameter resolver over decoded AF3 weights. It maps module-path + leaf-name pairs onto the
    ''' Haiku scope strings stored in the parameter record stream, including layer-stack concatenated scopes.
    ''' </summary>
    Public NotInheritable Class Af3Weights

        Public ReadOnly Property Store As Af3ParamStore
        Private ReadOnly m_scopeCache As New Dictionary(Of String, String)(StringComparer.Ordinal)
        Private ReadOnly m_missingCache As New HashSet(Of String)(StringComparer.Ordinal)

        Public Sub New(store As Af3ParamStore)
            If store Is Nothing Then Throw New ArgumentNullException(NameOf(store))
            Me.Store = store
            Me.Store.ValidateCoreSchema()
        End Sub

        Private Shared Function KeyOf(basePath As String, leaf As String, paramName As String) As String
            Return basePath & "|" & leaf & "|" & paramName
        End Function

        Private Function ResolveScope(basePath As String, leaf As String, paramName As String) As String
            Dim key As String = KeyOf(basePath, leaf, paramName)
            Dim cached As String = Nothing
            If m_scopeCache.TryGetValue(key, cached) Then Return cached
            If m_missingCache.Contains(key) Then Return Nothing

            Dim exact As String = basePath & "/" & leaf
            If Store.Contains(exact, paramName) Then
                m_scopeCache(key) = exact
                Return exact
            End If

            Dim matches As New List(Of String)()
            Dim prefix As String = basePath & "/"
            For Each p As Af3Param In Store.EnumerateAll()
                If Not String.Equals(p.Name, paramName, StringComparison.Ordinal) Then Continue For
                If Not p.Scope.StartsWith(prefix, StringComparison.Ordinal) Then Continue For
                If p.Scope.EndsWith("/" & leaf, StringComparison.Ordinal) OrElse
                   p.Scope.EndsWith(leaf, StringComparison.Ordinal) Then
                    If Not matches.Contains(p.Scope) Then Call matches.Add(p.Scope)
                End If
            Next

            If matches.Count = 1 Then
                m_scopeCache(key) = matches(0)
                Return matches(0)
            End If

            If matches.Count = 0 Then
                Call m_missingCache.Add(key)
                Return Nothing
            End If

            Throw New InvalidOperationException(
                $"ambiguous AF3 parameter lookup: base='{basePath}', leaf='{leaf}', name='{paramName}' matches {matches.Count} scopes: {String.Join(", ", matches)}")
        End Function

        Public Function TryGetSingle(basePath As String, leaf As String, paramName As String,
                                     Optional l0 As Integer = -1, Optional l1 As Integer = -1) As Single()
            Dim scope As String = ResolveScope(basePath, leaf, paramName)
            If scope Is Nothing Then Return Nothing
            Dim p As Af3Param = Store.GetParamOrNothing(scope, paramName)
            If p Is Nothing Then Return Nothing
            Return Slice(p, l0, l1)
        End Function

        Public Function GetSingle(basePath As String, leaf As String, paramName As String,
                                  Optional l0 As Integer = -1, Optional l1 As Integer = -1) As Single()
            Dim data As Single() = TryGetSingle(basePath, leaf, paramName, l0, l1)
            If data Is Nothing Then
                Throw New KeyNotFoundException($"AF3 parameter not found: base='{basePath}', leaf='{leaf}', name='{paramName}', layers=({l0},{l1})")
            End If
            Return data
        End Function

        Public Function GetShape(basePath As String, leaf As String, paramName As String,
                                 Optional l0 As Integer = -1, Optional l1 As Integer = -1) As Integer()
            Dim p As Af3Param = GetParam(basePath, leaf, paramName)
            Return SliceShape(p.Shape, l0, l1)
        End Function

        Public Function TryGetShape(basePath As String, leaf As String, paramName As String,
                                    Optional l0 As Integer = -1, Optional l1 As Integer = -1) As Integer()
            Dim scope As String = ResolveScope(basePath, leaf, paramName)
            If scope Is Nothing Then Return Nothing
            Dim p As Af3Param = Store.GetParamOrNothing(scope, paramName)
            If p Is Nothing Then Return Nothing
            Return SliceShape(p.Shape, l0, l1)
        End Function

        Public Function GetParam(basePath As String, leaf As String, paramName As String) As Af3Param
            Dim scope As String = ResolveScope(basePath, leaf, paramName)
            If scope Is Nothing Then
                Throw New KeyNotFoundException($"AF3 parameter not found: base='{basePath}', leaf='{leaf}', name='{paramName}'")
            End If
            Return Store.GetParam(scope, paramName)
        End Function

        Private Shared Function Slice(p As Af3Param, l0 As Integer, l1 As Integer) As Single()
            If p.Data Is Nothing Then
                Throw New InvalidOperationException($"AF3 parameter {p.QualifiedName} is not floating point")
            End If
            If l0 < 0 Then Return p.Data
            If l1 < 0 Then Return p.SliceSingle(l0)
            Return p.SliceSingle(l0, l1)
        End Function

        Private Shared Function SliceShape(shape As Integer(), l0 As Integer, l1 As Integer) As Integer()
            Dim skip As Integer = 0
            If l0 >= 0 Then skip += 1
            If l1 >= 0 Then skip += 1
            If skip = 0 Then Return shape
            Dim result(shape.Length - skip - 1) As Integer
            Array.Copy(shape, skip, result, 0, result.Length)
            Return result
        End Function

    End Class

End Namespace
