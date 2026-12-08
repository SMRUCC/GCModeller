Imports System.IO
Imports System.Text.Json

Namespace T5

    ''' <summary>
    ''' 从零训练的缩小版 T5 配置。
    ''' </summary>
    ''' <remarks>
    ''' 默认值对应 CataPro 的 ProtT5 1024 维与 MolT5 768 维输出；
    ''' 层数/FFN 宽度按 CPU 训练能力缩小，不是官方 XL/Base 超参数。
    ''' </remarks>
    Public Class T5Config

        Public Property DModel As Integer = 1024
        Public Property DKv As Integer = 64
        Public Property NHeads As Integer = 4
        Public Property NLayers As Integer = 4
        Public Property Dff As Integer = 2048
        Public Property VocabSize As Integer = 32
        Public Property NumBuckets As Integer = 32
        Public Property MaxDistance As Integer = 128
        Public Property Eps As Double = 0.000001
        Public Property SeqLen As Integer = 128
        Public Property IsGatedAct As Boolean = True
        Public Property Dropout As Double = 0.0

        ''' <summary>按目标维度创建蛋白 T5 配置。</summary>
        Public Shared Function ForProtein(Optional seqLen As Integer = 128) As T5Config
            Return New T5Config With {
                .DModel = 1024,
                .NHeads = 4,
                .DKv = 256,
                .NLayers = 4,
                .Dff = 2048,
                .SeqLen = seqLen
            }
        End Function

        ''' <summary>按目标维度创建 SMILES T5 配置。</summary>
        Public Shared Function ForSmiles(Optional seqLen As Integer = 128) As T5Config
            Return New T5Config With {
                .DModel = 768,
                .NHeads = 4,
                .DKv = 192,
                .NLayers = 4,
                .Dff = 2048,
                .SeqLen = seqLen
            }
        End Function

        Public Sub Validate()
            If DModel <= 0 OrElse NHeads <= 0 OrElse NLayers <= 0 OrElse Dff <= 0 Then
                Throw New InvalidOperationException("T5 配置的维度必须为正数")
            End If
            If DModel Mod NHeads <> 0 Then
                Throw New InvalidOperationException($"DModel({DModel}) 必须能被 NHeads({NHeads}) 整除")
            End If
            If DKv <> DModel \ NHeads Then
                Throw New InvalidOperationException($"DKv({DKv}) 应等于 DModel/NHeads({DModel \ NHeads})")
            End If
        End Sub

        Public Sub Save(path As String)
            Dim options As New JsonSerializerOptions With {.WriteIndented = True}
            File.WriteAllText(path, JsonSerializer.Serialize(Me, options))
        End Sub

        Public Shared Function Load(path As String) As T5Config
            Dim config As T5Config = JsonSerializer.Deserialize(Of T5Config)(File.ReadAllText(path))
            Call config.Validate()
            Return config
        End Function

    End Class

End Namespace
