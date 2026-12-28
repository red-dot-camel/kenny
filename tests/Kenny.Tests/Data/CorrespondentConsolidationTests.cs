using Kenny.Core.Access;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Tests.Data;

public sealed class CorrespondentConsolidationTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("AGS Verwaltungs- und Vermietungs GmbH", "agsverwaltungsundvermietungsgmbh")]
    [InlineData("ags  Verwaltungs-/Vermietungs", "agsverwaltungsvermietungs")]
    [InlineData("NÜRNBERGER Lebensversicherung AG", "nürnbergerlebensversicherungag")]
    [InlineData("Nu\u0308rnberger Lebensversicherung AG", "nürnbergerlebensversicherungag")]
    public void Correspondent_normalization_preserves_letters_and_ignores_formatting(string input, string expected) =>
        Assert.Equal(expected, CorrespondentNames.Normalize(input));

    [Fact]
    public async Task Known_aliases_resolve_but_ambiguous_aliases_do_not_choose()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using (var db = database.CreateDbContext())
        {
            var first = Correspondent("notebooksbilliger.de AG");
            var second = Correspondent("notebooksbilliger.de");
            db.AddRange(first, second);
            await db.SaveChangesAsync(Ct);
            db.AddRange(
                new CorrespondentAlias
                {
                    CorrespondentId = first.Id,
                    Name = "notebooksbilliger.de",
                    NormalizedName = CorrespondentNames.Normalize("notebooksbilliger.de"),
                    Created = DateTimeOffset.UtcNow,
                },
                new CorrespondentAlias
                {
                    CorrespondentId = second.Id,
                    Name = "notebooksbilliger.de",
                    NormalizedName = CorrespondentNames.Normalize("notebooksbilliger.de"),
                    Created = DateTimeOffset.UtcNow,
                });
            await db.SaveChangesAsync(Ct);
        }

        var resolver = new CorrespondentResolutionService(database);
        var ambiguous = await resolver.ResolveAsync("NOTEBOOKSBILLIGER.DE", Ct);

        Assert.Equal(CorrespondentResolutionKind.Ambiguous, ambiguous.Kind);
        Assert.Equal(2, ambiguous.Suggestions.Select(candidate => candidate.CorrespondentId).Distinct().Count());
    }

    [Fact]
    public async Task Similar_but_different_company_remains_a_suggestion_not_an_automatic_match()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using (var db = database.CreateDbContext())
        {
            db.Add(Correspondent("Welzel + Beck GmbH"));
            await db.SaveChangesAsync(Ct);
        }

        var resolution = await new CorrespondentResolutionService(database).ResolveAsync(
            "Welzel + Beck Heizung Lüftung Sanitäranlagen GmbH", Ct, create: true);

        Assert.Equal(CorrespondentResolutionKind.Ambiguous, resolution.Kind);
        Assert.Single(resolution.Suggestions);
        await using var verify = database.CreateDbContext();
        Assert.Single(await verify.Set<Correspondent>().ToListAsync(Ct));
    }

    [Fact]
    public async Task Concurrent_resolutions_reuse_one_normalized_correspondent()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var first = new CorrespondentResolutionService(database);
        var second = new CorrespondentResolutionService(database);

        var results = await Task.WhenAll(
            first.ResolveAsync("AGS-Verwaltungs GmbH", Ct, create: true),
            second.ResolveAsync("ags verwaltungs GmbH", Ct, create: true));

        Assert.All(results, result => Assert.Equal(CorrespondentResolutionKind.Resolved, result.Kind));
        Assert.Single(results.Select(result => result.CorrespondentId).Distinct());
        await using var db = database.CreateDbContext();
        Assert.Single(await db.Set<Correspondent>().ToListAsync(Ct));
    }

    [Fact]
    public async Task Merge_preserves_aliases_reassigns_all_documents_and_undo_restores_assignments()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var first = Correspondent("AGS Verwaltungs- und Vermietungs GmbH");
        var second = Correspondent("ags Verwaltungs-/Vermietungs");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, first, second);
            await db.SaveChangesAsync(Ct);
            db.Add(Document(admin.Id, first.Id, "First"));
            db.Add(Document(admin.Id, second.Id, "Second"));
            await db.SaveChangesAsync(Ct);
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);

        var merged = await service.MergeAsync(
            first.Id, [first.Id, second.Id], second.Name, Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Saved, merged.Status);
        await using (var db = database.CreateDbContext())
        {
            Assert.All(await db.Documents.ToListAsync(Ct), document => Assert.Equal(first.Id, document.CorrespondentId));
            var inactive = await db.Set<Correspondent>().SingleAsync(c => c.Id == second.Id, Ct);
            Assert.Equal(first.Id, inactive.MergedIntoId);
            Assert.Contains(await db.Set<CorrespondentAlias>().Where(a => a.CorrespondentId == second.Id).ToListAsync(Ct),
                alias => alias.Name == second.Name);
        }

        var undone = await service.UndoAsync(merged.ConsolidationId!.Value, Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Saved, undone.Status);
        await using var restored = database.CreateDbContext();
        Assert.Null((await restored.Set<Correspondent>().SingleAsync(c => c.Id == second.Id, Ct)).MergedIntoId);
        Assert.Equal(second.Id, (await restored.Documents.SingleAsync(d => d.Title == "Second", Ct)).CorrespondentId);
        Assert.Equal(first.Name, (await restored.Set<Correspondent>().SingleAsync(c => c.Id == first.Id, Ct)).Name);
    }

    [Fact]
    public async Task Undo_refuses_to_overwrite_a_document_changed_after_merge()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var first = Correspondent("First");
        var second = Correspondent("Second");
        Guid documentId;
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, first, second);
            await db.SaveChangesAsync(Ct);
            var document = Document(admin.Id, second.Id, "Changed later");
            db.Add(document);
            await db.SaveChangesAsync(Ct);
            documentId = document.Id;
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);
        var merged = await service.MergeAsync(first.Id, [first.Id, second.Id], "First", Session(admin), Ct);
        await using (var db = database.CreateDbContext())
        {
            var document = await db.Documents.SingleAsync(d => d.Id == documentId, Ct);
            document.Title = "Legitimate new title";
            document.Revision++;
            await db.SaveChangesAsync(Ct);
        }

        var undone = await service.UndoAsync(merged.ConsolidationId!.Value, Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Conflict, undone.Status);
        await using var verify = database.CreateDbContext();
        Assert.Equal("Legitimate new title", (await verify.Documents.SingleAsync(Ct)).Title);
        Assert.Equal(first.Id, (await verify.Documents.SingleAsync(Ct)).CorrespondentId);
    }

    [Fact]
    public async Task Merge_is_admin_only_and_a_name_conflict_changes_nothing()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var owner = Account(isAdmin: false);
        var admin = Account();
        var first = Correspondent("First");
        var second = Correspondent("Second");
        var collision = Correspondent("Occupied");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(owner, admin, first, second, collision);
            await db.SaveChangesAsync(Ct);
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);

        var forbidden = await service.MergeAsync(
            first.Id, [first.Id, second.Id], "Occupied", Session(owner), Ct);
        var conflict = await service.MergeAsync(
            first.Id, [first.Id, second.Id], "Occupied", Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Forbidden, forbidden.Status);
        Assert.Equal(CorrespondentCommandStatus.Conflict, conflict.Status);
        await using var verify = database.CreateDbContext();
        Assert.Equal(3, await verify.Set<Correspondent>().CountAsync(Ct));
        Assert.All(await verify.Set<Correspondent>().ToListAsync(Ct), correspondent =>
            Assert.Null(correspondent.MergedIntoId));
        Assert.Empty(await verify.CorrespondentConsolidations.ToListAsync(Ct));
    }

    [Fact]
    public async Task Aliases_of_earlier_merged_identities_do_not_block_a_later_merge_into_their_canonical()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var first = Correspondent("AGS Verwaltungs GmbH");
        var second = Correspondent("AGS-Verwaltungs GmbH");
        var third = Correspondent("AGS Verwaltungs  GmbH");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, first, second);
            await db.SaveChangesAsync(Ct);
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);
        var earlier = await service.MergeAsync(first.Id, [first.Id, second.Id], first.Name, Session(admin), Ct);
        Assert.Equal(CorrespondentCommandStatus.Saved, earlier.Status);
        await using (var db = database.CreateDbContext())
        {
            db.Add(third);
            await db.SaveChangesAsync(Ct);
        }

        var merged = await service.MergeAsync(first.Id, [first.Id, third.Id], second.Name, Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Saved, merged.Status);
    }

    [Fact]
    public async Task Aliases_of_identities_merged_through_a_chain_do_not_block_a_later_merge()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var a = Correspondent("AGS Verwaltungs GmbH");
        var b = Correspondent("AGS Verwaltung GmbH");
        var c = Correspondent("AGS-Verwaltungs GmbH");
        var d = Correspondent("Other GmbH");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, a, b, c, d);
            await db.SaveChangesAsync(Ct);
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);
        Assert.Equal(CorrespondentCommandStatus.Saved,
            (await service.MergeAsync(b.Id, [a.Id, b.Id], b.Name, Session(admin), Ct)).Status);
        Assert.Equal(CorrespondentCommandStatus.Saved,
            (await service.MergeAsync(c.Id, [b.Id, c.Id], c.Name, Session(admin), Ct)).Status);

        var merged = await service.MergeAsync(c.Id, [c.Id, d.Id], a.Name, Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Saved, merged.Status);
    }

    [Fact]
    public async Task Names_of_identities_merged_through_a_chain_resolve_to_the_active_correspondent()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var a = Correspondent("AGS Verwaltungs GmbH");
        var b = Correspondent("AGS Verwaltung GmbH");
        var c = Correspondent("AGS-Verwaltungs Immobilien GmbH");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, a, b, c);
            await db.SaveChangesAsync(Ct);
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);
        await service.MergeAsync(b.Id, [a.Id, b.Id], b.Name, Session(admin), Ct);
        await service.MergeAsync(c.Id, [b.Id, c.Id], c.Name, Session(admin), Ct);
        var resolver = new CorrespondentResolutionService(database);

        var exact = await resolver.ResolveAsync(a.Name, Ct);
        var similar = await resolver.ResolveAsync("AGS Verwaltungs GmbHH", Ct);
        var listed = Assert.Single(await new CorrespondentDuplicateService(database).ListAsync(Session(admin), Ct));

        Assert.Equal(c.Id, exact.CorrespondentId);
        Assert.Equal(c.Name, exact.CanonicalName);
        Assert.All(similar.Suggestions, candidate => Assert.Equal(c.Id, candidate.CorrespondentId));
        Assert.NotEmpty(similar.Suggestions);
        Assert.Equal(c.Id, listed.Id);
        Assert.Contains(a.Name, listed.Aliases);
        Assert.Contains(b.Name, listed.Aliases);
    }

    [Fact]
    public async Task Merging_only_some_identities_with_the_same_normalized_name_reports_the_ones_left_out()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var first = Correspondent("AGS Test GmbH");
        var second = Correspondent("AGS-Test GmbH");
        var third = Correspondent("AGS Test GmbH.");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, first, second, third);
            await db.SaveChangesAsync(Ct);
        }
        var service = new CorrespondentConsolidationService(database, FixedTime);

        var refused = await service.MergeAsync(first.Id, [first.Id, second.Id], first.Name, Session(admin), Ct);
        var merged = await service.MergeAsync(first.Id, [first.Id, second.Id, third.Id], first.Name, Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Conflict, refused.Status);
        Assert.Equal([third.Id], refused.NameTakenBy);
        Assert.Equal(CorrespondentCommandStatus.Saved, merged.Status);
    }

    [Fact]
    public async Task Learning_an_alias_ignores_aliases_of_identities_merged_into_the_same_correspondent()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var first = Correspondent("First");
        var second = Correspondent("Second");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, first, second);
            await db.SaveChangesAsync(Ct);
        }
        await new CorrespondentConsolidationService(database, FixedTime)
            .MergeAsync(first.Id, [first.Id, second.Id], "First", Session(admin), Ct);

        var learned = await new CorrespondentResolutionService(database)
            .LearnAliasAsync(first.Id, "SECOND", Session(admin), Ct);

        Assert.Equal(CorrespondentCommandStatus.Saved, learned.Status);
    }

    [Fact]
    public async Task Optional_ingestion_suggestion_survives_after_creation()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var existing = Correspondent("Nürnberger Lebensversicherung AG");
        await using (var db = database.CreateDbContext())
        {
            db.Add(existing);
            await db.SaveChangesAsync(Ct);
        }
        var resolver = new CorrespondentResolutionService(database);
        var created = await resolver.ResolveAsync(
            "Nürnberger Lebensversicherung", Ct, create: true, keepSeparate: true);
        await resolver.RememberPendingAsync(
            created, "upload", "synthetic", keepSeparate: true, cancellationToken: Ct);

        await using var verify = database.CreateDbContext();
        var pending = Assert.Single(await verify.CorrespondentPendingMatches.ToListAsync(Ct));
        Assert.Equal(created.CorrespondentId, pending.CorrespondentId);
        Assert.Contains(existing.Id, pending.CandidateIds);
        Assert.Equal(CorrespondentPendingMatchState.KeptSeparate, pending.State);
        Assert.NotNull(await verify.Set<CorrespondentMatchExclusion>().SingleOrDefaultAsync(exclusion =>
            exclusion.LeftCorrespondentId == existing.Id, Ct));
    }

    [Fact]
    public async Task Rejected_pair_is_absent_from_duplicate_suggestions_until_reset()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var admin = Account();
        var first = Correspondent("Welzel + Beck GmbH");
        var second = Correspondent("Welzel + Beck Heizung Lüftung Sanitäranlagen GmbH");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(admin, first, second);
            await db.SaveChangesAsync(Ct);
        }
        var management = new CorrespondentConsolidationService(database, FixedTime);
        var duplicates = new CorrespondentDuplicateService(database);

        Assert.Contains(await duplicates.GetAsync(Session(admin), Ct), group =>
            group.First.CorrespondentId == first.Id && group.Second.CorrespondentId == second.Id);
        await management.ExcludeAsync(first.Id, second.Id, Session(admin), Ct);
        Assert.DoesNotContain(await duplicates.GetAsync(Session(admin), Ct), group =>
            group.First.CorrespondentId == first.Id && group.Second.CorrespondentId == second.Id);
        await management.ResetExclusionAsync(first.Id, second.Id, Session(admin), Ct);
        Assert.Contains(await duplicates.GetAsync(Session(admin), Ct), group =>
            group.First.CorrespondentId == first.Id && group.Second.CorrespondentId == second.Id);
    }

    [Fact]
    public async Task Alias_text_searches_documents_by_the_canonical_correspondent()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        var owner = Account(isAdmin: false);
        var correspondent = Correspondent("notebooksbilliger.de AG");
        await using (var db = database.CreateDbContext())
        {
            db.AddRange(owner, correspondent);
            await db.SaveChangesAsync(Ct);
            db.Add(new CorrespondentAlias
            {
                CorrespondentId = correspondent.Id,
                Name = "notebooksbilliger.de",
                NormalizedName = CorrespondentNames.Normalize("notebooksbilliger.de"),
                Created = DateTimeOffset.UtcNow,
            });
            db.Add(Document(owner.Id, correspondent.Id, "Synthetic laptop invoice"));
            await db.SaveChangesAsync(Ct);
        }

        var hits = await new DocumentSearch(database).SearchAsync(
            new DocumentSearchRequest { Text = "notebooksbilliger" },
            Session(owner), includeSemantic: false, Ct);

        Assert.Single(hits);
    }

    static Account Account(bool isAdmin = true) => new()
    {
        Username = Guid.NewGuid().ToString("N"),
        NormalizedUsername = Guid.NewGuid().ToString("N").ToUpperInvariant(),
        DisplayName = "Synthetic administrator",
        IsAdmin = isAdmin,
        SecurityStamp = Guid.NewGuid().ToString("N"),
    };

    static Correspondent Correspondent(string name) => new()
    {
        Name = name,
        NormalizedName = CorrespondentNames.Normalize(name),
    };

    static Document Document(int ownerId, int correspondentId, string title) => new()
    {
        OwnerId = ownerId,
        Source = "synthetic",
        SourceItemId = Guid.NewGuid().ToString("N"),
        Title = title,
        Summary = "",
        CorrespondentId = correspondentId,
    };

    static SignedInUser Session(Account account) =>
        new(account.Id, account.Username, account.DisplayName, account.IsAdmin, account.SecurityStamp);

    static TimeProvider FixedTime => new FixedTime(
        new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero));
}
