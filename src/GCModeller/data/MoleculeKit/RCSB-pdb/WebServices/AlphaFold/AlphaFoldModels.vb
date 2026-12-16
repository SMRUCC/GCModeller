' AlphaFold Protein Structure Database API 1.0.0 data models.
' Schema reference: https://alphafold.com/api-docs
' Property names intentionally match the JSON keys from the REST API.
' GPL3 licensed, GCModeller project.

Imports System

Namespace WebServices.AlphaFold

    ''' <summary>
    ''' Controlled vocabulary values accepted by the AlphaFold DB API.
    ''' </summary>
    Public Module AlphaFoldTypes

        ' /sequence/summary: type parameter
        Public Const SequenceIdSequence As String = "sequence"
        Public Const SequenceIdMd5 As String = "md5"

        ' /annotations/{qualifier}.json: type parameter
        Public Const AnnotationMutagen As String = "MUTAGEN"

        ' confidence_threshold parameter used by the kinase annotation endpoints
        Public Const ConfidenceVeryLow As String = "very low"
        Public Const ConfidenceLow As String = "low"
        Public Const ConfidenceMedium As String = "medium"
        Public Const ConfidenceHigh As String = "high"
        Public Const ConfidenceVeryHigh As String = "very high"

        Public Const FormatPdb As String = "PDB"
        Public Const FormatBcif As String = "BCIF"
        Public Const FormatCif As String = "MMCIF"

    End Module

    ''' <summary>
    ''' One AlphaFold prediction entry returned by <c>/prediction/{qualifier}</c>.
    ''' </summary>
    Public Class EntrySummary

        Public Property toolUsed As String
        Public Property providerId As String
        Public Property entityType As String
        Public Property isUniProt As Boolean
        Public Property modelEntityId As String
        Public Property modelCreatedDate As String
        Public Property sequenceVersionDate As String
        Public Property globalMetricValue As Double
        Public Property fractionPlddtVeryLow As Double
        Public Property fractionPlddtLow As Double
        Public Property fractionPlddtConfident As Double
        Public Property fractionPlddtVeryHigh As Double
        Public Property latestVersion As Integer
        Public Property allVersions As Integer()
        Public Property sequence As String
        Public Property sequenceStart As Integer
        Public Property sequenceEnd As Integer
        Public Property sequenceChecksum As String
        Public Property uniprotAccession As String
        Public Property uniprotId As String
        Public Property uniprotDescription As String
        Public Property taxId As Integer
        Public Property organismScientificName As String
        Public Property isUniProtReviewed As Boolean
        Public Property gene As String
        Public Property chainId As String
        Public Property bcifUrl As String
        Public Property cifUrl As String
        Public Property pdbUrl As String
        Public Property paeImageUrl As String
        Public Property msaUrl As String
        Public Property plddtDocUrl As String
        Public Property paeDocUrl As String
        Public Property amAnnotationsUrl As String
        Public Property amAnnotationsHg19Url As String
        Public Property amAnnotationsHg38Url As String
        Public Property isComplex As Boolean
        Public Property assemblyType As String
        Public Property oligomericState As String
        Public Property complexComposition As Object
        Public Property entryId As String
        Public Property uniprotSequence As String
        Public Property uniprotStart As Integer
        Public Property uniprotEnd As Integer
        Public Property isReferenceProteome As Boolean
        Public Property isReviewed As Boolean

        ''' <summary>
        ''' Select the download URL of a structure model file.
        ''' </summary>
        Public Function ModelUrl(Optional format As String = AlphaFoldTypes.FormatCif) As String
            Select Case format.ToUpperInvariant()
                Case AlphaFoldTypes.FormatPdb
                    Return pdbUrl
                Case AlphaFoldTypes.FormatBcif
                    Return bcifUrl
                Case Else
                    Return cifUrl
            End Select
        End Function

        Public Overrides Function ToString() As String
            Return $"{modelEntityId} [{uniprotAccession}] pLDDT={globalMetricValue:F2}"
        End Function

    End Class

    ''' <summary>
    ''' One component of a predicted complex.
    ''' </summary>
    Public Class ComplexCompositionItem

        Public Property identifierType As String
        Public Property identifier As String
        Public Property stoichiometry As Integer

        Public Overrides Function ToString() As String
            Return $"{identifierType}:{identifier} x{stoichiometry}"
        End Function

    End Class

    ''' <summary>
    ''' One predicted complex model returned by <c>/complex/{qualifier}</c>.
    ''' </summary>
    Public Class ComplexModel

        Public Property modelEntityId As String
        Public Property latestVersion As Integer
        Public Property globalMetricValue As Double
        Public Property complexPredictionAccuracy_ipTM As Double
        Public Property complexPredictionAccuracy_ipSAE As Double
        Public Property complexPredictionAccuracy_pDockQ As Double
        Public Property complexPredictionAccuracy_pDockQ2 As Double
        Public Property complexPredictionAccuracy_LIS As Double
        Public Property providerId As String
        Public Property isUniProtReferenceProteome As Boolean
        Public Property isUniProtReviewed As Boolean
        Public Property organismScientificName As String()
        Public Property uniprotAccession As String()
        Public Property uniprotDescription As String()
        Public Property gene As String()
        Public Property taxId As Integer()
        Public Property sequenceStart As Integer?
        Public Property sequenceEnd As Integer?
        Public Property assemblyType As String
        Public Property oligomericState As String
        Public Property complexName As String
        Public Property complexComposition As ComplexCompositionItem()
        Public Property isIsoform As Boolean
        Public Property isAMdata As Boolean
        Public Property isComplex As Boolean

        Public Overrides Function ToString() As String
            Return $"{modelEntityId} ipTM={complexPredictionAccuracy_ipTM:F2}"
        End Function

    End Class

    ''' <summary>
    ''' UniProt entry metadata of a <c>/uniprot/summary</c> response.
    ''' </summary>
    Public Class UniprotEntry

        Public Property ac As String
        Public Property id As String
        Public Property uniprot_checksum As String
        Public Property sequence_length As Integer
        Public Property segment_start As Integer
        Public Property segment_end As Integer

        Public Overrides Function ToString() As String
            Return $"{ac} ({id}) {segment_start}-{segment_end}/{sequence_length}"
        End Function

    End Class

    ''' <summary>
    ''' Entity description of a structure summary.
    ''' </summary>
    Public Class ModelEntity

        Public Property entity_type As String
        Public Property entity_poly_type As String
        Public Property identifier As String
        Public Property identifier_category As String
        Public Property description As String
        Public Property chain_ids As String()

        Public Overrides Function ToString() As String
            Return $"{identifier} [{String.Join(",", If(chain_ids, {}))}]"
        End Function

    End Class

    ''' <summary>
    ''' Shared structure summary fields of the UniProt and sequence endpoints.
    ''' </summary>
    Public Class StructureSummary

        Public Property model_identifier As String
        Public Property model_category As String
        Public Property model_url As String
        Public Property model_format As String
        Public Property model_type As String
        Public Property model_page_url As String
        Public Property provider As String
        Public Property number_of_conformers As Integer?
        Public Property ensemble_sample_url As String
        Public Property ensemble_sample_format As String
        Public Property created As String
        Public Property sequence_identity As Double
        Public Property uniprot_start As Integer?
        Public Property uniprot_end As Integer?
        Public Property coverage As Double
        Public Property experimental_method As String
        Public Property resolution As Object
        Public Property confidence_type As String
        Public Property confidence_version As String
        Public Property confidence_avg_local_score As Double?
        Public Property oligomeric_state As String
        Public Property oligomeric_state_confidence As String
        Public Property preferred_assembly_id As String
        Public Property entities As ModelEntity()

        Public Overrides Function ToString() As String
            Return $"{model_identifier} ({model_format}) identity={sequence_identity:F3}"
        End Function

    End Class

    Public Class StructureOverview

        Public Property summary As StructureSummary

        Public Overrides Function ToString() As String
            Return If(summary, MyBase.ToString())
        End Function

    End Class

    ''' <summary>
    ''' Response of <c>/uniprot/summary/{qualifier}.json</c>.
    ''' </summary>
    Public Class UniprotSummary

        Public Property uniprot_entry As UniprotEntry
        Public Property structures As StructureOverview()

        Public Overrides Function ToString() As String
            Dim count As Integer = If(structures, {}).Length
            Return $"{uniprot_entry}: {count} structure(s)"
        End Function

    End Class

    ''' <summary>
    ''' Sequence/checksum entry of a <c>/sequence/summary</c> response.
    ''' </summary>
    Public Class SequenceEntry

        Public Property sequence As String
        Public Property checksum As String
        Public Property checksum_type As String

        Public Overrides Function ToString() As String
            Return $"{checksum_type}:{checksum} ({If(sequence, "").Length} aa)"
        End Function

    End Class

    ''' <summary>
    ''' Response of <c>/sequence/summary</c>.
    ''' </summary>
    Public Class SequenceSummary

        Public Property entry As SequenceEntry
        Public Property structures As StructureOverview()

        Public Overrides Function ToString() As String
            Dim count As Integer = If(structures, {}).Length
            Return $"{entry}: {count} structure(s)"
        End Function

    End Class

    Public Class KinaseAnnotationLicense

        Public Property text As String
        Public Property url As String

    End Class

    Public Class KinaseAnnotation

        Public Property kinase_accession As String
        Public Property score As Double
        Public Property kinase_model_entity_id As String
        Public Property kinase_name As String
        Public Property kinase_group As String
        Public Property kinase_family As String
        Public Property kinase_taxid As Integer
        Public Property is_afdb_entry As Boolean
        Public Property kinase_description As String

        Public Overrides Function ToString() As String
            Return $"{kinase_accession} score={score:F3}"
        End Function

    End Class

    Public Class KinaseAnnotationResidue

        Public Property substrate_accession As String
        Public Property unp_residue_number As Integer
        Public Property unp_residue_name As String
        Public Property site_prediction_confidence As Double
        Public Property confidence_classification As String
        Public Property substrate_description As String
        Public Property kinases As KinaseAnnotation()

        Public Overrides Function ToString() As String
            Return $"{substrate_accession}:{unp_residue_number}{unp_residue_name} ({confidence_classification})"
        End Function

    End Class

    ''' <summary>
    ''' Response of <c>/kinase-annotations/{substrate_accession}</c>.
    ''' </summary>
    Public Class KinaseAnnotationResidues

        Public Property license As KinaseAnnotationLicense
        Public Property results As KinaseAnnotationResidue()

    End Class

    Public Class KinaseSubstrateSite

        Public Property residue_number As Integer
        Public Property residue As String
        Public Property kinase_score As Double
        Public Property site_prediction_confidence As Double
        Public Property confidence_classification As String

    End Class

    Public Class KinaseSubstrate

        Public Property substrate_accession As String
        Public Property substrate_model_entity_id As String
        Public Property substrate_taxid As Integer
        Public Property substrate_description As String
        Public Property is_afdb_entry As Boolean
        Public Property sites As KinaseSubstrateSite()

    End Class

    ''' <summary>
    ''' One page of <c>/kinase-substrates/{kinase_accession}</c>.
    ''' </summary>
    Public Class KinaseSubstratesPage

        Public Property license As KinaseAnnotationLicense
        Public Property total As Integer
        Public Property results As KinaseSubstrate()

        Public Overrides Function ToString() As String
            Dim count As Integer = If(results, {}).Length
            Return $"{total} substrate(s), {count} on this page"
        End Function

    End Class

    ''' <summary>
    ''' Response of <c>/kinase-summary/{kinase_accession}</c>.
    ''' </summary>
    Public Class KinaseSummary

        Public Property license As KinaseAnnotationLicense
        Public Property kinase_accession As String
        Public Property kinase_name As String
        Public Property kinase_group As String
        Public Property kinase_family As String
        Public Property kinase_taxid As Integer
        Public Property is_afdb_entry As Boolean
        Public Property kinase_description As String

        Public Overrides Function ToString() As String
            Return $"{kinase_accession} ({kinase_name})"
        End Function

    End Class

    Public Class PhosphorylationSite

        Public Property residue_number As Integer
        Public Property residue As String
        Public Property score As Double

    End Class

    Public Class PhosphorylationSitesResult

        Public Property accession As String
        Public Property count As Integer
        Public Property sites As PhosphorylationSite()

    End Class

    ''' <summary>
    ''' Response of <c>/phosphorylation-sites</c>.
    ''' </summary>
    Public Class PhosphorylationSitesResults

        Public Property license As KinaseAnnotationLicense
        Public Property results As PhosphorylationSitesResult()

    End Class

    Public Class RegionItem

        Public Property start As Integer
        Public Property [end] As Integer
        Public Property annotation_value As String
        Public Property unit As String

    End Class

    Public Class AnnotationItem

        Public Property type As String
        Public Property description As String
        Public Property source_name As String
        Public Property source_url As String
        Public Property evidence As String
        Public Property residues As Integer()
        Public Property regions As RegionItem()

    End Class

    ''' <summary>
    ''' Response of <c>/annotations/{qualifier}.json</c>.
    ''' </summary>
    Public Class AnnotationResponse

        Public Property accession As String
        Public Property id As String
        Public Property sequence As String
        Public Property annotation As AnnotationItem()

        Public Overrides Function ToString() As String
            Dim count As Integer = If(annotation, {}).Length
            Return $"{accession} ({id}): {count} annotation(s)"
        End Function

    End Class

End Namespace
