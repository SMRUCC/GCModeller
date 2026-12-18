Imports System.Drawing
Imports Microsoft.VisualBasic.Imaging
Imports Microsoft.VisualBasic.Imaging.Drawing3D
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Structures
Imports ChemTheme = SMRUCC.genomics.Molecule.SMILES.Styling.ChemTheme
Imports MolDraw3D = SMRUCC.genomics.Molecule.SMILES.Draw3D

''' <summary>
''' A normalised protein structure scene ready for camera projection and rendering.
''' </summary>
Public Class ProteinScene

    Public Property Name As String = ""
    Public Property Atoms As New List(Of Structures.Atom)
    Public Property Residues As New List(Of Residue)
    Public Property Bonds As New List(Of Bond)
    Public Property SecondaryStructure As New Dictionary(Of String, SSState)
    Public Property Centroid As Point3D
    Public Property Radius As Double = 1

    ''' <summary>
    ''' Residues that have an alpha carbon, in chain/residue order.
    ''' </summary>
    Public ReadOnly Property CATrace As Residue()
        Get
            Return (From residue In Residues Where Not residue.CA Is Nothing Select residue).ToArray()
        End Get
    End Property

    ''' <summary>
    ''' Compile a PDB document into a rendering scene.
    ''' </summary>
    Public Shared Function Compile(pdb As PDB, Optional modelIndex As Integer = 0) As ProteinScene
        Dim scene As New ProteinScene With {.Name = If(pdb.Header Is Nothing, "protein", pdb.Header.ToString())}
        Dim model As Keywords.Atom = pdb.Model(modelIndex)

        If model Is Nothing Then Return scene

        For Each raw As Keywords.AtomUnit In model.Atoms
            If accepted(raw) Then scene.Atoms.Add(raw)
        Next

        If Not model.HetAtoms Is Nothing Then
            Dim iterator = model.HetAtoms.GenericEnumerator()

            While iterator.MoveNext()
                Dim het As Keywords.HETATM.HETATMRecord = iterator.Current

                If accepted(het) Then scene.Atoms.Add(het)
            End While
        End If

        If scene.Atoms.Count = 0 Then Return scene

        Dim cx As Double = scene.Atoms.Average(Function(a) a.X)
        Dim cy As Double = scene.Atoms.Average(Function(a) a.Y)
        Dim cz As Double = scene.Atoms.Average(Function(a) a.Z)

        scene.Centroid = New Point3D(cx, cy, cz)
        scene.Residues = ResidueModel.GroupResidues(scene.Atoms)
        scene.Bonds = Connectivity.ConectBonds(Of Structures.Atom)(scene.Atoms, pdb.Conect)

        If scene.Bonds.Count = 0 Then
            Dim container As New Molecule(Of Structures.Atom) With {
                .Atoms = scene.Atoms
            }
            Call StructureIO.PerceiveBonds(container)
            scene.Bonds = container.Bonds
        End If

        Call assignSecondaryStructure(scene, pdb)

        Dim radius As Double = 0

        For Each atom In scene.Atoms
            radius = Math.Max(radius, New Point3D(atom.X - cx, atom.Y - cy, atom.Z - cz).Length())
        Next

        scene.Radius = Math.Max(radius + 3.0, 5.0)

        Return scene
    End Function

    ''' <summary>
    ''' Compile a scene from raw PDB text.
    ''' </summary>
    Public Shared Function FromText(text As String) As ProteinScene
        Return Compile(PDB.Parse(text))
    End Function

    ''' <summary>
    ''' Compile a scene from a local PDB file.
    ''' </summary>
    Public Shared Function FromFile(path As String) As ProteinScene
        Return Compile(PDB.Load(path))
    End Function

    ''' <summary>
    ''' Create an auto-framed camera using the existing molecule-view camera helper.
    ''' </summary>
    Public Shared Function CreateCamera(scene As ProteinScene, size As Size, theme As ProteinTheme) As Camera
        Dim chem As New ChemTheme With {
            .CameraAngleX = theme.CameraAngleX,
            .CameraAngleY = theme.CameraAngleY,
            .CameraAngleZ = theme.CameraAngleZ,
            .FieldOfView = theme.FieldOfView,
            .AmbientStrength = theme.AmbientStrength
        }
        Dim proxy As New MolDraw3D.MoleculeScene With {.Radius = scene.Radius}
        Return MolDraw3D.MoleculeScene.CreateCamera(proxy, size, chem)
    End Function

    Private Shared Function accepted(atom As Structures.Atom) As Boolean
        If atom Is Nothing OrElse atom.IsWater Then Return False
        If String.Equals(atom.Element, "H", StringComparison.OrdinalIgnoreCase) Then Return False
        Return PdbLineParser.AcceptAltLoc(atom.AltLoc)
    End Function

    Private Shared Sub assignSecondaryStructure(scene As ProteinScene, pdb As PDB)
        Dim trace As Residue() = scene.CATrace
        Dim hasRecords As Boolean = Structures.SecondaryStructure.HasRecords(pdb)

        For Each residue In trace
            Dim code As String = If(residue.InsertionCode, " ").Trim()
            Dim state As SSState = If(hasRecords,
                Structures.SecondaryStructure.GetState(pdb, residue.ChainID, residue.ResSeq, code),
                SSState.Coil)
            scene.SecondaryStructure(residue.Key) = state
        Next

        If hasRecords Then Return

        ' 缺少 HELIX/SHEET 记录时（例如 AlphaFold 模型）采用 Cα 距离判据
        For i As Integer = 0 To trace.Length - 1
            If i + 3 < trace.Length AndAlso distance(trace(i).CA, trace(i + 3).CA) >= 4.5 AndAlso
               distance(trace(i).CA, trace(i + 3).CA) <= 6.4 Then
                For k As Integer = i To i + 3
                    scene.SecondaryStructure(trace(k).Key) = SSState.Helix
                Next
            End If

            If i + 2 < trace.Length AndAlso distance(trace(i).CA, trace(i + 2).CA) >= 6.1 AndAlso
               distance(trace(i).CA, trace(i + 2).CA) <= 8.6 Then
                For k As Integer = i To i + 1
                    If scene.SecondaryStructure(trace(k).Key) = SSState.Coil Then
                        scene.SecondaryStructure(trace(k).Key) = SSState.Strand
                    End If
                Next
            End If
        Next
    End Sub

    Private Shared Function distance(a As Structures.Atom, b As Structures.Atom) As Double
        Return Math.Sqrt((a.X - b.X) ^ 2 + (a.Y - b.Y) ^ 2 + (a.Z - b.Z) ^ 2)
    End Function
End Class
