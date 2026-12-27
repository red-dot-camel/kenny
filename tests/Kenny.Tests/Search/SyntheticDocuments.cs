using System.Globalization;
using System.Text;
using Kenny.Core.Documents;

namespace Kenny.Tests.Search;

/// <summary>
/// Makes filler documents for the benchmark: a skewed German vocabulary with tens of thousands of compounds, boilerplate,
/// numbers, and mostly short documents with a few long ones. The names do not occur in <see cref="HouseholdCorpus"/>.
/// </summary>
internal static class SyntheticDocuments
{
    static readonly string[] s_stems =
    [
        "Auftrag", "Lager", "Holz", "Papier", "Metall", "Garten", "Wald", "Markt", "Preis", "Liefer", "Werk", "Kunden", "Bestell", "Termin", "Projekt", "Material",
        "Farb", "Glas", "Stein", "Beton", "Kabel", "Motor", "Pumpen", "Ventil", "Filter", "Rohr", "Dach", "Wand", "Boden", "Decken", "Tür", "Fenster", "Möbel",
        "Küchen", "Bad", "Licht", "Lampen", "Schalter", "Sicherungs", "Zähler", "Mess", "Prüf", "Kontroll", "Qualitäts", "Umwelt", "Energie", "Wärme", "Kälte",
        "Luft", "Wasser", "Abfall", "Reinigungs", "Pflege", "Reparatur", "Wartungs", "Montage", "Transport", "Fracht", "Zoll", "Steuer", "Finanz", "Kredit",
        "Zins", "Konto", "Zahlungs", "Rechnungs", "Mahn", "Vertrags", "Miet", "Kauf", "Versicherungs", "Schadens", "Haftungs", "Gesundheits", "Kranken", "Arzt",
        "Apotheken", "Rezept", "Schul", "Kurs", "Lehr", "Buch", "Zeitungs", "Reise", "Hotel", "Flug", "Bahn", "Auto", "Fahrrad", "Werkstatt", "Reifen", "Öl",
        "Benzin", "Tier", "Futter", "Familien", "Kinder", "Alters", "Renten", "Verwaltungs", "Bau", "Grundstücks", "Straßen", "Brücken",
    ];

    static readonly string[] s_heads =
    [
        "abteilung", "anlage", "arbeit", "aufstellung", "bedarf", "bericht", "bescheid", "betrag", "dienst", "erklärung", "formular", "gebühr", "gerät", "gesellschaft",
        "gesetz", "gruppe", "karte", "kosten", "leistung", "liste", "mappe", "menge", "nachweis", "nummer", "ordnung", "plan", "protokoll", "prüfung", "recht",
        "satz", "schein", "system", "stelle", "summe", "tarif", "teil", "übersicht", "vereinbarung", "vermerk", "verordnung", "verzeichnis", "vorgang", "wert", "zeit", "zentrum", "zuschlag",
    ];

    static readonly string[] s_common =
    [
        "der", "die", "und", "in", "den", "von", "zu", "das", "mit", "sich", "des", "auf", "für", "ist", "im", "dem", "nicht", "ein", "eine", "als", "auch", "es", "an", "werden", "aus",
        "er", "hat", "dass", "sie", "nach", "wird", "bei", "einer", "um", "am", "sind", "noch", "wie", "einem", "über", "so", "zum", "haben", "nur", "oder", "aber", "vor", "zur", "bis",
        "Rechnung", "Betrag", "Datum", "Seite", "Kunde", "Vertrag", "Zahlung", "Versicherung", "Konto", "Bestellung", "Lieferung", "Leistung", "Preis", "Summe", "Euro", "Bitte", "Service",
    ];

    static readonly string[] s_places = ["Nordhausen", "Emden", "Passau", "Cottbus", "Trier", "Husum", "Görlitz", "Suhl", "Kleve", "Lindau"];
    static readonly string[] s_types = ["Lieferschein", "Mitteilung", "Protokoll", "Rundschreiben", "Aufstellung", "Quittung"];

    const string Boilerplate = "Die Ware bleibt bis zur vollständigen Bezahlung unser Eigentum. Gerichtsstand ist der Sitz der Gesellschaft. "
        + "Bitte geben Sie bei Zahlungen die Rechnungsnummer und die Kundennummer an. Dieses Schreiben wurde maschinell erstellt und ist ohne Unterschrift gültig.";

    public static string Company(Random random) =>
        $"{Pick(random, s_stems).TrimEnd('s')}{Pick(random, s_heads)} {Pick(random, s_places)} {Pick(random, ["GmbH", "AG", "KG", "e. V."])}";

    public static Document Create(Random random, int owner, string key)
    {
        var date = new DateOnly(2008, 1, 1).AddDays(random.Next(365 * 18));
        var type = Pick(random, s_types);
        var document = new Document
        {
            OwnerId = owner,
            Source = "bench",
            SourceItemId = key,
            Title = $"{type} {Compound(random)} {date.Year.ToString(CultureInfo.InvariantCulture)}",
            Summary = Words(random, 14),
            DocumentDate = random.Next(20) == 0 ? null : date,
        };
        var pages = random.Next(100) switch { < 60 => 1, < 85 => random.Next(2, 4), < 97 => random.Next(4, 11), _ => random.Next(20, 60) };
        for (var number = 1; number <= pages; number++)
        {
            var page = new DocumentPage { Number = number, SourceNumber = number };
            page.Texts.Add(new() { Engine = PageTextEngine.Tesseract, Text = Page(random, date, number, pages) });
            document.Pages.Add(page);
        }
        return document;
    }

    static string Page(Random random, DateOnly date, int number, int pages)
    {
        var text = new StringBuilder();
        text.Append(Company(random)).Append("\nBeleg ").Append(Pick(random, ["LS", "AB", "RG"])).Append('-').Append(date.Year).Append('-').Append(random.Next(100_000, 999_999))
            .Append("  Kundennummer ").Append(random.Next(10_000_000, 99_999_999)).Append("  Datum ").Append(date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))
            .Append("  Seite ").Append(number).Append(" von ").Append(pages).Append('\n');
        var lines = random.Next(12, 34);
        for (var line = 0; line < lines; line++)
            text.Append(Words(random, random.Next(6, 13))).Append(random.Next(4) == 0 ? $" {random.Next(1, 3000)},{random.Next(100):00} €" : "").Append('\n');
        return text.Append(Boilerplate).ToString();
    }

    static string Words(Random random, int count)
    {
        var words = new string[count];
        for (var index = 0; index < count; index++)
            words[index] = random.Next(100) switch
            {
                < 58 => s_common[(int)(s_common.Length * Math.Pow(random.NextDouble(), 1.6))],
                < 97 => Compound(random),
                // Reading errors make words that occur once.
                _ => Compound(random).Insert(3, ((char)('a' + random.Next(26))).ToString()),
            };
        return string.Join(' ', words);
    }

    // Few compounds are frequent and most are rare, as in real letters.
    static string Compound(Random random) =>
        s_stems[(int)(s_stems.Length * Math.Pow(random.NextDouble(), 2))] + (random.Next(12) == 0 ? Pick(random, s_stems).ToLowerInvariant() : "")
            + s_heads[(int)(s_heads.Length * Math.Pow(random.NextDouble(), 1.5))] + (random.Next(5) == 0 ? "en" : "");

    static string Pick(Random random, string[] values) => values[random.Next(values.Length)];
}
