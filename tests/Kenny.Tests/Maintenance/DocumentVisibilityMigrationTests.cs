using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Maintenance;
using Kenny.Tests.Data;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Maintenance;

public sealed class DocumentVisibilityMigrationTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Admin_migration_changes_all_documents_including_trash_and_preserves_everything_else()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var owner = Account(1, "owner");
        var other = Account(2, "other");
        var admin = Account(3, "admin", isAdmin: true);
        var privateDocument = Document(owner.Id, "private");
        privateDocument.Pages.Add(new DocumentPage
        {
            Number = 1,
            SourceNumber = 1,
            Texts = { new DocumentPageText { Engine = PageTextEngine.Tesseract, Text = "Unchanged synthetic OCR" } },
        });
        privateDocument.Assets.Add(new DocumentAsset
        {
            Kind = DocumentAssetKind.Original,
            Sha256 = new string('a', 64),
            MediaType = "application/pdf",
        });
        var sharedDocument = Document(other.Id, "shared", householdVisible: true);
        var trashedDocument = Document(other.Id, "trashed");
        trashedDocument.TrashedAt = TimeProvider.System.GetUtcNow();
        await using (var db = database.CreateDbContext())
        {
            db.Accounts.AddRange(owner, other, admin);
            db.Documents.AddRange(privateDocument, sharedDocument, trashedDocument);
            await db.SaveChangesAsync(Ct);
        }
        var migration = new DocumentVisibilityMigration(database, new OperationGate(), TimeProvider.System);

        var refused = await migration.RunAsync(Session(other), "HOUSEHOLD VISIBLE", Ct);
        Assert.Equal(DocumentVisibilityMigrationStatus.Refused, refused.Status);
        Assert.False((await ReadAsync(database, privateDocument.Id)).HouseholdVisible);
        var result = await migration.RunAsync(Session(admin), "HOUSEHOLD VISIBLE", Ct);

        Assert.Equal(DocumentVisibilityMigrationStatus.Succeeded, result.Status);
        Assert.Equal(3, result.Documents);
        Assert.Equal(2, result.Changed);
        Assert.All(await ReadAllAsync(database), document => Assert.True(document.HouseholdVisible));
        var changed = await ReadAsync(database, privateDocument.Id);
        Assert.Equal(2, changed.Revision);
        Assert.Equal(privateDocument.Title, changed.Title);
        Assert.Equal(privateDocument.Source, changed.Source);
        Assert.Equal(privateDocument.OwnerId, changed.OwnerId);
        Assert.Equal("Unchanged synthetic OCR", changed.Pages.Single().Texts.Single().Text);
        Assert.Equal(new string('a', 64), changed.Assets.Single().Sha256);
        Assert.Single(changed.Corrections);
        Assert.Equal(admin.Id, changed.Corrections.Single().ReviewedById);
        var alreadyVisible = await ReadAsync(database, sharedDocument.Id);
        Assert.Equal(1, alreadyVisible.Revision);
        Assert.Empty(alreadyVisible.Corrections);
        Assert.NotNull((await ReadAsync(database, trashedDocument.Id)).TrashedAt);
    }

    [Fact]
    public async Task Migration_uses_the_operation_gate_and_exact_confirmation()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account(1, "admin", isAdmin: true);
        await using (var db = database.CreateDbContext())
        {
            db.Accounts.Add(admin);
            db.Documents.Add(Document(admin.Id, "document"));
            await db.SaveChangesAsync(Ct);
        }
        var gate = new OperationGate();
        var migration = new DocumentVisibilityMigration(database, gate, TimeProvider.System);

        Assert.Equal(DocumentVisibilityMigrationStatus.Refused,
            (await migration.RunAsync(Session(admin), "household visible", Ct)).Status);
        using (gate.TryEnter())
            Assert.Equal(DocumentVisibilityMigrationStatus.Busy,
                (await migration.RunAsync(Session(admin), "HOUSEHOLD VISIBLE", Ct)).Status);
        Assert.False((await ReadAllAsync(database)).Single().HouseholdVisible);
    }

    static async Task<IReadOnlyList<Document>> ReadAllAsync(TestDatabase database)
    {
        await using var db = database.CreateDbContext();
        return await db.Documents.AsNoTracking().Include(d => d.Corrections)
            .Include(d => d.Pages).ThenInclude(page => page.Texts).Include(d => d.Assets).ToListAsync(Ct);
    }

    static async Task<Document> ReadAsync(TestDatabase database, Guid id)
    {
        await using var db = database.CreateDbContext();
        return await db.Documents.AsNoTracking().Include(d => d.Corrections)
            .Include(d => d.Pages).ThenInclude(page => page.Texts).Include(d => d.Assets)
            .SingleAsync(d => d.Id == id, Ct);
    }

    static Document Document(int ownerId, string item, bool householdVisible = false) =>
        new()
        {
            OwnerId = ownerId,
            HouseholdVisible = householdVisible,
            Source = "synthetic-migration",
            SourceItemId = item,
            Title = item,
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
