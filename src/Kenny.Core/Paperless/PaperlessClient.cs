using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kenny.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Paperless;

/// <summary>
/// The Paperless REST API, read only: with the token of the user <c>kenny</c>, the reads the later one-time import needs
/// (labels, custom fields, documents). Kenny no longer writes to
/// Paperless (docs/design.md, decision 24; docs/paperless-import-notes.md). Reads are retried on server errors and
/// timeouts unless the caller says otherwise. Logs paths without query, status codes and counts, never document
/// content or the token.
/// </summary>
public sealed partial class PaperlessClient(
    HttpClient http,
    PaperlessToken token,
    IOptionsMonitor<KennyOptions> options,
    PaperlessTimings timings,
    Random random,
    TimeProvider time,
    ILogger<PaperlessClient> logger)
{
    // The API version OmNom uses against the same Paperless.
    const string Accept = "application/json; version=10";
    const int PageSize = 1000;

    /// <param name="kind">Correspondents, document types or tags.</param>
    /// <param name="retry">False when a person waits and should not wait a minute for a Paperless that is down.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    public async Task<PaperlessResult<IReadOnlyList<PaperlessLabel>>> LabelsAsync(LabelKind kind, bool retry, CancellationToken cancellationToken)
    {
        var all = new List<PaperlessLabel>();
        for (var page = 1; ; page++)
        {
            var result = await SendAsync(() => Get($"api/{PathOf(kind)}/?page_size={PageSize}&page={page}&fields=id,name"),
                body => body, timings.RequestTimeout, retry, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
                return result.As<IReadOnlyList<PaperlessLabel>>();
            if (result.Value?["results"] is not JsonArray items)
                return PaperlessResult.Fail<IReadOnlyList<PaperlessLabel>>(PaperlessProblem.InvalidResponse, result.Status);
            foreach (var item in items.OfType<JsonObject>())
            {
                if (Int(item["id"]) is { } id && Str(item["name"]) is { } name)
                    all.Add(new PaperlessLabel(id, name));
            }
            if (result.Value["next"] is null || items.Count == 0)
                return PaperlessResult.Ok<IReadOnlyList<PaperlessLabel>>(all);
        }
    }

    public async Task<PaperlessResult<IReadOnlyList<PaperlessCustomField>>> CustomFieldsAsync(bool retry, CancellationToken cancellationToken)
    {
        var all = new List<PaperlessCustomField>();
        for (var page = 1; ; page++)
        {
            var result = await SendAsync(() => Get($"api/custom_fields/?page_size={PageSize}&page={page}"),
                body => body, timings.RequestTimeout, retry, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
                return result.As<IReadOnlyList<PaperlessCustomField>>();
            if (result.Value?["results"] is not JsonArray items)
                return PaperlessResult.Fail<IReadOnlyList<PaperlessCustomField>>(PaperlessProblem.InvalidResponse, result.Status);
            foreach (var item in items.OfType<JsonObject>())
            {
                if (Int(item["id"]) is { } id && Str(item["name"]) is { } name)
                    all.Add(new PaperlessCustomField(id, name, Str(item["data_type"]) ?? ""));
            }
            if (result.Value["next"] is null || items.Count == 0)
                return PaperlessResult.Ok<IReadOnlyList<PaperlessCustomField>>(all);
        }
    }

    /// <summary>A document's metadata, notes and, when asked for, its full text.</summary>
    public Task<PaperlessResult<PaperlessDocument>> DocumentAsync(int id, bool withContent, CancellationToken cancellationToken)
    {
        var fields = "id,title,created,correspondent,document_type,tags,owner,custom_fields,notes" + (withContent ? ",content" : "");
        return SendAsync(() => Get($"api/documents/{id}/?fields={fields}"), node => ParseDocument(node, withContent),
            timings.RequestTimeout, retry: true, cancellationToken);
    }

    static PaperlessDocument? ParseDocument(JsonNode? node, bool withContent)
    {
        if (node is not JsonObject d || Int(d["id"]) is not { } id)
            return null;
        var tags = (d["tags"] as JsonArray ?? []).Select(Int).OfType<int>().ToList();
        var fields = (d["custom_fields"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(f => Int(f["field"]) is not null)
            .Select(f => new PaperlessFieldValue(Int(f["field"]) ?? 0, f["value"]?.DeepClone()))
            .ToList();
        var notes = (d["notes"] as JsonArray ?? []).OfType<JsonObject>().Select(n => Str(n["note"])).OfType<string>().ToList();
        return new PaperlessDocument(id, Str(d["title"]) ?? "", Str(d["created"]), Int(d["correspondent"]), Int(d["document_type"]),
            tags, Int(d["owner"]), fields, notes, withContent ? Str(d["content"]) ?? "" : null);
    }

    async Task<PaperlessResult<T>> SendAsync<T>(Func<HttpRequestMessage> create, Func<JsonNode?, T?> parse, TimeSpan timeout, bool retry, CancellationToken cancellationToken)
    {
        var apiToken = await token.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (apiToken is null)
            return PaperlessResult.Fail<T>(PaperlessProblem.NoToken);
        var authorization = new AuthenticationHeaderValue("Token", apiToken);
        var attempts = retry ? timings.Attempts : 1;
        var result = PaperlessResult.Fail<T>(PaperlessProblem.Unreachable);
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            using var request = create();
            request.Headers.Authorization = authorization;
            request.Headers.Accept.ParseAdd(Accept);
            var host = options.CurrentValue.Paperless.HostHeader;
            if (!string.IsNullOrWhiteSpace(host))
                request.Headers.Host = host;
            var path = request.RequestUri?.OriginalString.Split('?')[0] ?? "";
            try
            {
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timer.CancelAfter(timeout);
                using var response = await http.SendAsync(request, timer.Token).ConfigureAwait(false);
                var code = (int)response.StatusCode;
                LogAnswer(request.Method.Method, path, code, attempt);
                if (response.IsSuccessStatusCode)
                {
                    var text = await response.Content.ReadAsStringAsync(timer.Token).ConfigureAwait(false);
                    JsonNode? node;
                    try
                    {
                        node = text.Length == 0 ? null : JsonNode.Parse(text);
                    }
                    catch (JsonException)
                    {
                        return PaperlessResult.Fail<T>(PaperlessProblem.InvalidResponse, code);
                    }
                    return parse(node) is { } value ? PaperlessResult.Ok(value, code) : PaperlessResult.Fail<T>(PaperlessProblem.InvalidResponse, code);
                }
                result = PaperlessResult.Fail<T>(Problem(response.StatusCode), code);
                if ((int)response.StatusCode < 500)
                    return result;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                LogUnreachable(request.Method.Method, path, "Timeout", attempt);
                result = PaperlessResult.Fail<T>(PaperlessProblem.Unreachable);
            }
            catch (HttpRequestException ex)
            {
                LogUnreachable(request.Method.Method, path, ex.HttpRequestError.ToString(), attempt);
                result = PaperlessResult.Fail<T>(PaperlessProblem.Unreachable);
            }
            if (attempt < attempts)
                await Task.Delay(Delay(attempt), time, cancellationToken).ConfigureAwait(false);
        }
        return result;
    }

    TimeSpan Delay(int attempt)
    {
        var delay = timings.RetryDelay * Math.Pow(2, attempt - 1);
        return delay + (timings.RetryDelay / 2 * random.NextDouble());
    }

    static HttpRequestMessage Request(HttpMethod method, string path) => new(method, new Uri(path, UriKind.Relative));

    static HttpRequestMessage Get(string path) => Request(HttpMethod.Get, path);

    static string PathOf(LabelKind kind) => kind switch
    {
        LabelKind.Correspondent => "correspondents",
        LabelKind.DocumentType => "document_types",
        _ => "tags",
    };

    static PaperlessProblem Problem(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => PaperlessProblem.Unauthorized,
        HttpStatusCode.Forbidden => PaperlessProblem.Forbidden,
        HttpStatusCode.NotFound => PaperlessProblem.NotFound,
        >= HttpStatusCode.InternalServerError => PaperlessProblem.ServerError,
        _ => PaperlessProblem.Rejected,
    };

    static int? Int(JsonNode? node) => node?.GetValueKind() switch
    {
        JsonValueKind.Number => node.AsValue().TryGetValue<int>(out var n) ? n : null,
        JsonValueKind.String => int.TryParse((string?)node, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null,
        _ => null,
    };

    static string? Str(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? (string?)node : null;

    [LoggerMessage(Level = LogLevel.Information, Message = "Paperless {Method} {Path}: HTTP {StatusCode} (attempt {Attempt})")]
    partial void LogAnswer(string method, string path, int statusCode, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Paperless {Method} {Path}: no answer ({Error}, attempt {Attempt})")]
    partial void LogUnreachable(string method, string path, string error, int attempt);
}
