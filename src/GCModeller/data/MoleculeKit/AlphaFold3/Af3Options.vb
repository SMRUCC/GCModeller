''' <summary>
''' Options controlling AlphaFold3 inference. Training is not supported.
''' </summary>
Public NotInheritable Class Af3Options

    ''' <summary>
    ''' Path to the compressed AF3 parameter file (for example <c>af3.bin.zst</c>).
    ''' Multi-part files (<c>*.bin.zst.N</c>, <c>*.N.bin.zst</c>, etc.) are resolved next to it.
    ''' </summary>
    Public Property WeightsPath As String

    ''' <summary>
    ''' Directory containing AF3 parameter files. Used when <see cref="WeightsPath"/> is empty.
    ''' </summary>
    Public Property ModelDirectory As String

    ''' <summary>
    ''' Optional external CCD resource path for the feature builder.
    ''' Supports AlphaFold3 <c>ccd.msgpack</c> and mmCIF (<c>components.cif</c>/<c>.mmcif</c>) files.
    ''' When empty, the embedded <c>protein_ccd_standard20.json</c> resource is used.
    ''' </summary>
    Public Property CcdResourcePath As String

    ''' <summary>
    ''' Enables the CUDA backend when a compatible GPU is available. Falls back to CPU when disabled or unavailable.
    ''' </summary>
    Public Property UseGpu As Boolean = True

    ''' <summary>
    ''' If false, the CPU reference backend is used even when CUDA is available.
    ''' </summary>
    Public Property UseCpu As Boolean

    ''' <summary>
    ''' Random seed controlling feature augmentation and diffusion sampling.
    ''' </summary>
    Public Property Seed As Integer = 42

    ''' <summary>
    ''' Number of additional trunk passes (official default is 10, giving 11 trunk evaluations).
    ''' </summary>
    Public Property NumRecycles As Integer = 10

    ''' <summary>
    ''' Number of diffusion samples generated per input (official default is 5).
    ''' </summary>
    Public Property NumSamples As Integer = 5

    ''' <summary>
    ''' Number of EDM denoising steps per sample (official default is 200).
    ''' </summary>
    Public Property DiffusionSteps As Integer = 200

    ''' <summary>
    ''' Token padding buckets. Defaults to the official AF3 CLI bucket list.
    ''' </summary>
    Public Property Buckets As Integer() = {128, 256, 384, 512, 768, 1024, 1280, 1536, 2048, 2560, 3072, 3584, 4096, 4608, 5120}

    ''' <summary>
    ''' Hard guard above which token counts are rejected before allocating pair representation memory.
    ''' </summary>
    Public Property MaxTokens As Integer = 5120

    ''' <summary>
    ''' Chain identifier written to the generated PDB file.
    ''' </summary>
    Public Property ChainId As String = "A"

    ''' <summary>
    ''' Optional structure title. Defaults to the sequence title.
    ''' </summary>
    Public Property Title As String

    ''' <summary>
    ''' Simulates bfloat16 rounding at parameter/activation boundaries when using the FP32 reference path.
    ''' </summary>
    Public Property SimulateBf16 As Boolean

    Public Function Clone() As Af3Options
        Return New Af3Options With {
            .WeightsPath = WeightsPath,
            .ModelDirectory = ModelDirectory,
            .CcdResourcePath = CcdResourcePath,
            .UseGpu = UseGpu,
            .UseCpu = UseCpu,
            .Seed = Seed,
            .NumRecycles = NumRecycles,
            .NumSamples = NumSamples,
            .DiffusionSteps = DiffusionSteps,
            .Buckets = If(Buckets, Nothing),
            .MaxTokens = MaxTokens,
            .ChainId = ChainId,
            .Title = Title,
            .SimulateBf16 = SimulateBf16
        }
    End Function

End Class
