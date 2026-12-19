using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kenny.Core.Rules;

namespace Kenny.Core.Ai;

/// <summary>
/// The request for the metadata proposal (docs/design.md, "AI metadata"): OmNom's first-pass prompt verbatim, the rules and
/// allowed values for this document, then the single-pass additions. The texts live in <c>Ai/Prompts</c>; raise
/// <see cref="Version"/> whenever they change, so each job records which prompt it was analysed with.
/// </summary>
public static class MetadataPrompt
{
    public const int Version = 1;

    /// <summary>OmNom's second pass reads up to this many characters; scans at the scanner are far shorter.</summary>
    public const int MaxOcrCharacters = 600_000;

    // Umlauts stay readable, as with Python's ensure_ascii=False; the model reads the same text OmNom sends.
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static readonly string FirstPass = Resource("first-pass.txt");
    static readonly string SinglePass = Resource("single-pass.txt").TrimEnd('\n');

    /// <summary>The system message. <paramref name="formatError"/> is the error of the previous attempt, if any.</summary>
    public static string System(ArchiveContext context, string ocrText, string? formatError = null)
    {
        var prompt = FirstPass + Rules(context, ocrText).ToJsonString(Json) + "\n" + SinglePass;
        if (!string.IsNullOrEmpty(formatError))
            prompt += "\nKorrigiere folgenden Formatfehler beim neuen Versuch: " + formatError + " . Halte das JSON-Schema exakt ein.";
        return prompt;
    }

    /// <summary>The rules and allowed values for this document: <c>kontext</c>, <c>partner</c>, <c>titel</c>, <c>typen</c>, <c>tags</c>, <c>felder</c>.</summary>
    public static JsonObject Rules(ArchiveContext context, string ocrText)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new JsonObject
        {
            ["kontext"] = ContextSelector.Select(context, ocrText),
            ["partner"] = context.CorrespondentRule?.DeepClone(),
            ["titel"] = context.TitleScheme?.DeepClone(),
            ["typen"] = new JsonArray([.. DocumentTypes.All.Select(t => (JsonNode)t)]),
            ["tags"] = context.TagRules.DeepClone(),
            ["felder"] = context.CustomFieldsJson.DeepClone(),
        };
    }

    /// <summary>The user message: the OCR text as data. A new scan has no previous title, so OmNom's <c>Titel bisher</c> is left out.</summary>
    public static string User(string ocrText) => JsonSerializer.Serialize(new Dictionary<string, string> { ["OCR"] = Limit(ocrText) }, Json);

    public static string Limit(string ocrText)
    {
        ArgumentNullException.ThrowIfNull(ocrText);
        return ocrText.Length <= MaxOcrCharacters ? ocrText : ocrText[..MaxOcrCharacters];
    }

    static string Resource(string name)
    {
        using var stream = typeof(MetadataPrompt).Assembly.GetManifestResourceStream("Kenny.Core.Ai.Prompts." + name)
            ?? throw new InvalidOperationException($"Prompt resource {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
