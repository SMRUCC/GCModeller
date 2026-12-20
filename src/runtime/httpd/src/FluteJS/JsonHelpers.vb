Imports System.Text.Json

''' <summary>
''' Converts JSON text to the plain CLR values (Dictionary/List/scalar) used by the
''' existing JsonResponse serializer and by POST parameter binding.
''' </summary>
Public Module JsonHelpers

    Public Function ParseAny(json As String) As Object
        Using document = JsonDocument.Parse(If(json, "null"))
            Return toClr(document.RootElement)
        End Using
    End Function

    Public Function ParseObject(json As String) As Dictionary(Of String, Object)
        Using document = JsonDocument.Parse(If(json, "{}"))
            If document.RootElement.ValueKind <> JsonValueKind.Object Then
                Throw New FormatException("request body must be a JSON object")
            End If
            Return DirectCast(toClr(document.RootElement), Dictionary(Of String, Object))
        End Using
    End Function

    Private Function toClr(element As JsonElement) As Object
        Select Case element.ValueKind
            Case JsonValueKind.Object
                Dim map As New Dictionary(Of String, Object)(StringComparer.Ordinal)
                For Each propertyItem In element.EnumerateObject()
                    map(propertyItem.Name) = toClr(propertyItem.Value)
                Next
                Return map
            Case JsonValueKind.Array
                Dim list As New List(Of Object)
                For Each item In element.EnumerateArray()
                    list.Add(toClr(item))
                Next
                Return list
            Case JsonValueKind.String
                Return element.GetString()
            Case JsonValueKind.Number
                Dim integerValue As Long
                If element.TryGetInt64(integerValue) Then Return integerValue
                Return element.GetDouble()
            Case JsonValueKind.True
                Return True
            Case JsonValueKind.False
                Return False
            Case Else
                Return Nothing
        End Select
    End Function

End Module
