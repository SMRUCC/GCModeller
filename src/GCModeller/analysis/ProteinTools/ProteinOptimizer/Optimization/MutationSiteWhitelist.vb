' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\MutationSiteWhitelist.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Assembly.Uniprot.XML

Namespace Optimization

    ''' <summary>
    ''' The set of positions permitted to mutate, represented as a zero-based Boolean mask.
    ''' </summary>
    ''' <remarks>
    ''' Priority: user mask takes precedence over the UniProt feature blacklist, which takes precedence over the default of allowing all positions.
    ''' For sequences longer than 1000 residues, only positions actually encoded by ProtT5, the union of [0,500) and [L-500,L), remain open for mutation.
    ''' </remarks>
    Public Class MutationSiteWhitelist

        ''' <summary>
        ''' The normalized UniProt feature types whose positions are excluded from mutation.
        ''' </summary>
        Private Shared ReadOnly ProtectedFeatures As String() = {
            "active site",
            "binding site",
            "disulfide bond",
            "glycosylation site",
            "metal ion-binding site",
            "short sequence motif"
        }

        ''' <summary>
        ''' The zero-based Boolean mask where True indicates that mutation is allowed.
        ''' </summary>
        Private ReadOnly _allowed As Boolean()

        ''' <summary>
        ''' Gets the number of positions covered by the whitelist mask.
        ''' </summary>
        Public ReadOnly Property Length As Integer
            Get
                Return If(_allowed Is Nothing, 0, _allowed.Length)
            End Get
        End Property

        ''' <summary>
        ''' Initializes a whitelist directly from an existing mask.
        ''' </summary>
        ''' <param name="allowed">The zero-based Boolean mask where <c>True</c> allows mutation.</param>
        Private Sub New(allowed As Boolean())
            _allowed = allowed
        End Sub

        ''' <summary>
        ''' Creates a whitelist that allows every position of a sequence of the given length.
        ''' </summary>
        ''' <param name="length">Length of the protein sequence.</param>
        ''' <returns>A whitelist with all positions allowed.</returns>
        ''' <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="length"/> is not positive.</exception>
        Public Shared Function All(length As Integer) As MutationSiteWhitelist
            If length <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(length))

            Dim allowed(length - 1) As Boolean

            For i As Integer = 0 To allowed.Length - 1
                allowed(i) = True
            Next

            Return New MutationSiteWhitelist(allowed)
        End Function

        ''' <summary>
        ''' Creates a whitelist by cloning a user-supplied Boolean mask.
        ''' </summary>
        ''' <param name="mask">The zero-based Boolean mask where <c>True</c> allows mutation.</param>
        ''' <returns>A whitelist containing a copy of <paramref name="mask"/>.</returns>
        ''' <exception cref="ArgumentNullException">Thrown when <paramref name="mask"/> is Nothing.</exception>
        Public Shared Function FromMask(mask As Boolean()) As MutationSiteWhitelist
            If mask Is Nothing Then Throw New ArgumentNullException(NameOf(mask))

            Return New MutationSiteWhitelist(DirectCast(mask.Clone, Boolean()))
        End Function

        ''' <summary>
        ''' Builds a mutation site whitelist for a protein sequence, applying optional UniProt feature annotations and a user mask.
        ''' </summary>
        ''' <param name="length">Length of the protein sequence.</param>
        ''' <param name="uniprotXml">Optional UniProt XML file used to exclude annotated functional sites such as active, binding, disulfide, and glycosylation sites.</param>
        ''' <param name="userMask">Optional user mask aligned with the sequence; <c>True</c> indicates that mutation is allowed.</param>
        ''' <returns>The constructed mutation site whitelist.</returns>
        ''' <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="length"/> is not positive.</exception>
        ''' <exception cref="ArgumentException">Thrown when <paramref name="userMask"/> length does not match <paramref name="length"/>.</exception>
        Public Shared Function Build(length As Integer, Optional uniprotXml As String = Nothing,
                                     Optional userMask As Boolean() = Nothing) As MutationSiteWhitelist
            If length <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(length))

            Dim allowed(length - 1) As Boolean

            For i As Integer = 0 To allowed.Length - 1
                allowed(i) = True
            Next

            If Not String.IsNullOrWhiteSpace(uniprotXml) Then
                Call applyUniProt(allowed, uniprotXml)
            End If

            If userMask IsNot Nothing Then
                If userMask.Length <> length Then
                    Throw New ArgumentException($"用户掩码长度 {userMask.Length} 与序列长度 {length} 不一致", NameOf(userMask))
                End If

                Call Array.Copy(userMask, allowed, length)
            End If

            If length > 1000 Then
                For i As Integer = 500 To length - 501
                    allowed(i) = False
                Next
            End If

            Return New MutationSiteWhitelist(allowed)
        End Function

        ''' <summary>
        ''' Determines whether mutation is allowed at the specified zero-based position.
        ''' </summary>
        ''' <param name="index">Zero-based residue position.</param>
        ''' <returns><c>True</c> when <paramref name="index"/> is in range and allowed; otherwise <c>False</c>.</returns>
        Public Function IsAllowed(index As Integer) As Boolean
            If index < 0 OrElse index >= Length Then Return False

            Return _allowed(index)
        End Function

        ''' <summary>
        ''' Returns all positions where mutation is allowed.
        ''' </summary>
        ''' <returns>An array of zero-based allowed positions in ascending order.</returns>
        Public Function AllowedPositions() As Integer()
            Dim result As New List(Of Integer)

            For i As Integer = 0 To Length - 1
                If _allowed(i) Then result.Add(i)
            Next

            Return result.ToArray()
        End Function

        ''' <summary>
        ''' Disables mutation at positions covered by protected UniProt features loaded from an XML file.
        ''' </summary>
        ''' <param name="allowed">The mutable-position mask to update in place.</param>
        ''' <param name="path">Path to the UniProt XML file containing protein feature annotations.</param>
        Private Shared Sub applyUniProt(allowed As Boolean(), path As String)
            Dim document As UniProtXML = UniProtXML.Load(path)

            If document Is Nothing OrElse document.entries Is Nothing Then Return

            For Each protein As entry In document.entries
                If protein.features Is Nothing Then Continue For

                For Each feature As feature In protein.features
                    Dim kind As String = normalize(feature.type)

                    If Array.IndexOf(ProtectedFeatures, kind) < 0 Then Continue For
                    If feature.location Is Nothing Then Continue For

                    Dim begin As Integer = 0
                    Dim [end] As Integer = 0

                    If feature.location.position IsNot Nothing Then
                        begin = feature.location.position.position
                        [end] = begin
                    ElseIf feature.location.begin IsNot Nothing Then
                        begin = feature.location.begin.position

                        If feature.location.end IsNot Nothing Then
                            [end] = feature.location.end.position
                        Else
                            [end] = begin
                        End If
                    End If

                    If begin <= 0 Then Continue For

                    For i As Integer = begin - 1 To [end] - 1
                        If i >= 0 AndAlso i < allowed.Length Then
                            allowed(i) = False
                        End If
                    Next
                Next
            Next
        End Sub

        ''' <summary>
        ''' Normalizes a UniProt feature type string for comparison against <see cref="ProtectedFeatures"/>.
        ''' </summary>
        ''' <param name="type">The raw UniProt feature type.</param>
        ''' <returns>The normalized lowercase feature type, or an empty string when <paramref name="type"/> is Nothing.</returns>
        Private Shared Function normalize(type As String) As String
            If type Is Nothing Then Return ""

            Return type.Replace("_"c, " "c).Trim().ToLowerInvariant()
        End Function

    End Class

End Namespace
