Imports System.Linq
Imports System.Text

Namespace Kcat

    ''' <summary>
    ''' 合成酶催化样本生成器：用于在没有真实标注数据的阶段验证整条融合流水线。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 蛋白质序列由「背景随机序列 + 植入基序」构成，背景序列的疏水残基比例随机取值，
    ''' 基序从固定的基序库中挑选并以随机次数植入，因此序列的局部模式与整体组成都带有可学习的信号。
    ''' </para>
    ''' <para>
    ''' 标签由一个显式的线性公式生成（基序计数、疏水比例、底物官能团统计），
    ''' 再叠加较小的对数正态噪声，保证存在可恢复的真实关系，但不会简单到可以靠常量预测通过。
    ''' </para>
    ''' </remarks>
    Public Class SyntheticKcatData

        ''' <summary>疏水性氨基酸集合。</summary>
        Private Shared ReadOnly Hydrophobic As Char() = "AVILMFWYC".ToCharArray()

        ''' <summary>亲水性氨基酸集合。</summary>
        Private Shared ReadOnly Hydrophilic As Char() = "RNDQEHKPSTG".ToCharArray()

        ''' <summary>植入用基序库，每个基序长度相同，便于统计出现次数。</summary>
        Public Shared ReadOnly Motifs As String() = New String() {
            "GGTGGSGGTG",
            "KDELKDELKD",
            "HHDDHHDDHH",
            "CCPPCCPPCC",
            "WWRRWWRRWW"
        }

        ''' <summary>底物库，包含 SMILES 与用于生成标签的官能团统计。</summary>
        Public Shared ReadOnly Substrates As SyntheticSubstrate() = New SyntheticSubstrate() {
            New SyntheticSubstrate With {.Smiles = "CC(=O)O", .Aromatic = 0, .Carboxyl = 1, .Hydroxyl = 0, .Size = 4},
            New SyntheticSubstrate With {.Smiles = "OCC(O)C(O)C(O)C(O)CO", .Aromatic = 0, .Carboxyl = 0, .Hydroxyl = 6, .Size = 12},
            New SyntheticSubstrate With {.Smiles = "c1ccccc1O", .Aromatic = 1, .Carboxyl = 0, .Hydroxyl = 1, .Size = 7},
            New SyntheticSubstrate With {.Smiles = "c1ccc(cc1)C(=O)O", .Aromatic = 1, .Carboxyl = 1, .Hydroxyl = 0, .Size = 9},
            New SyntheticSubstrate With {.Smiles = "CCCCO", .Aromatic = 0, .Carboxyl = 0, .Hydroxyl = 1, .Size = 5},
            New SyntheticSubstrate With {.Smiles = "CC(=O)C", .Aromatic = 0, .Carboxyl = 0, .Hydroxyl = 0, .Size = 4},
            New SyntheticSubstrate With {.Smiles = "N[C@@H](C)C(=O)O", .Aromatic = 0, .Carboxyl = 1, .Hydroxyl = 0, .Size = 6},
            New SyntheticSubstrate With {.Smiles = "O=C(O)CC(O)(CC(=O)O)C(=O)O", .Aromatic = 0, .Carboxyl = 3, .Hydroxyl = 1, .Size = 13},
            New SyntheticSubstrate With {.Smiles = "c1ccc2ccccc2c1", .Aromatic = 2, .Carboxyl = 0, .Hydroxyl = 0, .Size = 10},
            New SyntheticSubstrate With {.Smiles = "Nc1ccccc1", .Aromatic = 1, .Carboxyl = 0, .Hydroxyl = 0, .Size = 7},
            New SyntheticSubstrate With {.Smiles = "OC(=O)C=CC(=O)O", .Aromatic = 0, .Carboxyl = 2, .Hydroxyl = 0, .Size = 8},
            New SyntheticSubstrate With {.Smiles = "CCO", .Aromatic = 0, .Carboxyl = 0, .Hydroxyl = 1, .Size = 3}
        }

        ''' <summary>
        ''' 生成指定数量的可复现合成样本。
        ''' </summary>
        ''' <param name="count">样本数量。</param>
        ''' <param name="seed">随机种子。</param>
        ''' <returns>合成样本列表。</returns>
        Public Shared Function Generate(count As Integer, Optional seed As Integer = 20261129) As List(Of KcatSample)
            If count < 1 Then
                Throw New ArgumentOutOfRangeException(NameOf(count), "样本数量必须大于零")
            End If

            Dim random As New Random(seed)
            Dim samples As New List(Of KcatSample)(count)

            For i As Integer = 1 To count
                Dim sample As KcatSample = GenerateOne(random, i)

                Call samples.Add(sample)
            Next

            Return samples
        End Function

        ''' <summary>
        ''' 按给定比例随机划分训练集与测试集。
        ''' </summary>
        ''' <param name="samples">全部样本。</param>
        ''' <param name="testRatio">测试集比例，默认 0.25。</param>
        ''' <param name="seed">划分所用的随机种子。</param>
        ''' <returns>划分结果。</returns>
        Public Shared Function Split(samples As IEnumerable(Of KcatSample), Optional testRatio As Double = 0.25,
                                     Optional seed As Integer = 7) As KcatDataSplit
            If samples Is Nothing Then
                Throw New ArgumentNullException(NameOf(samples))
            End If

            Dim all As KcatSample() = samples.ToArray()
            Dim random As New Random(seed)
            Dim order As Integer() = Enumerable.Range(0, all.Length).ToArray()

            For i As Integer = order.Length - 1 To 1 Step -1
                Dim j As Integer = random.Next(i + 1)
                Dim tmp As Integer = order(i)

                order(i) = order(j)
                order(j) = tmp
            Next

            Dim testCount As Integer = Math.Max(1, CInt(Math.Round(all.Length * testRatio)))
            Dim test As New List(Of KcatSample)(testCount)
            Dim train As New List(Of KcatSample)(all.Length - testCount)

            For k As Integer = 0 To order.Length - 1
                If k < testCount Then
                    Call test.Add(all(order(k)))
                Else
                    Call train.Add(all(order(k)))
                End If
            Next

            Return New KcatDataSplit With {
                .Train = train,
                .Test = test
            }
        End Function

        ''' <summary>生成单条合成样本。</summary>
        Private Shared Function GenerateOne(random As Random, index As Integer) As KcatSample
            Dim hydrophobicRatio As Double = 0.25 + random.NextDouble() * 0.35
            Dim length As Integer = 140 + random.Next(0, 80)
            Dim buffer As New StringBuilder(randomSequence(length, hydrophobicRatio, random))

            ' 随机挑选 1 到 2 个基序，各自植入 1 到 4 次
            Dim motifMask As New HashSet(Of Integer)
            Dim motifKinds As Integer = 1 + random.Next(2)

            For k As Integer = 1 To motifKinds
                Dim motifIndex As Integer = random.Next(Motifs.Length)
                Dim motif As String = Motifs(motifIndex)
                Dim repeats As Integer = 1 + random.Next(4)

                Call motifMask.Add(motifIndex)

                For r As Integer = 1 To repeats
                    If buffer.Length <= motif.Length Then Exit For

                    Dim position As Integer = random.Next(0, buffer.Length - motif.Length)

                    Call buffer.Remove(position, motif.Length)
                    Call buffer.Insert(position, motif)
                Next
            Next

            Dim sequence As String = buffer.ToString()
            Dim substrate As SyntheticSubstrate = Substrates(random.Next(Substrates.Length))

            Dim motifCount As Integer = Motifs.Sum(Function(m) countOccurrences(sequence, m))
            Dim hydrophobic As Double = hydrophobicFraction(sequence)

            Dim logKcat As Double = 0.70 + 0.10 * motifCount + 0.90 * (hydrophobic - 0.38) +
                                    0.16 * substrate.Aromatic + 0.10 * substrate.Carboxyl +
                                    gaussian(random) * 0.05

            Dim logKm As Double = -0.90 - 0.06 * motifCount + 0.09 * substrate.Hydroxyl +
                                  0.02 * substrate.Size +
                                  gaussian(random) * 0.05

            Dim logVmax As Double = logKcat + 0.45 + 0.02 * substrate.Size + gaussian(random) * 0.05

            Return New KcatSample With {
                .ID = $"syn{index:D5}",
                .ProteinId = $"enzyme_{index:D5}",
                .Sequence = sequence,
                .Smiles = substrate.Smiles,
                .Kcat = Math.Pow(10, logKcat),
                .Vmax = Math.Pow(10, logVmax),
                .Km = Math.Pow(10, logKm)
            }
        End Function

        ''' <summary>按目标疏水比例生成一条随机背景序列。</summary>
        Private Shared Function randomSequence(length As Integer, hydrophobicRatio As Double, random As Random) As Char()
            Dim buffer As Char() = New Char(length - 1) {}

            For i As Integer = 0 To length - 1
                If random.NextDouble() < hydrophobicRatio Then
                    buffer(i) = Hydrophobic(random.Next(Hydrophobic.Length))
                Else
                    buffer(i) = Hydrophilic(random.Next(Hydrophilic.Length))
                End If
            Next

            Return buffer
        End Function

        ''' <summary>统计疏水性残基所占比例。</summary>
        Private Shared Function hydrophobicFraction(sequence As String) As Double
            If String.IsNullOrEmpty(sequence) Then Return 0

            Dim count As Integer = sequence.Count(Function(c) Array.IndexOf(Hydrophobic, c) >= 0)

            Return count / CDbl(sequence.Length)
        End Function

        ''' <summary>统计子串在序列中出现的次数（允许重叠）。</summary>
        Private Shared Function countOccurrences(sequence As String, motif As String) As Integer
            If String.IsNullOrEmpty(sequence) OrElse String.IsNullOrEmpty(motif) Then Return 0

            Dim count As Integer = 0
            Dim index As Integer = sequence.IndexOf(motif, StringComparison.Ordinal)

            While index >= 0
                count += 1
                index = sequence.IndexOf(motif, index + 1, StringComparison.Ordinal)
            End While

            Return count
        End Function

        ''' <summary>Box-Muller 变换生成标准正态随机数。</summary>
        Private Shared Function gaussian(random As Random) As Double
            Dim u1 As Double = 1.0 - random.NextDouble()
            Dim u2 As Double = 1.0 - random.NextDouble()

            Return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2)
        End Function

    End Class

    ''' <summary>
    ''' 合成数据使用的底物描述：SMILES 加上用于生成标签的官能团统计。
    ''' </summary>
    Public Class SyntheticSubstrate

        ''' <summary>代谢物的 SMILES 结构式。</summary>
        Public Property Smiles As String

        ''' <summary>芳香环数量。</summary>
        Public Property Aromatic As Integer

        ''' <summary>羧基数量。</summary>
        Public Property Carboxyl As Integer

        ''' <summary>羟基数量。</summary>
        Public Property Hydroxyl As Integer

        ''' <summary>重原子数量。</summary>
        Public Property Size As Integer

    End Class

    ''' <summary>
    ''' 训练集与测试集的划分结果。
    ''' </summary>
    Public Class KcatDataSplit

        ''' <summary>训练样本。</summary>
        Public Property Train As List(Of KcatSample)

        ''' <summary>测试样本。</summary>
        Public Property Test As List(Of KcatSample)

    End Class

End Namespace
