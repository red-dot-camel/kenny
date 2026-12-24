using Kenny.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kenny.Core.Documents;

/// <summary>Keeps document embeddings current without delaying startup, filing or review.</summary>
public sealed partial class DocumentEmbeddingWarmer(
    DocumentEmbeddingIndex index,
    TimeProvider time,
    OperationGate operationGate,
    ILogger<DocumentEmbeddingWarmer> logger) : BackgroundService
{
    const int BatchSize = 25;
    static readonly TimeSpan s_interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is NpgsqlException or DbUpdateException or HttpRequestException)
            {
                LogSweepFailed(logger, exception.GetType().Name);
            }
            await Task.Delay(s_interval, time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Indexes pending documents until none remain. It stops at the first document that produced no vectors,
    /// because a missing key or an exhausted daily budget would affect every other document too.
    /// </summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        var indexed = 0;
        while (true)
        {
            var pending = await index.PendingAsync(BatchSize, cancellationToken).ConfigureAwait(false);
            foreach (var id in pending)
            {
                using var operation = await operationGate.EnterAsync(cancellationToken).ConfigureAwait(false);
                if (await index.IndexAsync(id, cancellationToken).ConfigureAwait(false) == 0)
                    return indexed;
                indexed++;
            }
            if (pending.Count < BatchSize)
                return indexed;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document embedding indexing was interrupted ({ErrorType}); it will retry")]
    static partial void LogSweepFailed(ILogger logger, string errorType);
}
