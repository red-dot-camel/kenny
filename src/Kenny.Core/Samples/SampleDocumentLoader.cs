using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Core.Maintenance;
using Kenny.Core.Settings;
using Kenny.Core.Tags;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kenny.Core.Samples;

/// <summary>
/// Files a sample set into the archive on the server, optionally after erasing it. The metadata and page text come from the
/// catalog, so neither OCR nor an AI service is involved. Filing is keyed by catalog file, so a repeat run adds nothing twice.
/// </summary>
public sealed partial class SampleDocumentLoader(
    SampleCatalogs catalogs,
    DevelopmentReset reset,
    ArchiveContextStore archiveContext,
    DocumentWriter writer,
    AccountService accounts,
    IDbContextFactory<KennyDb> databases,
    CorrespondentResolutionService correspondents,
    PdfTools pdf,
    OperationGate gate,
    IHostApplicationLifetime lifetime,
    TimeProvider time,
    ILogger<SampleDocumentLoader> logger)
{
    internal const string SourceNamespace = "sample-documents";

    int _running;
    SampleLoadStatus _status = new(SampleLoadState.Idle);

    /// <summary>The latest run since the server started.</summary>
    public SampleLoadStatus Status => Volatile.Read(ref _status);

    /// <summary>The language codes of the available sample sets.</summary>
    public IReadOnlyList<string> Languages() => catalogs.Languages();

    /// <summary>Starts a run in the background. <paramref name="eraseConfirmation"/> is the reset confirmation, used only with <paramref name="erase"/>.</summary>
    public async Task<SampleStartOutcome> StartAsync(
        SignedInUser? caller, string language, bool erase, string? eraseConfirmation, Guid? initiatingCircuit,
        CancellationToken cancellationToken)
    {
        if (caller is null
            || await accounts.CurrentAsync(caller.Id, caller.SecurityStamp, cancellationToken).ConfigureAwait(false)
                is not { IsAdmin: true } admin)
            return SampleStartOutcome.Refused;
        var set = await catalogs.LoadAsync(language, cancellationToken).ConfigureAwait(false);
        if (set is null)
            return SampleStartOutcome.UnknownLanguage;
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return SampleStartOutcome.AlreadyRunning;

        var started = false;
        try
        {
            if (erase)
            {
                var result = await reset.ResetAsync(caller, eraseConfirmation ?? "", initiatingCircuit, cancellationToken)
                    .ConfigureAwait(false);
                if (result != ResetResult.Completed)
                    return result switch
                    {
                        ResetResult.Busy => SampleStartOutcome.Busy,
                        ResetResult.Refused => SampleStartOutcome.Refused,
                        _ => SampleStartOutcome.EraseFailed,
                    };
            }
            Volatile.Write(ref _status, new(SampleLoadState.Running, language, set.Documents.Count));
            started = true;
            _ = Task.Run(() => RunAsync(admin, set, lifetime.ApplicationStopping), CancellationToken.None);
            return SampleStartOutcome.Started;
        }
        finally
        {
            if (!started)
                Volatile.Write(ref _running, 0);
        }
    }

    async Task RunAsync(SignedInUser admin, SampleSet set, CancellationToken cancellationToken)
    {
        int added = 0, existing = 0, failed = 0;
        LogStarted(set.Language, set.Documents.Count);
        try
        {
            using var operation = await gate.EnterAsync(cancellationToken).ConfigureAwait(false);
            // An erase forgets the stored context. Its vocabulary must be back before the samples add their own, or the
            // next start imports the configured file into an archive whose fields it does not know.
            await archiveContext.InitializeAfterResetAsync(cancellationToken).ConfigureAwait(false);
            var vocabulary = new Vocabulary(databases, time);
            foreach (var entry in set.Documents)
            {
                try
                {
                    if (await FileAsync(admin, set.Language, entry, vocabulary, cancellationToken).ConfigureAwait(false))
                        added++;
                    else
                        existing++;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failed++;
                    LogEntryFailed(logger, exception.GetType().Name, exception);
                }
                Volatile.Write(ref _status, new(SampleLoadState.Running, set.Language, set.Documents.Count, added, existing, failed));
            }
            Volatile.Write(ref _status, new(
                failed == 0 ? SampleLoadState.Completed : SampleLoadState.Failed, set.Language, set.Documents.Count, added, existing, failed));
            LogFinished(set.Language, added, existing, failed);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Volatile.Write(ref _status, new(SampleLoadState.Failed, set.Language, set.Documents.Count, added, existing, failed));
            LogRunFailed(logger, exception.GetType().Name, exception);
        }
        catch (OperationCanceledException)
        {
            Volatile.Write(ref _status, new(SampleLoadState.Failed, set.Language, set.Documents.Count, added, existing, failed));
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Files one entry and returns false when it was already filed.</summary>
    async Task<bool> FileAsync(
        SignedInUser admin, string language, SampleDocumentEntry entry, Vocabulary vocabulary, CancellationToken cancellationToken)
    {
        var source = new DocumentDetails.SourceLink(SourceNamespace, $"{language}/{entry.File}", 1);
        if ((await writer.LookupAsync(source, cancellationToken).ConfigureAwait(false)).State != DocumentSourceState.Missing)
            return false;
        var path = catalogs.PdfPath(language, entry.File) ?? throw new InvalidDataException("A sample file is outside the sample folder.");
        if (entry.Pages.Count == 0)
            throw new InvalidDataException("A sample entry has no pages.");

        int? correspondentId = null;
        if (!string.IsNullOrWhiteSpace(entry.Correspondent))
        {
            var resolution = await correspondents.ResolveAsync(
                entry.Correspondent, cancellationToken, create: true, keepSeparate: true).ConfigureAwait(false);
            correspondentId = resolution.CorrespondentId
                ?? throw new InvalidOperationException("A sample correspondent did not resolve to an identity.");
            await correspondents.RememberPendingAsync(
                resolution, SourceNamespace, entry.File, documentId: null, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        int? typeId = entry.Type is null ? null : await vocabulary.TypeAsync(entry.Type, cancellationToken).ConfigureAwait(false);
        var tags = new List<int>();
        foreach (var tag in entry.Tags)
            tags.Add(await vocabulary.TagAsync(tag, entry.File, cancellationToken).ConfigureAwait(false));
        var fields = new List<DocumentFiling.Field>();
        foreach (var field in entry.Fields)
            fields.Add(new(await vocabulary.FieldAsync(field.Name, field.Kind, cancellationToken).ConfigureAwait(false),
                field.Text, field.Date, null, field.Number, null, field.Currency));

        // The sample folder may be read-only, and Poppler writes beside its input.
        var work = Directory.CreateTempSubdirectory("kenny-sample-");
        var streams = new List<Stream>();
        try
        {
            var copy = Path.Combine(work.FullName, "sample.pdf");
            File.Copy(path, copy);
            var pages = entry.Pages.Select((page, index) =>
                new DocumentFiling.Page(index + 1, index + 1, [new(page.Engine, page.Text)])).ToList();
            var original = Open(copy, streams);
            var assets = new List<DocumentFiling.Asset>
            {
                new(DocumentAssetKind.Original, "application/pdf", original,
                    pages.Select(page => new DocumentFiling.AssetPage(page.Number, page.Number)).ToList()),
            };
            foreach (var page in pages)
            {
                var jpeg = await pdf.RenderPageAsync(copy, page.Number, cancellationToken).ConfigureAwait(false);
                assets.Add(new(DocumentAssetKind.Preview, "image/jpeg", Open(jpeg, streams), [new(1, page.Number)]));
            }
            var filing = new DocumentFiling(source, admin.Id, entry.Title, pages, assets)
            {
                HouseholdVisible = true,
                Summary = entry.Summary,
                DocumentDate = entry.Date,
                CorrespondentId = correspondentId,
                TypeId = typeId,
                TagIds = tags,
                Fields = fields,
                ReviewedBy = admin.DisplayName,
                ReviewedAt = time.GetUtcNow(),
            };
            await writer.FileAsync(filing, cancellationToken).ConfigureAwait(false);
            return true;
        }
        finally
        {
            foreach (var stream in streams)
                await stream.DisposeAsync().ConfigureAwait(false);
            work.Delete(recursive: true);
        }
    }

    static FileStream Open(string path, List<Stream> streams)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        streams.Add(stream);
        return stream;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Adding sample documents for language {Language}: {Count} entries")]
    partial void LogStarted(string language, int count);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Sample documents for language {Language} finished: {Added} added, {Existing} already there, {Failed} failed")]
    partial void LogFinished(string language, int added, int existing, int failed);

    [LoggerMessage(Level = LogLevel.Error, Message = "A sample document could not be filed ({ExceptionType})")]
    static partial void LogEntryFailed(ILogger logger, string exceptionType, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Adding sample documents stopped ({ExceptionType})")]
    static partial void LogRunFailed(ILogger logger, string exceptionType, Exception exception);

    /// <summary>Looks up or creates the shared vocabulary once per run.</summary>
    sealed class Vocabulary(IDbContextFactory<KennyDb> databases, TimeProvider time)
    {
        readonly Dictionary<string, int> _tags = new(StringComparer.Ordinal);
        readonly Dictionary<string, int> _types = new(StringComparer.Ordinal);
        readonly Dictionary<string, int> _fields = new(StringComparer.Ordinal);

        public async Task<int> TypeAsync(string name, CancellationToken cancellationToken)
        {
            if (_types.TryGetValue(name, out var cached))
                return cached;
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO document_types (name) VALUES ({name}) ON CONFLICT (name) DO NOTHING", cancellationToken)
                .ConfigureAwait(false);
            return _types[name] = await db.Set<DocumentType>().Where(t => t.Name == name).Select(t => t.Id)
                .SingleAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>A standard tag keeps its rule when it has to be created, for instance after an erase in another language.</summary>
        public async Task<int> TagAsync(string name, string file, CancellationToken cancellationToken)
        {
            if (_tags.TryGetValue(name, out var cached))
                return cached;
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            if (await db.Set<DocumentTag>().Where(t => t.Name == name).Select(t => (int?)t.Id)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } existing)
                return _tags[name] = existing;
            var definition = new[] { UiLanguage.English, UiLanguage.German }
                .SelectMany(language => DefaultTags.For(language))
                .FirstOrDefault(tag => tag.Name == name)
                ?? throw new InvalidDataException($"Sample entry {file} uses a tag that is not a standard tag.");
            var row = DefaultTags.Row(definition, time.GetUtcNow());
            db.Set<DocumentTag>().Add(row);
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                return _tags[name] = await db.Set<DocumentTag>().Where(t => t.Name == name).Select(t => t.Id)
                    .SingleAsync(cancellationToken).ConfigureAwait(false);
            }
            return _tags[name] = row.Id;
        }

        public async Task<int> FieldAsync(string name, DocumentFieldKind kind, CancellationToken cancellationToken)
        {
            if (_fields.TryGetValue(name, out var cached))
                return cached;
            var storedKind = kind.ToString();
            await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO document_fields (name, kind) VALUES ({name}, {storedKind}) ON CONFLICT (name) DO NOTHING",
                cancellationToken).ConfigureAwait(false);
            var definition = await db.Set<DocumentField>().Where(f => f.Name == name).SingleAsync(cancellationToken)
                .ConfigureAwait(false);
            if (definition.Kind != kind)
                throw new InvalidDataException($"Archive field '{name}' has a different type.");
            return _fields[name] = definition.Id;
        }
    }
}
