using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Kenny.Tests.Paperless;

/// <summary>
/// An in-process Paperless with state (users, groups, labels, custom fields, documents), as an HTTP handler for
/// Kenny's read-only Paperless client: the sign-in and the reads the later import needs. Synthetic data only.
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

    /// <summary>People who may sign in with Basic authentication; synthetic.</summary>
    public List<User> Users { get; } = [];

    public List<Label> Groups { get; } = [];

    /// <summary>Whether kenny's token has <c>view_user</c> and <c>view_group</c>.</summary>
    public bool ServiceMayReadUsers { get; set; } = true;

    public User AddUser(string username, string password, params int[] groups)
    {
        var user = new User(NextId(), username, password, groups) { FirstName = "Erika", LastName = "Muster" };
        Users.Add(user);
        return user;
    }

    public Label AddGroup(string name)
    {
        var group = new Label(NextId(), name, null, null);
        Groups.Add(group);
        return group;
    }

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
            if (request.Headers.Authorization is { Scheme: "Basic", Parameter: { } basic })
                return Task.FromResult(path == "api/profile" ? Profile(basic) : Json(HttpStatusCode.Forbidden, new JsonObject()));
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
        if (method == HttpMethod.Get && parts is ["api", "users" or "groups"])
        {
            if (!ServiceMayReadUsers)
                return Json(HttpStatusCode.Forbidden, new JsonObject { ["detail"] = "You do not have permission to perform this action." });
            if (parts[1] == "users")
            {
                var name = query["username__iexact"] ?? "";
                return Page(Users.Where(u => string.Equals(u.Username, name, StringComparison.OrdinalIgnoreCase)).Select(u => new JsonObject
                {
                    ["id"] = u.Id,
                    ["username"] = u.Username,
                    ["is_active"] = u.IsActive,
                    ["groups"] = new JsonArray(u.Groups.Select(g => (JsonNode)g).ToArray()),
                }));
            }
            var group = query["name__iexact"] ?? "";
            return Page(Groups.Where(g => string.Equals(g.Name, group, StringComparison.OrdinalIgnoreCase))
                .Select(g => new JsonObject { ["id"] = g.Id, ["name"] = g.Name }));
        }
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

    HttpResponseMessage Profile(string basic)
    {
        var pair = Encoding.UTF8.GetString(Convert.FromBase64String(basic));
        var colon = pair.IndexOf(':', StringComparison.Ordinal);
        var user = Users.FirstOrDefault(u => u.IsActive && u.Username == pair[..colon] && u.Password == pair[(colon + 1)..]);
        // Paperless 3.5.1 answers a wrong Basic login with 401 (observed on the development instance, 2026-12-19).
        return user is null
            ? Json(HttpStatusCode.Unauthorized, new JsonObject { ["detail"] = "Invalid username/password." })
            : Json(HttpStatusCode.OK, new JsonObject { ["email"] = "", ["first_name"] = user.FirstName, ["last_name"] = user.LastName });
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

    public sealed record User(int Id, string Username, string Password, int[] Groups)
    {
        public string FirstName { get; init; } = "";
        public string LastName { get; init; } = "";
        public bool IsActive { get; init; } = true;
    }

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
