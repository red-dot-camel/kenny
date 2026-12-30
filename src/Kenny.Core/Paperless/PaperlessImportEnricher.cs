using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Documents;
using Kenny.Core.Imaging;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Core.Rules;
using Kenny.Core.Tags;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Paperless;

/// <summary>Runs Kenny OCR and metadata AI for one Paperless import item, with private retry artifacts.</summary>
public sealed partial class PaperlessImportEnricher(
    JobFolders folders,
    PdfTools pdf,
    PageEnhancer enhancer,
    OcrEngines ocrEngines,
    MetadataAnalyzer analyzer,
    ArchiveContextProvider contexts,
    TagStore tags,
    Spending spending,
    IOptionsMonitor<KennyOptions> options,
    ILogger<PaperlessImportEnricher> logger) : IPaperlessImportEnricher
{
    public async Task<PaperlessImportEnrichment> EnrichAsync(
        PaperlessImportJob job,
        PaperlessImportPlan.DocumentEntry entry,
        PaperlessImportOriginal original,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(original);
        if (!AiProvider.Enabled(options.CurrentValue.Ai.Provider))
            return new() { Problem = "ai-disabled" };
        if (original.MediaType is not ("application/pdf" or "image/jpeg" or "image/png"))
            return new() { Problem = "unsupported-media-type" };

        var workId = WorkId(entry);
        folders.Create(workId);
        var expectedDigest = entry.OriginalSha256
            ?? throw new InvalidDataException("The Paperless original has no verified digest.");
        var digestFile = folders.File(workId, JobFolders.ImportSourceDigest);
        if (File.Exists(digestFile) && await File.ReadAllTextAsync(digestFile, cancellationToken).ConfigureAwait(false) != expectedDigest)
        {
            folders.Delete(workId);
            folders.Create(workId);
        }
        if (!folders.Exists(workId, JobFolders.ImportOriginal))
        {
            original.Content.Position = 0;
            await folders.WriteStreamAsync(workId, JobFolders.ImportOriginal, original.Content, cancellationToken).ConfigureAwait(false);
            await folders.WriteTextAsync(workId, JobFolders.ImportSourceDigest, expectedDigest, cancellationToken).ConfigureAwait(false);
        }
        original.Content.Position = 0;

        var ocrResult = await OcrAsync(job, entry, workId, original.MediaType, cancellationToken).ConfigureAwait(false);
        if (ocrResult.Text is not { Length: > 0 } text)
            return new() { Problem = ocrResult.Problem };

        var source = AiTaskSource.ForSource(entry.Source.Namespace, entry.Source.ItemId, entry.Source.Part);
        var replyJson = await folders.ReadTextAsync(workId, JobFolders.AiReply, cancellationToken).ConfigureAwait(false);
        if (replyJson is null)
        {
            var analysis = await analyzer.AnalyseAsync(source, job.OwnerId,
                $"{entry.Source.Namespace}:{entry.Source.ItemId}:{entry.Source.Part}", text, cancellationToken)
                .ConfigureAwait(false);
            if (analysis.ReplyJson is not { } validReply)
                return new() { Problem = AnalysisProblem(analysis.Problem) };
            replyJson = validReply;
            await folders.WriteTextAsync(workId, JobFolders.AiReply, replyJson, cancellationToken).ConfigureAwait(false);
        }

        var context = contexts.Get();
        if (context is null)
            return new() { Problem = "no-archive-context" };
        ModelReply reply;
        try
        {
            reply = ModelReply.Parse(replyJson);
        }
        catch (JsonException)
        {
            folders.Remove(workId, JobFolders.AiReply);
            return new() { Problem = "invalid-metadata-reply" };
        }
        var review = Reviewer.Review(reply, text, context, await tags.CatalogAsync(cancellationToken).ConfigureAwait(false));
        var draft = ReviewDrafts.Create(new Proposal(reply, review), context);
        draft.Tags.Clear();
        draft.Fields.Clear();
        var problems = ReviewDrafts.Validate(draft, context);
        var useAiTitle = !review.Unreadable
            && !problems.Any(problem => problem.Kind is DraftProblemKind.TitleMissing or DraftProblemKind.TitleTooLong);
        var useAiDate = review.Checks.Any(check => check.Label.Kind == TargetKind.Date && check.Grade == ValueGrade.TextMatch)
            && !problems.Any(problem => problem.Kind == DraftProblemKind.DateInvalid);
        var useAiCorrespondent = review.Checks.Any(check =>
            check.Label.Kind == TargetKind.Correspondent && check.Grade == ValueGrade.TextMatch)
            && !problems.Any(problem => problem.Kind == DraftProblemKind.NameTooLong && problem.Name == "Korrespondent");
        var useAiDocumentType = review.Checks.Any(check =>
            check.Label.Kind == TargetKind.DocumentType && check.Grade == ValueGrade.TextMatch)
            && !problems.Any(problem => problem.Kind == DraftProblemKind.NameTooLong && problem.Name == "Typ");
        var needsReview = review.Unreadable || review.Decision is not null || review.Status != ReviewStatus.Proposal
            || !useAiTitle || !useAiDate || !useAiCorrespondent || !useAiDocumentType;
        if (needsReview)
            LogNeedsReview(logger, job.Id, entry.Source.ItemId, review.Status);

        return new PaperlessImportEnrichment
        {
            Title = useAiTitle ? draft.Title : null,
            Summary = review.Unreadable ? "" : draft.Summary,
            Date = useAiDate ? Dates.ParseIso(draft.Date) : null,
            Correspondent = useAiCorrespondent && !string.IsNullOrWhiteSpace(draft.Correspondent)
                ? draft.Correspondent.Trim() : null,
            DocumentType = useAiDocumentType && !string.IsNullOrWhiteSpace(draft.DocumentType)
                ? draft.DocumentType.Trim() : null,
            UseAiTitle = useAiTitle,
            UseAiSummary = !review.Unreadable,
            UseAiDate = useAiDate,
            UseAiCorrespondent = useAiCorrespondent,
            UseAiDocumentType = useAiDocumentType,
            Pages = ocrResult.Pages,
            ArchivePdf = File.OpenRead(folders.File(workId, JobFolders.DocumentPdf)),
            Previews = OpenPreviews(ocrResult.PreviewFiles),
            Problem = needsReview ? "metadata-needs-review" : null,
        };
    }

    public void Complete(PaperlessImportPlan.DocumentEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        folders.Delete(WorkId(entry));
    }

    async Task<(string? Text, string Problem, IReadOnlyList<DocumentFiling.Page> Pages,
        IReadOnlyList<string> PreviewFiles)> OcrAsync(
        PaperlessImportJob job,
        PaperlessImportPlan.DocumentEntry entry,
        string workId,
        string mediaType,
        CancellationToken cancellationToken)
    {
        if (!folders.Exists(workId, JobFolders.TesseractText)
            || !folders.Exists(workId, JobFolders.TesseractPagesJson)
            || !folders.Exists(workId, JobFolders.DocumentPdf))
        {
            var original = folders.File(workId, JobFolders.ImportOriginal);
            var isPdf = mediaType == "application/pdf";
            var pageCount = isPdf ? await pdf.PageCountAsync(original, cancellationToken).ConfigureAwait(false) : 1;
            var rendered = new List<string>(pageCount);
            var images = new List<string>(pageCount);
            try
            {
                if (isPdf)
                {
                    for (var number = 1; number <= pageCount; number++)
                        rendered.Add(await pdf.RenderPageAsync(original, number, cancellationToken).ConfigureAwait(false));
                }
                else
                {
                    rendered.Add(original);
                }
                for (var index = 0; index < rendered.Count; index++)
                {
                    var enhanced = folders.TemporaryFile(workId, ".jpg");
                    enhancer.Enhance(rendered[index], enhanced, index + 1);
                    images.Add(enhanced);
                }
                var input = folders.TemporaryFile(workId, ".pdf");
                var output = folders.TemporaryFile(workId, ".pdf");
                try
                {
                    OcrMyPdf.BuildImagePdf(images, input);
                    var result = await ocrEngines.Get(OcrEngine.Tesseract).ReadAsync(input, output, cancellationToken)
                        .ConfigureAwait(false);
                    if (result.Problem == OcrProblem.ToolFailed)
                    {
                        LogTesseractFailed(logger, job.Id, entry.Source.ItemId, result.ExitCode, result.TimedOut);
                        return (null, "tesseract-failed", [], []);
                    }
                    var pageTexts = result.PageTexts?.Select(page => page.Text).ToArray()
                        ?? throw new InvalidDataException("Tesseract returned no page records.");
                    if (pageTexts.Length != pageCount)
                        throw new InvalidDataException("OCR page count changed.");
                    await folders.WriteTextAsync(workId, JobFolders.TesseractText,
                        string.Join("\n\n", pageTexts).Trim(), cancellationToken).ConfigureAwait(false);
                    await folders.WriteAsync(workId, JobFolders.TesseractPagesJson,
                        JsonSerializer.SerializeToUtf8Bytes(pageTexts), cancellationToken).ConfigureAwait(false);
                    folders.MoveInto(workId, output, JobFolders.DocumentPdf);
                    for (var index = 0; index < images.Count; index++)
                        folders.MoveInto(workId, images[index], JobFolders.EnhancedPage(index + 1));
                }
                finally
                {
                    foreach (var temporary in new[] { input, output })
                        File.Delete(temporary);
                }
            }
            catch (InvalidPdfException)
            {
                return (null, "invalid-pdf", [], []);
            }
            catch (TooManyPdfPagesException)
            {
                return (null, "too-many-pages", [], []);
            }
            catch (ToolMissingException exception)
            {
                LogToolMissing(logger, exception.Tool);
                return (null, "ocr-tool-missing", [], []);
            }
            finally
            {
                foreach (var image in rendered.Concat(images).Distinct(StringComparer.Ordinal))
                    if (image != original)
                        File.Delete(image);
            }
        }

        var text = await folders.ReadTextAsync(workId, JobFolders.TesseractText, cancellationToken).ConfigureAwait(false);
        var tesseractPages = await ReadPagesAsync(workId, cancellationToken).ConfigureAwait(false);
        if (options.CurrentValue.Ocr.Provider != OcrEngine.Tesseract)
            await RemoteOcrAsync(job, entry, workId, tesseractPages.Count, cancellationToken).ConfigureAwait(false);
        var mistralText = await folders.ReadTextAsync(workId, JobFolders.MistralText, cancellationToken).ConfigureAwait(false);
        var mistralPages = await ReadMistralPagesAsync(workId, cancellationToken).ConfigureAwait(false);
        var remoteEngine = ocrEngines.Selected.Key;
        var pages = Enumerable.Range(1, tesseractPages.Count).Select(number =>
            new DocumentFiling.Page(number, number, Texts(number, tesseractPages, mistralPages, remoteEngine))).ToArray();
        var previewFiles = new List<string>(pages.Length);
        for (var number = 1; number <= pages.Length; number++)
        {
            var preview = folders.File(workId, JobFolders.EnhancedPage(number));
            if (!File.Exists(preview))
            {
                var rendered = await pdf.RenderPageAsync(
                    folders.File(workId, JobFolders.DocumentPdf), number, cancellationToken).ConfigureAwait(false);
                try
                {
                    folders.MoveInto(workId, rendered, JobFolders.EnhancedPage(number));
                }
                finally
                {
                    if (File.Exists(rendered))
                        File.Delete(rendered);
                }
            }
            previewFiles.Add(preview);
        }
        return (mistralText ?? text, string.IsNullOrWhiteSpace(mistralText ?? text) ? "no-ocr-text" : "",
            pages, previewFiles);
    }

    async Task RemoteOcrAsync(
        PaperlessImportJob job,
        PaperlessImportPlan.DocumentEntry entry,
        string workId,
        int pageCount,
        CancellationToken cancellationToken)
    {
        if (!AiProvider.Enabled(options.CurrentValue.Ai.Provider)
            || folders.Exists(workId, JobFolders.MistralText) || folders.Exists(workId, JobFolders.ImportMistralState))
            return;
        var engine = ocrEngines.Selected;
        var source = AiTaskSource.ForSource(entry.Source.Namespace, entry.Source.ItemId, entry.Source.Part);
        var estimate = pageCount * engine.PricePerPageUsd;
        var reservation = await spending.ReserveAsync(
            source, null, engine.Provider, engine.Model, CostKind.Ocr, pageCount, estimate, cancellationToken)
            .ConfigureAwait(false);
        if (reservation is null)
            return;
        OcrEngineResult result;
        try
        {
            result = await engine.ReadAsync(folders.File(workId, JobFolders.DocumentPdf), null, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            await folders.WriteTextAsync(
                workId, JobFolders.ImportMistralState, "unreachable", CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        var cost = result.OutcomeUnknown
            ? reservation.EstimateUsd
            : result.Pages * engine.PricePerPageUsd;
        if (!result.OutcomeUnknown)
            await spending.SettleAsync(reservation, result.Pages, cost, cancellationToken).ConfigureAwait(false);
        if (result.Text is { Length: > 0 } text && result.PageTexts is { Count: > 0 } pages
            && pages.Count == pageCount)
        {
            await folders.WriteTextAsync(workId, JobFolders.MistralText, text, cancellationToken).ConfigureAwait(false);
            await folders.WriteAsync(workId, JobFolders.MistralPagesJson,
                JsonSerializer.SerializeToUtf8Bytes(pages.Select(p => p.Text).ToArray()), cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await folders.WriteTextAsync(workId, JobFolders.ImportMistralState,
                result.Problem?.ToString() ?? "invalid-response", cancellationToken).ConfigureAwait(false);
        }
        LogMistral(logger, job.Id, entry.Source.ItemId, result.Pages, result.Text?.Length ?? 0, cost, result.Problem);
    }

    async Task<IReadOnlyList<string>> ReadPagesAsync(string workId, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(folders.File(workId, JobFolders.TesseractPagesJson));
        return await JsonSerializer.DeserializeAsync<List<string>>(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false) ?? throw new InvalidDataException("The Tesseract page text disappeared.");
    }

    async Task<IReadOnlyList<string>> ReadMistralPagesAsync(string workId, CancellationToken cancellationToken)
    {
        if (!folders.Exists(workId, JobFolders.MistralPagesJson))
            return [];
        await using var stream = File.OpenRead(folders.File(workId, JobFolders.MistralPagesJson));
        return await JsonSerializer.DeserializeAsync<List<string>>(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false) ?? [];
    }

    static List<DocumentDetails.PageText> Texts(
        int number, IReadOnlyList<string> tesseract, IReadOnlyList<string> mistral, string remoteEngine)
    {
        var values = new List<DocumentDetails.PageText>
        {
            new(PageTextEngine.Tesseract, tesseract[number - 1]),
        };
        if (mistral.Count == tesseract.Count)
            values.Add(new(remoteEngine, mistral[number - 1]));
        return values;
    }

    static string[] SplitPages(string text, int pageCount)
    {
        var pages = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\f').Select(value => value.Trim()).ToList();
        while (pages.Count > pageCount && string.IsNullOrWhiteSpace(pages[^1]))
            pages.RemoveAt(pages.Count - 1);
        if (pages.Count != pageCount)
            throw new InvalidDataException("OCR page count changed.");
        return pages.ToArray();
    }

    static FileStream[] OpenPreviews(IReadOnlyList<string> files) =>
        files.Select(File.OpenRead).ToArray();

    static string WorkId(PaperlessImportPlan.DocumentEntry entry) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{entry.Source.Namespace}\n{entry.Source.ItemId}\n{entry.Source.Part}")).AsSpan(0, 16));

    static string AnalysisProblem(Ai.AnalysisProblem? problem) => problem switch
    {
        Ai.AnalysisProblem.DailyLimit => "daily-limit",
        Ai.AnalysisProblem.NoKey => "no-mistral-key",
        Ai.AnalysisProblem.NoContext => "no-archive-context",
        Ai.AnalysisProblem.NoText => "no-ocr-text",
        _ => "metadata-failed",
    };

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Import {JobId} item {SourceItemId}: Tesseract failed with exit code {ExitCode}, timed out {TimedOut}")]
    static partial void LogTesseractFailed(
        ILogger logger, Guid jobId, string sourceItemId, int exitCode, bool timedOut);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Paperless import OCR tool is missing: {Tool}")]
    static partial void LogToolMissing(ILogger logger, string tool);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Import {JobId} item {SourceItemId}: metadata status {Status}; automatic filing withheld")]
    static partial void LogNeedsReview(ILogger logger, Guid jobId, string sourceItemId, ReviewStatus status);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Import {JobId} item {SourceItemId}: Mistral OCR read {Pages} pages and {TextLength} characters, estimated {CostUsd} USD ({Problem})")]
    static partial void LogMistral(
        ILogger logger, Guid jobId, string sourceItemId, int pages, int textLength, decimal costUsd, OcrProblem? problem);
}
