Imports System.Globalization
Imports System.Linq
Imports System.Text
Imports SMRUCC.genomics.Analysis.CataPro.Features
Imports SMRUCC.genomics.Molecule.SMILES
Imports SMRUCC.genomics.Molecule.SMILES.Graph

Namespace LightKcat

    ''' <summary>
    ''' 把蛋白序列和底物 SMILES 编码为固定长度的特征向量。
    ''' 该编码器不依赖 T5、Torch 或产物的 SMILES，特征维度由 <see cref="LightKcatFeatureOptions"/> 决定。
    ''' </summary>
    Public Class LightKcatFeatureEncoder

        Public Const AminoAcidAlphabet As String = "ARNDCQEGHILKMFPSTWYV"

        Private Const ProteinHeader As Integer = 80
        Private Const ReducedDipeptides As Integer = 49
        Private Const FullDipeptides As Integer = 400
        Private Const MoleculeDescriptors As Integer = 24
        Private Const MoleculeCacheCapacity As Integer = 8192

        Private Shared ReadOnly Hydrophobicity As Double() =
            New Double() {1.8, -4.5, -3.5, -3.5, 2.5, -3.5, -3.5, -0.4, -3.2, 4.5, 3.8, -3.9, 1.9, 2.8, -1.6, -0.8, -0.7, -0.9, -1.3, 4.2}

        Private Shared ReadOnly ResidueVolume As Double() =
            New Double() {88.6, 173.4, 114.1, 111.1, 108.5, 143.8, 138.4, 60.1, 153.2, 166.7, 166.7, 168.6, 162.9, 189.9, 112.7, 89.0, 116.1, 227.8, 193.6, 140.0}

        Private Shared ReadOnly Polarity As Double() =
            New Double() {8.1, 10.5, 11.6, 13.0, 5.5, 10.5, 12.3, 9.0, 10.4, 5.2, 4.9, 11.3, 5.7, 5.2, 8.0, 9.2, 8.6, 5.4, 6.2, 5.9}

        Private Shared ReadOnly ResidueCharge As Double() =
            New Double() {0, 1, 0, -1, 0, 0, -1, 0, 0, 0, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0}

        Private Shared ReadOnly Aromaticity As Double() =
            New Double() {0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 1, 1, 0}

        ''' <summary>编码配置。</summary>
        Public ReadOnly Property Options As LightKcatFeatureOptions

        ''' <summary>蛋白序列特征维度。</summary>
        Public ReadOnly Property ProteinDimension As Integer

        ''' <summary>底物分子特征维度。</summary>
        Public ReadOnly Property MoleculeDimension As Integer

        ''' <summary>编码后的总特征维度。</summary>
        Public ReadOnly Property FeatureDimension As Integer

        Private ReadOnly _moleculeCache As New Dictionary(Of String, Double())()

        ''' <summary>创建特征编码器。</summary>
        Public Sub New(Optional options As LightKcatFeatureOptions = Nothing)
            Me.Options = If(options, New LightKcatFeatureOptions())

            Dim [error] As String = Nothing
            If Not Me.Options.Validate([error]) Then Throw New ArgumentException([error])

            Me.ProteinDimension = ProteinHeader +
                                  If(Me.Options.IncludeFullDipeptide, FullDipeptides, 0) +
                                  Me.Options.KmerBits
            Me.MoleculeDimension = MoleculeDescriptors +
                                   Me.Options.FingerprintBits +
                                   If(Me.Options.IncludeMaccs, MaccsFingerprint.Dimension, 0)
            Me.FeatureDimension = Me.ProteinDimension + Me.MoleculeDimension
        End Sub

        ''' <summary>
        ''' 仅编码蛋白序列特征，供固定底物的批量评分复用。
        ''' </summary>
        Public Function EncodeProteinFeature(sequence As String, ByRef [error] As String) As Double()
            Return encodeProtein(sequence, [error])
        End Function

        ''' <summary>
        ''' 仅编码底物分子特征，供固定底物的批量评分预先计算一次。
        ''' </summary>
        Public Function EncodeMoleculeFeature(smiles As String, ByRef [error] As String) As Double()
            Return encodeMolecule(smiles, [error])
        End Function

        ''' <summary>
        ''' 同时编码蛋白序列和底物 SMILES；任一解析失败时返回 False。
        ''' </summary>
        Public Function TryEncode(sequence As String, smiles As String,
                                  ByRef vector As Double(), ByRef [error] As String) As Boolean
            Dim protein As Double() = encodeProtein(sequence, [error])
            If protein Is Nothing Then Return False

            Dim molecule As Double() = encodeMolecule(smiles, [error])
            If molecule Is Nothing Then Return False

            vector = New Double(FeatureDimension - 1) {}
            Array.Copy(protein, 0, vector, 0, ProteinDimension)
            Array.Copy(molecule, 0, vector, ProteinDimension, MoleculeDimension)
            Return True
        End Function

        ''' <summary>批量编码，失败的行留空并返回失败下标。</summary>
        Public Function EncodeBatch(sequences As String(), smiles As String(),
                                    ByRef failed As Integer()) As Double()()
            Dim result(sequences.Length - 1)() As Double
            Dim errors As New List(Of Integer)

            For i As Integer = 0 To sequences.Length - 1
                Dim [error] As String = Nothing
                Dim vector As Double() = Nothing

                If TryEncode(sequences(i), smiles(i), vector, [error]) Then
                    result(i) = vector
                Else
                    result(i) = Nothing
                    Call errors.Add(i)
                End If
            Next

            failed = errors.ToArray()
            Return result
        End Function

        ''' <summary>清空底物特征缓存。</summary>
        Public Sub ClearCache()
            SyncLock _moleculeCache
                _moleculeCache.Clear()
            End SyncLock
        End Sub

        Private Function encodeProtein(sequence As String, ByRef [error] As String) As Double()
            If String.IsNullOrWhiteSpace(sequence) Then
                [error] = "蛋白质序列为空"
                Return Nothing
            End If

            Dim residues As New List(Of Char)

            For Each ch As Char In sequence.ToUpperInvariant()
                If Char.IsLetter(ch) Then Call residues.Add(ch)
            Next

            If residues.Count = 0 Then
                [error] = "蛋白质序列中没有有效氨基酸"
                Return Nothing
            End If

            Dim counts(19) As Double
            Dim valid As Integer = 0
            Dim values As New List(Of Integer)

            For Each residue As Char In residues
                Dim index As Integer = AminoAcidAlphabet.IndexOf(residue)

                If index >= 0 Then
                    counts(index) += 1.0
                    valid += 1
                    Call values.Add(index)
                Else
                    Call values.Add(-1)
                End If
            Next

            If valid = 0 Then
                [error] = "蛋白质序列不包含标准氨基酸"
                Return Nothing
            End If

            Dim features(ProteinDimension - 1) As Double
            features(0) = Math.Log(1.0 + residues.Count)

            For i As Integer = 0 To 19
                features(1 + i) = counts(i) / valid
            Next

            Dim propertyValues As Double()() = {Hydrophobicity, ResidueVolume, Polarity, ResidueCharge, Aromaticity}

            For p As Integer = 0 To 4
                Dim sum As Double = 0
                Dim count As Integer = 0

                For Each index As Integer In values
                    If index >= 0 Then
                        sum += propertyValues(p)(index)
                        count += 1
                    End If
                Next

                Dim mean As Double = If(count > 0, sum / count, 0.0)
                Dim acc As Double = 0

                For Each index As Integer In values
                    If index >= 0 Then
                        acc += (propertyValues(p)(index) - mean) ^ 2
                    End If
                Next

                features(21 + p) = mean
                features(26 + p) = If(count > 0, Math.Sqrt(acc / count), 0.0)
            Next

            Dim dipeptides(ReducedDipeptides - 1) As Double
            Dim pairs As Integer = 0

            For i As Integer = 0 To values.Count - 2
                Dim g1 As Integer = reducedGroup(values(i))
                Dim g2 As Integer = reducedGroup(values(i + 1))

                If g1 >= 0 AndAlso g2 >= 0 Then
                    dipeptides(g1 * 7 + g2) += 1.0
                    pairs += 1
                End If
            Next

            For i As Integer = 0 To ReducedDipeptides - 1
                features(31 + i) = If(pairs > 0, dipeptides(i) / pairs, 0.0)
            Next

            Dim offset As Integer = ProteinHeader

            If Options.IncludeFullDipeptide Then
                Dim full(FullDipeptides - 1) As Double
                Dim fullPairs As Integer = 0

                For i As Integer = 0 To values.Count - 2
                    Dim a As Integer = values(i)
                    Dim b As Integer = values(i + 1)

                    If a >= 0 AndAlso b >= 0 Then
                        full(a * 20 + b) += 1.0
                        fullPairs += 1
                    End If
                Next

                For i As Integer = 0 To FullDipeptides - 1
                    features(offset + i) = If(fullPairs > 0, full(i) / fullPairs, 0.0)
                Next

                offset += FullDipeptides
            End If

            Dim kmerSize As Integer = Options.KmerSize
            Dim kmerCount As Integer = 0

            For i As Integer = 0 To values.Count - kmerSize
                Dim ok As Boolean = True
                Dim key As New StringBuilder(kmerSize)

                For j As Integer = 0 To kmerSize - 1
                    Dim index As Integer = values(i + j)

                    If index < 0 Then
                        ok = False
                        Exit For
                    End If

                    Call key.Append(AminoAcidAlphabet(index))
                Next

                If Not ok Then Continue For

                Dim h As Long = stableHash(key.ToString())
                Dim bucket As Integer = CInt(h Mod Options.KmerBits)
                Dim sign As Double = If(((h \ Options.KmerBits) Mod 2) = 0, 1.0, -1.0)

                features(offset + bucket) += sign
                kmerCount += 1
            Next

            If kmerCount > 0 Then
                For i As Integer = 0 To Options.KmerBits - 1
                    features(offset + i) /= kmerCount
                Next
            End If

            Return features
        End Function

        Private Function encodeMolecule(smiles As String, ByRef [error] As String) As Double()
            If String.IsNullOrWhiteSpace(smiles) Then
                [error] = "底物 SMILES 为空"
                Return Nothing
            End If

            Dim key As String = smiles.Trim()

            SyncLock _moleculeCache
                Dim cached As Double() = Nothing

                If _moleculeCache.TryGetValue(key, cached) Then
                    Return DirectCast(cached.Clone(), Double())
                End If
            End SyncLock

            Dim computed As Double() = computeMolecule(key, [error])

            If computed IsNot Nothing Then
                SyncLock _moleculeCache
                    If _moleculeCache.Count >= MoleculeCacheCapacity Then _moleculeCache.Clear()
                    _moleculeCache(key) = DirectCast(computed.Clone(), Double())
                End SyncLock
            End If

            Return computed
        End Function

        Private Function computeMolecule(smiles As String, ByRef [error] As String) As Double()
            Dim mol As MoleculeGraph

            Try
                mol = MoleculeIO.ParseSmiles(smiles)
            Catch ex As Exception
                [error] = $"SMILES 解析失败：{ex.Message}"
                Return Nothing
            End Try

            If mol Is Nothing OrElse mol.AtomCount = 0 Then
                [error] = "SMILES 解析结果为空分子"
                Return Nothing
            End If

            Try
                Dim atoms As List(Of Atom) = mol.Atoms
                Dim n As Integer = atoms.Count
                Dim heavy As Integer = atoms.Where(Function(a) Not String.Equals(a.Element, "H", StringComparison.OrdinalIgnoreCase)).Count()
                Dim bonds As List(Of Bond) = mol.Bonds
                Dim rings As Integer = 0

                Try
                    rings = mol.Rings().Count
                Catch
                    rings = 0
                End Try

                Dim features(MoleculeDimension - 1) As Double
                features(0) = Math.Log(1.0 + n)
                features(1) = Math.Log(1.0 + heavy)
                features(2) = Math.Log(1.0 + bonds.Count)
                features(3) = Math.Log(1.0 + rings)

                Dim mw As Double = 0

                Try
                    mw = mol.MolecularWeight()
                Catch
                    mw = 0
                End Try

                features(4) = mw / 100.0

                Dim carbons As Integer = 0, nitrogens As Integer = 0, oxygens As Integer = 0
                Dim sulfurs As Integer = 0, phosphors As Integer = 0, halogens As Integer = 0
                Dim others As Integer = 0, aromatics As Integer = 0
                Dim degreeSum As Double = 0
                Dim absCharge As Double = 0
                Dim netCharge As Double = 0
                Dim donors As Integer = 0, acceptors As Integer = 0

                For Each atom As Atom In atoms
                    Dim element As String = If(atom.Element, "").ToUpperInvariant()
                    Dim isHydrogen As Boolean = element = "H"

                    If Not isHydrogen Then
                        Select Case element
                            Case "C"
                                carbons += 1
                            Case "N"
                                nitrogens += 1
                                acceptors += 1
                                If safeTotalH(mol, atom.Index) > 0 Then donors += 1
                            Case "O"
                                oxygens += 1
                                acceptors += 1
                                If safeTotalH(mol, atom.Index) > 0 Then donors += 1
                            Case "S"
                                sulfurs += 1
                            Case "P"
                                phosphors += 1
                            Case "F", "CL", "BR", "I"
                                halogens += 1
                            Case Else
                                others += 1
                        End Select
                    End If

                    If atom.IsAromatic Then aromatics += 1

                    Try
                        degreeSum += mol.Degree(atom.Index)
                    Catch
                    End Try

                    absCharge += Math.Abs(atom.Charge)
                    netCharge += atom.Charge
                Next

                Dim denominator As Double = Math.Max(1, heavy)

                features(5) = carbons / denominator
                features(6) = nitrogens / denominator
                features(7) = oxygens / denominator
                features(8) = sulfurs / denominator
                features(9) = phosphors / denominator
                features(10) = halogens / denominator
                features(11) = others / denominator
                features(12) = aromatics / Math.Max(1, n)
                features(13) = degreeSum / Math.Max(1, n) / 4.0

                Dim doubleBonds As Integer = 0
                Dim tripleBonds As Integer = 0
                Dim aromaticBonds As Integer = 0
                Dim orderSum As Double = 0

                For Each bond As Bond In bonds
                    orderSum += bond.order
                    If bond.order >= 2.5 AndAlso bond.order < 3.5 Then tripleBonds += 1
                    If bond.order >= 1.5 AndAlso bond.order < 2.5 Then doubleBonds += 1
                    If bond.IsAromatic Then aromaticBonds += 1
                Next

                features(14) = If(bonds.Count > 0, orderSum / bonds.Count / 3.0, 0.0)
                features(15) = If(bonds.Count > 0, doubleBonds / bonds.Count, 0.0)
                features(16) = If(bonds.Count > 0, tripleBonds / bonds.Count, 0.0)
                features(17) = If(bonds.Count > 0, aromaticBonds / bonds.Count, 0.0)
                features(18) = absCharge / Math.Max(1, n)
                features(19) = netCharge / Math.Max(1, n)
                features(20) = donors / denominator
                features(21) = acceptors / denominator
                features(22) = (nitrogens + oxygens + sulfurs + phosphors + halogens + others) / denominator

                Dim components As Integer = 1
                Try
                    components = Math.Max(1, mol.Components().Count)
                Catch
                End Try

                features(23) = components / Math.Max(1, n)

                Dim labels(n - 1) As String

                For i As Integer = 0 To n - 1
                    Dim atom As Atom = atoms(i)
                    Dim degree As Integer = 0

                    Try
                        degree = mol.Degree(i)
                    Catch
                    End Try

                    labels(i) = String.Join("|",
                        If(atom.Element, "").ToUpperInvariant(),
                        degree.ToString(CultureInfo.InvariantCulture),
                        atom.Charge.ToString(CultureInfo.InvariantCulture),
                        If(atom.IsAromatic, "1", "0"),
                        Math.Min(4, safeTotalH(mol, i)).ToString(CultureInfo.InvariantCulture))
                Next

                Dim radius As Integer = Math.Max(0, Options.FingerprintRadius)

                For round As Integer = 0 To radius
                    Dim nextLabels(n - 1) As String

                    For i As Integer = 0 To n - 1
                        Dim neighbors As New List(Of String)

                        Try
                            For Each nb In mol.Neighbors(i)
                                Dim order As String = nb.order.ToString("F1", CultureInfo.InvariantCulture)
                                Call neighbors.Add(order & ":" & labels(nb.neighbor))
                            Next
                        Catch
                        End Try

                        Call neighbors.Sort()
                        Dim key As String = labels(i) & "[" & String.Join(",", neighbors) & "]"
                        Dim h As Long = stableHash(key)
                        Dim bit As Integer = CInt(h Mod Options.FingerprintBits)

                        features(MoleculeDescriptors + bit) = 1.0
                        nextLabels(i) = h.ToString(CultureInfo.InvariantCulture)
                    Next

                    labels = nextLabels
                Next

                If Options.IncludeMaccs Then
                    Dim maccs As Double() = MaccsFingerprint.Compute(smiles)
                    Call Array.Copy(maccs, 0, features,
                                    MoleculeDescriptors + Options.FingerprintBits,
                                    MaccsFingerprint.Dimension)
                End If

                Return features
            Catch ex As Exception
                [error] = $"分子特征计算失败：{ex.Message}"
                Return Nothing
            End Try
        End Function

        Private Shared Function safeTotalH(mol As MoleculeGraph, index As Integer) As Integer
            Try
                Return mol.TotalH(index)
            Catch
                Return 0
            End Try
        End Function

        Private Shared Function reducedGroup(index As Integer) As Integer
            If index < 0 Then Return -1

            Select Case AminoAcidAlphabet(index)
                Case "A", "G", "P", "S", "T"
                    Return 0
                Case "I", "L", "M", "V"
                    Return 1
                Case "F", "W", "Y"
                    Return 2
                Case "D", "E"
                    Return 3
                Case "K", "R", "H"
                    Return 4
                Case "N", "Q"
                    Return 5
                Case "C"
                    Return 6
                Case Else
                    Return -1
            End Select
        End Function

        ''' <summary>
        ''' 稳定哈希，不依赖运行时字符串哈希的随机种子。
        ''' </summary>
        Private Shared Function stableHash(text As String) As Long
            Dim h As Long = 2166136261L Mod 2147483647L

            For Each ch As Char In text
                h = (h * 131L + AscW(ch)) Mod 2147483647L
            Next

            Return h
        End Function

    End Class

End Namespace
