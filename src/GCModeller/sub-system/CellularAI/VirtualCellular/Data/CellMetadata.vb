Imports Microsoft.VisualBasic.Data.Framework
Imports SMRUCC.genomics.GCModeller.Workbench.ExperimentDesigner

Namespace Data

    Public Class CellMetadata : Inherits SampleMetadata

        Sub New()
        End Sub

        Sub New(metadata As IEnumerable(Of SampleInfo))
            Call MyBase.New(metadata)
        End Sub

        ''' <summary>从 CSV 反序列化元数据表。</summary>
        ''' <param name="path">元数据 CSV 路径（首行为表头）</param>
        Public Shared Function Load(path As String) As CellMetadata
            If String.IsNullOrWhiteSpace(path) Then
                Throw New ArgumentException("the metadata path is empty", NameOf(path))
            End If

            Dim records As List(Of SampleInfo) = path.LoadCsv(Of SampleInfo)(mute:=True)
            Dim metadata As New CellMetadata With {
                .Samples = records.ToArray
            }

            metadata.BuildIndex()

            Return metadata
        End Function

        ''' <summary>从 CSV 文本解析（模型包内部条目复用它，避免写临时文件）。</summary>
        ''' <param name="csv">带表头的 CSV 文本</param>
        Public Shared Function Parse(csv As String) As CellMetadata
            If csv Is Nothing Then
                Throw New ArgumentNullException(NameOf(csv))
            End If

            Dim lines As String() = csv.Split({ControlChars.Cr, ControlChars.Lf}, StringSplitOptions.RemoveEmptyEntries)
            Dim records As SampleInfo() = lines.LoadStream(Of SampleInfo)().ToArray
            Dim metadata As New CellMetadata With {
                .Samples = records
            }

            metadata.BuildIndex()

            Return metadata
        End Function
    End Class
End Namespace