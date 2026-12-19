using Kenny.Core.Rules;

namespace Kenny.Core.Jobs;

public enum DraftProblemKind
{
    TitleMissing,
    TitleTooLong,
    DateInvalid,

    /// <summary>Several existing correspondents fit the name (legal forms); the person picks one.</summary>
    CorrespondentUnclear,

    /// <summary>A correspondent, type or tag name over 128 characters; <see cref="DraftProblem.Name"/> says which.</summary>
    NameTooLong,

    /// <summary>A custom field value does not fit its type; see <see cref="DraftProblem.FieldProblem"/>.</summary>
    FieldInvalid,

    /// <summary>A custom field with a value, or the marker field, does not exist in Paperless; kenny never creates one.</summary>
    FieldMissingInPaperless,
}

/// <summary>Why a draft cannot be uploaded as it is. <see cref="Name"/> is a field or label name, never a value.</summary>
public sealed record DraftProblem(DraftProblemKind Kind, string? Name = null, FieldValueProblem? FieldProblem = null);
