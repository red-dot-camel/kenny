using System.Text.Json.Nodes;

namespace Kenny.Core.Paperless;

/// <summary>The kinds of labels kenny reads and creates, with their API path.</summary>
public enum LabelKind
{
    Correspondent,
    DocumentType,
    Tag,
}

/// <summary>A correspondent, document type or tag.</summary>
public sealed record PaperlessLabel(int Id, string Name);

/// <summary>A custom field definition; <see cref="DataType"/> as Paperless names it (<c>monetary</c>, <c>date</c>, <c>string</c>, …).</summary>
public sealed record PaperlessCustomField(int Id, string Name, string DataType);

public enum PaperlessTaskStatus
{
    Pending,
    Success,
    Failure,
}

/// <summary>A consumption task. <see cref="Duplicate"/>: Paperless refused the file because it already has it.</summary>
public sealed record PaperlessTask(PaperlessTaskStatus Status, int? DocumentId, bool Duplicate);

/// <summary>A custom field value of a document; the value as Paperless returns it.</summary>
public sealed record PaperlessFieldValue(int Field, JsonNode? Value);

/// <summary>The values of a document that kenny writes and checks. <see cref="Content"/> only when asked for.</summary>
public sealed record PaperlessDocument(
    int Id,
    string Title,
    string? Created,
    int? Correspondent,
    int? DocumentType,
    IReadOnlyList<int> Tags,
    int? Owner,
    IReadOnlyList<PaperlessFieldValue> CustomFields,
    IReadOnlyList<string> Notes,
    string? Content);

/// <summary>What <c>post_document</c> receives besides the file.</summary>
public sealed record PaperlessUpload(string Title, string? Created, int? Correspondent, int? DocumentType, IReadOnlyList<int> Tags);

/// <summary>A user's own profile, read with their credentials at sign-in.</summary>
public sealed record PaperlessProfile(string FirstName, string LastName);

/// <summary>A Paperless user as the service token sees it: ID, exact username, group IDs.</summary>
public sealed record PaperlessUser(int Id, string Username, IReadOnlyList<int> Groups, bool IsActive);
