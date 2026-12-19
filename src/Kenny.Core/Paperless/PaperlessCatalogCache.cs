namespace Kenny.Core.Paperless;

/// <summary>
/// Reads the <see cref="PaperlessCatalog"/> and keeps it for a short while, so opening review pages does not ask
/// Paperless each time. The upload always reads it fresh, with retries; the review screen asks once and shows a problem.
/// </summary>
public sealed class PaperlessCatalogCache(PaperlessClient client, TimeProvider time) : IDisposable
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    readonly SemaphoreSlim _gate = new(1, 1);
    (PaperlessCatalog Catalog, DateTimeOffset Read)? _cached;

    public async Task<PaperlessResult<PaperlessCatalog>> GetAsync(bool fresh, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!fresh && _cached is { } cached && time.GetUtcNow() - cached.Read < Lifetime)
                return PaperlessResult.Ok(cached.Catalog);
            var correspondents = await client.LabelsAsync(LabelKind.Correspondent, retry: fresh, cancellationToken).ConfigureAwait(false);
            if (!correspondents.Succeeded)
                return correspondents.As<PaperlessCatalog>();
            var types = await client.LabelsAsync(LabelKind.DocumentType, retry: fresh, cancellationToken).ConfigureAwait(false);
            if (!types.Succeeded)
                return types.As<PaperlessCatalog>();
            var tags = await client.LabelsAsync(LabelKind.Tag, retry: fresh, cancellationToken).ConfigureAwait(false);
            if (!tags.Succeeded)
                return tags.As<PaperlessCatalog>();
            var fields = await client.CustomFieldsAsync(retry: fresh, cancellationToken).ConfigureAwait(false);
            if (!fields.Succeeded)
                return fields.As<PaperlessCatalog>();
            var catalog = new PaperlessCatalog(correspondents.Value ?? [], types.Value ?? [], tags.Value ?? [], fields.Value ?? []);
            _cached = (catalog, time.GetUtcNow());
            return PaperlessResult.Ok(catalog);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Forgets the cached catalog, after kenny created labels.</summary>
    public void Invalidate() => _cached = null;

    public void Dispose() => _gate.Dispose();
}
