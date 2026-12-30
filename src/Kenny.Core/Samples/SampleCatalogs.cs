using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kenny.Core.Samples;

/// <summary>
/// Finds the sample sets in a folder. Each set lives in a folder named after its language code and holds a
/// <c>catalog.json</c> whose entries name the PDFs next to it, so another language needs only a new folder.
/// </summary>
public sealed class SampleCatalogs(string folder)
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The folder next to the application that holds the shipped sample sets.</summary>
    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "samples");

    /// <summary>The language codes of the available sets, in alphabetical order.</summary>
    public IReadOnlyList<string> Languages() =>
        !Directory.Exists(folder)
            ? []
            : [.. Directory.EnumerateDirectories(folder)
                .Select(path => Path.GetFileName(path))
                .Where(name => IsLanguageCode(name) && File.Exists(Path.Combine(folder, name, "catalog.json")))
                .Order(StringComparer.Ordinal)];

    /// <summary>Reads the set for a language, or null when there is none.</summary>
    public async Task<SampleSet?> LoadAsync(string language, CancellationToken cancellationToken)
    {
        if (!IsLanguageCode(language))
            return null;
        var path = Path.Combine(folder, language, "catalog.json");
        if (!File.Exists(path))
            return null;
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<SampleSet>(stream, Json, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException($"The sample catalog for '{language}' is empty.");
    }

    /// <summary>The full path of a catalog PDF, or null when the name leaves the language folder.</summary>
    public string? PdfPath(string language, string file)
    {
        if (!IsLanguageCode(language))
            return null;
        var root = Path.GetFullPath(Path.Combine(folder, language)) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(root, file));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : null;
    }

    static bool IsLanguageCode(string value) =>
        value.Length is >= 2 and <= 8 && value.All(c => c is >= 'a' and <= 'z');
}
