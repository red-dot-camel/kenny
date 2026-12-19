using Kenny.Core.Configuration;
using Kenny.Core.Rules;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>
/// Refuses to start kenny when <c>context.json</c> is missing, unreadable or lacks a key or has one of the wrong type
/// (docs/scan-app-handover.md, "The context file"). The message names the path and keys, never a value.
/// A file that breaks later, while kenny runs, only skips the AI step (<see cref="ArchiveContextProvider"/>).
/// </summary>
public sealed partial class ArchiveContextCheck(IOptions<KennyOptions> options, ILogger<ArchiveContextCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var path = options.Value.Context.File;
        if (!File.Exists(path))
            throw new InvalidOperationException($"Context file {path} not found (Kenny:Context:File).");
        try
        {
            ArchiveContext.Load(path);
        }
        catch (Exception ex) when (ex is FormatException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            // FormatException names keys only; a JsonException carries a position, not file content.
            throw new InvalidOperationException($"Context file {path} is invalid: {ex.Message}", ex);
        }
        LogChecked(path);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Context file {Path} checked")]
    partial void LogChecked(string path);
}
