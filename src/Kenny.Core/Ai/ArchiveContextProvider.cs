using Kenny.Core.Configuration;
using Kenny.Core.Rules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>
/// The owner's <c>context.json</c>, read from <c>Context:File</c> and reread when the file changes, so an edit needs no restart.
/// Returns null, and logs why, when the file is missing or invalid.
/// </summary>
public sealed partial class ArchiveContextProvider(IOptionsMonitor<KennyOptions> options, ILogger<ArchiveContextProvider> logger)
{
    readonly Lock _lock = new();
    (string Path, DateTime Written, ArchiveContext Context)? _cached;

    public ArchiveContext? Get()
    {
        var path = options.CurrentValue.Context.File;
        lock (_lock)
        {
            if (!File.Exists(path))
            {
                LogMissing(path);
                return null;
            }
            var written = File.GetLastWriteTimeUtc(path);
            if (_cached is { } cached && cached.Path == path && cached.Written == written)
                return cached.Context;
            try
            {
                var context = ArchiveContext.Load(path);
                _cached = (path, written, context);
                LogLoaded(path);
                return context;
            }
            catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
            {
                // The message names keys, never values: the file is private.
                LogInvalid(path, ex.GetType().Name);
                return null;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Context file {Path} not found; the AI step is skipped")]
    partial void LogMissing(string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Context file {Path} loaded")]
    partial void LogLoaded(string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Context file {Path} is invalid ({Error}); the AI step is skipped")]
    partial void LogInvalid(string path, string error);
}
