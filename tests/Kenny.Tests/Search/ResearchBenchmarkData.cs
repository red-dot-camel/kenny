using System.Globalization;
using ImageMagick;
using ImageMagick.Drawing;
using Kenny.Core.Archive;
using Kenny.Core.Data;
using Kenny.Core.Documents;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kenny.Tests.Search;

/// <summary>
/// Fills a disposable database and archive folder for the browser benchmark of the Research page
/// (docs/testing/verification.md, "Research page benchmark"): the household corpus and synthetic filler documents with
/// types, tags, page previews, an archive PDF and an original. Explicit only; never point it at an archive.
/// </summary>
public sealed class ResearchBenchmarkData
{
    const int Seed = 20261228;

    static readonly string? s_server = Environment.GetEnvironmentVariable("KENNY_BENCH_SERVER");
    static readonly string s_database = Environment.GetEnvironmentVariable("KENNY_BENCH_DATABASE") ?? "kenny_research_bench";
    static readonly string? s_archive = Environment.GetEnvironmentVariable("KENNY_BENCH_ARCHIVE");

    static readonly string[] s_types =
        ["Rechnung", "Vertrag", "Bescheid", "Kontoauszug", "Versicherungsschein", "Mitteilung", "Lieferschein", "Quittung", "Abrechnung", "Kündigung", "Angebot", "Mahnung"];

    static readonly string[] s_tags =
        ["Haus", "Auto", "Steuer", "Gesundheit", "Kinder", "Versicherung", "Bank", "Energie", "Telefon", "Garten", "Urlaub", "Arbeit", "Schule", "Garantie",
            "Wichtig", "Erledigt", "Miete", "Rente", "Spenden", "Handwerker", "Haustiere", "Internet", "Fahrrad", "Möbel"];

    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Fill()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(s_server) || string.IsNullOrEmpty(s_archive),
            "KENNY_BENCH_SERVER and KENNY_BENCH_ARCHIVE are not set.");
        var count = int.Parse(Environment.GetEnvironmentVariable("KENNY_BENCH_DOCUMENTS") ?? "2000", CultureInfo.InvariantCulture);
        var previews = int.Parse(Environment.GetEnvironmentVariable("KENNY_BENCH_PREVIEWS") ?? "400", CultureInfo.InvariantCulture);
        var options = new DbContextOptionsBuilder<KennyDb>();
        KennyDb.Configure(options, new NpgsqlConnectionStringBuilder(s_server) { Database = s_database, CommandTimeout = 3600 }.ConnectionString);
        KennyDb Open() => new(options.Options);

        await using (var db = Open())
        {
            Assert.False(await db.Database.CanConnectAsync(Ct), "The benchmark database already exists.");
            await db.Database.MigrateAsync(Ct);
            await SearchEvaluation.FileAsync(db, Ct);
        }

        var blobs = new ArchiveBlobStore(s_archive!);
        var random = new Random(Seed);
        var pool = new List<string>();
        var seeds = Enumerable.Range(0, previews).Select(_ => random.Next()).ToArray();
        var images = new byte[previews][];
        Parallel.For(0, previews, index => images[index] = Preview(new Random(seeds[index]), index));
        foreach (var image in images)
            pool.Add(await blobs.StoreDerivativeAsync(new MemoryStream(image), Ct));
        var pdf = await blobs.StoreDerivativeAsync(new MemoryStream(MinimalPdf()), Ct);
        var original = await blobs.StoreOriginalAsync(new MemoryStream(MinimalPdf()), Ct);

        int owner;
        int[] correspondents, types, tags;
        await using (var db = Open())
        {
            owner = await db.Accounts.Where(a => a.Username == "anna").Select(a => a.Id).SingleAsync(Ct);
            var names = Enumerable.Range(0, 300).Select(_ => SyntheticDocuments.Company(random)).Distinct().ToArray();
            var known = await db.Set<Correspondent>().Select(c => c.Name).ToListAsync(Ct);
            db.AddRange(names.Except(known).Select(name => new Correspondent { Name = name }));
            var knownTypes = await db.Set<DocumentType>().Select(t => t.Name).ToListAsync(Ct);
            db.AddRange(s_types.Except(knownTypes).Select(name => new DocumentType { Name = name }));
            var knownTags = await db.Set<DocumentTag>().Select(t => t.Name).ToListAsync(Ct);
            db.AddRange(s_tags.Except(knownTags).Select(name => new DocumentTag { Name = name }));
            await db.SaveChangesAsync(Ct);
            correspondents = await db.Set<Correspondent>().Select(c => c.Id).ToArrayAsync(Ct);
            types = await db.Set<DocumentType>().Select(t => t.Id).ToArrayAsync(Ct);
            tags = await db.Set<DocumentTag>().Select(t => t.Id).ToArrayAsync(Ct);
        }

        // The household corpus gets previews too, so that the documents people look for have thumbnails.
        var pages = new List<DocumentAssetPage>();
        await using (var db = Open())
        {
            var corpus = await db.Documents.Include(d => d.Pages).ToListAsync(Ct);
            foreach (var document in corpus)
            {
                document.HouseholdVisible = true;
                pages.AddRange(AddAssets(document, random, pool, pdf, original, withPreviews: random.Next(10) > 0));
                // Their keys are set, so EF Core would otherwise update assets that do not exist yet.
                db.AddRange(document.Assets);
            }
            await db.SaveChangesAsync(Ct);
            db.AddRange(pages);
            await db.SaveChangesAsync(Ct);
        }

        for (var done = 0; done < count;)
        {
            await using var db = Open();
            pages.Clear();
            var batchTags = await db.Set<DocumentTag>().Where(t => tags.Contains(t.Id)).ToDictionaryAsync(t => t.Id, Ct);
            for (var batch = 0; batch < 100 && done < count; batch++, done++)
            {
                var document = SyntheticDocuments.Create(random, owner, $"research-bench-{done}");
                document.HouseholdVisible = true;
                document.CorrespondentId = random.Next(10) == 0 ? null : correspondents[random.Next(correspondents.Length)];
                document.TypeId = random.Next(8) == 0 ? null : types[random.Next(types.Length)];
                foreach (var tag in Enumerable.Range(0, random.Next(5)).Select(_ => tags[random.Next(tags.Length)]).Distinct())
                    document.Tags.Add(batchTags[tag]);
                if (random.Next(30) == 0)
                    document.Title = (document.Title + " – " + string.Join(' ', Enumerable.Range(0, 6).Select(_ => SyntheticDocuments.Company(random))))[..128];
                if (random.Next(20) == 0)
                    document.Summary = string.Join(' ', Enumerable.Repeat(document.Summary, 8));
                pages.AddRange(AddAssets(document, random, pool, pdf, original, withPreviews: random.Next(7) > 0));
                db.Documents.Add(document);
            }
            await db.SaveChangesAsync(Ct);
            db.AddRange(pages);
            await db.SaveChangesAsync(Ct);
        }
        await using (var db = Open())
            await db.Database.ExecuteSqlRawAsync("VACUUM ANALYZE", Ct);
    }

    // EF Core would insert the asset pages before their assets, so they are saved afterwards.
    static List<DocumentAssetPage> AddAssets(Document document, Random random, List<string> pool, string pdf, string original, bool withPreviews)
    {
        var assetPages = new List<DocumentAssetPage>();
        var pages = document.Pages.OrderBy(p => p.Number).ToArray();
        var source = new DocumentAsset { DocumentId = document.Id, Kind = DocumentAssetKind.Original, Sha256 = original, MediaType = "application/pdf" };
        var archive = new DocumentAsset { DocumentId = document.Id, Kind = DocumentAssetKind.ArchivePdf, Sha256 = pdf, MediaType = "application/pdf" };
        foreach (var page in pages)
        {
            assetPages.Add(new() { DocumentId = document.Id, AssetId = source.Id, PageId = page.Id, Number = page.Number });
            assetPages.Add(new() { DocumentId = document.Id, AssetId = archive.Id, PageId = page.Id, Number = page.Number });
        }
        document.Assets.Add(source);
        document.Assets.Add(archive);
        if (!withPreviews)
            return assetPages;
        var first = random.Next(pool.Count);
        foreach (var page in pages)
        {
            var preview = new DocumentAsset
            {
                DocumentId = document.Id,
                Kind = DocumentAssetKind.Preview,
                Sha256 = pool[(first + page.Number - 1) % pool.Count],
                MediaType = "image/jpeg",
            };
            assetPages.Add(new() { DocumentId = document.Id, AssetId = preview.Id, PageId = page.Id, Number = 1 });
            document.Assets.Add(preview);
        }
        return assetPages;
    }

    // A scanned A4 page at 150 dpi with a letterhead, address block and text lines, so that the JPEG size and decoding cost
    // resemble a real preview.
    static byte[] Preview(Random random, int index)
    {
        using var image = new MagickImage(new MagickColor(250, 249, 245), 1240, 1754);
        var drawables = new Drawables().FillColor(new MagickColor(40, 50, 60)).Rectangle(90, 90, 90 + random.Next(200, 420), 150);
        for (var line = 0; line < random.Next(18, 40); line++)
        {
            var y = 340 + (line * 34);
            drawables.FillColor(new MagickColor(60, 60, 60)).Rectangle(110, y, 110 + random.Next(400, 1000), y + 12);
        }
        drawables.Draw(image);
        image.AddNoise(NoiseType.Gaussian, 0.4);
        image.Quality = 80;
        image.Comment = index.ToString(CultureInfo.InvariantCulture);
        return image.ToByteArray(MagickFormat.Jpeg);
    }

    static byte[] MinimalPdf() => "%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj 2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj 3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n"u8.ToArray();
}
