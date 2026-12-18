Imports System.IO
Imports Microsoft.VisualBasic.ApplicationServices.Debugging

''' <summary>
''' Output-directory discovery and DebugAudit report persistence.
''' </summary>
Public Module Report

    Public Function ResolveOutputDirectory() As String
        Dim folder As New DirectoryInfo(AppContext.BaseDirectory)

        While folder IsNot Nothing
            If File.Exists(Path.Combine(folder.FullName, "test.vbproj")) Then
                Return Ensure(Path.Combine(folder.FullName, "output"))
            End If

            folder = folder.Parent
        End While

        Return Ensure(Path.Combine(AppContext.BaseDirectory, "output"))
    End Function

    Public Function Save(folder As String) As (text As String, json As String)
        Dim textPath As String = Path.Combine(folder, "audit_report.txt")
        Dim jsonPath As String = Path.Combine(folder, "audit_report.json")

        Call File.WriteAllText(textPath, DebugAudit.Dump(includeRecords:=True))
        Call File.WriteAllText(jsonPath, DebugAudit.ToJson(indent:=True))

        Return (textPath, jsonPath)
    End Function

    Public Sub Section(title As String)
        Console.WriteLine()
        Console.WriteLine($"=== {title} ===")
    End Sub

    Private Function Ensure(folder As String) As String
        If Not Directory.Exists(folder) Then
            Call Directory.CreateDirectory(folder)
        End If

        Return folder
    End Function
End Module
