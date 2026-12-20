using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Kenny.Tests.Paperless;

/// <summary>
/// An in-process Paperless with state (labels, custom fields, documents), as an HTTP handler for Kenny's read-only
/// Paperless client: the reads the later import needs. Synthetic data only.
/// </summary>
public sealed class FakePaperless : HttpMessageHandler
{
    public const string Token = "test-token";
    public const int KennyUserId = 7;

    readonly Lock _lock = new();
    int _nextId = 100;

    public List<Label> Correspondents { get; } = [];
    public List<Label> DocumentTypes { get; } = [];
    public List<Label> Tags { get; } = [];
    public List<CustomField> CustomFields { get; } = [];
    public List<Document> Documents { get; } = [];

    /// <summary>Every request as "METHOD path" (without query), in order.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>The token Paperless accepts.</summary>
    public string AcceptedToken { get; set; } = Token;

    public int Count(string request) => Requests.Count(r => r == request);

    public Label AddLabel(List<Label> list, string name)
    {
        var label = new Label(NextId(), name, null, KennyUserId);
        list.Add(label);
        return label;
    }

    public CustomField AddField(string name, string dataType)
    {
        var field = new CustomField(NextId(), name, dataType);
        CustomFields.Add(field);
        return field;
    }

    public Document AddDocument(string title)
    {
        var document = new Document { Id = NextId(), Title = title, Owner = KennyUserId, Content = "Synthetischer Text" };
        Documents.Add(document);
        return document;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("No address.");
        var path = uri.AbsolutePath.Trim('/');
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        lock (_lock)
        {
            Requests.Add($"{request.Method.Method} {path}");
            if (request.Headers.Authorization?.ToString() != "Token " + AcceptedToken)
                return Task.FromResult(Json(HttpStatusCode.Unauthorized, new JsonObject { ["detail"] = "Invalid token." }));
            return Task.FromResult(Handle(request.Method, path, query));
        }
    }

    HttpResponseMessage Handle(HttpMethod method, string path, System.Collections.Specialized.NameValueCollection query)
    {
        var parts = path.Split('/');
        if (method == HttpMethod.Get && parts is ["api", "correspondents" or "document_types" or "tags"])
            return Page(List(parts[1]).Select(l => new JsonObject { ["id"] = l.Id, ["name"] = l.Name }));
        if (method == HttpMethod.Get && parts is ["api", "custom_fields"])
            return Page(CustomFields.Select(f => new JsonObject { ["id"] = f.Id, ["name"] = f.Name, ["data_type"] = f.DataType }));
        if (method == HttpMethod.Get && parts is ["api", "documents", var idText] && int.TryParse(idText, CultureInfo.InvariantCulture, out var id))
        {
            var document = Documents.FirstOrDefault(d => d.Id == id);
            return document is null
                ? Json(HttpStatusCode.NotFound, new JsonObject())
                : Json(HttpStatusCode.OK, document.ToJson((query["fields"] ?? "").Contains("content", StringComparison.Ordinal)));
        }
        return Json(HttpStatusCode.NotFound, new JsonObject { ["detail"] = "Not found." });
    }

    List<Label> List(string kind) => kind switch
    {
        "correspondents" => Correspondents,
        "document_types" => DocumentTypes,
        _ => Tags,
    };

    int NextId() => ++_nextId;

    static HttpResponseMessage Page(IEnumerable<JsonObject> items)
    {
        var results = new JsonArray(items.Select(i => (JsonNode)i).ToArray());
        return Json(HttpStatusCode.OK, new JsonObject { ["count"] = results.Count, ["next"] = null, ["previous"] = null, ["results"] = results });
    }

    static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    public sealed record Label(int Id, string Name, int? MatchingAlgorithm, int? Owner);

    public sealed record CustomField(int Id, string Name, string DataType);

    public sealed class Document
    {
        public int Id { get; init; }
        public string Title { get; set; } = "";
        public string? Created { get; set; } = "2026-12-19";
        public int? Correspondent { get; set; }
        public int? DocumentType { get; set; }
        public List<int> Tags { get; } = [];
        public int? Owner { get; set; }
        public Dictionary<int, JsonNode?> Fields { get; } = [];
        public List<string> Notes { get; } = [];
        public string Content { get; set; } = "";

        public string? Field(int id) => Fields.TryGetValue(id, out var value) ? value?.ToString() : null;

        public JsonObject ToJson(bool withContent)
        {
            var json = new JsonObject
            {
                ["id"] = Id,
                ["title"] = Title,
                ["created"] = Created,
                ["correspondent"] = Correspondent,
                ["document_type"] = DocumentType,
                ["tags"] = new JsonArray(Tags.Select(t => (JsonNode)t).ToArray()),
                ["owner"] = Owner,
                ["custom_fields"] = new JsonArray(Fields.Select(f => (JsonNode)new JsonObject { ["field"] = f.Key, ["value"] = f.Value?.DeepClone() }).ToArray()),
                ["notes"] = new JsonArray(Notes.Select((n, i) => (JsonNode)new JsonObject { ["id"] = i + 1, ["note"] = n }).ToArray()),
            };
            if (withContent)
                json["content"] = Content;
            return json;
        }
    }
}
