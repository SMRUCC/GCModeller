Imports System.Drawing
Imports System.IO
Imports Microsoft.VisualBasic.CommandLine.Reflection
Imports Microsoft.VisualBasic.ComponentModel.Collection
Imports Microsoft.VisualBasic.Linq
Imports Microsoft.VisualBasic.Scripting.MetaData
Imports SMRUCC.genomics.Data
Imports SMRUCC.genomics.Data.RCSB.PDB
Imports SMRUCC.genomics.Data.RCSB.PDB.Keywords
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView
Imports SMRUCC.genomics.MoleculeKit.ProteinStructureView.Visualization
Imports SMRUCC.Rsharp.Runtime
Imports SMRUCC.Rsharp.Runtime.Components
Imports SMRUCC.Rsharp.Runtime.Interop
Imports RInternal = SMRUCC.Rsharp.Runtime.Internal

<Package("pdb")>
Public Module pdbTools

    Sub Main()

    End Sub

    ''' <summary>
    ''' parse the pdb struct data from a given document text data
    ''' </summary>
    ''' <param name="pdb_txt">
    ''' the PDB document text data for parse as the protein structure object 
    ''' model.
    ''' </param>
    ''' <param name="safe">
    ''' catch and ignore the exception when the parsing is failed? if this 
    ''' parameter is TRUE, then a NULL value will be returned instead of 
    ''' throwing an exception when the given document text data is invalid.
    ''' </param>
    ''' <param name="verbose">
    ''' print the verbose log message of the parsing progress?
    ''' </param>
    ''' <returns>
    ''' a <see cref="PDB"/> protein structure object model that parsed from 
    ''' the given PDB document text data; NULL will be returned when the 
    ''' parsing is failed and the ``safe`` parameter is TRUE.
    ''' </returns>
    <ExportAPI("parse_pdb")>
    <RApiReturn(GetType(PDB))>
    Public Function parsePdb(pdb_txt As String, Optional safe As Boolean = False, Optional verbose As Boolean = False) As Object
        If safe Then
            Try
                Return PDB.Parse(pdb_txt, verbose)
            Catch ex As Exception
                Call App.LogException(ex)
                Call ex.Message.warning

                Return Nothing
            End Try
        Else
            Return PDB.Parse(pdb_txt, verbose)
        End If
    End Function

    ''' <summary>
    ''' Reads a Protein Data Bank (PDB) file and parses it into a PDB object model.
    ''' </summary>
    ''' <param name="file">A file path string or Stream object representing the PDB file to read.</param>
    ''' <param name="env">The R runtime environment for error handling and resource management.</param>
    ''' <returns>Returns a parsed <see cref="PDB"/> object if successful. Returns a <see cref="Message"/> 
    ''' error object if file loading fails due to invalid path or format issues.</returns>
    ''' <example>
    ''' let pdb = read.pdb("1abc.pdb");
    ''' </example>
    <ExportAPI("read.pdb")>
    <RApiReturn(GetType(PDB))>
    Public Function readPdb(<RRawVectorArgument>
                            file As Object,
                            Optional safe As Boolean = False,
                            Optional env As Environment = Nothing) As Object

        Dim is_path As Boolean = False
        Dim s = SMRUCC.Rsharp.GetFileStream(file, FileAccess.Read, env, is_filepath:=is_path)

        If s Like GetType(Message) Then
            Return s.TryCast(Of Message)
        End If

        Dim pdb As PDB() = Nothing

        If safe Then
            Try
                pdb = RCSB.PDB.PDB.Load(s.TryCast(Of Stream)).ToArray
            Catch ex As Exception
                Call ex.Message.warning
                Call App.LogException(ex)
            End Try
        Else
            pdb = RCSB.PDB.PDB.Load(s.TryCast(Of Stream)).ToArray
        End If
        If is_path Then
            Call s.TryCast(Of Stream).Dispose()
        End If

        Return pdb
    End Function

    ''' <summary>
    ''' get structure models inside the given pdb object
    ''' </summary>
    ''' <param name="pdb">
    ''' a <see cref="PDB"/> protein structure object for get its structure 
    ''' models, which is created by the ``parse_pdb`` or ``read.pdb`` api.
    ''' </param>
    ''' <returns>
    ''' a vector of the structure model data that inside the given pdb object, 
    ''' each structure model element is a collection of the 
    ''' <see cref="Atom"/> atom object.
    ''' </returns>
    <ExportAPI("pdb_models")>
    <RApiReturn(GetType(Atom))>
    Public Function pdbModels(pdb As PDB) As Object
        Return pdb.AsEnumerable.ToArray
    End Function

    ''' <summary>
    ''' get the geometry center coordinates of the given protein structure 
    ''' object
    ''' </summary>
    ''' <param name="pdb">
    ''' a <see cref="PDB"/> protein structure object for evaluate its centroid 
    ''' coordinates.
    ''' </param>
    ''' <param name="as_vector">
    ''' returns the centroid coordinates as a numeric vector? if this 
    ''' parameter is FALSE(the default value), then a <see cref="Point3D"/> 
    ''' coordinates object will be returned.
    ''' </param>
    ''' <returns>
    ''' the centroid coordinates of the given protein structure object.
    ''' </returns>
    <ExportAPI("pdb_centroid")>
    <RApiReturn(GetType(Point3D), GetType(Double))>
    Public Function pdb_centroid(pdb As PDB, Optional as_vector As Boolean = False) As Object
        If as_vector Then
            With pdb.ModelCentroid
                Return New Double() { .X, .Y, .Z}
            End With
        Else
            Return pdb.ModelCentroid
        End If
    End Function

    ''' <summary>
    ''' list the small molecule ligand compound data from the given protein 
    ''' structure object
    ''' </summary>
    ''' <param name="pdb">
    ''' a <see cref="PDB"/> protein structure object for list its ligand 
    ''' compound data.
    ''' </param>
    ''' <param name="key">
    ''' the compound name for filter the ligand data.
    ''' </param>
    ''' <param name="number">
    ''' the sequence number of the target ligand for filter the ligand data, a 
    ''' negative value means no filter.
    ''' </param>
    ''' <returns>
    ''' a vector of the <see cref="Het.HETRecord"/> ligand compound object 
    ''' when no filter condition is specified, or the single ligand compound 
    ''' object that matches the given compound name and sequence number.
    ''' </returns>
    <ExportAPI("ligands")>
    <RApiReturn(GetType(Het.HETRecord))>
    Public Function ligands(pdb As PDB, Optional key As String = Nothing, Optional number As Integer = -1) As Object
        If key.StringEmpty(, True) OrElse number <= 0 Then
            ' get all 
            Return pdb.ListLigands.Values.ToArray
        Else
            Return pdb.ListLigands _
                .Where(Function(li)
                           Return li.Name = key AndAlso
                               li.Value.SequenceNumber = number
                       End Function) _
                .FirstOrDefault
        End If
    End Function
    ''' <summary>
    ''' list all supported protein structure render mode tokens.
    ''' </summary>
    ''' <returns>
    ''' a character vector of render mode names that can be passed to the
    ''' ``mode`` parameter of ``plot_protein`` and ``render_protein``.
    ''' </returns>
    <ExportAPI("protein_render_modes")>
    <RApiReturn(GetType(String))>
    Public Function proteinRenderModes() As String()
        Dim tokens As New List(Of String)

        For Each mode As RenderMode In [Enum].GetValues(GetType(RenderMode))
            Call tokens.Add(RenderModes.FileToken(mode))
        Next

        Return tokens.ToArray()
    End Function

    ''' <summary>
    ''' create a drawing theme for the protein structure viewer.
    ''' </summary>
    ''' <param name="background">background colour in hex format, for example ``FFFFFF``.</param>
    ''' <param name="title_color">caption colour in hex format.</param>
    ''' <param name="title_font_size">caption font size in points.</param>
    ''' <param name="padding">caption padding in pixels.</param>
    ''' <param name="camera_x">camera rotation around the X axis.</param>
    ''' <param name="camera_y">camera rotation around the Y axis.</param>
    ''' <param name="camera_z">camera rotation around the Z axis.</param>
    ''' <param name="field_of_view">camera field of view.</param>
    ''' <param name="surface_color">surface colouring mode: uniform, element, bfactor, charge, chain or hydrophobicity.</param>
    ''' <param name="surface_threshold">isosurface threshold of the Gaussian molecular surface.</param>
    ''' <param name="env">the R# runtime environment.</param>
    ''' <returns>a <see cref="ProteinTheme"/> object.</returns>
    <ExportAPI("protein_theme")>
    <RApiReturn(GetType(ProteinTheme))>
    Public Function newProteinTheme(Optional background As String = "FFFFFF",
                                 Optional title_color As String = "555555",
                                 Optional title_font_size As Single = 15,
                                 Optional padding As Integer = 24,
                                 Optional camera_x As Single = 12,
                                 Optional camera_y As Single = -8,
                                 Optional camera_z As Single = 0,
                                 Optional field_of_view As Single = 320,
                                 Optional surface_color As String = "element",
                                 Optional surface_threshold As Single = 0.36,
                                 Optional env As Environment = Nothing) As Object
        Dim colorMode As SurfaceColorMode = SurfaceColorMode.Element

        If Not String.IsNullOrWhiteSpace(surface_color) Then
            If Not System.Enum.TryParse(Of SurfaceColorMode)(surface_color.Trim(), True, colorMode) Then
                Return RInternal.debug.stop($"invalid surface colour mode: {surface_color}", env)
            End If
        End If

        Dim theme As New ProteinTheme With {
            .BackgroundColor = If(String.IsNullOrWhiteSpace(background), "FFFFFF", background.Trim()),
            .TitleColor = If(String.IsNullOrWhiteSpace(title_color), "555555", title_color.Trim()),
            .TitleFontSize = title_font_size,
            .Padding = padding,
            .CameraAngleX = camera_x,
            .CameraAngleY = camera_y,
            .CameraAngleZ = camera_z,
            .FieldOfView = field_of_view,
            .SurfaceColorMode = colorMode,
            .SurfaceThreshold = surface_threshold
        }
        Return theme
    End Function

    ''' <summary>
    ''' compile a parsed PDB object into a normalised protein rendering scene.
    ''' </summary>
    ''' <param name="pdb">the parsed PDB structure object.</param>
    ''' <param name="model_index">the model index of a multi-model PDB file.</param>
    ''' <param name="env">the R# runtime environment.</param>
    ''' <returns>a <see cref="ProteinScene"/> object.</returns>
    <ExportAPI("protein_scene")>
    <RApiReturn(GetType(ProteinScene))>
    Public Function buildProteinScene(pdb As PDB, Optional model_index As Integer = 0,
                                 Optional env As Environment = Nothing) As Object
        Try
            Return ProteinScene.Compile(pdb, model_index)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to compile protein scene: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' create a protein structure viewer from a parsed PDB object.
    ''' </summary>
    ''' <param name="pdb">the parsed PDB structure object.</param>
    ''' <param name="theme">an optional <see cref="ProteinTheme"/> object created by ``protein_theme``.</param>
    ''' <param name="model_index">the model index of a multi-model PDB file.</param>
    ''' <param name="env">the R# runtime environment.</param>
    ''' <returns>a <see cref="ProteinViewer"/> object.</returns>
    <ExportAPI("protein_viewer")>
    <RApiReturn(GetType(ProteinViewer))>
    Public Function newProteinViewer(pdb As PDB, Optional theme As Object = Nothing,
                                  Optional model_index As Integer = 0,
                                  Optional env As Environment = Nothing) As Object
        Dim drawingTheme As Object = resolveTheme(theme, env)

        If TypeOf drawingTheme Is Message Then Return drawingTheme

        Try
            Dim scene As ProteinScene = ProteinScene.Compile(pdb, model_index)
            Return New ProteinViewer(scene, DirectCast(drawingTheme, ProteinTheme))
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to create protein viewer: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' render an existing protein viewer object into a PNG image file.
    ''' </summary>
    ''' <param name="viewer">a <see cref="ProteinViewer"/> object.</param>
    ''' <param name="png_file">the output PNG file path.</param>
    ''' <param name="mode">one of the tokens returned by ``protein_render_modes``.</param>
    ''' <param name="width">image width in pixels.</param>
    ''' <param name="height">image height in pixels.</param>
    ''' <param name="env">the R# runtime environment.</param>
    ''' <returns>the full path of the generated PNG file.</returns>
    <ExportAPI("render_protein")>
    <RApiReturn(GetType(String))>
    Public Function renderProtein(viewer As ProteinViewer, png_file As String,
                                  Optional mode As String = "ribbon",
                                  Optional width As Integer = 1200, Optional height As Integer = 900,
                                  Optional env As Environment = Nothing) As Object
        Dim renderMode As RenderMode = RenderMode.Ribbon

        If Not parseRenderMode(mode, renderMode) Then
            Return RInternal.debug.stop($"unknown protein render mode: {mode}", env)
        End If

        Try
            If Not viewer.SavePng(png_file, renderMode, New Size(width, height)) Then
                Return RInternal.debug.stop($"failed to save protein PNG: {png_file}", env)
            End If

            Return Path.GetFullPath(png_file)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to render protein structure: {ex.Message}", env)
        End Try
    End Function

    ''' <summary>
    ''' render a parsed PDB object into a PNG image file in one step.
    ''' </summary>
    ''' <param name="pdb">the parsed PDB structure object.</param>
    ''' <param name="png_file">the output PNG file path.</param>
    ''' <param name="mode">one of the tokens returned by ``protein_render_modes``.</param>
    ''' <param name="width">image width in pixels.</param>
    ''' <param name="height">image height in pixels.</param>
    ''' <param name="theme">an optional <see cref="ProteinTheme"/> object.</param>
    ''' <param name="model_index">the model index of a multi-model PDB file.</param>
    ''' <param name="env">the R# runtime environment.</param>
    ''' <returns>the full path of the generated PNG file.</returns>
    <ExportAPI("plot_protein")>
    <RApiReturn(GetType(String))>
    Public Function plotProtein(pdb As PDB, png_file As String,
                                Optional mode As String = "ribbon",
                                Optional width As Integer = 1200, Optional height As Integer = 900,
                                Optional theme As Object = Nothing,
                                Optional model_index As Integer = 0,
                                Optional env As Environment = Nothing) As Object
        Dim viewer As Object = newProteinViewer(pdb, theme, model_index, env)

        If TypeOf viewer Is Message Then Return viewer

        Return renderProtein(DirectCast(viewer, ProteinViewer), png_file, mode, width, height, env)
    End Function

    ''' <summary>
    ''' load a local PDB file and render it into a PNG image file.
    ''' </summary>
    ''' <param name="pdb_file">the local PDB file path.</param>
    ''' <param name="png_file">the output PNG file path.</param>
    ''' <param name="mode">one of the tokens returned by ``protein_render_modes``.</param>
    ''' <param name="width">image width in pixels.</param>
    ''' <param name="height">image height in pixels.</param>
    ''' <param name="theme">an optional <see cref="ProteinTheme"/> object.</param>
    ''' <param name="model_index">the model index of a multi-model PDB file.</param>
    ''' <param name="env">the R# runtime environment.</param>
    ''' <returns>the full path of the generated PNG file.</returns>
    <ExportAPI("plot_protein_file")>
    <RApiReturn(GetType(String))>
    Public Function plotProteinFile(pdb_file As String, png_file As String,
                                    Optional mode As String = "ribbon",
                                    Optional width As Integer = 1200, Optional height As Integer = 900,
                                    Optional theme As Object = Nothing,
                                    Optional model_index As Integer = 0,
                                    Optional env As Environment = Nothing) As Object
        If String.IsNullOrWhiteSpace(pdb_file) OrElse Not File.Exists(pdb_file) Then
            Return RInternal.debug.stop($"PDB file not found: {pdb_file}", env)
        End If

        Try
            Dim pdb As PDB = PDB.Load(pdb_file)

            If pdb Is Nothing Then Return RInternal.debug.stop($"failed to parse PDB file: {pdb_file}", env)

            Return plotProtein(pdb, png_file, mode, width, height, theme, model_index, env)
        Catch ex As Exception
            Return RInternal.debug.stop($"failed to render PDB file: {ex.Message}", env)
        End Try
    End Function

    Private Function parseRenderMode(mode As String, ByRef result As RenderMode) As Boolean
        If String.IsNullOrWhiteSpace(mode) Then Return False

        Dim token As String = mode.Trim().ToLowerInvariant()

        Select Case token
            Case "wire", "wireframe"
                result = RenderMode.Wireframe
            Case "ball_and_stick", "ball-and-stick", "ball & stick", "ballstick"
                result = RenderMode.BallAndStick
            Case "ca", "ca_trace", "ca-trace", "catrace"
                result = RenderMode.CaTrace
            Case "ribbon"
                result = RenderMode.Ribbon
            Case "cartoon"
                result = RenderMode.Cartoon
            Case "cpk", "space_filling", "space-filling", "spacefilling"
                result = RenderMode.CPK
            Case "surface", "gaussian"
                result = RenderMode.Surface
            Case Else
                Return System.Enum.TryParse(Of RenderMode)(token.Replace("_", "").Replace("-", ""), True, result)
        End Select

        Return True
    End Function

    Private Function resolveTheme(theme As Object, env As Environment) As Object
        If theme Is Nothing Then Return ProteinTheme.Default
        If TypeOf theme Is ProteinTheme Then Return DirectCast(theme, ProteinTheme)
        Return RInternal.debug.stop("invalid protein theme object, expected the result of protein_theme()", env)
    End Function
End Module
