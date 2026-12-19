using System.Text.Json;
using Kenny.Core.Configuration;
using Kenny.Core.Ocr;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Ai;

/// <summary>
/// Asks Mistral for the metadata proposal, as OmNom's <c>request_one</c> does (docs/design.md, "Reply handling"): up to three
/// attempts that share format errors and retryable HTTP errors, a format error fed back into the next prompt, one extra
/// attempt with the larger token limit when the reply is cut off, and a stop at once on key, billing and model errors.
/// Every request is checked against the daily limit first and recorded in the ledger afterwards.
/// </summary>
public sealed partial class MetadataAnalyzer(
    MistralChatClient chat,
    ArchiveContextProvider contexts,
    Spending spending,
    IOptionsMonitor<KennyOptions> options,
    MistralTimings timings,
    Random random,
    TimeProvider time,
    ILogger<MetadataAnalyzer> logger)
{
    public const int TokenLimit = 32_768;
    public const int LargerTokenLimit = 65_536;
    const int Attempts = 3;

    public async Task<AnalysisResult> AnalyseAsync(string jobId, string ocrText, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ocrText);
        if (string.IsNullOrWhiteSpace(ocrText))
            return new AnalysisResult(null, AnalysisProblem.NoText, ChatUsage.None, 0, 0);
        var context = contexts.Get();
        if (context is null)
            return new AnalysisResult(null, AnalysisProblem.NoContext, ChatUsage.None, 0, 0);

        var mistral = options.CurrentValue.Mistral;
        var user = MetadataPrompt.User(ocrText);
        var usage = ChatUsage.None;
        var cost = 0m;
        var requests = 0;
        var limit = TokenLimit;
        string? formatError = null;
        AnalysisProblem problem = AnalysisProblem.Unreachable;

        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var system = MetadataPrompt.System(context, ocrText, formatError);
            if (!await spending.FitsAsync(Estimate(system.Length + user.Length, limit, mistral), cancellationToken).ConfigureAwait(false))
                return new AnalysisResult(null, AnalysisProblem.DailyLimit, usage, cost, requests);

            var answer = await chat.SendAsync(system, user, limit, cancellationToken).ConfigureAwait(false);
            if (answer.Failure == ChatFailure.NoKey)
                return new AnalysisResult(null, AnalysisProblem.NoKey, usage, cost, requests);
            requests++;
            if (answer.Usage.PromptTokens + answer.Usage.CompletionTokens > 0)
            {
                var spent = Price(answer.Usage, mistral);
                await spending.RecordAsync(jobId, CostKind.Chat, answer.Usage.PromptTokens + answer.Usage.CompletionTokens, spent, cancellationToken).ConfigureAwait(false);
                usage = usage.Add(answer.Usage);
                cost += spent;
            }

            if (answer.FinishReason == "length")
            {
                LogTokenLimit(jobId, limit);
                if (limit == LargerTokenLimit)
                    return new AnalysisResult(null, AnalysisProblem.TokenLimit, usage, cost, requests);
                // The larger limit is an extra attempt, as in OmNom, and follows without a wait.
                limit = LargerTokenLimit;
                attempt--;
                continue;
            }

            if (answer.Failure is null && answer.Content is { } content)
            {
                formatError = Validate(content, out var json);
                if (formatError is null)
                {
                    LogAnalysed(jobId, requests, usage.PromptTokens, usage.CompletionTokens, cost);
                    return new AnalysisResult(json, null, usage, cost, requests);
                }
                LogFormatError(jobId, attempt);
                problem = AnalysisProblem.InvalidReply;
            }
            else if (answer.Failure == ChatFailure.NoText)
            {
                formatError = "Kein Antworttext";
                problem = AnalysisProblem.InvalidReply;
            }
            else if (answer.Failure == ChatFailure.Http)
            {
                switch (answer.StatusCode)
                {
                    case 401 or 403: return new AnalysisResult(null, AnalysisProblem.Unauthorized, usage, cost, requests);
                    case 402: return new AnalysisResult(null, AnalysisProblem.PaymentRequired, usage, cost, requests);
                    case 404: return new AnalysisResult(null, AnalysisProblem.ModelNotFound, usage, cost, requests);
                    case 429: problem = AnalysisProblem.RateLimited; break;
                    case 408 or 500 or 502 or 503 or 504: problem = AnalysisProblem.ServerError; break;
                    default: return new AnalysisResult(null, AnalysisProblem.Refused, usage, cost, requests);
                }
            }
            else
            {
                problem = answer.Failure == ChatFailure.InvalidResponse ? AnalysisProblem.InvalidReply : AnalysisProblem.Unreachable;
            }

            if (attempt < Attempts)
                await Task.Delay(timings.ChatRetryStep * attempt + TimeSpan.FromSeconds(random.NextDouble()), time, cancellationToken).ConfigureAwait(false);
        }
        LogFailed(jobId, problem, requests);
        return new AnalysisResult(null, problem, usage, cost, requests);
    }

    /// <summary>
    /// OmNom's schema check: a JSON object; <c>titel</c> and <c>kurz</c> non-empty strings; <c>tags</c> and <c>felder</c> arrays of
    /// objects; <c>entscheidung</c> a string (a key of the single pass). Returns OmNom's German error text, or null when valid.
    /// </summary>
    public static string? Validate(string content, out string? json)
    {
        json = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            return "JSON ungültig bei Zeichen " + (ex.BytePositionInLine ?? 0);
        }
        using (document)
        {
            var reply = document.RootElement;
            if (reply.ValueKind != JsonValueKind.Object)
                return "JSON-Objekt erwartet";
            var issues = new List<string>();
            foreach (var key in new[] { "titel", "kurz", "felder", "tags" })
            {
                if (!reply.TryGetProperty(key, out var value))
                    issues.Add(key + " fehlt");
                else if (key is "titel" or "kurz")
                {
                    if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
                        issues.Add(key + " kein nutzbarer Text");
                }
                else if (value.ValueKind != JsonValueKind.Array)
                    issues.Add(key + " kein Array");
                else if (value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.Object))
                    issues.Add(key + " enthält Nicht-Objekt");
            }
            if (issues.Count > 0)
                return string.Join(", ", issues);
            if (!reply.TryGetProperty("entscheidung", out var decision) || decision.ValueKind != JsonValueKind.String)
                return "entscheidung fehlt oder ist kein Text";
            json = reply.GetRawText();
            return null;
        }
    }

    static decimal Price(ChatUsage usage, MistralOptions mistral) =>
        (usage.PromptTokens * mistral.ChatInputPricePerMillionUsd + usage.CompletionTokens * mistral.ChatOutputPricePerMillionUsd) / 1_000_000m;

    // Before the request the tokens are unknown: about three characters per token in, the whole token limit out.
    static decimal Estimate(int characters, int maxTokens, MistralOptions mistral) =>
        Price(new ChatUsage(characters / 3, maxTokens, 0), mistral);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {JobId}: metadata proposal after {Requests} requests, {PromptTokens} prompt and {CompletionTokens} completion tokens, estimated {CostUsd} USD")]
    partial void LogAnalysed(string jobId, int requests, int promptTokens, int completionTokens, decimal costUsd);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: reply cut off at the token limit of {Limit}")]
    partial void LogTokenLimit(string jobId, int limit);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: attempt {Attempt} broke the JSON schema")]
    partial void LogFormatError(string jobId, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId}: no metadata proposal ({Problem}) after {Requests} requests")]
    partial void LogFailed(string jobId, AnalysisProblem problem, int requests);
}
