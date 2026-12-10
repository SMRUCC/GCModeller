' /********************************************************************************/
'  SMRUCC.genomics.Analysis.ProteinTools.ProteinOptimizer
'  Optimization\MutationSiteWhitelist.vb
' /********************************************************************************/

Imports SMRUCC.genomics.Assembly.Uniprot.XML

Namespace Optimization

    ''' <summary>
    ''' 允许发生突变的位点集合（0-based 掩码）。
    ''' </summary>
    ''' <remarks>
    ''' 优先级：用户掩码 &gt; UniProt feature 黑名单 &gt; 默认全开放；
    ''' 序列长度 &gt; 1000 时，只开放 ProtT5 实际编码的 <c>[0,500) ∪ [L-500,L)</c>。
    ''' </remarks>
    Public Class MutationSiteWhitelist

        Private Shared ReadOnly ProtectedFeatures As String() = {
            "active site",
            "binding site",
            "disulfide bond",
            "glycosylation site",
            "metal ion-binding site",
            "short sequence motif"
        }

        Private ReadOnly _allowed As Boolean()

        Public ReadOnly Property Length As Integer
            Get
                Return If(_allowed Is Nothing, 0, _allowed.Length)
            End Get
        End Property

        Private Sub New(allowed As Boolean())
            _allowed = allowed
        End Sub

        Public Shared Function All(length As Integer) As MutationSiteWhitelist
            If length <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(length))

            Dim allowed(length - 1) As Boolean

            For i As Integer = 0 To allowed.Length - 1
                allowed(i) = True
            Next

            Return New MutationSiteWhitelist(allowed)
        End Function

        Public Shared Function FromMask(mask As Boolean()) As MutationSiteWhitelist
            If mask Is Nothing Then Throw New ArgumentNullException(NameOf(mask))

            Return New MutationSiteWhitelist(DirectCast(mask.Clone, Boolean()))
        End Function

        ''' <summary>
        ''' 构建白名单。
        ''' </summary>
        ''' <param name="length">蛋白序列长度。</param>
        ''' <param name="uniprotXml">可选的 UniProt XML；用于屏蔽 active/binding/disulfide/glyco 等位点。</param>
        ''' <param name="userMask">可选的用户掩码，长度必须等于序列；<c>True</c> 表示允许突变。</param>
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

        Public Function IsAllowed(index As Integer) As Boolean
            If index < 0 OrElse index >= Length Then Return False

            Return _allowed(index)
        End Function

        ''' <summary>返回全部允许位点（0-based）。</summary>
        Public Function AllowedPositions() As Integer()
            Dim result As New List(Of Integer)

            For i As Integer = 0 To Length - 1
                If _allowed(i) Then result.Add(i)
            Next

            Return result.ToArray()
        End Function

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

        Private Shared Function normalize(type As String) As String
            If type Is Nothing Then Return ""

            Return type.Replace("_"c, " "c).Trim().ToLowerInvariant()
        End Function

    End Class

End Namespace
