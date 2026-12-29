namespace Kenny.Core.Configuration;

/// <summary>All settings of kenny, bound from the configuration section <c>Kenny</c>. See docs/design.md, "Configuration".</summary>
public sealed class KennyOptions
{
    public const string Section = "Kenny";

    public PaperlessOptions Paperless { get; set; } = new();
    public AiOptions Ai { get; set; } = new();
    public OcrOptions Ocr { get; set; } = new();
    /// <summary>Legacy Mistral settings. They are migrated into <see cref="Ai"/> and <see cref="Ocr"/> when options are built.</summary>
    public MistralOptions Mistral { get; set; } = new();
    public EnhancementOptions Enhancement { get; set; } = new();
    public ContextOptions Context { get; set; } = new();
    public IList<ScannerOptions> Scanners { get; init; } = [];
    public IList<PresetOptions> Presets { get; init; } = [];
    public SaneOptions Sane { get; set; } = new();
    public JobsOptions Jobs { get; set; } = new();
    public IntakeOptions Intake { get; set; } = new();
    public ArchiveOptions Archive { get; set; } = new();
    public TransferOptions Transfer { get; set; } = new();
    public SignInOptions SignIn { get; set; } = new();
    public DisplayOptions Display { get; set; } = new();
    public DatabaseOptions Database { get; set; } = new();
}
