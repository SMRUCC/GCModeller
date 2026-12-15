
''' <summary>
''' A collection of predicted kinetic parameter vectors used to build a data.frame result table.
''' </summary>
Public Class CataProPredictionSet

    ''' <summary>
    ''' Sample identifiers corresponding to each prediction row.
    ''' </summary>
    Public Property Ids As String()

    ''' <summary>
    ''' Substrate SMILES strings corresponding to each prediction row.
    ''' </summary>
    Public Property Smiles As String()

    ''' <summary>
    ''' Predicted log10 turnover number (kcat) values.
    ''' </summary>
    Public Property Kcat As Double()

    ''' <summary>
    ''' Predicted log10 Michaelis constant (Km) values.
    ''' </summary>
    Public Property Km As Double()

    ''' <summary>
    ''' Predicted log10 catalytic efficiency (kcat/Km) values.
    ''' </summary>
    Public Property Activity As Double()

End Class
