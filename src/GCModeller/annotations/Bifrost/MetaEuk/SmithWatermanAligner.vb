' ========================================================================
' MODULE 4: BANDED SMITH-WATERMAN LOCAL ALIGNMENT (Homology Search)
' ========================================================================

Imports System.Text

Public Class SmithWatermanAligner

    Private Const NEG As Integer = -100000000
    Private Const NEG_HALF As Integer = -50000000
    Private Const DEFAULT_SEARCH_EVALUE As Double = 100.0

    ' BLOSUM62 substitution matrix (standard for protein alignment)
    Private Shared ReadOnly BLOSUM62 As Dictionary(Of String, Integer) = CreateBlosum62()
    Private Shared ReadOnly AA_CODE As Integer() = BuildAminoAcidCode()
    Private Shared ReadOnly SUB_MATRIX As Integer(,) = BuildSubMatrix()

    Private Shared Function CreateBlosum62() As Dictionary(Of String, Integer)
        Dim m As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        m("AA") = 4 : m("AR") = -1 : m("AN") = -2 : m("AD") = -2 : m("AC") = 0 : m("AQ") = -1 : m("AE") = -1 : m("AG") = 0 : m("AH") = -2 : m("AI") = -1 : m("AL") = -1 : m("AK") = -1 : m("AM") = -1 : m("AF") = -2 : m("AP") = -1 : m("AS") = 1 : m("AT") = 0 : m("AW") = -3 : m("AY") = -2 : m("AV") = 0
        m("RA") = -1 : m("RR") = 5 : m("RN") = 0 : m("RD") = -2 : m("RC") = -3 : m("RQ") = 1 : m("RE") = 0 : m("RG") = -2 : m("RH") = 0 : m("RI") = -3 : m("RL") = -2 : m("RK") = 2 : m("RM") = -1 : m("RF") = -3 : m("RP") = -2 : m("RS") = -1 : m("RT") = -1 : m("RW") = -3 : m("RY") = -2 : m("RV") = -3
        m("NA") = -2 : m("NR") = 0 : m("NN") = 6 : m("ND") = 1 : m("NC") = -3 : m("NQ") = 0 : m("NE") = 0 : m("NG") = 0 : m("NH") = 1 : m("NI") = -3 : m("NL") = -3 : m("NK") = 0 : m("NM") = -2 : m("NF") = -3 : m("NP") = -2 : m("NS") = 1 : m("NT") = 0 : m("NW") = -4 : m("NY") = -2 : m("NV") = -3
        m("DA") = -2 : m("DR") = -2 : m("DN") = 1 : m("DD") = 6 : m("DC") = -3 : m("DQ") = 0 : m("DE") = 2 : m("DG") = -1 : m("DH") = -1 : m("DI") = -3 : m("DL") = -4 : m("DK") = -1 : m("DM") = -3 : m("DF") = -3 : m("DP") = -1 : m("DS") = 0 : m("DT") = -1 : m("DW") = -4 : m("DY") = -3 : m("DV") = -3
        m("CA") = 0 : m("CR") = -3 : m("CN") = -3 : m("CD") = -3 : m("CC") = 9 : m("CQ") = -3 : m("CE") = -4 : m("CG") = -3 : m("CH") = -3 : m("CI") = -1 : m("CL") = -1 : m("CK") = -3 : m("CM") = -1 : m("CF") = -2 : m("CP") = -3 : m("CS") = -1 : m("CT") = -1 : m("CW") = -2 : m("CY") = -2 : m("CV") = -1
        m("QA") = -1 : m("QR") = 1 : m("QN") = 0 : m("QD") = 0 : m("QC") = -3 : m("QQ") = 5 : m("QE") = 2 : m("QG") = -2 : m("QH") = 0 : m("QI") = -3 : m("QL") = -2 : m("QK") = 1 : m("QM") = 0 : m("QF") = -3 : m("QP") = -1 : m("QS") = 0 : m("QT") = -1 : m("QW") = -2 : m("QY") = -1 : m("QV") = -2
        m("EA") = -1 : m("ER") = 0 : m("EN") = 0 : m("ED") = 2 : m("EC") = -4 : m("EQ") = 2 : m("EE") = 5 : m("EG") = -2 : m("EH") = 0 : m("EI") = -3 : m("EL") = -3 : m("EK") = 1 : m("EM") = -2 : m("EF") = -3 : m("EP") = -1 : m("ES") = 0 : m("ET") = -1 : m("EW") = -3 : m("EY") = -2 : m("EV") = -2
        m("GA") = 0 : m("GR") = -2 : m("GN") = 0 : m("GD") = -1 : m("GC") = -3 : m("GQ") = -2 : m("GE") = -2 : m("GG") = 6 : m("GH") = -2 : m("GI") = -4 : m("GL") = -4 : m("GK") = -2 : m("GM") = -3 : m("GF") = -3 : m("GP") = -2 : m("GS") = 0 : m("GT") = -2 : m("GW") = -2 : m("GY") = -3 : m("GV") = -3
        m("HA") = -2 : m("HR") = 0 : m("HN") = 1 : m("HD") = -1 : m("HC") = -3 : m("HQ") = 0 : m("HE") = 0 : m("HG") = -2 : m("HH") = 8 : m("HI") = -3 : m("HL") = -3 : m("HK") = -1 : m("HM") = -2 : m("HF") = -1 : m("HP") = -2 : m("HS") = -1 : m("HT") = -2 : m("HW") = -2 : m("HY") = 2 : m("HV") = -3
        m("IA") = -1 : m("IR") = -3 : m("IN") = -3 : m("ID") = -3 : m("IC") = -1 : m("IQ") = -3 : m("IE") = -3 : m("IG") = -4 : m("IH") = -3 : m("II") = 4 : m("IL") = 2 : m("IK") = -3 : m("IM") = 1 : m("IF") = 0 : m("IP") = -3 : m("IS") = -2 : m("IT") = -1 : m("IW") = -3 : m("IY") = -1 : m("IV") = 3
        m("LA") = -1 : m("LR") = -2 : m("LN") = -3 : m("LD") = -4 : m("LC") = -1 : m("LQ") = -2 : m("LE") = -3 : m("LG") = -4 : m("LH") = -3 : m("LI") = 2 : m("LL") = 4 : m("LK") = -2 : m("LM") = 2 : m("LF") = 0 : m("LP") = -3 : m("LS") = -2 : m("LT") = -1 : m("LW") = -2 : m("LY") = -1 : m("LV") = 1
        m("KA") = -1 : m("KR") = 2 : m("KN") = 0 : m("KD") = -1 : m("KC") = -3 : m("KQ") = 1 : m("KE") = 1 : m("KG") = -2 : m("KH") = -1 : m("KI") = -3 : m("KL") = -2 : m("KK") = 5 : m("KM") = -1 : m("KF") = -3 : m("KP") = -1 : m("KS") = 0 : m("KT") = -1 : m("KW") = -3 : m("KY") = -2 : m("KV") = -2
        m("MA") = -1 : m("MR") = -1 : m("MN") = -2 : m("MD") = -3 : m("MC") = -1 : m("MQ") = 0 : m("ME") = -2 : m("MG") = -3 : m("MH") = -2 : m("MI") = 1 : m("ML") = 2 : m("MK") = -1 : m("MM") = 5 : m("MF") = 0 : m("MP") = -2 : m("MS") = -1 : m("MT") = -1 : m("MW") = -1 : m("MY") = -1 : m("MV") = 1
        m("FA") = -2 : m("FR") = -3 : m("FN") = -3 : m("FD") = -3 : m("FC") = -2 : m("FQ") = -3 : m("FE") = -3 : m("FG") = -3 : m("FH") = -1 : m("FI") = 0 : m("FL") = 0 : m("FK") = -3 : m("FM") = 0 : m("FF") = 6 : m("FP") = -4 : m("FS") = -2 : m("FT") = -2 : m("FW") = 1 : m("FY") = 3 : m("FV") = -1
        m("PA") = -1 : m("PR") = -2 : m("PN") = -2 : m("PD") = -1 : m("PC") = -3 : m("PQ") = -1 : m("PE") = -1 : m("PG") = -2 : m("PH") = -2 : m("PI") = -3 : m("PL") = -3 : m("PK") = -1 : m("PM") = -2 : m("PF") = -4 : m("PP") = 7 : m("PS") = -1 : m("PT") = -1 : m("PW") = -4 : m("PY") = -3 : m("PV") = -2
        m("SA") = 1 : m("SR") = -1 : m("SN") = 1 : m("SD") = 0 : m("SC") = -1 : m("SQ") = 0 : m("SE") = 0 : m("SG") = 0 : m("SH") = -1 : m("SI") = -2 : m("SL") = -2 : m("SK") = 0 : m("SM") = -1 : m("SF") = -2 : m("SP") = -1 : m("SS") = 4 : m("ST") = 1 : m("SW") = -3 : m("SY") = -2 : m("SV") = -2
        m("TA") = 0 : m("TR") = -1 : m("TN") = 0 : m("TD") = -1 : m("TC") = -1 : m("TQ") = -1 : m("TE") = -1 : m("TG") = -2 : m("TH") = -2 : m("TI") = -1 : m("TL") = -1 : m("TK") = -1 : m("TM") = -1 : m("TF") = -2 : m("TP") = -1 : m("TS") = 1 : m("TT") = 5 : m("TW") = -2 : m("TY") = -2 : m("TV") = 0
        m("WA") = -3 : m("WR") = -3 : m("WN") = -4 : m("WD") = -4 : m("WC") = -2 : m("WQ") = -2 : m("WE") = -3 : m("WG") = -2 : m("WH") = -2 : m("WI") = -3 : m("WL") = -2 : m("WK") = -3 : m("WM") = -1 : m("WF") = 1 : m("WP") = -4 : m("WS") = -3 : m("WT") = -2 : m("WW") = 11 : m("WY") = 2 : m("WV") = -3
        m("YA") = -2 : m("YR") = -2 : m("YN") = -2 : m("YD") = -3 : m("YC") = -2 : m("YQ") = -1 : m("YE") = -2 : m("YG") = -3 : m("YH") = 2 : m("YI") = -1 : m("YL") = -1 : m("YK") = -2 : m("YM") = -1 : m("YF") = 3 : m("YP") = -3 : m("YS") = -2 : m("YT") = -2 : m("YW") = 2 : m("YY") = 7 : m("YV") = -1
        m("VA") = 0 : m("VR") = -3 : m("VN") = -3 : m("VD") = -3 : m("VC") = -1 : m("VQ") = -2 : m("VE") = -2 : m("VG") = -3 : m("VH") = -3 : m("VI") = 3 : m("VL") = 1 : m("VK") = -2 : m("VM") = 1 : m("VF") = -1 : m("VP") = -2 : m("VS") = -2 : m("VT") = 0 : m("VW") = -3 : m("VY") = -1 : m("VV") = 4
        Return m
    End Function

    Private Shared Function BuildAminoAcidCode() As Integer()
        Dim code(255) As Integer
        For i As Integer = 0 To code.Length - 1
            code(i) = 20  ' unknown / X
        Next
        Dim alphabet As String = "ARNDCQEGHILKMFPSTWYV"
        For i As Integer = 0 To alphabet.Length - 1
            code(AscW(alphabet(i))) = i
            code(AscW(Char.ToLowerInvariant(alphabet(i)))) = i
        Next
        Return code
    End Function

    Private Shared Function BuildSubMatrix() As Integer(,)
        Dim matrix(20, 20) As Integer
        Dim alphabet As String = "ARNDCQEGHILKMFPSTWYV"
        For i As Integer = 0 To 19
            For j As Integer = 0 To 19
                Dim key = $"{alphabet(i)}{alphabet(j)}"
                matrix(i, j) = If(BLOSUM62.ContainsKey(key), BLOSUM62(key), -1)
            Next
            matrix(i, 20) = -1
            matrix(20, i) = -1
        Next
        matrix(20, 20) = -1
        Return matrix
    End Function

    ''' <summary>Get substitution score from BLOSUM62</summary>
    Public Shared Function GetSubScore(a As Char, b As Char) As Integer
        Return SUB_MATRIX(AA_CODE(AscW(a)), AA_CODE(AscW(b)))
    End Function

    ''' <summary>
    ''' Banded affine Smith-Waterman local alignment.
    ''' The alignment is restricted to a diagonal band around <paramref name="diagonal"/> (targetPos - queryPos),
    ''' which makes the search dramatically faster while retaining exact local alignment scores within the band.
    ''' </summary>
    ''' <param name="query">query peptide sequence</param>
    ''' <param name="target">target reference protein sequence</param>
    ''' <param name="gapOpen">gap open penalty (positive value)</param>
    ''' <param name="gapExtend">gap extend penalty (positive value)</param>
    ''' <param name="config">algorithm configuration</param>
    ''' <param name="diagonal">
    ''' expected diagonal offset (targetPos - queryPos, 0-based); if omitted the full matrix is scanned.
    ''' </param>
    ''' <param name="databaseAA">total database size in AAs used for E-value computation</param>
    Public Shared Function Align(
        query As String,
        target As String,
        gapOpen As Integer,
        gapExtend As Integer,
        config As MetaEukConfig,
        Optional diagonal As Integer = Integer.MinValue,
        Optional databaseAA As Integer = 0) As HomologyHit

        Dim m As Integer = query.Length
        Dim n As Integer = target.Length
        If m = 0 OrElse n = 0 Then Return Nothing

        Dim band As Integer
        Dim diag0 As Integer

        If diagonal = Integer.MinValue Then
            ' full local alignment fallback
            diag0 = 0
            band = Math.Max(m, n) + 1
        Else
            diag0 = diagonal
            band = Math.Max(8, config.AlignmentBandWidth)
            ' early exit when the diagonal band does not intersect the matrix
            If m + diag0 + band < 1 OrElse 1 + diag0 - band > n Then
                Return Nothing
            End If
        End If

        Dim width As Integer = 2 * band + 1
        Dim trace((m + 1) * width - 1) As Byte
        Dim currH(width - 1) As Integer
        Dim currF(width - 1) As Integer
        Dim currE(width - 1) As Integer

        ' row 0: H(0, j) = 0, F(0, j) = -inf
        Dim prevH(width - 1) As Integer
        Dim prevF(width - 1) As Integer
        For k As Integer = 0 To width - 1
            prevF(k) = NEG
        Next

        Dim maxScore As Integer = 0
        Dim maxI As Integer = 0
        Dim maxJ As Integer = 0
        Dim maxD As Integer = 0

        Dim gapOpenExtend As Integer = gapOpen + gapExtend

        For i As Integer = 1 To m
            ' initialize current row to -inf
            For k As Integer = 0 To width - 1
                currH(k) = NEG
                currE(k) = NEG
                currF(k) = NEG
            Next

            Dim qa As Integer = AA_CODE(AscW(query(i - 1)))
            Dim rowOffset As Integer = i * width
            Dim dMin As Integer = Math.Max(-band, -band)
            Dim dMax As Integer = band

            For d As Integer = dMin To dMax
                Dim j As Integer = i + diag0 + d
                If j < 1 OrElse j > n Then Continue For

                Dim idx As Integer = d + band

                ' --- E: gap in query (move from j-1 -> j) ---
                Dim eVal As Integer = NEG
                Dim eOpenFlag As Integer = 0
                If d > -band Then
                    Dim hLeft As Integer = currH(idx - 1)
                    If j - 1 = 0 Then hLeft = 0
                    If hLeft > NEG_HALF Then
                        Dim openScore As Integer = hLeft - gapOpenExtend
                        eVal = openScore
                        eOpenFlag = 4
                    End If
                    Dim viaE As Integer = currE(idx - 1) - gapExtend
                    If viaE > eVal Then
                        eVal = viaE
                        eOpenFlag = 0
                    End If
                End If
                currE(idx) = eVal

                ' --- F: gap in target (move from i-1 -> i, same j) ---
                Dim fVal As Integer = NEG
                Dim fOpenFlag As Integer = 0
                If d < band Then
                    Dim hUp As Integer = prevH(idx + 1)
                    If i = 1 Then hUp = 0
                    If hUp > NEG_HALF Then
                        Dim openScore As Integer = hUp - gapOpenExtend
                        fVal = openScore
                        fOpenFlag = 8
                    End If
                    Dim viaF As Integer = prevF(idx + 1) - gapExtend
                    If viaF > fVal Then
                        fVal = viaF
                        fOpenFlag = 0
                    End If
                End If
                currF(idx) = fVal

                ' --- diagonal ---
                Dim diagVal As Integer = NEG
                Dim hDiag As Integer
                If i = 1 Then
                    hDiag = 0
                ElseIf j = 1 Then
                    hDiag = 0
                Else
                    hDiag = prevH(idx)
                End If
                If hDiag > NEG_HALF Then
                    diagVal = hDiag + SUB_MATRIX(qa, AA_CODE(AscW(target(j - 1))))
                End If

                Dim best As Integer = diagVal
                Dim hDir As Byte = 1
                If eVal > best Then
                    best = eVal
                    hDir = 2
                End If
                If fVal > best Then
                    best = fVal
                    hDir = 3
                End If
                If best <= 0 Then
                    best = 0
                    hDir = 0
                End If

                currH(idx) = best
                trace(rowOffset + idx) = CByte(hDir Or eOpenFlag Or fOpenFlag)

                If best > maxScore Then
                    maxScore = best
                    maxI = i
                    maxJ = j
                    maxD = d
                End If
            Next

            ' swap rows
            Dim tmpH() As Integer = prevH : prevH = currH : currH = tmpH
            Dim tmpF() As Integer = prevF : prevF = currF : currF = tmpF
        Next

        If maxScore <= 0 Then Return Nothing

        Dim rawScore As Double = maxScore
        Dim bitscore As Double = ComputeBitScore(rawScore, m, n)
        If bitscore < config.MinExonScore Then Return Nothing

        ' Traceback
        Dim qRev As New StringBuilder(m)
        Dim tRev As New StringBuilder(m)
        Dim ti As Integer = maxI
        Dim tj As Integer = maxJ
        Dim state As Integer = 0 ' 0=H, 1=E, 2=F

        While ti > 0 AndAlso tj > 0
            Dim d As Integer = tj - ti - diag0
            If d < -band OrElse d > band Then Exit While
            Dim idx As Integer = d + band
            Dim bits As Byte = trace(ti * width + idx)

            Select Case state
                Case 0
                    Dim dir As Byte = bits And CByte(3)
                    If dir = 0 Then
                        Exit While
                    ElseIf dir = 1 Then
                        qRev.Append(query(ti - 1))
                        tRev.Append(target(tj - 1))
                        ti -= 1
                        tj -= 1
                        state = 0
                    ElseIf dir = 2 Then
                        state = 1
                    Else
                        state = 2
                    End If
                Case 1
                    ' gap in query
                    qRev.Append("-"c)
                    tRev.Append(target(tj - 1))
                    Dim opened As Boolean = (bits And CByte(4)) <> 0
                    tj -= 1
                    state = If(opened, 0, 1)
                Case 2
                    ' gap in target
                    qRev.Append(query(ti - 1))
                    tRev.Append("-"c)
                    Dim opened As Boolean = (bits And CByte(8)) <> 0
                    ti -= 1
                    state = If(opened, 0, 2)
            End Select
        End While

        Dim alignedQuery As String = ReverseString(qRev)
        Dim alignedTarget As String = ReverseString(tRev)
        Dim alignLen As Integer = alignedQuery.Length

        If alignLen = 0 Then Return Nothing

        Dim matches As Integer = 0
        Dim positives As Integer = 0
        For k As Integer = 0 To alignLen - 1
            If alignedQuery(k) = alignedTarget(k) Then
                matches += 1
                positives += 1
            ElseIf GetSubScore(alignedQuery(k), alignedTarget(k)) > 0 Then
                positives += 1
            End If
        Next

        Dim identity As Double = matches / CDbl(alignLen)
        If identity < config.MinIdentity Then Return Nothing

        Dim evalue As Double = ComputeEValue(bitscore, m, If(databaseAA > 0, databaseAA, n))
        If evalue > Math.Max(DEFAULT_SEARCH_EVALUE, config.EvalueThreshold) Then Return Nothing

        Dim hit As New HomologyHit()
        hit.TargetLength = n
        hit.Score = bitscore
        hit.Evalue = evalue
        hit.Identity = identity
        hit.AlignStartQuery = Math.Max(0, ti)
        hit.AlignEndQuery = Math.Max(0, maxI - 1)
        hit.AlignStartTarget = Math.Max(0, tj)
        hit.AlignEndTarget = Math.Max(0, maxJ - 1)
        If hit.AlignStartQuery > hit.AlignEndQuery Then
            Dim t = hit.AlignStartQuery : hit.AlignStartQuery = hit.AlignEndQuery : hit.AlignEndQuery = t
        End If
        If hit.AlignStartTarget > hit.AlignEndTarget Then
            Dim t = hit.AlignStartTarget : hit.AlignStartTarget = hit.AlignEndTarget : hit.AlignEndTarget = t
        End If
        hit.AlignedQuery = alignedQuery
        hit.AlignedTarget = alignedTarget
        Return hit
    End Function

    Private Shared Function ReverseString(sb As StringBuilder) As String
        Dim len = sb.Length
        Dim chars(len - 1) As Char
        For i As Integer = 0 To len - 1
            chars(i) = sb(len - 1 - i)
        Next
        Return New String(chars)
    End Function

    ''' <summary>Compute bit score from raw alignment score</summary>
    Public Shared Function ComputeBitScore(rawScore As Double, queryLen As Integer, targetLen As Integer) As Double
        ' Karlin-Altschul parameters for BLOSUM62 gap 11/1: lambda ~ 0.267, K ~ 0.041
        Const lambda As Double = 0.267
        Const K As Double = 0.041
        If rawScore <= 0 Then Return 0
        Return (lambda * rawScore - Math.Log(K)) / Math.Log(2)
    End Function

    ''' <summary>Compute E-value from bit score</summary>
    Public Shared Function ComputeEValue(bitScore As Double, queryLen As Integer, targetLen As Integer) As Double
        If bitScore <= 0 Then Return Double.MaxValue
        ' E = m * n * 2^(-bitscore), where m = query length and n = database/search space size
        Dim searchSpace = CDbl(queryLen) * CDbl(targetLen)
        Return searchSpace * Math.Pow(2.0, -bitScore)
    End Function

End Class
