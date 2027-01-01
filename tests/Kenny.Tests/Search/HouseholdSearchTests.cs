using Kenny.Core.Access;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Kenny.Core.Jobs;
using Kenny.Tests.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kenny.Tests.Search;

public sealed class HouseholdSearchTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Renamed_and_reassigned_names_are_found_at_once_under_their_current_name_only()
    {
        await using var archive = await Archive.CreateAsync();
        var correspondent = new Correspondent { Name = "Stadtwerke Uhingen" };
        var tag = new DocumentTag { Name = "Energie" };
        var type = new DocumentType { Name = "Abrechnung" };
        var document = archive.Add("Schreiben", "Verbrauch");
        document.Correspondent = correspondent;
        document.Type = type;
        document.Tags.Add(tag);
        await archive.SaveAsync();
        foreach (var name in new[] { "Stadtwerke", "Energie", "Abrechnungen" })
            Assert.Equal([document.Id], await archive.FindAsync(name));

        correspondent.Name = "Albwerk";
        tag.Name = "Versorger";
        type.Name = "Bescheid";
        await archive.SaveAsync();

        foreach (var name in new[] { "Albwerk", "Versorger", "Bescheide", "Albwek" })
            Assert.Equal([document.Id], await archive.FindAsync(name));
        foreach (var name in new[] { "Stadtwerke", "Energie", "Abrechnung" })
            Assert.Empty(await archive.FindAsync(name));

        document.Tags.Clear();
        document.Correspondent = null;
        await archive.SaveAsync();
        Assert.Empty(await archive.FindAsync("Versorger"));
        Assert.Empty(await archive.FindAsync("Albwerk"));
    }

    [Fact]
    public async Task Words_may_be_spread_over_pages_names_date_and_file_name()
    {
        await using var archive = await Archive.CreateAsync();
        var job = new Job { Id = "20261227-120000-abcd", OriginalFileName = "Kaminofen_Quittung.pdf", User = "me", Scanner = "", Preset = "" };
        var document = archive.Add("Rechnung", "Erste Seite mit Ziegel", "Zweite Seite mit Mörtel");
        document.Correspondent = new Correspondent { Name = "Baustoffe Huber" };
        document.DocumentDate = new DateOnly(2024, 11, 5);
        document.Jobs.Add(new DocumentJob { JobId = job.Id });
        archive.Db.Jobs.Add(job);
        archive.Add("Rechnung", "Ziegel").DocumentDate = new DateOnly(2023, 11, 5);
        await archive.SaveAsync();

        Assert.Equal([document.Id], await archive.FindAsync("Huber Ziegel Mörtel"));
        Assert.Equal(document.Id, (await archive.FindAsync("Ziegel 2024"))[0]);
        Assert.Equal(document.Id, (await archive.FindAsync("Huber November"))[0]);
        Assert.Equal([document.Id], await archive.FindAsync("05.11.2024"));
        Assert.Equal([document.Id], await archive.FindAsync("Kaminofen"));
    }

    [Theory]
    [InlineData("Rechnung", "Unsere Rechnungen liegen bei")]
    [InlineData("invoices", "Your invoice is attached")]
    [InlineData("Versicherung", "Die Gebäudeversicherung endet")]
    [InlineData("Gebäude", "Die Gebäudeversicherung endet")]
    [InlineData("Heizkosten", "Heizkostenabrechnung der Wohnung")]
    [InlineData("Miete", "Ihr Mietvertrag")]
    [InlineData("Müller", "Fa. Mueller")]
    [InlineData("Mueller", "Fa. Müller")]
    [InlineData("Straße", "Haupt-Strasse 5")]
    [InlineData("Häuser", "Das Haus")]
    [InlineData("Verträge", "Ein Vertrag")]
    [InlineData("Café", "Cafe am Markt")]
    [InlineData("Verschwiegenheit", "zur Verschwiegen-\nheit verpflichtet")]
    [InlineData("KFZ Versicherung", "Kfz-Versicherung")]
    [InlineData("Kfzversicherung", "Kfz-Versicherung")]
    [InlineData("Finanzamt", "\uFB01nanzamt mit Ligatur")]
    [InlineData("Rechnug", "Ihre Rechnung")]
    [InlineData("Versichrung", "Ihre Versicherung")]
    [InlineData("Telekomm", "Telekom AG")]
    [InlineData("Schornsteinfger", "Bezirksschornsteinfeger")]
    [InlineData("Muller", "Fa. Müller")]
    [InlineData("Brillenrechnung", "Rechnung über eine Gleitsichtbrille")]
    [InlineData("Unbekannt 123/456", "Az. 123/456")]
    public async Task Finds_other_forms_and_spellings(string typed, string written)
    {
        await using var archive = await Archive.CreateAsync();
        var document = archive.Add("Brief", written);
        archive.Add("Anderes", "Völlig unbeteiligter Text");
        await archive.SaveAsync();

        Assert.Equal([document.Id], await archive.FindAsync(typed));
    }

    [Theory]
    [InlineData("RE-2025-004231", "Nr. RE2025004231", true)]
    [InlineData("RE2025004231", "Nr. RE-2025-004231", true)]
    [InlineData("re 2025 004231", "Nr. RE-2025/004231", true)]
    [InlineData("123/456/789", "Az. 123/456/789", true)]
    [InlineData("KD 00123456", "Kunde KD00123456", true)]
    [InlineData("DE89370400440532013000", "IBAN DE89 3704 0044 0532 0130 00", true)]
    [InlineData("DE89 3704 0044 0532 0130 00", "IBAN DE89370400440532013000", true)]
    [InlineData("73066", "73066 Uhingen", true)]
    [InlineData("1.249,95 €", "Summe 1249,95 EUR", true)]
    [InlineData("1249,95", "Summe 1.249,95 €", true)]
    [InlineData("-50,00", "Gutschrift 50,00-", true)]
    [InlineData("24.12.2025", "am 24. Dezember 2025", true)]
    [InlineData("2025-12-24", "am 24.12.2025", true)]
    [InlineData("RE-2025-004231", "Nr. RE-2025-004232", false)]
    [InlineData("00123456", "Kunde 123456", false)]
    [InlineData("123456", "Kunde 00123456", false)]
    [InlineData("1-2345", "Az. 12-345", false)]
    [InlineData("12345678", "Kunde 12345687", false)]
    [InlineData("1.249,95", "Summe 1.249,96", false)]
    [InlineData("Kundennummer 4711", "Kundennummer 4712", false)]
    public async Task Numbers_match_with_any_punctuation_but_never_approximately(string typed, string written, bool found)
    {
        await using var archive = await Archive.CreateAsync();
        var document = archive.Add("Brief", written);
        await archive.SaveAsync();

        Assert.Equal(found ? [document.Id] : [], await archive.FindAsync(typed));
    }

    [Fact]
    public async Task Quotes_exclusions_and_alternatives_work_and_a_name_with_a_hyphen_is_no_exclusion()
    {
        await using var archive = await Archive.CreateAsync();
        var purchase = archive.Add("Heizung", "Kauf der Heizung bei Meier-Schulz", "Strom");
        var service = archive.Add("Heizung", "Wartung der Heizung", "Gas");
        var together = archive.Add("Post", "Deutsche Telekom AG");
        archive.Add("Post", "Telekom und die Deutsche Bahn");
        await archive.SaveAsync();

        Assert.Equal([purchase.Id], await archive.FindAsync("Heizung -Wartung"));
        Assert.Equal([together.Id], await archive.FindAsync("\"Deutsche Telekom\""));
        Assert.Equal([together.Id], await archive.FindAsync("„Deutsche Telekom“"));
        Assert.Equal(new[] { purchase.Id, service.Id }.Order(), (await archive.FindAsync("Strom OR Gas")).Order());
        Assert.Equal(new[] { purchase.Id, service.Id }.Order(), (await archive.FindAsync("Strom oder Gas")).Order());
        Assert.Equal([purchase.Id], await archive.FindAsync("Meier-Schulz"));
        Assert.Empty(await archive.FindAsync("\"Telekom Deutsche\""));
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("\"offen")]
    [InlineData("-")]
    [InlineData("- - -")]
    [InlineData("OR")]
    [InlineData("OR OR oder")]
    [InlineData("a & b | !c <-> d:*")]
    [InlineData("'; DROP TABLE documents; --")]
    [InlineData("\\' OR ''=''")]
    [InlineData("%_%")]
    [InlineData("\uD800 kaputt")]
    [InlineData("😀 ﷽ \u202E abc")]
    [InlineData("-geheim")]
    [InlineData("99999999999999999999999999999,99")]
    [InlineData("31.02.2025")]
    [InlineData("((((((((((")]
    public async Task Unusual_input_is_answered_without_an_error(string typed)
    {
        await using var archive = await Archive.CreateAsync();
        archive.Add("Brief", "Harmloser Text");
        await archive.SaveAsync();

        Assert.True((await archive.SearchAsync(typed)).Total <= 1);
        Assert.Equal(1, await archive.Db.Documents.CountAsync(Ct));
    }

    [Fact]
    public async Task The_longest_query_stays_bounded()
    {
        await using var archive = await Archive.CreateAsync();
        archive.Add("Brief", "a b c d");
        await archive.SaveAsync();

        await archive.SearchAsync(string.Join(' ', Enumerable.Range(0, 128).Select(i => (char)('a' + (i % 26)))));
        await Assert.ThrowsAsync<ArgumentException>(() => archive.SearchAsync(new string('a', 257)));
    }

    [Fact]
    public async Task Ranking_prefers_the_title_and_the_sender_to_a_mention_and_ignores_repetition()
    {
        await using var archive = await Archive.CreateAsync();
        var mention = archive.Add("Kontoauszug", [.. Enumerable.Repeat("Telekom Telekom Telekom Telekom", 30)]);
        mention.DocumentDate = new DateOnly(2026, 1, 1);
        var sender = archive.Add("Rechnung", "Ihr Anschluss");
        sender.Correspondent = new Correspondent { Name = "Telekom" };
        var title = archive.Add("Kündigung Telekom", "Zum Jahresende");
        await archive.SaveAsync();

        Assert.Equal(mention.Id, (await archive.FindAsync("Telekom"))[^1]);
        Assert.Equal(title.Id, (await archive.FindAsync("Kündigung Telekom"))[0]);
    }

    [Fact]
    public async Task Close_matches_follow_direct_ones_and_are_reported_as_such()
    {
        await using var archive = await Archive.CreateAsync();
        var misread = archive.Add("Scan", "Rechnug vom Schreiner");
        var correct = archive.Add("Beleg", "Rechnung vom Maler");
        await archive.SaveAsync();

        var mixed = await archive.SearchAsync("Rechnug");
        Assert.Equal(DocumentSearchPrecision.DirectThenClose, mixed.Precision);
        Assert.Equal([misread.Id, correct.Id], mixed.Hits.Select(h => h.DocumentId));
        Assert.Equal(DocumentSearchPrecision.Direct, (await archive.SearchAsync("Schreiner")).Precision);
        var partly = await archive.SearchAsync("Maler Klavier");
        Assert.Equal(DocumentSearchPrecision.Close, partly.Precision);
        Assert.Equal([correct.Id], partly.Hits.Select(h => h.DocumentId));
        Assert.Empty(await archive.FindAsync("Klavier Helikopter"));
        Assert.Empty(await archive.FindAsync("Maler 4711"));
        Assert.Empty(await archive.FindAsync("Klavier 2031"));
        Assert.Empty(await archive.FindAsync("Maler \"grüner Hund\""));
    }

    [Fact]
    public async Task Other_peoples_words_counts_and_corrections_stay_hidden()
    {
        await using var archive = await Archive.CreateAsync();
        archive.Db.Documents.Add(Archive.New(archive.OtherId, "Diagnose", "Schlafapnoe Befund"));
        var own = archive.Add("Befund", "Zahnarzt mit Schlafsofa");
        await archive.SaveAsync();

        foreach (var typed in new[] { "Schlafapnoe", "Schlafapnö", "Schlafapnoee", "Diagnose" })
        {
            var result = await archive.SearchAsync(typed);
            Assert.Equal(0, result.Total);
            Assert.Empty(result.Hits);
        }
        var befund = await archive.SearchAsync("Befund");
        Assert.Equal(1, befund.Total);
        Assert.Equal([own.Id], befund.Hits.Select(h => h.DocumentId));
    }

    [Fact]
    public async Task Pages_of_results_do_not_overlap_and_the_total_counts_every_visible_match()
    {
        await using var archive = await Archive.CreateAsync();
        for (var index = 0; index < 57; index++)
            archive.Add("Gleicher Titel", "Derselbe Inhalt").DocumentDate = new DateOnly(2025, 1, 1);
        await archive.SaveAsync();

        var seen = new List<Guid>();
        for (var offset = 0; offset < 60; offset += 10)
        {
            var page = await archive.Search.FindAsync(new() { Text = "Inhalt", Offset = offset, Limit = 10 }, archive.Caller, false, Ct);
            Assert.Equal(57, page.Total);
            seen.AddRange(page.Hits.Select(h => h.DocumentId));
        }
        Assert.Equal(57, seen.Distinct().Count());
        Assert.Equal(57, seen.Count);
        Assert.Equal(57, (await archive.Search.FindAsync(new(), archive.Caller, false, Ct)).Total);
    }

    [Fact]
    public async Task A_passage_shows_the_original_text_the_best_page_and_how_many_pages_match()
    {
        await using var archive = await Archive.CreateAsync();
        archive.Add("Police", "Inhaltsverzeichnis", "Die Versicherung gilt.", "Schäden durch\n<b>Leitungswasser</b> trägt die Gebäudeversicherung.");
        await archive.SaveAsync();

        var match = Assert.Single((await archive.SearchAsync("Versicherung Leitungswasser")).Hits).Match!;

        Assert.Equal(3, match.PageNumber);
        Assert.Equal(2, match.MatchingPages);
        Assert.True(match.IsComplete);
        Assert.Equal("Schäden durch <b>Leitungswasser</b> trägt die Gebäudeversicherung.", string.Concat(match.Spans.Select(s => s.Text)));
        Assert.Equal(["Leitungswasser", "versicherung"], match.Spans.Where(s => s.Highlighted).Select(s => s.Text));
    }

    [Fact]
    public async Task Changed_removed_and_rolled_back_text_never_leaves_a_stale_match()
    {
        await using var archive = await Archive.CreateAsync();
        var document = archive.Add("Brief", "Altbau");
        await archive.SaveAsync();
        await archive.Db.Set<DocumentPageText>().ExecuteUpdateAsync(t => t.SetProperty(p => p.Text, "Neubau"), Ct);
        Assert.Empty(await archive.FindAsync("Altbau"));
        Assert.Equal([document.Id], await archive.FindAsync("Neubau"));

        await using (var transaction = await archive.Db.Database.BeginTransactionAsync(Ct))
        {
            await archive.Db.Documents.ExecuteUpdateAsync(d => d.SetProperty(p => p.Title, "Dachgeschoss"), Ct);
            await transaction.RollbackAsync(Ct);
        }
        Assert.Empty(await archive.FindAsync("Dachgeschoss"));

        await archive.Db.Documents.ExecuteUpdateAsync(d => d.SetProperty(p => p.TrashedAt, DateTimeOffset.UtcNow), Ct);
        Assert.Empty(await archive.FindAsync("Neubau"));
        await archive.Db.Documents.ExecuteUpdateAsync(d => d.SetProperty(p => p.TrashedAt, (DateTimeOffset?)null), Ct);
        Assert.Equal([document.Id], await archive.FindAsync("Neubau"));
        await archive.Db.Documents.ExecuteDeleteAsync(Ct);
        Assert.Empty(await archive.FindAsync("Neubau"));
    }

    [Fact]
    public async Task Documents_without_text_metadata_or_date_are_found_by_what_they_have()
    {
        await using var archive = await Archive.CreateAsync();
        var untitled = archive.Add("", "Nur Text");
        var empty = archive.Add("Leere Seite", "", " \n ");
        var pageless = archive.Add("Ohne Seiten");
        await archive.SaveAsync();

        Assert.Equal([untitled.Id], await archive.FindAsync("Text"));
        Assert.Equal([empty.Id], await archive.FindAsync("leere"));
        Assert.Equal([pageless.Id], await archive.FindAsync("ohne"));
    }

    [Fact]
    [Extended("files a very large synthetic text; the Essential search tests cover ordinary documents")]
    public async Task A_huge_text_is_filed_and_searchable_to_its_last_word()
    {
        await using var archive = await Archive.CreateAsync();
        // Far more than the megabyte that one search vector can hold with positions.
        var words = Enumerable.Range(0, 400_000).Select(i => i % 5 == 0 ? $"wort{Letters(i / 5 % 40_000)}" : "Bedingung");
        var document = archive.Add("Band", string.Join(' ', words) + " Schlusswort AZ-99/1234");
        await archive.SaveAsync();

        Assert.Equal([document.Id], await archive.FindAsync("Schlusswort"));
        Assert.Equal([document.Id], await archive.FindAsync("AZ991234"));
        Assert.Equal([document.Id], await archive.FindAsync($"wort{Letters(39_999)}"));
        Assert.Contains("Schlusswort", string.Concat(Assert.Single((await archive.SearchAsync("Schlusswort")).Hits).Match!.Spans.Select(s => s.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task People_filing_the_same_new_words_do_not_wait_for_each_other()
    {
        await using var archive = await Archive.CreateAsync();
        await using var first = archive.Database.CreateDbContext();
        await using var second = archive.Database.CreateDbContext();
        await using var one = await first.Database.BeginTransactionAsync(Ct);
        await using var two = await second.Database.BeginTransactionAsync(Ct);
        second.Database.SetCommandTimeout(5);
        async Task FileAsync(KennyDb db, string text)
        {
            db.Documents.Add(Archive.New(archive.Caller.Id, "Brief", text));
            await db.SaveChangesAsync(Ct);
        }

        // Opposite order: with locks on words, these two would block each other.
        await FileAsync(first, "Birnbaum");
        await FileAsync(second, "Apfelbaum");
        await FileAsync(second, "Birnbaum");
        await FileAsync(first, "Apfelbaum");
        await one.CommitAsync(Ct);
        await two.CommitAsync(Ct);

        Assert.Equal(2, (await archive.FindAsync("Birnbaum")).Count);
        Assert.Equal(4, (await archive.FindAsync("Baum")).Count);
    }

    [Fact]
    public async Task Lost_search_data_is_rebuilt_from_the_documents_as_often_as_needed()
    {
        await using var archive = await Archive.CreateAsync();
        var caller = await SearchEvaluation.FileAsync(archive.Db, Ct);
        var queries = new[] { "Versichrung", "Heizkosten 2023", "RE2025004231", "Schornsteinfger 2024" };
        async Task<List<string>> AnswersAsync()
        {
            var answers = new List<string>();
            foreach (var query in queries)
                answers.AddRange((await archive.Search.SearchAsync(new() { Text = query }, caller, false, Ct)).Select(h => $"{query}: {h.DocumentId}"));
            return answers;
        }
        async Task<string> DocumentsAsync() => await archive.Db.Database.SqlQuery<string>($"""
            SELECT md5(string_agg(d::text, '' ORDER BY d.id)) || (SELECT md5(string_agg(t::text, '' ORDER BY t.page_id)) FROM document_page_texts AS t) AS "Value"
            FROM documents AS d
            """).SingleAsync(Ct);
        var (before, documents) = (await AnswersAsync(), await DocumentsAsync());
        var words = await archive.Db.Set<SearchWord>().Select(w => w.Word).Distinct().CountAsync(Ct);
        await archive.Db.Database.ExecuteSqlRawAsync("TRUNCATE search_words; DROP INDEX ix_document_page_texts_search;", Ct);
        Assert.NotEqual(before, await AnswersAsync());

        for (var round = 0; round < 2; round++)
        {
            Assert.Equal((HouseholdCorpus.Documents.Count, words), await DocumentSearchIndex.RebuildAsync(archive.Db, Ct));
            Assert.Equal(before, await AnswersAsync());
            Assert.Equal(documents, await DocumentsAsync());
            Assert.Equal(words, await archive.Db.Set<SearchWord>().CountAsync(Ct));
        }
        Assert.Equal(1, await archive.Db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_document_page_texts_search'").SingleAsync(Ct));

        using var interrupted = new CancellationTokenSource(TimeSpan.FromMilliseconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await using var other = archive.Database.CreateDbContext();
            while (true)
                await DocumentSearchIndex.RebuildAsync(other, interrupted.Token);
        });
        Assert.Equal(before, await AnswersAsync());
    }

    [Fact]
    [Extended("migration rollback rehearsal; the database suite covers the current schema in Essential")]
    public async Task The_migration_can_be_undone_and_applied_again_without_changing_a_document()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        var caller = await SearchEvaluation.FileAsync(db, Ct);
        async Task<List<string>> DocumentsAsync() => await db.Database.SqlQuery<string>($"""
            SELECT concat_ws('|', d.id, d.title, d.summary, d.document_date, d.correspondent_id, d.type_id, p.number, t.engine, t.text) AS "Value"
            FROM documents AS d JOIN document_pages AS p ON p.document_id = d.id JOIN document_page_texts AS t ON t.page_id = p.id
            """).OrderBy(row => row).ToListAsync(Ct);
        var before = await DocumentsAsync();
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync("20261226111153_GeneralizeOcrEngineKeys", Ct);
        Assert.Equal(before, await DocumentsAsync());
        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal(before, await DocumentsAsync());
        Assert.NotEmpty(await new DocumentSearch(database).SearchAsync(new() { Text = "Versichrung" }, caller, false, Ct));
    }

    [Fact]
    public async Task A_cancelled_search_stops()
    {
        await using var archive = await Archive.CreateAsync();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            archive.Search.FindAsync(new() { Text = "Rechnung" }, archive.Caller, false, cancelled.Token));
    }

    [Fact]
    public async Task Kenny_and_PostgreSQL_fold_and_divide_text_alike()
    {
        using var database = PostgresFixture.Instance.CreateDatabase();
        await using var db = database.CreateDbContext();
        string[] samples =
        [
            "Müller-Lüdenscheidt GmbH & Co. KG", "Verschwiegen-\nheit, Haus-\nund Garten, Kfz-\r\n  versicherung, Müller-\nSchulz", "STRAẞE Straße ß",
            "Crème brûlée, Łódź, Ærø, smørrebrød, Dvořák, İzmir", "RE-2025-004231 A1B2C3 WVWZZZCDZLW114477", "1.249,95 € 24.12.2025 E:15",
            "ﬁnden ﬂiegen Ｆｕｌｌ １２３", "weich\u00ADes Tren\u200Bnen", "u\u0308ber a\u030A", "eine\tZeile\nnoch   eine", "😀 Привет Ελλάδα", "",
            .. HouseholdCorpus.Documents.SelectMany(d => d.Pages),
        ];
        foreach (var sample in samples)
        {
            var folded = await db.Database.SqlQuery<string>($"SELECT kenny_search_fold({sample}) AS \"Value\"").SingleAsync(Ct);
            Assert.Equal(folded, SearchText.Fold(sample));
            var words = await db.Database.SqlQuery<string>($"SELECT lexeme AS \"Value\" FROM unnest(kenny_search_vector({sample})) WHERE lexeme !~ '^='").ToListAsync(Ct);
            Assert.Equal(words.Order(StringComparer.Ordinal), SearchText.Tokens(sample).Select(t => t.Word).Distinct().Order(StringComparer.Ordinal));
        }
    }

    static string Letters(int number)
    {
        var letters = "";
        for (var rest = number; letters.Length < 4; rest /= 26)
            letters += (char)('a' + (rest % 26));
        return letters;
    }

    /// <summary>An archive of its own for one test, with one signed-in person and another one.</summary>
    sealed class Archive : IAsyncDisposable
    {
        Archive(TestDatabase database)
        {
            Database = database;
            Db = database.CreateDbContext();
            Search = new DocumentSearch(database);
        }

        public TestDatabase Database { get; }
        public KennyDb Db { get; }
        public DocumentSearch Search { get; }
        public SignedInUser Caller { get; private set; } = null!; // Set by CreateAsync.
        public int OtherId { get; private set; }

        public static async Task<Archive> CreateAsync()
        {
            var archive = new Archive(PostgresFixture.Instance.CreateDatabase());
            var me = new Account { Username = "me", NormalizedUsername = "ME", DisplayName = "me", SecurityStamp = "me" };
            var other = new Account { Username = "guest", NormalizedUsername = "GUEST", DisplayName = "guest", SecurityStamp = "guest" };
            archive.Db.Accounts.AddRange(me, other);
            await archive.Db.SaveChangesAsync(Ct);
            archive.Caller = new(me.Id, "me", "me", false, "me");
            archive.OtherId = other.Id;
            return archive;
        }

        public static Document New(int owner, string title, params string[] pages)
        {
            var document = new Document { OwnerId = owner, Source = "synthetic", SourceItemId = Guid.NewGuid().ToString("N"), Title = title };
            for (var index = 0; index < pages.Length; index++)
            {
                var page = new DocumentPage { Number = index + 1, SourceNumber = index + 1 };
                page.Texts.Add(new() { Engine = PageTextEngine.Embedded, Text = pages[index] });
                document.Pages.Add(page);
            }
            return document;
        }

        public Document Add(string title, params string[] pages)
        {
            var document = New(Caller.Id, title, pages);
            Db.Documents.Add(document);
            return document;
        }

        public Task<int> SaveAsync() => Db.SaveChangesAsync(Ct);

        public Task<DocumentSearchResult> SearchAsync(string text) => Search.FindAsync(new() { Text = text, Limit = 100 }, Caller, false, Ct);

        public async Task<IReadOnlyList<Guid>> FindAsync(string text) => [.. (await SearchAsync(text)).Hits.Select(h => h.DocumentId)];

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            Database.Dispose();
        }
    }
}
