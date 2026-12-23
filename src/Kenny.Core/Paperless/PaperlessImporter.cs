using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Paperless;

/// <summary>Runs a checkpointed, read-only Paperless import through the retry-safe archive writer.</summary>
public sealed class PaperlessImporter(
    IDbContextFactory<KennyDb> databases,
    DocumentWriter writer,
    TimeProvider time)
{
    readonly PaperlessImportStore _store = new(databases, time);

    /// <summary>Prepares or reopens the stable job for this source namespace and exact P2 plan.</summary>
    public async Task<PaperlessImportResult> StartAsync(
        int ownerId, string sourceNamespace, IPaperlessImportSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceNamespace);
        var plan = PaperlessImportDryRun.Map(source.Export(), sourceNamespace);
        var id = await _store.PrepareAsync(ownerId, sourceNamespace, plan, Fingerprint(plan), cancellationToken);
        return await _store.ResultAsync(id, cancellationToken);
    }

    /// <summary>Marks a prepared or running job so the loop stops after its current item.</summary>
    public async Task<PaperlessImportResult> PauseAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await RequiredAsync(jobId, cancellationToken);
        if (job.State is PaperlessImportJobState.Prepared or PaperlessImportJobState.Running)
            await _store.SetStateAsync(jobId, PaperlessImportJobState.Paused, cancellationToken);
        return await _store.ResultAsync(jobId, cancellationToken);
    }

    /// <summary>Processes every pending checkpoint until completion, pause or failure.</summary>
    public async Task<PaperlessImportResult> RunAsync(
        Guid jobId, IPaperlessImportSource source, CancellationToken cancellationToken)
    {
        var (_, plan) = await PrepareRunAsync(jobId, source, cancellationToken);
        return await RunPreparedAsync(jobId, source, plan, cancellationToken);
    }

    async Task<PaperlessImportResult> RunPreparedAsync(
        Guid jobId, IPaperlessImportSource source, PaperlessImportPlan plan, CancellationToken cancellationToken)
    {
        var job = await RequiredAsync(jobId, cancellationToken);
        if (job.State is not (PaperlessImportJobState.Prepared or PaperlessImportJobState.Running))
            return await _store.ResultAsync(jobId, cancellationToken);
        Dictionary<(PaperlessImportReport.SourceKind Kind, int Id), int>? vocabulary = null;
        while (true)
        {
            var next = await RunOneAsync(jobId, source, plan, vocabulary, cancellationToken);
            vocabulary = next.Vocabulary;
            if (!next.Continue)
                return await _store.ResultAsync(jobId, cancellationToken);
        }
    }

    /// <summary>Resumes a paused or restarted job without resetting completed checkpoints.</summary>
    public async Task<PaperlessImportResult> ResumeAsync(
        Guid jobId, IPaperlessImportSource source, CancellationToken cancellationToken)
    {
        var (job, plan) = await PrepareRunAsync(jobId, source, cancellationToken);
        if (job.State is PaperlessImportJobState.Paused or PaperlessImportJobState.Prepared or PaperlessImportJobState.Running)
            await _store.SetStateAsync(jobId, PaperlessImportJobState.Running, cancellationToken);
        return await RunPreparedAsync(jobId, source, plan, cancellationToken);
    }

    /// <summary>Retries failed source items with fresh streams; completed checkpoints stay complete.</summary>
    public async Task<PaperlessImportResult> RetryAsync(
        Guid jobId, IPaperlessImportSource source, CancellationToken cancellationToken)
    {
        var (job, plan) = await PrepareRunAsync(jobId, source, cancellationToken);
        if (job.State == PaperlessImportJobState.Failed)
            await _store.RetryAsync(jobId, cancellationToken);
        return await RunPreparedAsync(jobId, source, plan, cancellationToken);
    }

    /// <summary>Runs one pending source item. A second process or browser can pause between checkpoints.</summary>
    public async Task<PaperlessImportResult> RunNextAsync(
        Guid jobId, IPaperlessImportSource source, CancellationToken cancellationToken)
    {
        await RunOneAsync(jobId, source, null, null, cancellationToken);
        return await _store.ResultAsync(jobId, cancellationToken);
    }

    async Task<(bool Continue, Dictionary<(PaperlessImportReport.SourceKind Kind, int Id), int>? Vocabulary)> RunOneAsync(
        Guid jobId, IPaperlessImportSource source, PaperlessImportPlan? plan,
        Dictionary<(PaperlessImportReport.SourceKind Kind, int Id), int>? vocabulary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var job = await RequiredAsync(jobId, cancellationToken);
        if (job.State == PaperlessImportJobState.Paused)
            return (false, vocabulary);
        if (plan is null)
            plan = ValidatedPlan(source, job);
        if (job.State == PaperlessImportJobState.Completed)
            return (false, vocabulary);
        if (job.State == PaperlessImportJobState.Failed)
            return (false, vocabulary);
        if (plan.Report.Issues.Any(IsBlocking))
        {
            await _store.FailAsync(jobId, null, null, "dry-run-not-reconcilable", cancellationToken);
            return (false, vocabulary);
        }

        await _store.SetStateAsync(jobId, PaperlessImportJobState.Running, cancellationToken);
        job = await RequiredAsync(jobId, cancellationToken);
        if (job.State == PaperlessImportJobState.Paused)
            return (false, vocabulary);
        var checkpoint = await _store.NextAsync(jobId, cancellationToken);
        if (checkpoint is null)
        {
            await _store.CompleteAsync(jobId, cancellationToken);
            return (false, vocabulary);
        }
        var entry = plan.Documents.Single(e =>
            e.Source.ItemId == checkpoint.SourceItemId && e.Source.Part == checkpoint.SourcePart);
        if ((await writer.LookupAsync(entry.Source, cancellationToken).ConfigureAwait(false)).State
            == DocumentSourceState.PermanentlyDeleted)
        {
            await _store.PermanentlyDeletedAsync(
                jobId, checkpoint.SourceItemId, checkpoint.SourcePart, cancellationToken).ConfigureAwait(false);
            return (true, vocabulary);
        }
        var problem = "execution-failed";
        try
        {
            await _store.AttemptAsync(jobId, checkpoint.SourceItemId, checkpoint.SourcePart, cancellationToken);
            problem = "vocabulary-resolution-failed";
            vocabulary ??= await ResolveVocabularyAsync(plan, cancellationToken);
            if (!int.TryParse(entry.Source.ItemId, System.Globalization.CultureInfo.InvariantCulture, out var sourceId))
                throw new InvalidDataException("Invalid Paperless source ID.");
            problem = "source-read-failed";
            var original = await source.OpenOriginalAsync(sourceId, cancellationToken);
            await using var content = original.Content;
            if (!content.CanSeek)
                throw new InvalidDataException("The original source stream must be seekable.");
            var actualSha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, cancellationToken));
            content.Position = 0;
            problem = "original-hash-mismatch";
            if (actualSha256 != entry.OriginalSha256)
                throw new InvalidDataException("The original does not match the export digest.");
            var filing = Filing(job, entry, vocabulary, original.MediaType, content);
            problem = "filing-invalid";
            var documentId = await writer.FileAsync(filing, cancellationToken);
            problem = "reconciliation-mismatch";
            await ReconcileAsync(documentId, job, entry, vocabulary, cancellationToken);
            problem = "checkpoint-write-failed";
            await _store.FileAsync(jobId, checkpoint.SourceItemId, checkpoint.SourcePart, documentId, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DocumentSourcePermanentlyDeletedException)
        {
            await _store.PermanentlyDeletedAsync(
                jobId, checkpoint.SourceItemId, checkpoint.SourcePart, cancellationToken).ConfigureAwait(false);
            return (true, vocabulary);
        }
        catch (Exception)
        {
            await _store.FailAsync(jobId, checkpoint.SourceItemId, checkpoint.SourcePart, problem, cancellationToken);
            throw;
        }
        return (true, vocabulary);
    }

    public Task<PaperlessImportResult> GetAsync(Guid jobId, CancellationToken cancellationToken) =>
        _store.ResultAsync(jobId, cancellationToken);

    async Task<(PaperlessImportJob Job, PaperlessImportPlan Plan)> PrepareRunAsync(
        Guid jobId, IPaperlessImportSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        var job = await RequiredAsync(jobId, cancellationToken);
        return (job, ValidatedPlan(source, job));
    }

    static PaperlessImportPlan ValidatedPlan(IPaperlessImportSource source, PaperlessImportJob job)
    {
        var plan = PaperlessImportDryRun.Map(source.Export(), job.SourceNamespace);
        if (Fingerprint(plan) != job.PlanSha256)
            throw new InvalidOperationException("The supplied source changed after the import was prepared.");
        return plan;
    }

    async Task<PaperlessImportJob> RequiredAsync(Guid jobId, CancellationToken cancellationToken) =>
        await _store.GetAsync(jobId, cancellationToken)
        ?? throw new InvalidOperationException("The Paperless import job does not exist.");

    async Task<Dictionary<(PaperlessImportReport.SourceKind Kind, int Id), int>> ResolveVocabularyAsync(
        PaperlessImportPlan plan, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var result = new Dictionary<(PaperlessImportReport.SourceKind, int), int>();
        foreach (var group in plan.Vocabulary.GroupBy(row => (row.Kind, row.Name), PairComparer.Instance))
        {
            if (group.Count() > 1)
                throw new InvalidOperationException("A P2 vocabulary collision reached the filing step.");
            var entry = group.Single();
            var id = entry.Kind switch
            {
                PaperlessImportReport.SourceKind.Correspondent =>
                    await GetOrAddAsync(db, db.Set<Correspondent>(), entry.Name, c => c.Name, c => c.Id, () =>
                        new Correspondent { Name = entry.Name }, cancellationToken),
                PaperlessImportReport.SourceKind.DocumentType =>
                    await GetOrAddAsync(db, db.Set<DocumentType>(), entry.Name, t => t.Name, t => t.Id, () =>
                        new DocumentType { Name = entry.Name }, cancellationToken),
                PaperlessImportReport.SourceKind.Tag =>
                    await GetOrAddAsync(db, db.Set<DocumentTag>(), entry.Name, t => t.Name, t => t.Id, () =>
                        new DocumentTag { Name = entry.Name }, cancellationToken),
                PaperlessImportReport.SourceKind.CustomField =>
                    await GetOrAddFieldAsync(db, entry, cancellationToken),
                _ => throw new InvalidOperationException("Unsupported vocabulary kind."),
            };
            result[(entry.Kind, entry.Id)] = id;
        }
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }

    static async Task<int> GetOrAddFieldAsync(KennyDb db, PaperlessImportPlan.VocabularyEntry entry,
        CancellationToken cancellationToken)
    {
        var field = await db.Set<DocumentField>().SingleOrDefaultAsync(f => f.Name == entry.Name, cancellationToken);
        if (field is null)
        {
            field = new DocumentField
            {
                Name = entry.Name,
                Kind = entry.FieldKind
                ?? throw new InvalidOperationException("A custom field has no target type.")
            };
            db.Add(field);
            await db.SaveChangesAsync(cancellationToken);
            return field.Id;
        }
        if (field.Kind != entry.FieldKind)
            throw new InvalidOperationException("A Paperless custom field name has a different Kenny type.");
        return field.Id;
    }

    static async Task<int> GetOrAddAsync<T>(KennyDb db, DbSet<T> set, string name, Func<T, string> readName,
        Func<T, int> readId, Func<T> create, CancellationToken cancellationToken) where T : class
    {
        var row = await set.ToListAsync(cancellationToken);
        if (row.FirstOrDefault(item => readName(item) == name) is { } existing)
            return readId(existing);
        var added = create();
        set.Add(added);
        await db.SaveChangesAsync(cancellationToken);
        return readId(added);
    }

    static DocumentFiling Filing(PaperlessImportJob job, PaperlessImportPlan.DocumentEntry entry,
        Dictionary<(PaperlessImportReport.SourceKind Kind, int Id), int> vocabulary, string mediaType, Stream content)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
            throw new ArgumentException("The source must provide an original media type.");
        return new(entry.Source, job.OwnerId, entry.Title, [], [
            new(DocumentAssetKind.Original, mediaType, content, []),
        ])
        {
            SourceMetadataJson = JsonSerializer.Serialize(entry.SourceDocument),
            DocumentDate = entry.Date,
            CorrespondentId = entry.Correspondent is { } correspondent
                ? vocabulary[(PaperlessImportReport.SourceKind.Correspondent, correspondent)] : null,
            TypeId = entry.DocumentType is { } type
                ? vocabulary[(PaperlessImportReport.SourceKind.DocumentType, type)] : null,
            TagIds = entry.Tags.Select(id => vocabulary[(PaperlessImportReport.SourceKind.Tag, id)]).ToArray(),
            Fields = entry.Fields.Select(field => new DocumentFiling.Field(
                vocabulary[(PaperlessImportReport.SourceKind.CustomField, field.Id)],
                field.Text, field.Date, field.WholeNumber, field.Number, field.Boolean, field.Currency)).ToArray(),
        };
    }

    async Task ReconcileAsync(Guid documentId, PaperlessImportJob job, PaperlessImportPlan.DocumentEntry entry,
        Dictionary<(PaperlessImportReport.SourceKind Kind, int Id), int> vocabulary, CancellationToken cancellationToken)
    {
        await using var db = await databases.CreateDbContextAsync(cancellationToken);
        var document = await db.Documents.AsNoTracking()
            .Include(d => d.Assets).Include(d => d.Tags).Include(d => d.Fields)
            .SingleAsync(d => d.Id == documentId, cancellationToken);
        var expectedTags = entry.Tags.Select(id => vocabulary[(PaperlessImportReport.SourceKind.Tag, id)]).Order().ToArray();
        var expectedFields = entry.Fields.Select(f =>
            new DocumentFiling.Field(vocabulary[(PaperlessImportReport.SourceKind.CustomField, f.Id)],
                f.Text, f.Date, f.WholeNumber, f.Number, f.Boolean, f.Currency)).OrderBy(f => f.FieldId).ToArray();
        var original = document.Assets.SingleOrDefault(a => a.Kind == DocumentAssetKind.Original);
        var matches = document.OwnerId == job.OwnerId
            && document.Source == entry.Source.Namespace && document.SourceItemId == entry.Source.ItemId
            && document.SourcePart == entry.Source.Part && document.Title == entry.Title
            && document.DocumentDate == entry.Date
            && document.CorrespondentId == (entry.Correspondent is { } correspondent
                ? vocabulary[(PaperlessImportReport.SourceKind.Correspondent, correspondent)] : null)
            && document.TypeId == (entry.DocumentType is { } type
                ? vocabulary[(PaperlessImportReport.SourceKind.DocumentType, type)] : null)
            && document.SourceMetadataJson is { } metadata
            && JsonSerializer.Deserialize<PaperlessDocument>(metadata) is { } storedSource
            && JsonNode.DeepEquals(JsonSerializer.SerializeToNode(CanonicalSource(storedSource)),
                JsonSerializer.SerializeToNode(CanonicalSource(entry.SourceDocument)))
            && document.Tags.Select(t => t.Id).Order().SequenceEqual(expectedTags)
            && document.Fields.Select(f => new DocumentFiling.Field(f.FieldId, f.Text, f.Date, f.WholeNumber,
                f.Number, f.Boolean, f.Currency)).OrderBy(f => f.FieldId).SequenceEqual(expectedFields)
            && document.Assets.Count == 1 && original?.Sha256 == entry.OriginalSha256;
        if (!matches)
            throw new InvalidDataException("The filed document does not reconcile with the source plan.");
    }

    static bool IsBlocking(PaperlessImportReport.Issue issue) =>
        issue.Kind is PaperlessImportReport.IssueKind.Discrepancy or PaperlessImportReport.IssueKind.UnresolvedLink;

    static PaperlessDocument CanonicalSource(PaperlessDocument document) => document with
    {
        Tags = document.Tags.Order().ToArray(),
        CustomFields = document.CustomFields.OrderBy(field => field.Field)
            .ThenBy(field => field.Value?.ToJsonString(), StringComparer.Ordinal).ToArray(),
        Notes = document.Notes.Order(StringComparer.Ordinal).ToArray(),
    };

    static string Fingerprint(PaperlessImportPlan plan)
    {
        var canonical = plan with
        {
            Documents = plan.Documents.Select(entry => entry with { SourceDocument = CanonicalSource(entry.SourceDocument) }).ToArray(),
        };
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }

    sealed class PairComparer : IEqualityComparer<(PaperlessImportReport.SourceKind Kind, string Name)>
    {
        public static PairComparer Instance { get; } = new();
        public bool Equals((PaperlessImportReport.SourceKind Kind, string Name) x,
            (PaperlessImportReport.SourceKind Kind, string Name) y) =>
            x.Kind == y.Kind && x.Name == y.Name;
        public int GetHashCode((PaperlessImportReport.SourceKind Kind, string Name) value) =>
            HashCode.Combine(value.Kind, value.Name);
    }
}
