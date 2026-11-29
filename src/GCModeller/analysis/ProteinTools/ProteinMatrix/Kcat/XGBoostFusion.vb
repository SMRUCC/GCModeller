Imports System.IO
Imports System.Linq
Imports System.Text
Imports Microsoft.VisualBasic.ComponentModel.TagData
Imports Microsoft.VisualBasic.DataMining.Evaluation
Imports Microsoft.VisualBasic.MachineLearning.XGBoost.DataSet
Imports xgb = Microsoft.VisualBasic.MachineLearning.XGBoost.train

Namespace Kcat

    ''' <summary>
    ''' 基于 XGBoost 梯度提升树的融合回归头。
    ''' </summary>
    ''' <remarks>
    ''' 由于 <c>TrainData</c> 的标签为单值 <see cref="Double"/> 序列、<c>GBM.predict</c> 返回一维数组，
    ''' 引擎本身不支持多输出，所以三个目标各自训练一个独立的回归器（<c>squareloss</c> + <c>mse</c>），
    ''' 预测时再把三条结果按列拼装。
    ''' </remarks>
    Public Class XGBoostFusion
        Implements IKcatFusion

        Private _models As xgb.GBM()

        ''' <summary>融合头的训练参数。</summary>
        Public ReadOnly Property Options As FusionOptions

        ''' <summary>后端名称。</summary>
        Public ReadOnly Property Name As String Implements IKcatFusion.Name
            Get
                Return "XGBoost"
            End Get
        End Property

        ''' <summary>是否已经完成训练或装载。</summary>
        Public ReadOnly Property IsFitted As Boolean Implements IKcatFusion.IsFitted
            Get
                Return _models IsNot Nothing AndAlso _models.Length = KcatTargetIndex.Count AndAlso
                       _models.All(Function(m) m IsNot Nothing)
            End Get
        End Property

        ''' <summary>按目标顺序排列的三个梯度提升树模型。</summary>
        Public ReadOnly Property Models As xgb.GBM()
            Get
                Return _models
            End Get
        End Property

        ''' <summary>创建一个 XGBoost 融合头。</summary>
        ''' <param name="options">训练参数；为空时使用默认参数。</param>
        Public Sub New(Optional options As FusionOptions = Nothing)
            Me.Options = If(options, New FusionOptions())
        End Sub

        ''' <summary>为三个目标分别训练一个梯度提升树回归器。</summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的拼接特征矩阵。</param>
        ''' <param name="y">形状为 [样本数, 3] 的目标矩阵（变换空间）。</param>
        Public Sub Fit(x As Double()(), y As Double()()) Implements IKcatFusion.Fit
            If x Is Nothing OrElse x.Length = 0 Then
                Throw New ArgumentException("融合特征矩阵不能为空", NameOf(x))
            End If
            If x.Length <> y.Length Then
                Throw New ArgumentException("特征样本数与标签样本数不一致")
            End If
            If y(0).Length <> KcatTargetIndex.Count Then
                Throw New ArgumentException($"融合标签必须为 {KcatTargetIndex.Count} 维")
            End If

            Dim dims As Integer = x(0).Length
            Dim columns As String() = Enumerable.Range(0, dims).Select(Function(i) $"f{i}").ToArray()
            Dim matrix As Single()() = x.Select(Function(row) row.Select(Function(d) CSng(d)).ToArray()).ToArray()
            Dim models As xgb.GBM() = New xgb.GBM(KcatTargetIndex.Count - 1) {}

            For j As Integer = 0 To KcatTargetIndex.Count - 1
                Dim jj As Integer = j
                Dim rows As DoubleTagged(Of Single())() = matrix _
                    .Select(Function(row, i) New DoubleTagged(Of Single())(CSng(y(i)(jj)), row)) _
                    .ToArray

                Dim trainset As xgb.TrainData = rows.ToTrainingSet(columns, New String() {})
                Dim gbm As New xgb.GBM()

                Call gbm.fit(trainset:=trainset,
                             valset:=Nothing,
                             maximize:=False,
                             eval_metric:=Metrics.mse,
                             loss:="squareloss",
                             eta:=Options.Eta,
                             num_boost_round:=Options.BoostingRounds,
                             max_depth:=Options.MaxDepth,
                             rowsample:=Options.RowSample,
                             colsample:=Options.ColSample,
                             lambda:=Options.Lambda,
                             num_thread:=Options.NumThread,
                             random_seed:=Options.Seed)

                models(j) = gbm
            Next

            _models = models
        End Sub

        ''' <summary>预测融合输出。</summary>
        ''' <param name="x">形状为 [样本数, 特征维] 的拼接特征矩阵。</param>
        ''' <returns>形状为 [样本数, 3] 的预测矩阵（变换空间）。</returns>
        Public Function Predict(x As Double()()) As Double()() Implements IKcatFusion.Predict
            If Not IsFitted Then
                Throw New InvalidOperationException("融合头尚未训练，无法预测")
            End If
            If x Is Nothing OrElse x.Length = 0 Then
                Return New Double()() {}
            End If

            Dim features As Single()() = x.Select(Function(row) row.Select(Function(d) CSng(d)).ToArray()).ToArray()
            Dim result As Double()() = New Double(x.Length - 1)() {}

            For i As Integer = 0 To x.Length - 1
                result(i) = New Double(KcatTargetIndex.Count - 1) {}
            Next

            For j As Integer = 0 To KcatTargetIndex.Count - 1
                Dim values As Double() = _models(j).predict(features)

                For i As Integer = 0 To x.Length - 1
                    result(i)(j) = If(i < values.Length, values(i), 0)
                Next
            Next

            Return result
        End Function

        ''' <summary>把三个目标模型写入目录。</summary>
        ''' <param name="directory">模型目录。</param>
        Public Sub Save(directory As String) Implements IKcatFusion.Save
            If Not IsFitted Then
                Throw New InvalidOperationException("融合头尚未训练，无法保存")
            End If

            Call IO.Directory.CreateDirectory(directory)

            For j As Integer = 0 To KcatTargetIndex.Count - 1
                Dim path As String = IO.Path.Combine(directory, $"fusion_xgb_{j}.model")
                Dim lines As String() = xgb.ModelSerializer.save_model(_models(j)).ToArray()

                Call File.WriteAllLines(path, lines, Encoding.UTF8)
            Next
        End Sub

        ''' <summary>从目录恢复三个目标模型。</summary>
        ''' <param name="directory">模型目录。</param>
        Public Sub Load(directory As String) Implements IKcatFusion.Load
            Dim models As xgb.GBM() = New xgb.GBM(KcatTargetIndex.Count - 1) {}

            For j As Integer = 0 To KcatTargetIndex.Count - 1
                Dim path As String = IO.Path.Combine(directory, $"fusion_xgb_{j}.model")

                If Not File.Exists(path) Then
                    Throw New FileNotFoundException($"找不到目标 {KcatTargetIndex.Names(j)} 的 XGBoost 模型", path)
                End If

                models(j) = xgb.ModelSerializer.load_model(File.ReadAllLines(path, Encoding.UTF8))
            Next

            _models = models
        End Sub

        ''' <summary>返回融合头的可读描述。</summary>
        ''' <returns>包含后端名称的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"XGBoost fusion ({If(IsFitted, "fitted", "untrained")})"
        End Function

    End Class

End Namespace
