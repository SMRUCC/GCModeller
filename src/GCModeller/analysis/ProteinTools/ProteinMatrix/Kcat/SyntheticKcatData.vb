Imports System.Linq
Imports System.Text

Namespace Kcat

    ''' <summary>
    ''' 合成酶催化反应样本生成器：用于在没有真实标注数据的阶段验证整条三路编码与集成融合流水线。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 蛋白质序列由「背景随机序列 + 植入基序」构成，背景序列的疏水残基比例随机取值，
    ''' 基序从固定的基序库中挑选并以随机次数植入，因此序列的局部模式与整体组成都带有可学习的信号。
    ''' </para>
    ''' <para>
    ''' 反应由固定的反应库挑选，每条记录同时给出底物与产物的 SMILES、反应方向与 EC 号；
    ''' 标签由一个显式的线性公式生成（基序计数、疏水比例、底物与产物的官能团统计、反应方向），
    ''' 再叠加较小的对数正态噪声，保证存在可恢复的真实关系，但不会简单到可以靠常量预测通过。
    ''' </para>
    ''' <para>
    ''' 反应库覆盖 EC 1 ~ EC 7 全部七个一级分类，且同时包含可逆与不可逆反应，
    ''' 因此方向分类器与 EC 分类器都能获得两个以上的类别。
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

        ''' <summary>合成反应库：覆盖 EC 1 ~ EC 7，并同时包含可逆与不可逆反应。</summary>
        Public Shared ReadOnly Reactions As SyntheticReaction() = New SyntheticReaction() {
            New SyntheticReaction With {
                .Name = "alcohol-dehydrogenase", .Substrate = "CCO", .Product = "CC=O",
                .Direction = 1, .EcNumber = "1.1.1.1",
                .SubAromatic = 0, .SubCarboxyl = 0, .SubHydroxyl = 1, .SubSize = 3,
                .ProAromatic = 0, .ProCarboxyl = 0, .ProHydroxyl = 0, .ProSize = 3
            },
            New SyntheticReaction With {
                .Name = "lactate-dehydrogenase", .Substrate = "CC(O)C(=O)O", .Product = "CC(=O)C(=O)O",
                .Direction = 1, .EcNumber = "1.1.1.27",
                .SubAromatic = 0, .SubCarboxyl = 1, .SubHydroxyl = 1, .SubSize = 6,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 0, .ProSize = 6
            },
            New SyntheticReaction With {
                .Name = "acetate-kinase", .Substrate = "CC(=O)O", .Product = "CC(=O)OP(=O)(O)O",
                .Direction = 1, .EcNumber = "2.7.2.1",
                .SubAromatic = 0, .SubCarboxyl = 1, .SubHydroxyl = 0, .SubSize = 4,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 2, .ProSize = 8
            },
            New SyntheticReaction With {
                .Name = "alcohol-acyltransferase", .Substrate = "CC(=O)O", .Product = "CC(=O)OCC",
                .Direction = 0, .EcNumber = "2.3.1.84",
                .SubAromatic = 0, .SubCarboxyl = 1, .SubHydroxyl = 0, .SubSize = 4,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 0, .ProSize = 6
            },
            New SyntheticReaction With {
                .Name = "esterase", .Substrate = "CC(=O)OC", .Product = "CC(=O)O.CO",
                .Direction = 1, .EcNumber = "3.1.1.1",
                .SubAromatic = 0, .SubCarboxyl = 1, .SubHydroxyl = 0, .SubSize = 5,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 1, .ProSize = 6
            },
            New SyntheticReaction With {
                .Name = "urease", .Substrate = "NC(N)=O", .Product = "N.O=C=O",
                .Direction = 1, .EcNumber = "3.5.1.5",
                .SubAromatic = 0, .SubCarboxyl = 0, .SubHydroxyl = 0, .SubSize = 4,
                .ProAromatic = 0, .ProCarboxyl = 0, .ProHydroxyl = 0, .ProSize = 4
            },
            New SyntheticReaction With {
                .Name = "fumarase", .Substrate = "OC(=O)C=CC(=O)O", .Product = "OC(=O)CC(O)C(=O)O",
                .Direction = 0, .EcNumber = "4.2.1.2",
                .SubAromatic = 0, .SubCarboxyl = 2, .SubHydroxyl = 0, .SubSize = 8,
                .ProAromatic = 0, .ProCarboxyl = 2, .ProHydroxyl = 1, .ProSize = 9
            },
            New SyntheticReaction With {
                .Name = "citrate-lyase", .Substrate = "OC(=O)CC(O)(CC(=O)O)C(=O)O", .Product = "OC(=O)CC(=O)C(=O)O",
                .Direction = 1, .EcNumber = "4.1.3.6",
                .SubAromatic = 0, .SubCarboxyl = 3, .SubHydroxyl = 1, .SubSize = 13,
                .ProAromatic = 0, .ProCarboxyl = 2, .ProHydroxyl = 0, .ProSize = 8
            },
            New SyntheticReaction With {
                .Name = "glucose-isomerase", .Substrate = "OCC(O)C(O)C(O)C(O)CO", .Product = "OCC(=O)C(O)C(O)CO",
                .Direction = 0, .EcNumber = "5.3.1.5",
                .SubAromatic = 0, .SubCarboxyl = 0, .SubHydroxyl = 6, .SubSize = 12,
                .ProAromatic = 0, .ProCarboxyl = 0, .ProHydroxyl = 5, .ProSize = 12
            },
            New SyntheticReaction With {
                .Name = "keto-enol-isomerase", .Substrate = "CC(=O)C", .Product = "CC(O)=C",
                .Direction = 0, .EcNumber = "5.3.2.1",
                .SubAromatic = 0, .SubCarboxyl = 0, .SubHydroxyl = 0, .SubSize = 4,
                .ProAromatic = 0, .ProCarboxyl = 0, .ProHydroxyl = 1, .ProSize = 4
            },
            New SyntheticReaction With {
                .Name = "asparagine-synthase", .Substrate = "OC(=O)CC(=O)O", .Product = "NC(=O)CC(=O)O",
                .Direction = 1, .EcNumber = "6.3.1.1",
                .SubAromatic = 0, .SubCarboxyl = 2, .SubHydroxyl = 0, .SubSize = 8,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 0, .ProSize = 8
            },
            New SyntheticReaction With {
                .Name = "asparagine-ligase", .Substrate = "OC(=O)CC(N)C(=O)O", .Product = "NC(=O)CC(N)C(=O)O",
                .Direction = 1, .EcNumber = "6.3.5.4",
                .SubAromatic = 0, .SubCarboxyl = 2, .SubHydroxyl = 0, .SubSize = 9,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 0, .ProSize = 9
            },
            New SyntheticReaction With {
                .Name = "aspartate-translocase", .Substrate = "OC(=O)CC(N)C(=O)O", .Product = "OC(=O)CC(N)C(=O)O",
                .Direction = 1, .EcNumber = "7.1.1.1",
                .SubAromatic = 0, .SubCarboxyl = 2, .SubHydroxyl = 0, .SubSize = 9,
                .ProAromatic = 0, .ProCarboxyl = 2, .ProHydroxyl = 0, .ProSize = 9
            },
            New SyntheticReaction With {
                .Name = "fatty-acid-translocase", .Substrate = "CCCCCCCC(=O)O", .Product = "CCCCCCCC(=O)O",
                .Direction = 0, .EcNumber = "7.6.2.2",
                .SubAromatic = 0, .SubCarboxyl = 1, .SubHydroxyl = 0, .SubSize = 10,
                .ProAromatic = 0, .ProCarboxyl = 1, .ProHydroxyl = 0, .ProSize = 10
            }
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
            Dim motifKinds As Integer = 1 + random.Next(2)

            For k As Integer = 1 To motifKinds
                Dim motifIndex As Integer = random.Next(Motifs.Length)
                Dim motif As String = Motifs(motifIndex)
                Dim repeats As Integer = 1 + random.Next(4)

                For r As Integer = 1 To repeats
                    If buffer.Length <= motif.Length Then Exit For

                    Dim position As Integer = random.Next(0, buffer.Length - motif.Length)

                    Call buffer.Remove(position, motif.Length)
                    Call buffer.Insert(position, motif)
                Next
            Next

            Dim sequence As String = buffer.ToString()
            Dim reaction As SyntheticReaction = Reactions(random.Next(Reactions.Length))

            Dim motifCount As Integer = Motifs.Sum(Function(m) countOccurrences(sequence, m))
            Dim hydrophobic As Double = hydrophobicFraction(sequence)

            Dim logKcat As Double = 0.70 + 0.10 * motifCount + 0.90 * (hydrophobic - 0.38) +
                                    0.16 * reaction.SubAromatic + 0.10 * reaction.SubCarboxyl -
                                    0.08 * reaction.SubHydroxyl +
                                    0.12 * reaction.ProAromatic + 0.08 * reaction.ProCarboxyl -
                                    0.06 * reaction.ProHydroxyl +
                                    0.06 * reaction.Direction +
                                    gaussian(random) * 0.05

            Dim logKm As Double = -0.90 - 0.06 * motifCount +
                                  0.09 * reaction.SubHydroxyl + 0.02 * reaction.SubSize +
                                  0.05 * reaction.ProHydroxyl - 0.01 * reaction.ProSize +
                                  gaussian(random) * 0.05

            Dim logVmax As Double = logKcat + 0.45 + 0.02 * reaction.SubSize -
                                    0.015 * reaction.ProSize + gaussian(random) * 0.05

            Return New KcatSample With {
                .ID = $"syn{index:D5}",
                .ProteinId = $"enzyme_{index:D5}",
                .Sequence = sequence,
                .Smiles = reaction.Substrate,
                .ProductSmiles = reaction.Product,
                .Direction = reaction.Direction,
                .EcNumber = reaction.EcNumber,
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
    ''' 合成数据使用的一条反应记录：底物与产物的 SMILES、反应方向、EC 号，
    ''' 以及用于生成标签的官能团统计。
    ''' </summary>
    Public Class SyntheticReaction

        ''' <summary>反应名称，仅用于诊断输出。</summary>
        Public Property Name As String

        ''' <summary>底物的 SMILES 结构式。</summary>
        Public Property Substrate As String

        ''' <summary>产物的 SMILES 结构式。</summary>
        Public Property Product As String

        ''' <summary>反应方向：0 可逆、1 不可逆。</summary>
        Public Property Direction As Integer

        ''' <summary>EC 号。</summary>
        Public Property EcNumber As String

        ''' <summary>底物的芳香环数量。</summary>
        Public Property SubAromatic As Integer

        ''' <summary>底物的羧基数量。</summary>
        Public Property SubCarboxyl As Integer

        ''' <summary>底物的羟基数量。</summary>
        Public Property SubHydroxyl As Integer

        ''' <summary>底物的重原子数量。</summary>
        Public Property SubSize As Integer

        ''' <summary>产物的芳香环数量。</summary>
        Public Property ProAromatic As Integer

        ''' <summary>产物的羧基数量。</summary>
        Public Property ProCarboxyl As Integer

        ''' <summary>产物的羟基数量。</summary>
        Public Property ProHydroxyl As Integer

        ''' <summary>产物的重原子数量。</summary>
        Public Property ProSize As Integer

        ''' <summary>EC 一级分类号。</summary>
        Public ReadOnly Property EcLevel1 As Integer
            Get
                Return KcatTargetEncoder.EcLevel1Of(EcNumber)
            End Get
        End Property

        ''' <summary>返回反应的可读描述。</summary>
        ''' <returns>包含名称、EC 号与方向的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Name} EC={EcNumber} direction={Direction} {Substrate} -> {Product}"
        End Function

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
