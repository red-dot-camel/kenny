using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>
/// The ledger of paid Mistral requests and the daily limit on it: 2 USD in production (decision 16), 5 USD on a
/// development day (decision 20). A request is sent only if its estimate still fits under the limit of the local day.
/// </summary>
public sealed class Spending(IDbContextFactory<KennyDb> databases, IOptionsMonitor<KennyOptions> options, TimeProvider time)
{
    const decimal Micro = 1_000_000m;

    /// <summary>Whether a request with this estimated cost still fits under today's limit.</summary>
    public async Task<bool> FitsAsync(decimal estimateUsd, CancellationToken cancellationToken)
    {
        var summary = await SummaryAsync(cancellationToken).ConfigureAwait(false);
        return summary.TodayUsd + estimateUsd <= summary.DailyLimitUsd;
    }

    public async Task RecordAsync(string jobId, CostKind kind, int units, decimal usd, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.Costs.Add(new Cost { JobId = jobId, Kind = kind, Time = time.GetUtcNow(), Units = units, MicroUsd = (long)Math.Ceiling(usd * Micro) });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<SpendingSummary> SummaryAsync(CancellationToken cancellationToken)
    {
        // The day is kenny's local day, so the limit resets at local midnight. Compared in UTC, as the costs are stored:
        // the database compares the encoded clock time, so a local midnight would miss the costs of the first local hour.
        var now = time.GetLocalNow();
        var midnight = new DateTimeOffset(now.Date, now.Offset).ToUniversalTime();
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var today = await db.Costs.AsNoTracking().Where(c => c.Time >= midnight).Select(c => c.MicroUsd).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new SpendingSummary(today.Sum() / Micro, options.CurrentValue.Mistral.DailyLimitUsd);
    }
}
