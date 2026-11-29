Imports System.IO

Namespace Kcat

    ''' <summary>
    ''' 模型目录的清单文件（<c>manifest.txt</c>）内容。
    ''' </summary>
    ''' <remarks>
    ''' <para>
    ''' 清单记录了装载时必须校验的维度与文件布局，任何不匹配都会在 <see cref="KcatFusionModel.LoadModel"/>
    ''' 阶段直接抛出 <see cref="InvalidDataException"/>，不做静默降级。
    ''' </para>
    ''' <para>
    ''' 本类型只包含基础类型、基础类型数组与枚举，可被 <see cref="KcatModelText"/> 完整往返。
    ''' </para>
    ''' </remarks>
    Public Class KcatModelManifest

        ''' <summary>当前模型目录格式的版本号。</summary>
        Public Const CurrentFormatVersion As Integer = 2

        ''' <summary>模型目录的格式版本。</summary>
        Public Property FormatVersion As Integer = CurrentFormatVersion

        ''' <summary>模型的融合方式标识。</summary>
        Public Property Fusion As String = "ensemble-voting"

        ''' <summary>目标空间的维度，固定为 11。</summary>
        Public Property TargetCount As Integer = KcatTargetIndex.Count

        ''' <summary>连续目标的维度，固定为 3。</summary>
        Public Property ContinuousCount As Integer = KcatTargetIndex.ContinuousCount

        ''' <summary>EC 一级分类的维度，固定为 7。</summary>
        Public Property EcCount As Integer = KcatTargetIndex.EcCount

        ''' <summary>三路卷积分支的名称，顺序与拼接顺序一致。</summary>
        Public Property Branches As String() = New String() {"enzyme", "substrate", "product"}

        ''' <summary>三路卷积分支对应的模型文件名，顺序与 <see cref="Branches"/> 一致。</summary>
        Public Property BranchFiles As String() = New String() {"enzyme.cnn", "substrate.cnn", "product.cnn"}

        ''' <summary>每一路嵌入向量的维度，顺序与 <see cref="Branches"/> 一致。</summary>
        Public Property EmbeddingSizes As Integer() = New Integer() {0, 0, 0}

        ''' <summary>融合层输入特征的维度（三路嵌入维度之和）。</summary>
        Public Property FeatureCount As Integer

        ''' <summary>是否保存了反应方向的分类模型。</summary>
        Public Property HasDirectionModel As Boolean

        ''' <summary>是否保存了 EC 一级分类模型。</summary>
        Public Property HasEcModel As Boolean

        ''' <summary>
        ''' 反应方向分类器被禁用时使用的常数输出（0 或 1）。
        ''' 只有在训练集里只有一个方向类别时才会发生。
        ''' </summary>
        Public Property DirectionConstant As Integer

        ''' <summary>模型生成时间（UTC，ISO 8601）。</summary>
        Public Property CreatedAt As String = ""

        ''' <summary>
        ''' 校验清单与当前程序版本、以及目标空间布局是否兼容。
        ''' </summary>
        ''' <param name="error">校验失败时的原因说明。</param>
        ''' <returns>清单是否可用于装载。</returns>
        Public Function Validate(ByRef [error] As String) As Boolean
            If FormatVersion <> CurrentFormatVersion Then
                [error] = $"模型目录格式版本不兼容：期望 {CurrentFormatVersion}，实际 {FormatVersion}"
                Return False
            End If
            If TargetCount <> KcatTargetIndex.Count Then
                [error] = $"目标维度不匹配：期望 {KcatTargetIndex.Count}，实际 {TargetCount}"
                Return False
            End If
            If EcCount <> KcatTargetIndex.EcCount Then
                [error] = $"EC 分类维度不匹配：期望 {KcatTargetIndex.EcCount}，实际 {EcCount}"
                Return False
            End If
            If Branches Is Nothing OrElse Branches.Length <> 3 Then
                [error] = "模型清单必须描述三路卷积分支"
                Return False
            End If
            If BranchFiles Is Nothing OrElse BranchFiles.Length <> Branches.Length Then
                [error] = "模型清单的分支名称与模型文件数量不一致"
                Return False
            End If
            If EmbeddingSizes Is Nothing OrElse EmbeddingSizes.Length <> Branches.Length Then
                [error] = "模型清单的嵌入维度数量与分支数量不一致"
                Return False
            End If
            Return True
        End Function

        ''' <summary>返回清单的可读摘要。</summary>
        ''' <returns>包含版本、维度与分支信息的文本。</returns>
        Public Overrides Function ToString() As String
            Return $"v{FormatVersion} {Fusion} branches={String.Join("+", Branches)} features={FeatureCount}"
        End Function

    End Class

End Namespace
