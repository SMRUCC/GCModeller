' AlphaFold Protein Structure Database REST client.
' API reference: https://alphafold.com/api-docs
' All requests use the public base URL https://alphafold.com/api and require no API key.
' GPL3 licensed, GCModeller project.

Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Text
Imports Microsoft.VisualBasic.Serialization.JSON

Namespace WebServices.AlphaFold

    ''' <summary>
    ''' Web request module for the AlphaFold Protein Structure Database API (v1.0.0).
    ''' </summary>
    ''' <remarks>
    ''' All methods are synchronous wrappers around <see cref="HttpClient"/>. HTTP errors
    ''' raise an <see cref="System.Net.Http.HttpRequestException"/>.
    ''' AlphaFold data are licensed CC BY 4.0; AlphaFold Kinome data are CC BY-NC 4.0.
    ''' </remarks>
    Public Module AlphaFoldAPI

        Public Const API_BASE As String = "https://alphafold.com/api"

        ''' <summary>
        ''' GET /prediction/{qualifier} - all prediction models for a UniProt accession or model ID.
        ''' </summary>
        Public Function GetPredictions(qualifier As String,
                                       Optional sequenceChecksum As String = Nothing,
                                       Optional includeComplexes As Boolean = False) As EntrySummary()
            Dim args As New Dictionary(Of String, String)

            If Not String.IsNullOrEmpty(sequenceChecksum) Then
                args("sequence_checksum") = sequenceChecksum
            End If
            If includeComplexes Then
                args("include_complexes") = "true"
            End If

            Return HttpGet(Of EntrySummary())($"/prediction/{Encode(qualifier)}", args)
        End Function

        ''' <summary>
        ''' Returns the canonical (first) prediction entry of a UniProt accession.
        ''' </summary>
        Public Function GetPrediction(qualifier As String) As EntrySummary
            Dim entries As EntrySummary() = GetPredictions(qualifier)

            If entries Is Nothing OrElse entries.Length = 0 Then
                Return Nothing
            End If

            Return entries(0)
        End Function

        ''' <summary>
        ''' GET /complex/{qualifier} - predicted complex models for a UniProt accession or model ID.
        ''' </summary>
        Public Function GetComplexes(qualifier As String) As ComplexModel()
            Return HttpGet(Of ComplexModel())($"/complex/{Encode(qualifier)}")
        End Function

        ''' <summary>
        ''' GET /uniprot/summary/{qualifier}.json - summary of all models of a UniProt accession.
        ''' </summary>
        Public Function GetUniprotSummary(qualifier As String) As UniprotSummary
            Return HttpGet(Of UniprotSummary)($"/uniprot/summary/{Encode(qualifier)}.json")
        End Function

        ''' <summary>
        ''' GET /sequence/summary - structure models matching a protein sequence or MD5 checksum.
        ''' </summary>
        ''' <param name="id">The sequence, or its checksum, depending on <paramref name="idType"/>.</param>
        ''' <param name="idType">Either <see cref="AlphaFoldTypes.SequenceIdSequence"/> or <see cref="AlphaFoldTypes.SequenceIdMd5"/>.</param>
        ''' <param name="rows">Maximum number of results. Zero means the API default.</param>
        Public Function GetSequenceSummary(id As String,
                                           Optional idType As String = AlphaFoldTypes.SequenceIdSequence,
                                           Optional rows As Integer = 0) As SequenceSummary
            Dim args As New Dictionary(Of String, String) From {
                {"id", id},
                {"type", idType}
            }

            If rows > 0 Then
                args("rows") = CStr(rows)
            End If

            Return HttpGet(Of SequenceSummary)("/sequence/summary", args)
        End Function

        ''' <summary>
        ''' GET /kinase-annotations/{substrate_accession} - predicted kinases of substrate residues.
        ''' </summary>
        Public Function GetKinaseAnnotations(substrateAccession As String,
                                             Optional residue As Integer = 0,
                                             Optional confidenceThreshold As String = Nothing) As KinaseAnnotationResidues
            Dim args As New Dictionary(Of String, String)

            If residue > 0 Then
                args("residue") = CStr(residue)
            End If
            If Not String.IsNullOrEmpty(confidenceThreshold) Then
                args("confidence_threshold") = confidenceThreshold
            End If

            Return HttpGet(Of KinaseAnnotationResidues)($"/kinase-annotations/{Encode(substrateAccession)}", args)
        End Function

        ''' <summary>
        ''' GET /kinase-substrates/{kinase_accession} - one page of predicted kinase substrates.
        ''' </summary>
        Public Function GetKinaseSubstrates(kinaseAccession As String,
                                            Optional limit As Integer = 100,
                                            Optional offset As Integer = 0,
                                            Optional kinaseScoreRank As Integer = 0,
                                            Optional confidenceThreshold As String = Nothing) As KinaseSubstratesPage
            Dim args As New Dictionary(Of String, String) From {
                {"limit", CStr(limit)},
                {"offset", CStr(offset)}
            }

            If kinaseScoreRank > 0 Then
                args("kinase_score_rank") = CStr(kinaseScoreRank)
            End If
            If Not String.IsNullOrEmpty(confidenceThreshold) Then
                args("confidence_threshold") = confidenceThreshold
            End If

            Return HttpGet(Of KinaseSubstratesPage)($"/kinase-substrates/{Encode(kinaseAccession)}", args)
        End Function

        ''' <summary>
        ''' GET /kinase-summary/{kinase_accession} - summary of a predicted kinase.
        ''' </summary>
        Public Function GetKinaseSummary(kinaseAccession As String) As KinaseSummary
            Return HttpGet(Of KinaseSummary)($"/kinase-summary/{Encode(kinaseAccession)}")
        End Function

        ''' <summary>
        ''' POST /kinase-substrates - substrates for multiple kinases.
        ''' </summary>
        ''' <remarks>
        ''' The response is a dynamic object keyed by kinase accession, plus a <c>license</c>
        ''' field. It is returned as raw JSON so callers can choose the matching page/count shape.
        ''' </remarks>
        Public Function PostKinaseSubstrates(kinaseAccessions As IEnumerable(Of String),
                                             Optional countOnly As Boolean = False,
                                             Optional limit As Integer = 100,
                                             Optional offset As Integer = 0,
                                             Optional kinaseScoreRank As Integer = 0,
                                             Optional confidenceThreshold As String = Nothing) As String
            Dim args As New Dictionary(Of String, String) From {
                {"limit", CStr(limit)},
                {"offset", CStr(offset)}
            }

            If countOnly Then
                args("count") = "true"
            End If
            If kinaseScoreRank > 0 Then
                args("kinase_score_rank") = CStr(kinaseScoreRank)
            End If
            If Not String.IsNullOrEmpty(confidenceThreshold) Then
                args("confidence_threshold") = confidenceThreshold
            End If

            Dim path$ = "/kinase-substrates" & QuerySuffix(args)

            Return HttpPost(path, JsonArray(kinaseAccessions))
        End Function

        ''' <summary>
        ''' POST /phosphorylation-sites - predicted phosphorylation sites for multiple UniProt accessions.
        ''' </summary>
        Public Function PostPhosphorylationSites(accessions As IEnumerable(Of String)) As PhosphorylationSitesResults
            Dim json$ = HttpPost("/phosphorylation-sites", JsonArray(accessions))

            Return json.LoadJSON(Of PhosphorylationSitesResults)
        End Function

        ''' <summary>
        ''' GET /annotations/{qualifier}.json - residue annotations such as AlphaMissense.
        ''' </summary>
        Public Function GetAnnotations(qualifier As String,
                                       Optional annotationType As String = AlphaFoldTypes.AnnotationMutagen) As AnnotationResponse
            Dim args As New Dictionary(Of String, String) From {
                {"type", annotationType}
            }

            Return HttpGet(Of AnnotationResponse)($"/annotations/{Encode(qualifier)}.json", args)
        End Function

        ''' <summary>
        ''' Download a structure model file using one of the URLs from a prediction entry.
        ''' </summary>
        ''' <param name="model">The prediction entry returned by <see cref="GetPrediction"/>.</param>
        ''' <param name="savePath">Local destination path.</param>
        ''' <param name="format">PDB, BCIF or MMCIF (default).</param>
        Public Function DownloadModel(model As EntrySummary,
                                      savePath As String,
                                      Optional format As String = AlphaFoldTypes.FormatCif) As String
            If model Is Nothing Then
                Throw New ArgumentNullException(NameOf(model))
            End If

            Dim url$ = model.ModelUrl(format)

            If String.IsNullOrEmpty(url) Then
                Throw New ArgumentException("The model does not provide a download URL for this format.", NameOf(format))
            End If

            Using client As HttpClient = NewClient()
                Dim buffer As Byte() = client.GetByteArrayAsync(url).GetAwaiter().GetResult()
                Call File.WriteAllBytes(savePath, buffer)
            End Using

            Return savePath
        End Function

        Private Function HttpGet(Of T)(path As String, Optional args As Dictionary(Of String, String) = Nothing) As T
            Dim url$ = API_BASE & path & QuerySuffix(args)

            Using client As HttpClient = NewClient()
                Using response As HttpResponseMessage = client.GetAsync(url).GetAwaiter().GetResult()
                    Call response.EnsureSuccessStatusCode()
                    Dim json$ = response.Content.ReadAsStringAsync().GetAwaiter().GetResult()

                    Return json.LoadJSON(Of T)
                End Using
            End Using
        End Function

        Private Function HttpPost(path As String, body As String) As String
            Dim url$ = API_BASE & path

            Using client As HttpClient = NewClient()
                Using content As New StringContent(body, Encoding.UTF8, "application/json")
                    Using response As HttpResponseMessage = client.PostAsync(url, content).GetAwaiter().GetResult()
                        Call response.EnsureSuccessStatusCode()

                        Return response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                    End Using
                End Using
            End Using
        End Function

        ''' <summary>
        ''' Create an HTTP client with the headers expected by the AlphaFold API.
        ''' </summary>
        Private Function NewClient() As HttpClient
            Dim client As New HttpClient With {
                .Timeout = TimeSpan.FromMinutes(2)
            }

            client.DefaultRequestHeaders.Accept.Add(New MediaTypeWithQualityHeaderValue("application/json"))
            client.DefaultRequestHeaders.UserAgent.ParseAdd("GCModeller-AlphaFoldDB-Client/1.0 (https://gcmodeller.org/)")

            Return client
        End Function

        Private Function Encode(value As String) As String
            If String.IsNullOrEmpty(value) Then
                Throw New ArgumentException("The qualifier cannot be empty.", NameOf(value))
            End If

            Return Uri.EscapeDataString(value)
        End Function

        Private Function QuerySuffix(args As Dictionary(Of String, String)) As String
            If args Is Nothing OrElse args.Count = 0 Then
                Return ""
            End If

            Dim parts As String() = (From arg In args
                                     Where Not String.IsNullOrEmpty(arg.Value)
                                     Select $"{arg.Key}={Uri.EscapeDataString(arg.Value)}").ToArray

            If parts.Length = 0 Then
                Return ""
            End If

            Return "?" & String.Join("&", parts)
        End Function

        Private Function JsonArray(values As IEnumerable(Of String)) As String
            If values Is Nothing Then
                Return "[]"
            End If

            Return values.ToArray.GetJson
        End Function

    End Module

End Namespace
