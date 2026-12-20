Imports System.IO
Imports System.Reflection
Imports Microsoft.VisualBasic.ApplicationServices.VM.JavaScript

Namespace Runtime

    ''' <summary>
    ''' Script-side globals installed before config.js runs. The public objects call
    ''' through to <c>__host</c>; route metadata and module functions stay on the CLR side.
    ''' </summary>
    Public Module Prelude

        Private Const PreludeResourceName As String = "FluteJS.Runtime.Prelude.js"

        Private ReadOnly source As String = loadSource()

        Private Function loadSource() As String
            Dim asm As Assembly = Assembly.GetExecutingAssembly()
            Dim resource = asm.GetManifestResourceStream(PreludeResourceName)
            If resource Is Nothing Then
                Throw New InvalidOperationException(
                    $"embedded resource '{PreludeResourceName}' was not found in assembly '{asm.GetName().Name}'")
            End If
            Using resource
                Using reader As New StreamReader(resource)
                    Return reader.ReadToEnd()
                End Using
            End Using
        End Function

        Public ReadOnly Program As Program = Parser.Parse(source)

    End Module

End Namespace
