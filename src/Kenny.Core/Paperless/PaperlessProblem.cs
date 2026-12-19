namespace Kenny.Core.Paperless;

/// <summary>Why a Paperless request or an upload did not succeed. The UI turns these into messages.</summary>
public enum PaperlessProblem
{
    /// <summary>The token file is missing or empty.</summary>
    NoToken,

    /// <summary>401: the token is wrong.</summary>
    Unauthorized,

    /// <summary>403: the user <c>kenny</c> lacks a permission.</summary>
    Forbidden,

    NotFound,

    /// <summary>Another 4xx: Paperless refused the request.</summary>
    Rejected,

    ServerError,

    /// <summary>No answer: connection refused, name not found or timeout.</summary>
    Unreachable,

    /// <summary>An answer kenny cannot read.</summary>
    InvalidResponse,

    /// <summary>The consumption task failed, for example because Paperless could not read the file.</summary>
    ConsumptionFailed,

    /// <summary>The consumption task is still pending after <see cref="PaperlessTimings.TaskTimeout"/>.</summary>
    StillProcessing,

    /// <summary>A custom field kenny writes (from context.json, or the marker) does not exist in Paperless; kenny never creates one.</summary>
    MissingCustomField,

    /// <summary>The review draft has a problem the review screen shows (a value that does not fit its field, an unclear correspondent).</summary>
    InvalidDraft,

    /// <summary>After finishing, Paperless holds other values than kenny wrote.</summary>
    Mismatch,
}
