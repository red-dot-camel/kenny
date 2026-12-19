using Kenny.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ocr;

/// <summary>Reads the Mistral API key from its file at each use, so a new key needs no restart. The key is never logged.</summary>
public sealed class MistralKey(IOptionsMonitor<KennyOptions> options)
{
    public async Task<string?> ReadAsync(CancellationToken cancellationToken)
    {
        var file = Expand(options.CurrentValue.Mistral.KeyFile);
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            return null;
        var key = (await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)).Trim();
        return key.Length == 0 ? null : key;
    }

    /// <summary>A leading <c>~/</c> means the home folder, so development settings need no user name.</summary>
    public static string Expand(string path) =>
        path.StartsWith("~/", StringComparison.Ordinal)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..])
            : path;
}
