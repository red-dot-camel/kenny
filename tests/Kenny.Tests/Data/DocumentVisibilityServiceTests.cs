using System.Text.Json;
using Kenny.Core.Access;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Data;

public sealed class DocumentVisibilityServiceTests
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_owner_can_change_visibility_and_access_updates_immediately()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        using var files = new TempFolder();
        var owner = Account(1, "owner");
        var other = Account(2, "other");
        var admin = Account(3, "admin", isAdmin: true);
        var document = Document(owner.Id, "individual", householdVisible: true);
        document.Title = "Synthetic title";
        document.Summary = "Synthetic summary";
        document.Pages.Add(new DocumentPage
        {
            Number = 1,
            SourceNumber = 1,
            Texts = { new DocumentPageText { Engine = PageTextEngine.Embedded, Text = "Synthetic searchable text" } },
        });
        var asset = new DocumentAsset
        {
            Kind = DocumentAssetKind.Original,
            Sha256 = new string('a', 64),
            MediaType = "application/pdf",
        };
        document.Assets.Add(asset);
        document.Fields.Add(new DocumentFieldValue
        {
            Kind = DocumentFieldKind.Text,
            Text = "Unchanged field",
            Field = new DocumentField { Name = "Synthetic field", Kind = DocumentFieldKind.Text },
        });
        await SeedAsync(database, [owner, other, admin], [document]);
        var service = new DocumentVisibilityService(database, TimeProvider.System);
        var reader = new DocumentReader(database);
        var search = new DocumentSearch(database);
        var research = new ResearchWorkspaceService(database, search, new ArchiveBlobStore(files.Path), TimeProvider.System);
        await research.SaveAsync(new() { SelectedIds = [document.Id] }, Session(other), Ct);

        Assert.NotNull(await reader.GetAsync(document.Id, Session(other), Ct));
        Assert.NotNull(await reader.GetAssetAsync(document.Id, asset.Id, Session(other), Ct));
        Assert.Single(await search.SearchAsync(new() { Text = "searchable" }, Session(other), Ct));
        Assert.Equal(DocumentVisibilityStatus.NotOwned,
            (await service.SetAsync(document.Id, document.Revision, false, Session(other), Ct)).Status);
        Assert.Equal(DocumentVisibilityStatus.NotOwned,
            (await service.SetAsync(document.Id, document.Revision, false, Session(admin), Ct)).Status);
        Assert.Equal(DocumentVisibilityStatus.SelectionChanged,
            (await service.SetAsync(document.Id, document.Revision + 1, false, Session(owner), Ct)).Status);
        Assert.True((await ReadAsync(database, document.Id)).HouseholdVisible);

        var changed = await service.SetAsync(document.Id, document.Revision, false, Session(owner), Ct);

        Assert.Equal(DocumentVisibilityStatus.Succeeded, changed.Status);
        Assert.Equal(1, changed.Changed);
        Assert.Null(await reader.GetAsync(document.Id, Session(other), Ct));
        Assert.Null(await reader.GetAsync(document.Id, Session(admin), Ct));
        Assert.Null(await reader.GetAssetAsync(document.Id, asset.Id, Session(other), Ct));
        Assert.NotNull(await reader.GetAsync(document.Id, Session(owner), Ct));
        Assert.Empty(await search.SearchAsync(new() { Text = "searchable" }, Session(other), Ct));
        Assert.Equal(ResearchSelectionStatus.SelectionChanged,
            (await research.ExportAsync(Session(other), Ct))!.Status);
        var updated = await ReadAsync(database, document.Id);
        Assert.False(updated.HouseholdVisible);
        Assert.Equal(2, updated.Revision);
        Assert.Equal("Synthetic title", updated.Title);
        Assert.Equal("Synthetic summary", updated.Summary);
        Assert.Equal("Unchanged field", updated.Fields.Single().Text);
        var audit = Assert.Single(updated.Corrections);
        Assert.Equal(owner.Id, audit.ReviewedById);
        Assert.Equal(owner.DisplayName, audit.ReviewedBy);
        Assert.NotEqual(default, audit.ReviewedAt);
        var before = DocumentMetadataSnapshot.FromJson(audit.BeforeJson);
        var after = DocumentMetadataSnapshot.FromJson(audit.AfterJson);
        Assert.True(before.HouseholdVisible);
        Assert.False(after.HouseholdVisible);
        var beforeMetadata = before with { HouseholdVisible = null };
        var afterMetadata = after with { HouseholdVisible = null };
        Assert.Equal(JsonSerializer.Serialize(beforeMetadata, Json), JsonSerializer.Serialize(afterMetadata, Json));
    }

    [Fact]
    public async Task Bulk_visibility_rejects_mixed_owners_and_stale_state_without_partial_changes()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var owner = Account(1, "owner", isAdmin: true);
        var other = Account(2, "other");
        var first = Document(owner.Id, "first");
        var second = Document(owner.Id, "second", householdVisible: true);
        var foreign = Document(other.Id, "foreign", householdVisible: true);
        await SeedAsync(database, [owner, other], [first, second, foreign]);
        var service = new DocumentVisibilityService(database, TimeProvider.System);
        await SaveSelectionAsync(database, owner.Id, [first.Id, foreign.Id]);

        var mixed = await service.ChangeSelectionAsync(Selection(first, foreign), true, Session(owner), Ct);
        Assert.Equal(DocumentVisibilityStatus.NotOwned, mixed.Status);
        Assert.False((await ReadAsync(database, first.Id)).HouseholdVisible);
        Assert.True((await ReadAsync(database, foreign.Id)).HouseholdVisible);
        Assert.Empty((await ReadAsync(database, first.Id)).Corrections);

        await SaveSelectionAsync(database, owner.Id, [first.Id, second.Id]);
        var staleSelection = await service.ChangeSelectionAsync([new(first.Id, first.Revision)], true, Session(owner), Ct);
        Assert.Equal(DocumentVisibilityStatus.SelectionChanged, staleSelection.Status);
        var staleRevision = await service.ChangeSelectionAsync(
            [new(first.Id, first.Revision - 1), new(second.Id, second.Revision)], true, Session(owner), Ct);
        Assert.Equal(DocumentVisibilityStatus.SelectionChanged, staleRevision.Status);
        Assert.False((await ReadAsync(database, first.Id)).HouseholdVisible);
        Assert.True((await ReadAsync(database, second.Id)).HouseholdVisible);

        var saved = await service.ChangeSelectionAsync(Selection(first, second), true, Session(owner), Ct);

        Assert.Equal(DocumentVisibilityStatus.Succeeded, saved.Status);
        Assert.Equal(1, saved.Changed);
        var firstUpdated = await ReadAsync(database, first.Id);
        var secondUnchanged = await ReadAsync(database, second.Id);
        Assert.True(firstUpdated.HouseholdVisible);
        Assert.Equal(2, firstUpdated.Revision);
        Assert.Single(firstUpdated.Corrections);
        Assert.True(secondUnchanged.HouseholdVisible);
        Assert.Equal(1, secondUnchanged.Revision);
        Assert.Empty(secondUnchanged.Corrections);
    }

    [Fact]
    public async Task Unchanged_visibility_does_not_add_a_revision_or_audit_record()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var owner = Account(1, "owner");
        var document = Document(owner.Id, "unchanged", householdVisible: true);
        await SeedAsync(database, [owner], [document]);
        var service = new DocumentVisibilityService(database, TimeProvider.System);

        var result = await service.SetAsync(document.Id, document.Revision, true, Session(owner), Ct);

        Assert.Equal(DocumentVisibilityStatus.Unchanged, result.Status);
        var stored = await ReadAsync(database, document.Id);
        Assert.Equal(1, stored.Revision);
        Assert.Empty(stored.Corrections);
    }

    static async Task SeedAsync(
        TestDatabase database, IEnumerable<Account> accounts, IEnumerable<Document> documents)
    {
        await using var db = database.CreateDbContext();
        db.Accounts.AddRange(accounts);
        db.Documents.AddRange(documents);
        await db.SaveChangesAsync(Ct);
    }

    static async Task SaveSelectionAsync(TestDatabase database, int accountId, IReadOnlyList<Guid> ids)
    {
        await using var db = database.CreateDbContext();
        var workspace = await db.ResearchWorkspaces.SingleOrDefaultAsync(item => item.AccountId == accountId, Ct);
        if (workspace is null)
        {
            workspace = new ResearchWorkspace
            {
                AccountId = accountId,
                StateJson = "",
            };
            db.ResearchWorkspaces.Add(workspace);
        }
        workspace.StateJson = JsonSerializer.Serialize(new ResearchWorkspaceState { SelectedIds = ids }, Json);
        workspace.Changed = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(Ct);
    }

    static async Task<Document> ReadAsync(TestDatabase database, Guid id)
    {
        await using var db = database.CreateDbContext();
        return await db.Documents.AsNoTracking().Include(d => d.Fields).ThenInclude(field => field.Field)
            .Include(d => d.Corrections).SingleAsync(document => document.Id == id, Ct);
    }

    static DocumentMutationSelection[] Selection(params Document[] documents) =>
        documents.Select(document => new DocumentMutationSelection(document.Id, document.Revision)).ToArray();

    static Document Document(int ownerId, string suffix, bool householdVisible = false) =>
        new()
        {
            OwnerId = ownerId,
            HouseholdVisible = householdVisible,
            Source = "synthetic-visibility",
            SourceItemId = suffix,
            Title = suffix,
            Revision = 1,
        };

    static Account Account(int id, string name, bool isAdmin = false) =>
        new()
        {
            Id = id,
            Username = name,
            NormalizedUsername = name.ToUpperInvariant(),
            DisplayName = name,
            IsAdmin = isAdmin,
            SecurityStamp = name + "-stamp",
        };

    static SignedInUser Session(Account account) =>
        new(account.Id, account.Username, account.DisplayName, account.IsAdmin, account.SecurityStamp);
}
