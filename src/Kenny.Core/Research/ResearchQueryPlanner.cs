using System.Text.Encodings.Web;
using System.Text.Json;
using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Kenny.Core.Research;

/// <summary>Rewrites a question into bounded, filter-aware evidence retrieval queries.</summary>
public sealed class ResearchQueryPlanner(
    AiTaskChat tasks,
    IDbContextFactory<KennyDb> databases,
    IOptionsMonitor<KennyOptions> options)
{
    const int MaxQueries = 3;
    const int MaxQueryLength = 200;

    static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true,
    };

    static readonly string SystemMessage = Resource();

    public async Task<(ResearchQueryPlan? Plan, bool BudgetExceeded)> PlanAsync(
        AiTaskContext task,
        AskKennyRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(request);
        var prompt = JsonSerializer.Serialize(new
        {
            question = request.Question,
            history = request.History.Select(turn => new { question = turn.Question, answer = turn.Answer }),
        }, Json);
        var reply = await tasks.SendAsync(task,
            [
                new(ChatRole.System, SystemMessage),
                new(ChatRole.User, prompt),
            ],
            new()
            {
                ModelId = options.CurrentValue.Ai.Model,
                Temperature = 0,
                MaxOutputTokens = 2_048,
                ResponseFormat = ChatResponseFormat.Json,
            }, cancellationToken).ConfigureAwait(false);
        if (reply.BudgetExceeded)
            return (null, true);
        var content = reply.ProviderAnswer?.Content ?? reply.Response.Text;
        if (reply.ProviderAnswer?.Failure is not null || string.IsNullOrWhiteSpace(content))
            return (null, false);

        ModelPlan? model;
        try
        {
            model = JsonSerializer.Deserialize<ModelPlan>(content, Json);
        }
        catch (JsonException)
        {
            return (null, false);
        }
        if (model is null
            || !TryKind(model.Kind, out var kind)
            || model.Queries is null or { Count: 0 or > MaxQueries }
            || model.Queries.Any(q => q is null || string.IsNullOrWhiteSpace(q.Text) || q.Text.Length > MaxQueryLength)
            || model.Refinement is not null
                && (string.IsNullOrWhiteSpace(model.Refinement.Text) || model.Refinement.Text.Length > MaxQueryLength))
            return (null, false);

        var queries = new List<ResearchQuery>();
        foreach (var query in model.Queries)
            queries.Add(new(query.Text!.Trim(), await ResolveAsync(query.Filters, cancellationToken).ConfigureAwait(false)));
        var refinement = model.Refinement is null
            ? null
            : new ResearchQuery(
                model.Refinement.Text!.Trim(),
                await ResolveAsync(model.Refinement.Filters, cancellationToken).ConfigureAwait(false));
        return (new(kind, queries, refinement), false);
    }

    async Task<DocumentSearchRequest> ResolveAsync(ModelFilters? input, CancellationToken cancellationToken)
    {
        if (input is null)
            return new();
        await using var db = await databases.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var correspondent = await ResolveCorrespondentAsync(db, input.Correspondent, cancellationToken).ConfigureAwait(false);
        var type = await ResolveTypeAsync(db, input.Type, cancellationToken)
            .ConfigureAwait(false);
        var tags = await ResolveTagsAsync(db, input.Tags, cancellationToken).ConfigureAwait(false);
        var ranges = await ResolveAmountRangesAsync(db, input.Amounts, cancellationToken).ConfigureAwait(false);
        return new()
        {
            CorrespondentId = correspondent,
            TypeId = type,
            TagIds = tags,
            FromDate = input.FromDate,
            ThroughDate = input.ThroughDate,
            NumericRanges = ranges,
        };
    }

    static async Task<int?> ResolveCorrespondentAsync(
        KennyDb db, string? name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
            return null;
        var normalized = CorrespondentNames.Normalize(name);
        var rows = await db.Set<Correspondent>()
            .Include(c => c.Aliases)
            .AsNoTracking()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.FirstOrDefault(row =>
                string.Equals(row.NormalizedName, normalized, StringComparison.Ordinal)
                || row.Aliases.Any(alias => string.Equals(alias.NormalizedName, normalized, StringComparison.Ordinal)))
            ?.Id;
    }

    static async Task<int?> ResolveTypeAsync(
        KennyDb db, string? requested, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(requested) || requested.Length > 200)
            return null;
        var rows = await db.Set<DocumentType>().AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        var matches = rows.Where(row =>
                string.Equals(row.Name, requested.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(row => row.Id)
            .Take(2)
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    static async Task<IReadOnlyList<int>> ResolveTagsAsync(
        KennyDb db, IReadOnlyList<string>? names, CancellationToken cancellationToken)
    {
        if (names is null or { Count: 0 })
            return [];
        var rows = await db.Set<DocumentTag>().AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        return names.Where(name => !string.IsNullOrWhiteSpace(name) && name.Length <= 200)
            .Select(name => rows
                .Where(row => string.Equals(row.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(row => row.Id)
                .Take(2)
                .ToArray())
            .Where(ids => ids.Length == 1)
            .Select(ids => ids[0])
            .Distinct()
            .ToArray();
    }

    static async Task<IReadOnlyList<DocumentNumericRange>> ResolveAmountRangesAsync(
        KennyDb db, IReadOnlyList<ModelAmountRange>? amounts, CancellationToken cancellationToken)
    {
        if (amounts is null or { Count: 0 })
            return [];
        var fields = await db.Set<DocumentField>().AsNoTracking()
            .Where(field => field.Kind == DocumentFieldKind.Money)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var ranges = new List<DocumentNumericRange>();
        foreach (var amount in amounts.Take(5))
        {
            var named = fields.Where(field =>
                string.IsNullOrWhiteSpace(amount.Field)
                || string.Equals(field.Name, amount.Field.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (named.Length != 1 || amount.Minimum > amount.Maximum || amount.Currency is not { Length: 3 }
                || !amount.Currency.All(char.IsAsciiLetterUpper)
                || amount.Minimum is null && amount.Maximum is null)
                continue;
            ranges.Add(new(named[0].Id, amount.Minimum, amount.Maximum, amount.Currency));
        }
        return ranges;
    }

    static bool TryKind(string? text, out ResearchQueryKind kind) =>
        Enum.TryParse(text, ignoreCase: true, out kind) && Enum.IsDefined(kind);

    static string Resource()
    {
        using var stream = typeof(ResearchQueryPlanner).Assembly
            .GetManifestResourceStream("Kenny.Core.Ai.Prompts.research-plan.txt")
            ?? throw new InvalidOperationException("The research query planning prompt resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd();
    }

    sealed class ModelPlan
    {
        public string? Kind { get; init; }
        public IReadOnlyList<ModelQuery>? Queries { get; init; }
        public ModelQuery? Refinement { get; init; }
    }

    sealed class ModelQuery
    {
        public string? Text { get; init; }
        public ModelFilters? Filters { get; init; }
    }

    sealed class ModelFilters
    {
        public DateOnly? FromDate { get; init; }
        public DateOnly? ThroughDate { get; init; }
        public string? Correspondent { get; init; }
        public string? Type { get; init; }
        public IReadOnlyList<string>? Tags { get; init; }
        public IReadOnlyList<ModelAmountRange>? Amounts { get; init; }
    }

    sealed class ModelAmountRange
    {
        public string? Field { get; init; }
        public decimal? Minimum { get; init; }
        public decimal? Maximum { get; init; }
        public string? Currency { get; init; }
    }
}
