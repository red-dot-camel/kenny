using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kenny.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Paperless;

/// <summary>
/// The Paperless REST API with the token of the user <c>kenny</c> (docs/design.md, "Upload to Paperless").
/// Reads and the PATCH are repeatable and retried on server errors and timeouts; requests that create something
/// (labels, the upload, notes) are sent once, because a retry could create it twice. The caller checks before it acts.
/// Logs paths without query, status codes and counts, never document content or the token.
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
    static readonly JsonSerializerOptions Json = new();

    /// <param name="kind">Correspondents, document types or tags.</param>
    /// <param name="retry">False for the review screen, which should not wait a minute for a Paperless that is down.</param>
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

    /// <summary>Creates a label without automatic matching and without owner, so every user sees it (handover).</summary>
    public Task<PaperlessResult<PaperlessLabel>> CreateLabelAsync(LabelKind kind, string name, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["name"] = name, ["matching_algorithm"] = 0, ["owner"] = null };
        return SendAsync(() => Send(HttpMethod.Post, $"api/{PathOf(kind)}/", body), node =>
            Int(node?["id"]) is { } id ? new PaperlessLabel(id, Str(node?["name"]) ?? name) : null,
            timings.RequestTimeout, retry: false, cancellationToken);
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

    /// <summary>The ID of the document whose original file has this MD5 checksum, or null when there is none.</summary>
    public async Task<PaperlessResult<int?>> FindByChecksumAsync(string md5, CancellationToken cancellationToken)
    {
        var result = await SendAsync(() => Get($"api/documents/?checksum__iexact={md5}&fields=id"),
            body => body, timings.RequestTimeout, retry: true, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            return result.As<int?>();
        if (result.Value?["results"] is not JsonArray items)
            return PaperlessResult.Fail<int?>(PaperlessProblem.InvalidResponse, result.Status);
        return PaperlessResult.Ok(items.OfType<JsonObject>().Select(i => Int(i["id"])).FirstOrDefault(i => i is not null));
    }

    /// <summary>Sends the PDF to <c>post_document</c> and returns the task UUID. Sent once: a lost answer is resolved by the checksum.</summary>
    public Task<PaperlessResult<string>> UploadAsync(byte[] pdf, string fileName, PaperlessUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        return SendAsync(() =>
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(pdf);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(file, "document", fileName);
            form.Add(new StringContent(upload.Title, Encoding.UTF8), "title");
            if (upload.Created is { } created)
                form.Add(new StringContent(created), "created");
            if (upload.Correspondent is { } correspondent)
                form.Add(new StringContent(correspondent.ToString(CultureInfo.InvariantCulture)), "correspondent");
            if (upload.DocumentType is { } type)
                form.Add(new StringContent(type.ToString(CultureInfo.InvariantCulture)), "document_type");
            foreach (var tag in upload.Tags)
                form.Add(new StringContent(tag.ToString(CultureInfo.InvariantCulture)), "tags");
            var request = Request(HttpMethod.Post, "api/documents/post_document/");
            request.Content = form;
            return request;
        }, node => node?.GetValueKind() == JsonValueKind.String ? (string?)node : null, timings.UploadTimeout, retry: false, cancellationToken);
    }

    /// <summary>The consumption task, or <see cref="PaperlessProblem.NotFound"/> while Paperless does not list it yet.</summary>
    public async Task<PaperlessResult<PaperlessTask>> TaskAsync(string taskId, CancellationToken cancellationToken)
    {
        var result = await SendAsync(() => Get($"api/tasks/?task_id={Uri.EscapeDataString(taskId)}"),
            body => body, timings.RequestTimeout, retry: true, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            return result.As<PaperlessTask>();
        var items = result.Value as JsonArray ?? result.Value?["results"] as JsonArray;
        if (items is null)
            return PaperlessResult.Fail<PaperlessTask>(PaperlessProblem.InvalidResponse, result.Status);
        if (items.OfType<JsonObject>().FirstOrDefault() is not { } task)
            return PaperlessResult.Fail<PaperlessTask>(PaperlessProblem.NotFound, result.Status);
        // API version 10 (Paperless 3.5.1) writes the status in lower case and the document in result_data and
        // related_document_ids; older versions used upper case and related_document. Both are read.
        var status = Str(task["status"])?.ToUpperInvariant() switch
        {
            "SUCCESS" => PaperlessTaskStatus.Success,
            "FAILURE" or "REVOKED" => PaperlessTaskStatus.Failure,
            _ => PaperlessTaskStatus.Pending,
        };
        var documentId = Int(task["result_data"]?["document_id"])
            ?? (task["related_document_ids"] as JsonArray)?.Select(Int).FirstOrDefault(i => i is not null)
            ?? Int(task["related_document"]);
        // Paperless words a refused duplicate as "… It is a duplicate of …"; only this marker is read, the text is not kept.
        var duplicate = status == PaperlessTaskStatus.Failure
            && ((task["result"]?.ToJsonString() ?? "") + (task["result_data"]?.ToJsonString() ?? "")).Contains("duplicate", StringComparison.OrdinalIgnoreCase);
        return PaperlessResult.Ok(new PaperlessTask(status, documentId, duplicate), result.Status);
    }

    public Task<PaperlessResult<PaperlessDocument>> DocumentAsync(int id, bool withContent, CancellationToken cancellationToken)
    {
        var fields = "id,title,created,correspondent,document_type,tags,owner,custom_fields,notes" + (withContent ? ",content" : "");
        return SendAsync(() => Get($"api/documents/{id}/?fields={fields}"), node => ParseDocument(node, withContent),
            timings.RequestTimeout, retry: true, cancellationToken);
    }

    /// <summary>Changes a document. Repeatable: the body holds complete values, never additions.</summary>
    public Task<PaperlessResult<JsonNode>> PatchDocumentAsync(int id, JsonObject body, CancellationToken cancellationToken) =>
        SendAsync(() => Send(HttpMethod.Patch, $"api/documents/{id}/", body), node => node ?? new JsonObject(),
            timings.RequestTimeout, retry: true, cancellationToken);

    public Task<PaperlessResult<JsonNode>> AddNoteAsync(int id, string note, CancellationToken cancellationToken) =>
        SendAsync(() => Send(HttpMethod.Post, $"api/documents/{id}/notes/", new JsonObject { ["note"] = note }), node => node ?? new JsonObject(),
            timings.RequestTimeout, retry: false, cancellationToken);

    /// <summary>
    /// Checks a user's own Paperless credentials with HTTP Basic authentication (docs/design.md, "Sign-in and access").
    /// <c>GET /api/profile/</c> has no side effects; <c>POST /api/token/</c> would create a token. Sent once: the person waits.
    /// Wrong credentials answer 401 (observed on the development instance); 403 is treated the same, in case the
    /// authentication classes change.
    /// </summary>
    public Task<PaperlessResult<PaperlessProfile>> ProfileAsync(string username, string password, CancellationToken cancellationToken)
    {
        var basic = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(username + ":" + password)));
        return SendAsync(() => Get("api/profile/"), node => node is JsonObject p
            ? new PaperlessProfile(Str(p["first_name"]) ?? "", Str(p["last_name"]) ?? "")
            : null, timings.RequestTimeout, retry: false, cancellationToken, basic);
    }

    /// <summary>
    /// The Paperless user with exactly this username, or <see cref="PaperlessProblem.NotFound"/>. Needs the service
    /// user's <c>view_user</c> permission, because a user's own profile does not list their groups. Not retried: the person waits.
    /// </summary>
    public async Task<PaperlessResult<PaperlessUser>> UserAsync(string username, CancellationToken cancellationToken)
    {
        var result = await SendAsync(() => Get($"api/users/?username__iexact={Uri.EscapeDataString(username)}"),
            body => body, timings.RequestTimeout, retry: false, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            return result.As<PaperlessUser>();
        if (result.Value?["results"] is not JsonArray items)
            return PaperlessResult.Fail<PaperlessUser>(PaperlessProblem.InvalidResponse, result.Status);
        // Paperless compares usernames case-sensitively when it checks a password, so the exact spelling counts.
        var user = items.OfType<JsonObject>().FirstOrDefault(u => string.Equals(Str(u["username"]), username, StringComparison.Ordinal));
        if (user is null || Int(user["id"]) is not { } id)
            return PaperlessResult.Fail<PaperlessUser>(PaperlessProblem.NotFound, result.Status);
        var groups = (user["groups"] as JsonArray ?? []).Select(Int).OfType<int>().ToList();
        var active = user["is_active"]?.GetValueKind() != JsonValueKind.False;
        return PaperlessResult.Ok(new PaperlessUser(id, username, groups, active), result.Status);
    }

    /// <summary>The ID of the group with this name (case ignored), or null when there is none. Needs <c>view_group</c>.</summary>
    public async Task<PaperlessResult<int?>> GroupIdAsync(string name, CancellationToken cancellationToken)
    {
        var result = await SendAsync(() => Get($"api/groups/?name__iexact={Uri.EscapeDataString(name)}"),
            body => body, timings.RequestTimeout, retry: false, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
            return result.As<int?>();
        if (result.Value?["results"] is not JsonArray items)
            return PaperlessResult.Fail<int?>(PaperlessProblem.InvalidResponse, result.Status);
        return PaperlessResult.Ok(items.OfType<JsonObject>()
            .Where(g => string.Equals(Str(g["name"]), name, StringComparison.OrdinalIgnoreCase))
            .Select(g => Int(g["id"])).FirstOrDefault(i => i is not null), result.Status);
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

    async Task<PaperlessResult<T>> SendAsync<T>(Func<HttpRequestMessage> create, Func<JsonNode?, T?> parse, TimeSpan timeout, bool retry, CancellationToken cancellationToken,
        AuthenticationHeaderValue? userCredentials = null)
    {
        // With a user's own credentials (the sign-in check) the service token is not needed and not sent.
        var authorization = userCredentials;
        if (authorization is null)
        {
            var apiToken = await token.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (apiToken is null)
                return PaperlessResult.Fail<T>(PaperlessProblem.NoToken);
            authorization = new AuthenticationHeaderValue("Token", apiToken);
        }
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

    static HttpRequestMessage Send(HttpMethod method, string path, JsonObject body)
    {
        var request = Request(method, path);
        request.Content = new StringContent(body.ToJsonString(Json), Encoding.UTF8, "application/json");
        return request;
    }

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
