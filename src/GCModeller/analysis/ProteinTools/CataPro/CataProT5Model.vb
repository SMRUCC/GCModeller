
Imports SMRUCC.genomics.Analysis.CataPro.Features

''' <summary>
''' A handle to the loaded ProtT5 and MolT5 encoders used to extract CataPro features.
''' </summary>
Public Class CataProT5Model

    ''' <summary>
    ''' Directory containing the ProtT5 encoder model files.
    ''' </summary>
    Public Property ProtDirectory As String

    ''' <summary>
    ''' Directory containing the MolT5 encoder model files.
    ''' </summary>
    Public Property Molt5Directory As String

    ''' <summary>
    ''' The loaded ProtT5 protein sequence encoder provider.
    ''' </summary>
    Public Property Prot As ProtT5EncoderProvider

    ''' <summary>
    ''' The loaded MolT5 molecule encoder provider.
    ''' </summary>
    Public Property Molt As MolT5EncoderProvider

    ''' <summary>
    ''' Gets the fixed feature dimension (1959) produced by the CataPro feature builder.
    ''' </summary>
    Public ReadOnly Property Dimension As Integer
        Get
            Return 1959
        End Get
    End Property

    ''' <summary>
    ''' Initializes a new T5 encoder handle by loading the ProtT5 and MolT5 models from the specified directories.
    ''' </summary>
    ''' <param name="protT5">Directory containing the ProtT5 encoder model files.</param>
    ''' <param name="molT5">Directory containing the MolT5 encoder model files.</param>
    Sub New(protT5 As String, molT5 As String)
        ProtDirectory = protT5
        Molt5Directory = molT5
        Prot = New ProtT5EncoderProvider(ProtDirectory)
        Molt = New MolT5EncoderProvider(Molt5Directory)
    End Sub

End Class
