using ImageMagick;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Maintenance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Kenny.Core.Archive;

/// <summary>Warms research thumbnails without delaying application startup or document filing.</summary>
public sealed partial class ArchiveThumbnailWarmer(
    IDbContextFactory<KennyDb> databases,
    ArchiveBlobStore blobs,
    ArchiveThumbnails thumbnails,
    TimeProvider time,
    OperationGate operationGate,
    ILogger<ArchiveThumbnailWarmer> logger) : BackgroundService
{
    const int BatchSize = 100;
    static readonly TimeSpan s_interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        await SweepAsync(stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            while (blobs.TryTakeThumbnail(out var candidate))
                await WarmOneAsync(candidate.AssetId, candidate.Digest, stoppingToken).ConfigureAwait(false);
            if (blobs.TakeThumbnailRescan())
                await SweepAsync(stoppingToken).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(s_interval, time);
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stoppingToken);
            try
            {
                await blobs.WaitForThumbnailAsync(wait.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
            {
                await SweepAsync(stoppingToken).ConfigureAwait(false);
            }
        }
    }

    async Task SweepAsync(CancellationToken cancellationToken)
    {
        try
        {
            await WarmAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (NpgsqlException exception)
        {
            LogSweepFailed(logger, exception.GetType().Name);
        }
    }

    /// <summary>Visits the preview selected for each document outside the trash, creating missing thumbnails.</summary>
    public async Task WarmAsync(CancellationToken cancellationToken)
    {
        using var operation = await operationGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var offset = 0;
        while (true)
        {
            var batch = await db.Documents.AsNoTracking().Where(d => d.TrashedAt == null).OrderBy(d => d.Id).Skip(offset).Take(BatchSize)
                .Select(d => d.Assets.Where(a => a.Kind == DocumentAssetKind.Preview).OrderBy(a => a.Id)
                    .Select(a => new Candidate(a.Id, a.Sha256)).FirstOrDefault())
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (var candidate in batch)
            {
                if (candidate is null)
                    continue;
                await WarmOneAsync(candidate.Id, candidate.Sha256, cancellationToken).ConfigureAwait(false);
            }
            if (batch.Count < BatchSize)
                return;
            offset += batch.Count;
        }
    }

    async Task WarmOneAsync(Guid assetId, string digest, CancellationToken cancellationToken)
    {
        using var operation = await operationGate.EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!thumbnails.Exists(digest))
                await thumbnails.GetAsync(digest, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or MagickException)
        {
            LogThumbnailFailed(logger, assetId, exception.GetType().Name);
        }
    }

    sealed record Candidate(Guid Id, string Sha256);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not warm archive thumbnail for asset {AssetId} ({ErrorType})")]
    static partial void LogThumbnailFailed(ILogger logger, Guid assetId, string errorType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Archive thumbnail warming was interrupted ({ErrorType}); it will retry")]
    static partial void LogSweepFailed(ILogger logger, string errorType);
}
