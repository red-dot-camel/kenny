using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Jobs;
using Kenny.Core.Rules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Paperless;

/// <summary>
/// Uploads a reviewed job to Paperless and finishes the document (docs/design.md, "Upload to Paperless", steps 1 to 5).
/// Every step records its result in the job before the next one starts and checks before it acts (an existing document,
/// label, note or value), so a retry or a restart after any failure repeats nothing twice. Expected failures end in
/// <see cref="JobState.Failed"/> with a <see cref="PaperlessProblem"/>; the job folder is kept until the document is verified.
/// </summary>
public sealed partial class DocumentUploader(
    JobStore store,
    JobFolders folders,
    ReviewDrafts drafts,
    ArchiveContextProvider contexts,
    PaperlessClient client,
    PaperlessCatalogCache catalogs,
    IOptionsMonitor<KennyOptions> options,
    PaperlessTimings timings,
    TimeProvider time,
    ILogger<DocumentUploader> logger)
{
    /// <summary>The prefix of kenny's and OmNom's summary note; a document never gets a second one.</summary>
    public const string NotePrefix = "KI · ";

    // Paperless keeps the original file name; the title is set separately, so the name carries nothing.
    const string FileName = "scan.pdf";

    /// <summary>Runs or resumes the upload of a job in <see cref="JobState.Uploading"/> or <see cref="JobState.Finishing"/>.</summary>
    public async Task UploadAsync(string jobId, CancellationToken cancellationToken)
    {
        var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is not { State: JobState.Uploading or JobState.Finishing })
            return;
        var draft = await drafts.GetAsync(jobId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("A job in upload has no review draft.");
        var started = time.GetTimestamp();
        var documentId = job.PaperlessDocumentId;
        if (documentId is null)
        {
            documentId = await SendAsync(job, draft, cancellationToken).ConfigureAwait(false);
            if (documentId is null)
                return;
        }
        if (!await FinishAsync(jobId, documentId.Value, draft, cancellationToken).ConfigureAwait(false))
            return;

        var done = await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Done;
            j.UploadStep = null;
            j.UploadProblem = null;
            j.UploadDetail = null;
            j.FullText = draft.FullText;
        }, cancellationToken).ConfigureAwait(false);
        // Decision 10: the scan is deleted as soon as Paperless has the document as reviewed.
        folders.Delete(jobId);
        var elapsed = (long)time.GetElapsedTime(started).TotalMilliseconds;
        var alreadyThere = done?.AlreadyInPaperless ?? false;
        LogDone(jobId, documentId.Value, alreadyThere, elapsed);
    }

    // Steps 1 to 3. Returns the document ID, or null when the job failed (recorded).
    async Task<int?> SendAsync(Job job, ReviewDraft draft, CancellationToken cancellationToken)
    {
        var pdf = await File.ReadAllBytesAsync(folders.File(job.Id, JobFolders.DocumentPdf), cancellationToken).ConfigureAwait(false);
        var taskId = job.PaperlessTaskId;
        if (taskId is null)
        {
            await StepAsync(job.Id, UploadStep.Checking, cancellationToken).ConfigureAwait(false);
            var existing = await ExistingAsync(pdf, cancellationToken).ConfigureAwait(false);
            if (!existing.Succeeded)
                return await FailAsync(job.Id, existing.Problem).ConfigureAwait(false);
            if (existing.Value is { } found)
                return await LinkAsync(job.Id, found, alreadyThere: true, cancellationToken).ConfigureAwait(false);

            await StepAsync(job.Id, UploadStep.Labels, cancellationToken).ConfigureAwait(false);
            var labels = await LabelsAsync(job.Id, draft, cancellationToken).ConfigureAwait(false);
            if (labels is null)
                return null;

            await StepAsync(job.Id, UploadStep.Sending, cancellationToken).ConfigureAwait(false);
            var upload = new PaperlessUpload(Text.Clean(draft.Title), IsoDate(draft.Date), labels.Correspondent, labels.DocumentType, labels.Tags);
            var sent = await client.UploadAsync(pdf, FileName, upload, cancellationToken).ConfigureAwait(false);
            if (!sent.Succeeded || sent.Value is null)
                return await FailAsync(job.Id, sent.Problem ?? PaperlessProblem.InvalidResponse).ConfigureAwait(false);
            taskId = sent.Value;
            var since = time.GetUtcNow();
            await store.UpdateAsync(job.Id, j =>
            {
                j.PaperlessTaskId = sent.Value;
                j.PaperlessTaskSince = since;
            }, cancellationToken).ConfigureAwait(false);
            LogSent(job.Id, pdf.Length, labels.Tags.Count);
        }
        return await WaitForTaskAsync(job.Id, taskId, pdf, cancellationToken).ConfigureAwait(false);
    }

    async Task<int?> WaitForTaskAsync(string jobId, string taskId, byte[] pdf, CancellationToken cancellationToken)
    {
        await StepAsync(jobId, UploadStep.WaitingForPaperless, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var task = await client.TaskAsync(taskId, cancellationToken).ConfigureAwait(false);
            // A task Paperless does not list yet counts as pending.
            if (!task.Succeeded && task.Problem != PaperlessProblem.NotFound)
                return await FailAsync(jobId, task.Problem).ConfigureAwait(false);
            if (task.Value is { Status: PaperlessTaskStatus.Success } success)
            {
                if (success.DocumentId is { } id)
                    return await LinkAsync(jobId, id, alreadyThere: false, cancellationToken).ConfigureAwait(false);
                // Some versions report the ID only in the result text; the checksum finds the document instead.
                var created = await ExistingAsync(pdf, cancellationToken).ConfigureAwait(false);
                return created.Value is { } byChecksum
                    ? await LinkAsync(jobId, byChecksum, alreadyThere: false, cancellationToken).ConfigureAwait(false)
                    : await FailAsync(jobId, created.Problem ?? PaperlessProblem.InvalidResponse).ConfigureAwait(false);
            }
            if (task.Value is { Status: PaperlessTaskStatus.Failure } failure)
            {
                LogTaskFailed(jobId, failure.Duplicate);
                if (failure.Duplicate)
                {
                    var existing = await ExistingAsync(pdf, cancellationToken).ConfigureAwait(false);
                    if (existing.Value is { } found)
                        return await LinkAsync(jobId, found, alreadyThere: true, cancellationToken).ConfigureAwait(false);
                }
                // The file never became a document, so a retry uploads again.
                await store.UpdateAsync(jobId, j =>
                {
                    j.PaperlessTaskId = null;
                    j.PaperlessTaskSince = null;
                }, cancellationToken).ConfigureAwait(false);
                return await FailAsync(jobId, PaperlessProblem.ConsumptionFailed).ConfigureAwait(false);
            }
            var job = await store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
            if (job?.PaperlessTaskSince is { } since && time.GetUtcNow() - since > timings.TaskTimeout)
                return await FailAsync(jobId, PaperlessProblem.StillProcessing).ConfigureAwait(false);
            await Task.Delay(timings.TaskPoll, time, cancellationToken).ConfigureAwait(false);
        }
    }

    // Steps 4 and 5. Returns false when the job failed (recorded).
    async Task<bool> FinishAsync(string jobId, int documentId, ReviewDraft draft, CancellationToken cancellationToken)
    {
        await StepAsync(jobId, UploadStep.Finishing, cancellationToken).ConfigureAwait(false);
        var labels = await LabelsAsync(jobId, draft, cancellationToken).ConfigureAwait(false);
        if (labels is null)
            return false;
        var document = await client.DocumentAsync(documentId, withContent: false, cancellationToken).ConfigureAwait(false);
        if (!document.Succeeded || document.Value is not { } current)
        {
            await FailAsync(jobId, document.Problem ?? PaperlessProblem.InvalidResponse).ConfigureAwait(false);
            return false;
        }

        var title = Text.Clean(draft.Title);
        var date = IsoDate(draft.Date);
        var content = draft.FullText == OcrEngine.Mistral
            ? (await folders.ReadTextAsync(jobId, JobFolders.MistralText, cancellationToken).ConfigureAwait(false))?.Trim()
            : null;
        // A PATCH replaces whole lists: tags keep what Paperless added on its own, custom fields keep the ones kenny does not write.
        var tags = current.Tags.Union(labels.Tags).Order().ToList();
        var fields = current.CustomFields.Where(f => !labels.Fields.ContainsKey(f.Field))
            .Select(f => (JsonNode)new JsonObject { ["field"] = f.Field, ["value"] = f.Value?.DeepClone() })
            .Concat(labels.Fields.Select(f => (JsonNode)new JsonObject { ["field"] = f.Key, ["value"] = f.Value }))
            .ToArray();
        var patch = new JsonObject
        {
            ["title"] = title,
            ["tags"] = new JsonArray(tags.Select(t => (JsonNode)t).ToArray()),
            ["custom_fields"] = new JsonArray(fields),
        };
        if (date is not null)
            patch["created"] = date;
        if (labels.Correspondent is { } correspondent)
            patch["correspondent"] = correspondent;
        if (labels.DocumentType is { } type)
            patch["document_type"] = type;
        // Decision 5: no owner, so every Paperless user sees the document. The upload made kenny the owner.
        if (current.Owner is not null)
            patch["owner"] = null;
        if (content is not null)
            patch["content"] = content;
        var patched = await client.PatchDocumentAsync(documentId, patch, cancellationToken).ConfigureAwait(false);
        if (!patched.Succeeded)
        {
            await FailAsync(jobId, patched.Problem).ConfigureAwait(false);
            return false;
        }

        var summary = Text.Clean(draft.Summary);
        if (summary.Length > 0 && !current.Notes.Any(n => n.StartsWith(NotePrefix.TrimEnd(), StringComparison.Ordinal)))
        {
            var note = await client.AddNoteAsync(documentId, NotePrefix + summary, cancellationToken).ConfigureAwait(false);
            if (!note.Succeeded)
            {
                await FailAsync(jobId, note.Problem).ConfigureAwait(false);
                return false;
            }
        }

        await StepAsync(jobId, UploadStep.Verifying, cancellationToken).ConfigureAwait(false);
        var after = await client.DocumentAsync(documentId, withContent: content is not null, cancellationToken).ConfigureAwait(false);
        if (!after.Succeeded || after.Value is not { } read)
        {
            await FailAsync(jobId, after.Problem ?? PaperlessProblem.InvalidResponse).ConfigureAwait(false);
            return false;
        }
        var differing = new List<string>();
        if (Text.Clean(read.Title) != title)
            differing.Add("title");
        if (date is not null && !(read.Created?.StartsWith(date, StringComparison.Ordinal) ?? false))
            differing.Add("created");
        if (labels.Correspondent is not null && read.Correspondent != labels.Correspondent)
            differing.Add("correspondent");
        if (labels.DocumentType is not null && read.DocumentType != labels.DocumentType)
            differing.Add("document_type");
        if (!labels.Tags.All(read.Tags.Contains))
            differing.Add("tags");
        if (read.Owner is not null)
            differing.Add("owner");
        foreach (var (field, value) in labels.Fields)
        {
            if (ValueText(read.CustomFields.FirstOrDefault(f => f.Field == field)?.Value) != value)
                differing.Add(labels.FieldNames[field]);
        }
        if (summary.Length > 0 && !read.Notes.Any(n => n.StartsWith(NotePrefix.TrimEnd(), StringComparison.Ordinal)))
            differing.Add("notes");
        if (content is not null && read.Content?.Trim() != content)
            differing.Add("content");
        if (differing.Count > 0)
        {
            await FailAsync(jobId, PaperlessProblem.Mismatch, string.Join(", ", differing)).ConfigureAwait(false);
            return false;
        }
        return true;
    }

    /// <summary>
    /// The IDs to write: correspondent, type and tags (created when missing, without matching and owner) and the custom
    /// field values in Paperless's form, with the marker. Null when the job failed (recorded).
    /// </summary>
    async Task<ResolvedLabels?> LabelsAsync(string jobId, ReviewDraft draft, CancellationToken cancellationToken)
    {
        var read = await catalogs.GetAsync(fresh: true, cancellationToken).ConfigureAwait(false);
        if (!read.Succeeded || read.Value is not { } catalog)
        {
            await FailAsync(jobId, read.Problem ?? PaperlessProblem.InvalidResponse).ConfigureAwait(false);
            return null;
        }
        var context = contexts.Get();
        var marker = options.CurrentValue.Marker;
        var problems = ReviewDrafts.Validate(draft, context, catalog, marker);
        var missing = problems.Where(p => p.Kind == DraftProblemKind.FieldMissingInPaperless).Select(p => p.Name).OfType<string>().ToList();
        if (missing.Count > 0)
        {
            await FailAsync(jobId, PaperlessProblem.MissingCustomField, string.Join(", ", missing)).ConfigureAwait(false);
            return null;
        }
        if (problems.Count > 0)
        {
            await FailAsync(jobId, PaperlessProblem.InvalidDraft, string.Join(", ", problems.Select(p => p.Name ?? p.Kind.ToString()).Distinct())).ConfigureAwait(false);
            return null;
        }

        int? correspondent = null;
        var correspondentName = Text.Clean(draft.Correspondent);
        if (correspondentName.Length > 0)
        {
            var match = ReviewDrafts.CorrespondentMatch(correspondentName, catalog);
            var id = await LabelIdAsync(jobId, LabelKind.Correspondent, match.Name, catalog, cancellationToken).ConfigureAwait(false);
            if (id is null)
                return null;
            correspondent = id;
        }
        int? type = null;
        var typeName = Text.Clean(draft.DocumentType);
        if (typeName.Length > 0)
        {
            type = await LabelIdAsync(jobId, LabelKind.DocumentType, typeName, catalog, cancellationToken).ConfigureAwait(false);
            if (type is null)
                return null;
        }
        var tags = new List<int>();
        foreach (var tagName in draft.Tags.Select(Text.Clean).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal))
        {
            if (await LabelIdAsync(jobId, LabelKind.Tag, tagName, catalog, cancellationToken).ConfigureAwait(false) is not { } tag)
                return null;
            if (!tags.Contains(tag))
                tags.Add(tag);
        }

        var fields = new Dictionary<int, string>();
        var names = new Dictionary<int, string>();
        foreach (var field in draft.Fields.Where(f => f.Value.Trim().Length > 0))
        {
            // Validate found every field and every value fit.
            var definition = ReviewDrafts.Field(catalog, field.Name) ?? throw new InvalidOperationException("A checked field is missing.");
            fields[definition.Id] = PaperlessValues.ForField(definition.DataType, field.Value.Trim()).Value;
            names[definition.Id] = definition.Name;
        }
        var markerField = ReviewDrafts.Field(catalog, marker.Field) ?? throw new InvalidOperationException("The checked marker field is missing.");
        var markerValue = PaperlessValues.ForField(markerField.DataType, marker.Value);
        if (markerValue.Problem is not null)
        {
            await FailAsync(jobId, PaperlessProblem.InvalidDraft, markerField.Name).ConfigureAwait(false);
            return null;
        }
        fields[markerField.Id] = markerValue.Value;
        names[markerField.Id] = markerField.Name;
        return new ResolvedLabels(correspondent, type, tags, fields, names);
    }

    async Task<int?> LabelIdAsync(string jobId, LabelKind kind, string name, PaperlessCatalog catalog, CancellationToken cancellationToken)
    {
        if (ReviewDrafts.Label(catalog.Labels(kind), name) is { } existing)
            return existing.Id;
        var created = await client.CreateLabelAsync(kind, name, cancellationToken).ConfigureAwait(false);
        if (!created.Succeeded || created.Value is null)
            return await FailAsync(jobId, created.Problem ?? PaperlessProblem.InvalidResponse).ConfigureAwait(false);
        catalogs.Invalidate();
        LogLabelCreated(jobId, kind, created.Value.Id);
        return created.Value.Id;
    }

    Task<PaperlessResult<int?>> ExistingAsync(byte[] pdf, CancellationToken cancellationToken)
    {
#pragma warning disable CA5351 // Paperless identifies files by their MD5 checksum; nothing here depends on its strength.
        var md5 = Convert.ToHexStringLower(MD5.HashData(pdf));
#pragma warning restore CA5351
        return client.FindByChecksumAsync(md5, cancellationToken);
    }

    async Task<int?> LinkAsync(string jobId, int documentId, bool alreadyThere, CancellationToken cancellationToken)
    {
        await store.UpdateAsync(jobId, j =>
        {
            j.PaperlessDocumentId = documentId;
            j.AlreadyInPaperless = alreadyThere;
            j.State = JobState.Finishing;
        }, cancellationToken).ConfigureAwait(false);
        LogLinked(jobId, documentId, alreadyThere);
        return documentId;
    }

    Task<Job?> StepAsync(string jobId, UploadStep step, CancellationToken cancellationToken) =>
        store.UpdateAsync(jobId, j => j.UploadStep = step, cancellationToken);

    // Always returns null, so a failing step can end with `return await FailAsync(…)`.
    async Task<int?> FailAsync(string jobId, PaperlessProblem? problem, string? detail = null)
    {
        var reason = problem ?? PaperlessProblem.InvalidResponse;
        await store.UpdateAsync(jobId, j =>
        {
            j.State = JobState.Failed;
            j.UploadStep = null;
            j.UploadProblem = reason;
            j.UploadDetail = detail;
        }, CancellationToken.None).ConfigureAwait(false);
        LogFailed(jobId, reason, detail ?? "");
        return null;
    }

    static string? IsoDate(string value) => Dates.ParseIso(value.Trim()) is { } date ? Dates.ToIso(date) : null;

    static string? ValueText(JsonNode? value) => value?.GetValueKind() switch
    {
        null or JsonValueKind.Null => null,
        JsonValueKind.String => (string?)value,
        _ => value?.ToJsonString(),
    };

    sealed record ResolvedLabels(int? Correspondent, int? DocumentType, IReadOnlyList<int> Tags, IReadOnlyDictionary<int, string> Fields, IReadOnlyDictionary<int, string> FieldNames);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: created Paperless {Kind} {LabelId}")]
    partial void LogLabelCreated(string jobId, LabelKind kind, int labelId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: sent {Bytes} bytes to Paperless with {Tags} tags")]
    partial void LogSent(string jobId, int bytes, int tags);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: Paperless could not consume the file, duplicate {Duplicate}")]
    partial void LogTaskFailed(string jobId, bool duplicate);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: Paperless document {DocumentId}, already there {AlreadyThere}")]
    partial void LogLinked(string jobId, int documentId, bool alreadyThere);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: upload failed with {Problem} {Detail}")]
    partial void LogFailed(string jobId, PaperlessProblem problem, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: done as Paperless document {DocumentId}, already there {AlreadyThere}, in {ElapsedMs} ms")]
    partial void LogDone(string jobId, int documentId, bool alreadyThere, long elapsedMs);
}
