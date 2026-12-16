#Region "Microsoft.VisualBasic::33cab704696526a3b9f2cb1bc00a29dc, data\RCSB PDB\WebServices\PDBEntry.vb"

    ' Author:
    ' 
    '       asuka (amethyst.asuka@gcmodeller.org)
    '       xie (genetics@smrucc.org)
    '       xieguigang (xie.guigang@live.com)
    ' 
    ' Copyright (c) 2018 GPL3 Licensed
    ' 
    ' 
    ' GNU GENERAL PUBLIC LICENSE (GPL3)
    ' 
    ' 
    ' This program is free software: you can redistribute it and/or modify
    ' it under the terms of the GNU General Public License as published by
    ' the Free Software Foundation, either version 3 of the License, or
    ' (at your option) any later version.
    ' 
    ' This program is distributed in the hope that it will be useful,
    ' but WITHOUT ANY WARRANTY; without even the implied warranty of
    ' MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    ' GNU General Public License for more details.
    ' 
    ' You should have received a copy of the GNU General Public License
    ' along with this program. If not, see <http://www.gnu.org/licenses/>.



    ' /********************************************************************************/

    ' Summaries:


    ' Code Statistics:

    '   Total Lines: 26
    '    Code Lines: 20 (76.92%)
    ' Comment Lines: 0 (0.00%)
    '    - Xml Docs: 0.00%
    ' 
    '   Blank Lines: 6 (23.08%)
    '     File Size: 1.12 KB


    '     Module PDBEntry
    ' 
    '         Function: DownloadEntryList, DownloadPDBFile
    ' 
    ' 
    ' /********************************************************************************/

#End Region

Imports System.IO

Namespace WebServices

    Public Module PDBEntry

        Public Const PDBENTRY_LIST_FROM_LIGAND_COMPOUND As String = "http://www.ebi.ac.uk/pdbe-srv/pdbechem/PDBEntry/download/{0}"

        Public Function DownloadEntryList(CompoundCode As String) As String()
            Dim PageContent As String = String.Format(PDBENTRY_LIST_FROM_LIGAND_COMPOUND, CompoundCode).GET
            If String.IsNullOrEmpty(PageContent) Then
                Return New String() {}
            End If

            Dim ChunkTemp As String() = Strings.Split(PageContent, vbLf)
            ChunkTemp = ChunkTemp.Skip(2).ToArray
            Return ChunkTemp
        End Function

        Public Const PDBML_NOATOM As String = "http://www.ebi.ac.uk/pdbe/entry-files/download/{0}-noatom.xml"

        Public Function DownloadPDBFile(Entry As String, savedDir As String) As String
            Dim SavedFile As String = String.Format("{0}/{1}.xml", savedDir, Entry)
            Call String.Format(PDBML_NOATOM, Entry).DownloadFile(SavedFile)
            Return SavedFile
        End Function

        ''' <summary>
        ''' RCSB 数据文件服务：下载经典的 PDB 固定列格式结构文件。
        ''' </summary>
        Public Const RCSB_PDB_FILE As String = "https://files.rcsb.org/download/{0}.pdb"

        ''' <summary>
        ''' RCSB 序列服务：下载某个 PDB 条目全部链的 FASTA 文本。
        ''' </summary>
        Public Const RCSB_FASTA_FILE As String = "https://www.rcsb.org/fasta/entry/{0}/download"

        ''' <summary>
        ''' RCSB 数据 API：获取条目元数据（JSON）。
        ''' </summary>
        Public Const RCSB_REST_ENTRY As String = "https://data.rcsb.org/rest/v1/core/entry/{0}"

        ''' <summary>
        ''' 从 RCSB 下载 PDB 结构文件，返回本地保存路径。
        ''' </summary>
        ''' <param name="Entry">PDB entry id，例如 1CRN。</param>
        ''' <param name="savedDir">保存目录，调用方需确保目录存在。</param>
        ''' <param name="fileName">可选的本地文件名，默认使用 {Entry}.pdb。</param>
        Public Function DownloadPDBStructure(Entry As String, savedDir As String,
                                             Optional fileName As String = Nothing) As String
            Dim savedFile As String = Path.Combine(savedDir, If(fileName, Entry & ".pdb"))
            Dim content As String = String.Format(RCSB_PDB_FILE, Entry).GET

            If String.IsNullOrEmpty(content) Then
                Throw New IOException($"failed to download PDB entry '{Entry}' from RCSB")
            End If

            Call File.WriteAllText(savedFile, content)

            Return savedFile
        End Function

        ''' <summary>
        ''' 从 RCSB 下载 PDB 条目的 FASTA 序列文件，返回本地保存路径。
        ''' </summary>
        Public Function DownloadRCSBFasta(Entry As String, savedDir As String) As String
            Dim savedFile As String = Path.Combine(savedDir, Entry & ".fasta")
            Dim content As String = String.Format(RCSB_FASTA_FILE, Entry).GET

            If String.IsNullOrEmpty(content) Then
                Throw New IOException($"failed to download FASTA of PDB entry '{Entry}' from RCSB")
            End If

            Call File.WriteAllText(savedFile, content)

            Return savedFile
        End Function

        ''' <summary>
        ''' 从 RCSB 数据 API 获取条目元数据的原始 JSON 文本。
        ''' </summary>
        Public Function GetRCSBEntryMetadata(Entry As String) As String
            Return String.Format(RCSB_REST_ENTRY, Entry).GET
        End Function
    End Module
End Namespace
