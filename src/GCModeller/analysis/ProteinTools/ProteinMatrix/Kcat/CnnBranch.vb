Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports Microsoft.VisualBasic.MachineLearning.CNN
Imports Microsoft.VisualBasic.MachineLearning.CNN.data
Imports Microsoft.VisualBasic.MachineLearning.CNN.layers
Imports Microsoft.VisualBasic.MachineLearning.CNN.trainers

Namespace Kcat

    ''' <summary>
    ''' 一个 2D 卷积特征提取分支的封装：多层「卷积 + ReLU + 池化」之后接嵌入层与辅助回归层。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 该分支的训练目标与融合层的目标空间一致（已编码的 11 列混合目标），因此卷积核会朝着
    ''' 动力学参数、反应方向与 EC 一级分类相关的局部模式收敛。训练完成之后通过 <see cref="Encode"/>
    ''' 沿图层链前向传播到嵌入层，取出固定维度的特征向量，作为集成融合层的输入。
    ''' </para>
    ''' <para>
    ''' 辅助输出层的维度由 <see cref="TargetCount"/> 决定，且必须大于 1：<c>TrainerAlgorithm.train</c>
    ''' 在标签长度为 1 时会走分类分支并对目标值做 <c>CInt</c> 截断，单元素标签会破坏回归训练。
    ''' </para>
    ''' </remarks>
    Public Class CnnBranch

        ''' <summary>分支名称，用于日志与模型文件命名。</summary>
        Public ReadOnly Property Name As String

        ''' <summary>分支的训练参数。</summary>
        Public ReadOnly Property Options As CnnBranchOptions

        ''' <summary>输入图像的宽度。</summary>
        Public ReadOnly Property InputWidth As Integer

        ''' <summary>输入图像的高度。</summary>
        Public ReadOnly Property InputHeight As Integer

        ''' <summary>输入图像的通道数。</summary>
        Public ReadOnly Property InputChannels As Integer

        ''' <summary>嵌入向量的维度。</summary>
        Public ReadOnly Property EmbeddingSize As Integer
            Get
                Return Options.EmbeddingSize
            End Get
        End Property

        ''' <summary>辅助回归头的输出维度，即目标空间的列数。</summary>
        Public ReadOnly Property TargetCount As Integer

        ''' <summary>用于提取嵌入向量的最后一个图层下标。</summary>
        Public ReadOnly Property EmbeddingLayerIndex As Integer

        ''' <summary>底层的卷积神经网络实例。</summary>
        Public Property Network As ConvolutionalNN

        ''' <summary>
        ''' 写入 <see cref="DataBlock"/> 之前叠加的常数偏移，默认 0.5。
        ''' </summary>
        ''' <remarks>
        ''' <c>DataBlock.addImageData</c> 内部固定执行 <c>v / maxValue - 0.5</c>，会把全零背景压到 <c>-0.5</c>。
        ''' 输入因此带有一个很大的负偏置，卷积输出会被这个常数项主导，ReLU 之后大量神经元永久失活，
        ''' 嵌入退化为常量。预先叠加 0.5 之后网络实际看到的数值重新回到以 0 为背景的正常尺度。
        ''' </remarks>
        Public Property InputShift As Double = 0.5

        Private ReadOnly history As New List(Of Double)

        ''' <summary>每一轮训练之后的平均损失。</summary>
        Public ReadOnly Property LossHistory As IReadOnlyList(Of Double)
            Get
                Return history
            End Get
        End Property

        ''' <summary>创建一个卷积分支。</summary>
        ''' <param name="name">分支名称，例如 <c>enzyme</c>、<c>substrate</c> 或 <c>product</c>。</param>
        ''' <param name="width">输入图像宽度。</param>
        ''' <param name="height">输入图像高度。</param>
        ''' <param name="channels">输入图像通道数。</param>
        ''' <param name="options">CNN 参数。</param>
        ''' <param name="targetCount">
        ''' 辅助回归头的输出维度；小于等于 0 时使用 <see cref="KcatTargetIndex.Count"/>。
        ''' </param>
        Public Sub New(name As String, width As Integer, height As Integer, channels As Integer,
                       Optional options As CnnBranchOptions = Nothing,
                       Optional targetCount As Integer = 0)
            Me.Name = name
            Me.InputWidth = width
            Me.InputHeight = height
            Me.InputChannels = channels
            Me.Options = If(options, New CnnBranchOptions())
            Me.TargetCount = If(targetCount > 0, targetCount, KcatTargetIndex.Count)

            Dim filters As Integer() = Me.Options.ConvFilters
            Dim n As Integer = If(filters Is Nothing, 0, filters.Length)

            ' 图层序列：0=input，(conv, relu, pool) × n，FC(emb)，tanh[dropout]，FC(target)，Regression
            Me.EmbeddingLayerIndex = 3 * n + 2

            Call Build()
        End Sub

        ''' <summary>按当前参数重新构建（并随机初始化）卷积网络。</summary>
        Public Sub Build()
            ' 卷积核的初始化走全局随机数序列，固定种子之后同一配置的训练结果可以复现
            Call Microsoft.VisualBasic.Math.RandomExtensions.SetSeed(Options.Seed)

            Dim builder As New LayerBuilder()

            Call builder.buildInputLayer(New Dimension(InputWidth, InputHeight), InputChannels)

            For Each filters As Integer In Options.ConvFilters
                Call builder.buildConvLayer(Options.KernelSize, filters, Options.Stride, Options.Padding)
                Call builder.buildReLULayer()
                Call builder.buildPoolLayer(Options.PoolSize, Options.PoolSize, padding:=0)
            Next

            Call builder.buildFullyConnectedLayer(Options.EmbeddingSize)
            ' 嵌入层使用 tanh 而不是 ReLU：回归分支在训练初期输出接近常数，
            ' ReLU 会把大量神经元压到 0 并永久失活，导致嵌入退化为常量；tanh 的双极性饱和区
            ' 仍能保留样本间的差异，梯度也不会完全消失。
            Call builder.buildTanhLayer()

            If Options.Dropout > 0 Then
                Call builder.buildDropoutLayer(Options.Dropout)
            End If

            Call builder.buildFullyConnectedLayer(TargetCount)
            Call builder.buildRegressionLayer()

            Me.Network = New ConvolutionalNN(builder)
            Call history.Clear()
        End Sub

        ''' <summary>
        ''' 在预编码的图像张量上训练该分支。
        ''' </summary>
        ''' <param name="images">形状为 [样本数, 扁平图像] 的输入张量。</param>
        ''' <param name="targets">形状为 [样本数, TargetCount] 的已编码目标矩阵。</param>
        ''' <param name="seed">打乱顺序所用的随机种子。</param>
        ''' <param name="log">可选的日志回调。</param>
        ''' <returns>每一轮训练之后的平均损失。</returns>
        Public Function Train(images As Double()(), targets As Double()(),
                              Optional seed As Integer = 42,
                              Optional log As Action(Of String) = Nothing) As Double()
            If images Is Nothing OrElse images.Length = 0 Then
                Throw New ArgumentException("训练图像不能为空", NameOf(images))
            End If
            If images.Length <> targets.Length Then
                Throw New ArgumentException("图像数量与标签数量不一致")
            End If
            If TargetCount <= 1 Then
                Throw New InvalidOperationException(
                    "辅助回归头的输出维度必须大于 1，否则底层训练器会把目标当作类别索引")
            End If
            If targets(0).Length <> TargetCount Then
                Throw New ArgumentException($"分支标签必须为 {TargetCount} 维，实际 {targets(0).Length} 维")
            End If

            Call history.Clear()

            Dim trainer As TrainerAlgorithm

            Select Case Options.Solver
                Case CnnSolver.Adam
                    trainer = New AdamTrainer(Options.BatchSize, Options.L2Decay)
                Case CnnSolver.AdaGrad
                    trainer = New AdaGradTrainer(Options.BatchSize, Options.L2Decay)
                Case Else
                    trainer = New SGDTrainer(Options.BatchSize, Options.L2Decay)
            End Select

            trainer.learning_rate = Options.LearningRate
            trainer.momentum = Options.Momentum
            Call trainer.SetKernel(Network)

            Dim block As New DataBlock(InputWidth, InputHeight, InputChannels, 0)
            Dim random As New Random(seed)
            Dim order As Integer() = Enumerable.Range(0, images.Length).ToArray()
            Dim limit As Integer = If(Options.EpochSampleSize > 0,
                                      Math.Min(Options.EpochSampleSize, images.Length),
                                      images.Length)

            For epoch As Integer = 1 To Options.Epochs
                ' Fisher-Yates 洗牌，保证每个 epoch 的样本顺序不同
                For i As Integer = order.Length - 1 To 1 Step -1
                    Dim j As Integer = random.Next(i + 1)
                    Dim tmp As Integer = order(i)

                    order(i) = order(j)
                    order(j) = tmp
                Next

                Dim loss As Double = 0
                Dim watch As Stopwatch = Stopwatch.StartNew()

                ' 只取洗牌之后的前 limit 条：大样本集时每轮抽样，多轮累计仍覆盖全部样本
                For k As Integer = 0 To limit - 1
                    Dim index As Integer = order(k)

                    Call writeInput(block, images(index))

                    Dim result = trainer.train(block, targets(index), Nothing)

                    loss += result.Loss
                Next

                watch.Stop()

                Dim mean As Double = loss / Math.Max(limit, 1)

                Call history.Add(mean)
                Call log?.Invoke($"[{Name}] epoch {epoch}/{Options.Epochs} loss={mean:G6} " &
                                 $"n={limit} {watch.ElapsedMilliseconds} ms")
            Next

            Return history.ToArray()
        End Function

        ''' <summary>
        ''' 对单张图像提取嵌入特征向量。
        ''' </summary>
        ''' <param name="image">扁平的输入图像。</param>
        ''' <returns>长度为 <see cref="EmbeddingSize"/> 的特征向量。</returns>
        Public Function Encode(image As Double()) As Double()
            Dim block As New DataBlock(InputWidth, InputHeight, InputChannels, 0)

            Call writeInput(block, image)

            Dim act As DataBlock = block

            For i As Integer = 0 To EmbeddingLayerIndex
                act = Network.Layer(i).forward(act, training:=False)
            Next

            Return DirectCast(act.Weights.Clone(), Double())
        End Function

        ''' <summary>对一批图像提取嵌入特征向量。</summary>
        ''' <param name="images">形状为 [样本数, 扁平图像] 的输入张量。</param>
        ''' <returns>形状为 [样本数, EmbeddingSize] 的特征矩阵。</returns>
        Public Function EncodeBatch(images As Double()()) As Double()()
            Dim result As Double()() = New Double(images.Length - 1)() {}

            For i As Integer = 0 To images.Length - 1
                result(i) = Encode(images(i))
            Next

            Return result
        End Function

        ''' <summary>把卷积网络序列化为 CNN 二进制模型文件。</summary>
        ''' <param name="path">目标文件路径。</param>
        Public Sub Save(path As String)
            Dim dir As String = IO.Path.GetDirectoryName(path)

            If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then
                Call Directory.CreateDirectory(dir)
            End If

            Using stream As New FileStream(path, FileMode.Create, FileAccess.Write)
                Call SaveModelCNN.Write(Network, stream)
            End Using
        End Sub

        ''' <summary>从 CNN 二进制模型文件恢复卷积网络。</summary>
        ''' <param name="path">模型文件路径。</param>
        Public Sub Load(path As String)
            If Not File.Exists(path) Then
                Throw New FileNotFoundException("找不到卷积分支模型文件", path)
            End If

            Using stream As New FileStream(path, FileMode.Open, FileAccess.Read)
                Me.Network = ReadModelCNN.Read(stream)
            End Using
        End Sub

        ''' <summary>
        ''' 把一张扁平图像写入输入块：先叠加 <see cref="InputShift"/> 抵消 <c>addImageData</c> 内部的 -0.5 平移。
        ''' </summary>
        ''' <param name="block">目标输入块。</param>
        ''' <param name="image">扁平的输入图像。</param>
        Private Sub writeInput(block As DataBlock, image As Double())
            Dim shifted As Double() = New Double(image.Length - 1) {}

            For i As Integer = 0 To image.Length - 1
                shifted(i) = image(i) + InputShift
            Next

            Call block.addImageData(shifted, 1.0)
        End Sub

        ''' <summary>设置卷积运算使用的并行线程数量。</summary>
        ''' <param name="n">线程数。</param>
        Public Shared Sub SetThreads(n As Integer)
            Call ConvolutionalNN.SetThreads(n)
        End Sub

        ''' <summary>返回分支的可读描述。</summary>
        ''' <returns>包含输入尺寸与层数的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"{Name} CNN {InputWidth}x{InputHeight}x{InputChannels} -> embed {EmbeddingSize} -> {TargetCount}"
        End Function

    End Class

End Namespace
