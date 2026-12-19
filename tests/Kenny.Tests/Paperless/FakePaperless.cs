using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Kenny.Tests.Paperless;

/// <summary>
/// An in-process Paperless with state (labels, custom fields, documents, tasks, notes), as an HTTP handler for kenny's
/// Paperless client. The upload checks before it acts and verifies what Paperless stored, which needs a Paperless that
/// remembers; request/answer pairs (WireMock) cannot show that. Synthetic data only.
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
    public Dictionary<string, PendingTask> Tasks { get; } = [];

    /// <summary>Every request as "METHOD path" (without query), in order.</summary>
    public List<string> Requests { get; } = [];

    public TaskOutcome Outcome { get; set; } = TaskOutcome.Success;

    /// <summary>Questions about a task before Paperless reports it consumed.</summary>
    public int PollsUntilConsumed { get; set; } = 1;

    /// <summary>The next checksum lookups find nothing, as if the document were not indexed yet.</summary>
    public int ChecksumLookupsToMiss { get; set; }

    /// <summary>The next PATCH ignores its custom fields, so the verification finds a difference.</summary>
    public int PatchesIgnoringFields { get; set; }

    /// <summary>A tag Paperless's own matching adds on consumption.</summary>
    public int? AutoTag { get; set; }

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

    /// <summary>The fields a document upload needs in a usual archive, with the marker.</summary>
    public FakePaperless WithUsualFields()
    {
        AddField("Quelle", "string");
        AddField("Rechnungsbetrag", "monetary");
        AddField("Rechnungsnummer", "string");
        AddField("Fälligkeit", "date");
        return this;
    }

    public Document AddDocument(byte[] file, string title = "Vorhandenes Dokument", int? owner = KennyUserId)
    {
        var document = new Document { Id = NextId(), Checksum = Md5(file), Title = title, Owner = owner, Content = "Tesseract-Text" };
        Documents.Add(document);
        return document;
    }

    public static string Md5(byte[] data)
    {
#pragma warning disable CA5351 // Paperless's checksum is MD5.
        return Convert.ToHexStringLower(MD5.HashData(data));
#pragma warning restore CA5351
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("No address.");
        var path = uri.AbsolutePath.Trim('/');
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var body = request.Content is null or MultipartFormDataContent ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var form = request.Content as MultipartFormDataContent;
        var formValues = form is null ? null : await FormAsync(form, cancellationToken);
        lock (_lock)
        {
            Requests.Add($"{request.Method.Method} {path}");
            if (request.Headers.Authorization is { Scheme: "Basic", Parameter: { } basic })
                return path == "api/profile" ? Profile(basic) : Json(HttpStatusCode.Forbidden, new JsonObject());
            if (request.Headers.Authorization?.ToString() != "Token " + AcceptedToken)
                return Json(HttpStatusCode.Unauthorized, new JsonObject { ["detail"] = "Invalid token." });
            return Handle(request.Method, path, query, body, formValues);
        }
    }

    HttpResponseMessage Handle(HttpMethod method, string path, System.Collections.Specialized.NameValueCollection query, string? body, Form? form)
    {
        var parts = path.Split('/');
        if (method == HttpMethod.Get && parts is ["api", "correspondents" or "document_types" or "tags"])
            return Page(List(parts[1]).Select(l => new JsonObject { ["id"] = l.Id, ["name"] = l.Name }));
        if (method == HttpMethod.Post && parts is ["api", "correspondents" or "document_types" or "tags"])
        {
            var data = JsonNode.Parse(body ?? "{}")!.AsObject(); // the client always sends an object
            var list = List(parts[1]);
            var name = (string?)data["name"] ?? "";
            if (list.Any(l => l.Name == name))
                return Json(HttpStatusCode.BadRequest, new JsonObject { ["name"] = "exists" });
            var label = new Label(NextId(), name, (int?)data["matching_algorithm"], data.ContainsKey("owner") ? (int?)data["owner"] : KennyUserId);
            list.Add(label);
            return Json(HttpStatusCode.Created, new JsonObject { ["id"] = label.Id, ["name"] = label.Name });
        }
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
        if (method == HttpMethod.Get && parts is ["api", "documents"] && query["checksum__iexact"] is { } checksum)
        {
            if (ChecksumLookupsToMiss > 0)
            {
                ChecksumLookupsToMiss--;
                return Page([]);
            }
            return Page(Documents.Where(d => d.Checksum == checksum).Select(d => new JsonObject { ["id"] = d.Id }));
        }
        if (method == HttpMethod.Post && parts is ["api", "documents", "post_document"] && form is not null)
            return PostDocument(form);
        if (method == HttpMethod.Get && parts is ["api", "tasks"] && query["task_id"] is { } taskId)
            return TaskAnswer(taskId);
        if (parts is ["api", "documents", var idText] && int.TryParse(idText, CultureInfo.InvariantCulture, out var id))
        {
            var document = Documents.FirstOrDefault(d => d.Id == id);
            if (document is null)
                return Json(HttpStatusCode.NotFound, new JsonObject());
            if (method == HttpMethod.Get)
                return Json(HttpStatusCode.OK, document.ToJson((query["fields"] ?? "").Contains("content", StringComparison.Ordinal)));
            if (method == HttpMethod.Patch)
                return Patch(document, JsonNode.Parse(body ?? "{}")!.AsObject()); // the client always sends an object
        }
        if (method == HttpMethod.Post && parts is ["api", "documents", var noteId, "notes"] && int.TryParse(noteId, CultureInfo.InvariantCulture, out var nid)
            && Documents.FirstOrDefault(d => d.Id == nid) is { } noted)
        {
            noted.Notes.Add((string?)JsonNode.Parse(body ?? "{}")?["note"] ?? "");
            return Json(HttpStatusCode.OK, new JsonArray(noted.Notes.Select((n, i) => (JsonNode)new JsonObject { ["id"] = i + 1, ["note"] = n }).ToArray()));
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

    HttpResponseMessage PostDocument(Form form)
    {
        var task = new PendingTask(Guid.NewGuid().ToString(), form) { Polls = 0 };
        Tasks[task.Id] = task;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"\"{task.Id}\"", Encoding.UTF8, "application/json") };
    }

    HttpResponseMessage TaskAnswer(string taskId)
    {
        if (!Tasks.TryGetValue(taskId, out var task))
            return Page([]);
        task.Polls++;
        if (task.Result is null && Outcome != TaskOutcome.Pending && task.Polls >= PollsUntilConsumed)
        {
            switch (Outcome)
            {
                case TaskOutcome.Success:
                    var document = new Document
                    {
                        Id = NextId(),
                        Checksum = Md5(task.Form.File),
                        Title = task.Form.Values.GetValueOrDefault("title")?.FirstOrDefault() ?? "",
                        Created = task.Form.Values.GetValueOrDefault("created")?.FirstOrDefault() ?? "2026-12-19",
                        Correspondent = Int(task.Form.Values.GetValueOrDefault("correspondent")?.FirstOrDefault()),
                        DocumentType = Int(task.Form.Values.GetValueOrDefault("document_type")?.FirstOrDefault()),
                        Owner = KennyUserId,
                        Content = "Tesseract-Text",
                    };
                    document.Tags.AddRange((task.Form.Values.GetValueOrDefault("tags") ?? []).Select(t => Int(t) ?? 0));
                    if (AutoTag is { } auto)
                        document.Tags.Add(auto);
                    Documents.Add(document);
                    task.Result = ("SUCCESS", document.Id, "Success. New document id created");
                    break;
                case TaskOutcome.FailureDuplicate:
                    task.Result = ("FAILURE", null, "Not consuming scan.pdf: It is a duplicate of Vorhandenes Dokument (#1).");
                    break;
                default:
                    task.Result = ("FAILURE", null, "scan.pdf: Error occurred while consuming document.");
                    break;
            }
        }
        // The shape of API version 10 (Paperless 3.5.1, observed on the development instance): a page, the status in
        // lower case, the document in result_data and related_document_ids.
        var (status, related, result) = task.Result ?? ("PENDING", null, null);
        return Page([new JsonObject
        {
            ["task_id"] = task.Id,
            ["task_type"] = "consume_file",
            ["status"] = status.ToLowerInvariant(),
            ["result_data"] = related is { } id ? new JsonObject { ["document_id"] = id } : result is null ? null : new JsonObject { ["error"] = result },
            ["related_document_ids"] = new JsonArray(related is { } d ? [(JsonNode)d] : []),
        }]);
    }

    HttpResponseMessage Patch(Document document, JsonObject patch)
    {
        if (patch["title"] is { } title)
            document.Title = (string?)title ?? "";
        if (patch["created"] is { } created)
            document.Created = (string?)created;
        if (patch.ContainsKey("correspondent"))
            document.Correspondent = (int?)patch["correspondent"];
        if (patch.ContainsKey("document_type"))
            document.DocumentType = (int?)patch["document_type"];
        if (patch["tags"] is JsonArray tags)
        {
            document.Tags.Clear();
            document.Tags.AddRange(tags.Select(t => (int?)t ?? 0));
        }
        if (patch.ContainsKey("owner"))
            document.Owner = (int?)patch["owner"];
        if (patch["content"] is { } content)
            document.Content = (string?)content ?? "";
        if (patch["custom_fields"] is JsonArray fields)
        {
            if (PatchesIgnoringFields > 0)
                PatchesIgnoringFields--;
            else
            {
                document.Fields.Clear();
                foreach (var field in fields.OfType<JsonObject>())
                    document.Fields[(int?)field["field"] ?? 0] = field["value"]?.DeepClone();
            }
        }
        return Json(HttpStatusCode.OK, document.ToJson(withContent: false));
    }

    List<Label> List(string kind) => kind switch
    {
        "correspondents" => Correspondents,
        "document_types" => DocumentTypes,
        _ => Tags,
    };

    int NextId() => ++_nextId;

    static int? Int(string? value) => int.TryParse(value, CultureInfo.InvariantCulture, out var n) ? n : null;

    static HttpResponseMessage Page(IEnumerable<JsonObject> items)
    {
        var results = new JsonArray(items.Select(i => (JsonNode)i).ToArray());
        return Json(HttpStatusCode.OK, new JsonObject { ["count"] = results.Count, ["next"] = null, ["previous"] = null, ["results"] = results });
    }

    static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    static async Task<Form> FormAsync(MultipartFormDataContent form, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        byte[] file = [];
        foreach (var part in form)
        {
            var name = part.Headers.ContentDisposition?.Name?.Trim('"') ?? "";
            if (name == "document")
                file = await part.ReadAsByteArrayAsync(cancellationToken);
            else
            {
                if (!values.TryGetValue(name, out var list))
                    values[name] = list = [];
                list.Add(await part.ReadAsStringAsync(cancellationToken));
            }
        }
        return new Form(file, values);
    }

    public enum TaskOutcome
    {
        Success,
        Pending,
        Failure,
        FailureDuplicate,
    }

    public sealed record Label(int Id, string Name, int? MatchingAlgorithm, int? Owner);

    public sealed record User(int Id, string Username, string Password, int[] Groups)
    {
        public string FirstName { get; init; } = "";
        public string LastName { get; init; } = "";
        public bool IsActive { get; init; } = true;
    }

    public sealed record CustomField(int Id, string Name, string DataType);

    public sealed record Form(byte[] File, Dictionary<string, List<string>> Values);

    public sealed class PendingTask(string id, Form form)
    {
        public string Id { get; } = id;
        public Form Form { get; } = form;
        public int Polls { get; set; }
        public (string Status, int? Document, string? Message)? Result { get; set; }
    }

    public sealed class Document
    {
        public int Id { get; init; }
        public string Checksum { get; init; } = "";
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
