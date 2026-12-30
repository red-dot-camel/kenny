using Kenny.Core.Configuration;
using Kenny.Core.Settings;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ocr;

/// <summary>Reads the configured provider API key at each use, so a new key needs no restart. The key is never logged.</summary>
public sealed class MistralKey(IOptionsMonitor<KennyOptions> options, AiSettings? saved = null)
{
    public Task<string?> ReadAsync(CancellationToken cancellationToken) =>
        ReadAsync(options.CurrentValue.Ai.KeyFile, cancellationToken);

    internal Task<string?> ReadMistralAsync(Uri? destination, bool ocr, CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (!AiProvider.Enabled(settings.Ai.Provider) || (!ocr && settings.Ai.Provider == AiProvider.Local))
            return Task.FromResult<string?>(null);
        if (saved is not null)
        {
            var key = saved.ReadKey(destination, out var hasSavedKey);
            if (hasSavedKey)
                return Task.FromResult(key);
        }
        var file = ocr ? settings.Ocr.KeyFile : settings.Ai.KeyFile;
        return string.IsNullOrWhiteSpace(file) ? Task.FromResult<string?>(null) : ReadAsync(file, cancellationToken);
    }

    public static async Task<string?> ReadAsync(string keyFile, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyFile);
        var file = HomePath.Expand(keyFile);
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            return null;
        var key = (await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false)).Trim();
        return key.Length == 0 ? null : key;
    }
}
