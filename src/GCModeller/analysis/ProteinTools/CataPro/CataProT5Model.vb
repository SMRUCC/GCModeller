
Imports SMRUCC.genomics.Analysis.CataPro.Features

''' <summary>
''' 已加载的 ProtT5 / MolT5 编码器句柄。
''' </summary>
Public Class CataProT5Model

    Public Property ProtDirectory As String
    Public Property Molt5Directory As String

    Public Property Prot As ProtT5EncoderProvider
    Public Property Molt As MolT5EncoderProvider

    Public ReadOnly Property Dimension As Integer
        Get
            Return 1959
        End Get
    End Property

    Sub New(protT5 As String, molT5 As String)
        ProtDirectory = protT5
        Molt5Directory = molT5
        Prot = New ProtT5EncoderProvider(ProtDirectory)
        Molt = New MolT5EncoderProvider(Molt5Directory)
    End Sub

End Class