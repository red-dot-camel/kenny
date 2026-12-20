using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kenny.Tests.Data;

public sealed class DocumentSearchTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Finds_German_and_English_stems_and_cites_the_best_page()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = await AddAccountAsync(db, "owner");
        var document = NewDocument(owner, "Firmenpost", "letter");
        var german = AddPage(document, "Die Versicherungen gelten ab Dezember.", PageTextEngine.Tesseract);
        var english = AddPage(document, "The runners were running across the bridge.", PageTextEngine.Embedded);
        // A second engine's match must not produce another result for the document.
        german.Texts.Add(new() { Engine = PageTextEngine.Mistral, Text = german.Texts[0].Text });
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        var search = new DocumentSearch(database);

        var de = Assert.Single(await search.SearchAsync(new() { Text = "Versicherung" }, Session(owner), Ct));
        Assert.Equal(document.Id, de.DocumentId);
        AssertPassage(de, german, "Versicherungen");
        var en = Assert.Single(await search.SearchAsync(new() { Text = "run bridge" }, Session(owner), Ct));
        AssertPassage(en, english, "running", "bridge");
    }

    [Fact]
    public async Task Highlights_literal_partial_and_fuzzy_matches_without_interpreting_source_markup()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = await AddAccountAsync(db, "owner");
        var document = NewDocument(owner, "Synthetic letter", "letter");
        var page = AddPage(document, "\u0001<script>sample</script>\u0002 Versicherungsnummer A100%_testz");
        db.Documents.Add(document);
        db.Documents.Add(NewDocument(owner, "A100xXtestz", "wildcard-decoy"));
        await db.SaveChangesAsync(Ct);
        var search = new DocumentSearch(database);

        var partial = Assert.Single(await search.SearchAsync(new() { Text = "sicherungsnum" }, Session(owner), Ct));
        AssertPassage(partial, page, "sicherungsnum");
        Assert.Contains(Assert.IsType<DocumentSearchHit.Passage>(partial.Match).Spans,
            s => !s.Highlighted && s.Text.Contains("<script>", StringComparison.Ordinal));
        var fuzzy = Assert.Single(await search.SearchAsync(new() { Text = "Versicherungsnummre" }, Session(owner), Ct));
        AssertPassage(fuzzy, page, "Versicherungsnummer");
        var literal = Assert.Single(await search.SearchAsync(new() { Text = "100%_test" }, Session(owner), Ct));
        AssertPassage(literal, page, "100%_test");
    }

    [Fact]
    public async Task Relevance_prefers_summary_full_text_then_literal_substring_then_fuzzy()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = await AddAccountAsync(db, "owner");
        var fuzzy = NewDocument(owner, "Calibratoin", "fuzzy", 1);
        var partial = NewDocument(owner, "Microcalibrationkit", "partial", 2);
        var stemmed = NewDocument(owner, "Instrument", "summary", 3);
        stemmed.Summary = "Calibrations were recorded.";
        db.Documents.AddRange(fuzzy, partial, stemmed);
        await db.SaveChangesAsync(Ct);

        var hits = await new DocumentSearch(database).SearchAsync(new() { Text = "calibration" }, Session(owner), Ct);
        Assert.Equal(new[] { stemmed.Id, partial.Id, fuzzy.Id }, hits.Select(hit => hit.DocumentId));
        AssertPassage(hits[0], null, "Calibrations");
    }

    [Fact]
    public async Task Combines_label_date_and_typed_ranges_and_sorts_ties_across_pages()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = await AddAccountAsync(db, "owner");
        var count = new DocumentField { Name = "Anzahl", Kind = DocumentFieldKind.WholeNumber };
        var decimalField = new DocumentField { Name = "Messwert", Kind = DocumentFieldKind.Number };
        var money = new DocumentField { Name = "Betrag", Kind = DocumentFieldKind.Money };
        var mainTag = new DocumentTag { Name = "Beleg" };
        var extraTag = new DocumentTag { Name = "Geprüft" };
        var correspondent = new Correspondent { Name = "Testverein" };
        var type = new DocumentType { Name = "Quittung" };
        var date = new DateOnly(2026, 1, 2);

        Document Example(string part, int id, DateOnly? day, string currency = "EUR",
            decimal amount = 12.5m, bool bothTags = true, long quantity = 9_007_199_254_740_993, decimal measure = 2.75m)
        {
            var doc = NewDocument(owner, "Example " + part, part, id);
            doc.DocumentDate = day;
            doc.Type = type;
            doc.Correspondent = correspondent;
            doc.Tags.Add(mainTag);
            if (bothTags)
                doc.Tags.Add(extraTag);
            doc.Fields.Add(new() { Field = count, Kind = count.Kind, WholeNumber = quantity });
            doc.Fields.Add(new() { Field = decimalField, Kind = decimalField.Kind, Number = measure });
            doc.Fields.Add(new() { Field = money, Kind = money.Kind, Number = amount, Currency = currency });
            return doc;
        }

        var first = Example("a", 1, date);
        var second = Example("b", 2, date, amount: 13);
        var undated = Example("c", 3, null);
        var older = Example("d", 4, date.AddDays(-1));
        db.Documents.AddRange(second, first, undated, older,
            Example("e", 5, date, "USD"), Example("f", 6, date, amount: 11), Example("g", 7, date, bothTags: false),
            Example("h", 8, date, quantity: 9_007_199_254_740_992), Example("i", 9, date, measure: 2.74m));
        await db.SaveChangesAsync(Ct);
        var search = new DocumentSearch(database);
        var criteria = new DocumentSearchRequest
        {
            Text = "example",
            CorrespondentId = correspondent.Id,
            TypeId = type.Id,
            TagIds = [mainTag.Id, extraTag.Id],
            FromDate = date,
            ThroughDate = date,
            Sort = DocumentSearchSort.Newest,
            Limit = 1,
            NumericRanges =
            [
                new(count.Id, 9_007_199_254_740_992.5m, 9_007_199_254_740_993),
                new(decimalField.Id, 2.75m, null),
                new(money.Id, 12.5m, 13, "EUR"),
            ],
        };

        var result = Assert.Single(await search.SearchAsync(criteria, Session(owner), Ct));
        Assert.Equal(first.Id, result.DocumentId);
        AssertPassage(result, null, "Example");
        Assert.Equal(second.Id, Assert.Single(await search.SearchAsync(criteria with { Offset = 1 }, Session(owner), Ct)).DocumentId);
        Assert.Empty(await search.SearchAsync(criteria with { Offset = 2 }, Session(owner), Ct));
        Assert.Empty(await search.SearchAsync(criteria with { CorrespondentId = correspondent.Id + 1 }, Session(owner), Ct));
        Assert.Empty(await search.SearchAsync(criteria with { TypeId = type.Id + 1 }, Session(owner), Ct));

        var filtered = criteria with { Text = null, FromDate = null, ThroughDate = null, Limit = 10 };
        var newest = await search.SearchAsync(filtered, Session(owner), Ct);
        Assert.Equal(new[] { first.Id, second.Id, older.Id, undated.Id }, newest.Select(hit => hit.DocumentId));
        Assert.All(newest, hit => Assert.Null(hit.Match));
        var oldest = await search.SearchAsync(filtered with { Sort = DocumentSearchSort.Oldest }, Session(owner), Ct);
        Assert.Equal(new[] { older.Id, first.Id, second.Id, undated.Id }, oldest.Select(hit => hit.DocumentId));
        var title = await search.SearchAsync(filtered with { Sort = DocumentSearchSort.Title }, Session(owner), Ct);
        Assert.Equal(new[] { first.Id, second.Id, undated.Id, older.Id }, title.Select(hit => hit.DocumentId));
    }

    [Fact]
    public async Task Search_requires_a_current_session_and_never_grants_admin_access_to_private_matches()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var owner = await AddAccountAsync(db, "owner");
        var admin = await AddAccountAsync(db, "admin", admin: true);
        var privateDocument = NewDocument(owner, "Private", "private");
        AddPage(privateDocument, "Synthetic confidential passage");
        var sharedDocument = NewDocument(owner, "Shared", "shared");
        sharedDocument.HouseholdVisible = true;
        AddPage(sharedDocument, "Synthetic household passage");
        db.Documents.AddRange(privateDocument, sharedDocument);
        await db.SaveChangesAsync(Ct);
        var search = new DocumentSearch(database);
        var request = new DocumentSearchRequest { Text = "synthetic" };
        var adminSession = Session(admin);

        Assert.Empty(await search.SearchAsync(request, null, Ct));
        Assert.Empty(await search.SearchAsync(new() { Text = "confidential" }, adminSession, Ct));
        Assert.Equal(2, (await search.SearchAsync(request, Session(owner), Ct)).Count);
        var sharedHit = Assert.Single(await search.SearchAsync(request, adminSession, Ct));
        Assert.Equal(sharedDocument.Id, sharedHit.DocumentId);
        AssertPassage(sharedHit, sharedDocument.Pages[0], "Synthetic");
        Assert.Equal(sharedDocument.Id, Assert.Single(await search.SearchAsync(new(), adminSession, Ct)).DocumentId);
        Assert.Empty(await search.SearchAsync(request, adminSession with { SecurityStamp = "stale" }, Ct));

        sharedDocument.HouseholdVisible = false;
        await db.SaveChangesAsync(Ct);
        Assert.Empty(await search.SearchAsync(request, adminSession, Ct));

        sharedDocument.HouseholdVisible = true;
        admin.Disabled = true;
        await db.SaveChangesAsync(Ct);
        Assert.Empty(await search.SearchAsync(request, adminSession, Ct));
    }

    [Fact]
    public async Task Migration_backfills_existing_rows_and_updates_and_reindex_keep_results_consistent()
    {
        using var database = PostgresFixture.Instance.CreateDatabase(empty: true);
        await using var db = database.CreateDbContext();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261220094447_AddArchiveDocuments", Ct);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO accounts (id, username, normalized_username, display_name, security_stamp, password_hash,
                is_admin, disabled, created, changed)
            VALUES (99, 'owner', 'OWNER', 'Owner', 'synthetic', '', false, false, now(), now());
            INSERT INTO documents (id, owner_id, source, source_item_id, source_part, title, summary, household_visible)
            VALUES ('00000000-0000-0000-0000-000000000001', 99, 'test', 'sample', 1, 'Vorläufig', '', false);
            INSERT INTO document_pages (id, document_id, number, source_number)
            VALUES ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-000000000001', 1, 1);
            INSERT INTO document_page_texts (page_id, engine, text)
            VALUES ('00000000-0000-0000-0000-000000000002', 'Embedded', 'Calibration checks');
            """, Ct);
        await migrator.MigrateAsync(cancellationToken: Ct);
        var search = new DocumentSearch(database);
        var session = new SignedInUser(99, "owner", "Owner", false, "synthetic");

        async Task<IReadOnlyList<DocumentSearchHit>> FindAsync(string term) => await search.SearchAsync(new() { Text = term }, session, Ct);
        Assert.Single(await FindAsync("Vorläufig"));
        Assert.Single(await FindAsync("calibration"));
        await db.Documents.ExecuteUpdateAsync(d => d.SetProperty(p => p.Title, "Umbau"), Ct);
        await db.Set<DocumentPageText>().ExecuteUpdateAsync(t => t.SetProperty(p => p.Text, "Synthetic servicing"), Ct);
        Assert.Empty(await FindAsync("Vorläufig"));
        Assert.Empty(await FindAsync("calibration"));
        Assert.Single(await FindAsync("Umbau"));
        var before = Assert.Single(await FindAsync("service"));

        await db.Database.ExecuteSqlRawAsync("REINDEX TABLE CONCURRENTLY documents", Ct);
        await db.Database.ExecuteSqlRawAsync("REINDEX TABLE CONCURRENTLY document_page_texts", Ct);
        var after = Assert.Single(await FindAsync("service"));
        Assert.Equal(before.DocumentId, after.DocumentId);
        Assert.Equal(before.Match?.PageId, after.Match?.PageId);
        Assert.Equal(before.Match?.Spans.ToArray(), after.Match?.Spans.ToArray());

        await db.Set<DocumentPage>().ExecuteDeleteAsync(Ct);
        Assert.Empty(await FindAsync("service"));
        await db.Documents.ExecuteDeleteAsync(Ct);
        Assert.Empty(await FindAsync("Umbau"));
    }

    [Fact]
    public async Task Candidate_query_can_use_GIN_indexes_for_both_languages_and_trigram_operators()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off; SET LOCAL enable_indexscan = off;", Ct);
        await using var command = DocumentSearch.Matches(db, "Versicherungsnummer").CreateDbCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "EXPLAIN (COSTS OFF) " + command.CommandText;
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var plan = new List<string>();
        while (await reader.ReadAsync(Ct))
            plan.Add(reader.GetString(0));
        var explanation = string.Join('\n', plan);
        TestContext.Current.TestOutputHelper?.WriteLine(explanation);
        foreach (var table in new[] { "documents", "document_page_texts" })
        {
            foreach (var suffix in new[] { "english", "german", "trgm" })
                Assert.Contains($"Bitmap Index Scan on ix_{table}_search_{suffix}", explanation, StringComparison.Ordinal);
        }
        Assert.Contains("~~*", explanation, StringComparison.Ordinal);
        Assert.Contains("%>>", explanation, StringComparison.Ordinal);
    }

    static async Task<Account> AddAccountAsync(KennyDb db, string name, bool admin = false)
    {
        var account = new Account
        {
            Username = name,
            NormalizedUsername = name.ToUpperInvariant(),
            DisplayName = name,
            IsAdmin = admin,
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync(Ct);
        return account;
    }

    static SignedInUser Session(Account account) =>
        new(account.Id, account.Username, account.DisplayName, account.IsAdmin, account.SecurityStamp);

    static Document NewDocument(Account owner, string title, string sourceItemId, int? id = null) =>
        new()
        {
            Id = id is int number ? new Guid(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)number) : Guid.NewGuid(),
            OwnerId = owner.Id,
            Source = "synthetic",
            SourceItemId = sourceItemId,
            Title = title
        };

    static DocumentPage AddPage(Document doc, string text, PageTextEngine engine = PageTextEngine.Embedded)
    {
        var number = doc.Pages.Count + 1;
        var page = new DocumentPage { Number = number, SourceNumber = number };
        page.Texts.Add(new() { Text = text, Engine = engine });
        doc.Pages.Add(page);
        return page;
    }

    static void AssertPassage(DocumentSearchHit hit, DocumentPage? page, params string[] highlights)
    {
        var passage = Assert.IsType<DocumentSearchHit.Passage>(hit.Match);
        Assert.Equal(page?.Id, passage.PageId);
        Assert.Equal(page?.Number, passage.PageNumber);
        Assert.Equal(highlights, passage.Spans.Where(s => s.Highlighted).Select(s => s.Text));
    }
}
