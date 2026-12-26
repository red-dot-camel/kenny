namespace Kenny.Core.Ocr;

/// <summary>Provider-neutral OCR output, usage and outcome.</summary>
public sealed record OcrEngineResult(
    string? Text,
    int Pages,
    OcrProblem? Problem,
    IReadOnlyList<OcrPageText>? PageTexts = null,
    int ExitCode = 0,
    bool TimedOut = false)
{
    public bool OutcomeUnknown => Pages == 0 && Problem is OcrProblem.Unreachable or OcrProblem.InvalidResponse;
}
