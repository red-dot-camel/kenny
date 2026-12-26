namespace Kenny.Core.Ocr;

/// <summary>A provider-neutral reason an OCR read did not produce usable text.</summary>
public enum OcrProblem
{
    NoKey,
    Unauthorized,
    PaymentRequired,
    RateLimited,
    ServerError,
    Unreachable,
    InvalidResponse,
    EmptyText,
    ToolFailed,
    DailyLimit,
}
