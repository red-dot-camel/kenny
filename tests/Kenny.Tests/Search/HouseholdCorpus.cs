using System.Globalization;

namespace Kenny.Tests.Search;

/// <summary>
/// A synthetic household archive of about 200 German and English documents: yearly and monthly series that differ only
/// by date, bank statements that mention everybody, long policies and manuals, OCR errors and incomplete metadata.
/// All people, numbers and letters are invented.
/// </summary>
internal static class HouseholdCorpus
{
    static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    static readonly string[] s_months =
        ["Januar", "Februar", "März", "April", "Mai", "Juni", "Juli", "August", "September", "Oktober", "November", "Dezember"];

    const string Footer = "Bitte überweisen Sie den Rechnungsbetrag innerhalb von 14 Tagen ohne Abzug. "
        + "Für Rückfragen steht Ihnen unser Kundenservice gerne zur Verfügung. Es gelten unsere Allgemeinen Geschäftsbedingungen.";

    const string Household = "Familie Sommer\nLindenweg 12\n73066 Uhingen\n\n";

    public static IReadOnlyList<HouseholdDocument> Documents { get; } = [.. Create()];

    static IEnumerable<HouseholdDocument> Create()
    {
        foreach (var document in Communication().Concat(Energy()).Concat(Insurance()).Concat(BankAndTax())
            .Concat(Home()).Concat(Purchases()).Concat(Vehicles()).Concat(Health()).Concat(Authorities())
            .Concat(English()).Concat(Unavailable()))
            yield return document;
    }

    static IEnumerable<HouseholdDocument> Communication()
    {
        foreach (var year in new[] { 2024, 2025 })
            for (var month = 1; month <= 12; month++)
            {
                var amount = 49.95m + (month % 3);
                yield return new($"telekom-{year}-{month:00}", $"Rechnung {s_months[month - 1]} {year}", "Deutsche Telekom",
                    "Rechnung", new(year, month, 9), ["Internet"], $"Monatliche Rechnung für den Festnetz- und Internetanschluss, {s_months[month - 1]} {year}.",
                    [$"Telekom Deutschland GmbH\n{Household}Ihre Rechnung für {s_months[month - 1]} {year}\nRechnungsnummer: 74 {year} {month:00}33 8812\n"
                        + $"Kundennummer: 4711009832\nMagentaZuhause XL Internet und Telefon\nZu zahlender Betrag {Euro(amount)}\n{Footer}"],
                    Amount: ("Betrag", amount));
            }
        for (var month = 1; month <= 12; month++)
            yield return new($"vodafone-2024-{month:00}", $"Mobilfunkrechnung {month:00}/2024", "Vodafone GmbH", "Rechnung",
                new(2024, month, 21), ["Mobilfunk"], $"Rechnung für zwei Handyverträge, {s_months[month - 1]} 2024.",
                [$"Vodafone GmbH\n{Household}Mobilfunk-Rechnung vom 21.{month:00}.2024\nKundennummer 118833{month:00}7\nGigaMobil M, zwei SIM-Karten\n"
                    + $"Rechnungsbetrag {Euro(39.98m)}\n{Footer}"], Amount: ("Betrag", 39.98m));
        yield return new("vodafone-vertrag", "Vertragsbestätigung Mobilfunk", "Vodafone GmbH", "Vertrag", new(2023, 11, 2),
            ["Mobilfunk"], "Bestätigung der Vertragsverlängerung um 24 Monate.",
            [$"Vodafone GmbH\n{Household}Vielen Dank für Ihre Vertragsverlängerung.\nVertragsnummer 12345678\nMindestlaufzeit bis 01.11.2025."],
            [("Vertragsnummer", "12345678")]);
        yield return new("telekom-kuendigung", "Kündigungsbestätigung DSL", "Deutsche Telekom", "Schreiben", new(2019, 6, 3),
            ["Internet"], "Bestätigung der Kündigung des alten DSL-Anschlusses.",
            [$"Telekom Deutschland GmbH\n{Household}hiermit bestätigen wir die Kündigung Ihres Anschlusses zum 30.06.2019."]);
    }

    static IEnumerable<HouseholdDocument> Energy()
    {
        for (var year = 2019; year <= 2025; year++)
        {
            var owed = year is 2021 or 2024;
            yield return new($"strom-{year}", $"Stromrechnung {year}", "Stadtwerke Uhingen", "Rechnung", new(year, 12, 18),
                ["Strom", "Haus"], owed ? $"Jahresabrechnung Strom {year} mit einer Nachzahlung." : $"Jahresabrechnung Strom {year} mit einem Guthaben.",
                [$"Stadtwerke Uhingen\n{Household}Jahresabrechnung Strom {year}\nZählernummer 1ESY116{year}77\nVerbrauch {3100 + (year % 7 * 90)} kWh\n"
                    + (owed ? "Ihre Nachzahlung beträgt 214,37 €." : "Ihr Guthaben beträgt 88,12 €.") + "\n" + Footer,
                 $"Erläuterungen zur Abrechnung\nArbeitspreis und Grundpreis im Abrechnungszeitraum {year}. Stromkennzeichnung gemäß Energiewirtschaftsgesetz."]);
            yield return new($"gas-{year}", $"Gasabrechnung {year}", "Stadtwerke Uhingen", "Rechnung", new(year, 12, 20),
                ["Gas", "Haus"], $"Jahresabrechnung Erdgas {year}.",
                [$"Stadtwerke Uhingen\n{Household}Jahresabrechnung Erdgas {year}\nZählernummer 7GMT000{year}41\nVerbrauch in kWh, Brennwert und Zustandszahl\n{Footer}"]);
        }
        for (var year = 2022; year <= 2025; year++)
            yield return new($"wasser-{year}", $"Wasser- und Abwassergebühren {year}", "Stadt Uhingen", "Bescheid", new(year, 2, 11),
                ["Wasser", "Haus"], $"Gebührenbescheid für Frischwasser und Schmutzwasser {year}.",
                [$"Stadt Uhingen, Eigenbetrieb Wasserversorgung\n{Household}Bescheid über Wasser- und Abwassergebühren {year}\nKassenzeichen 5.0815.{year}.3"]);
        yield return new("pv-rechnung", "Rechnung Photovoltaikanlage 9,8 kWp", "Solar Schwab GmbH", "Rechnung", new(2022, 5, 17),
            ["Photovoltaik", "Haus"], "Lieferung und Montage der Solarmodule mit Wechselrichter und Speicher.",
            [$"Solar Schwab GmbH\n{Household}Rechnung RE-2022-000871\nPhotovoltaikanlage 9,8 kWp, 24 Module, Wechselrichter Fronius Symo\nGesamtbetrag 18.450,00 €\n{Footer}"],
            [("Rechnungsnummer", "RE-2022-000871")], ("Betrag", 18450m));
        yield return new("pv-einspeisung", "Einspeisevertrag Netze BW", "Netze BW GmbH", "Vertrag", new(2022, 6, 30),
            ["Photovoltaik"], "Vertrag über die Einspeisung von Strom aus erneuerbaren Energien.",
            [$"Netze BW GmbH\n{Household}Einspeisevertrag für Ihre Erzeugungsanlage\nEEG-Anlagenschlüssel E3112301000000000001234567800001"]);
        yield return new("wechselrichter-garantie", "Garantiezertifikat Wechselrichter", "Fronius", "Garantie", new(2022, 6, 2),
            ["Photovoltaik", "Garantie"], "Garantieverlängerung auf zehn Jahre.",
            ["Fronius International\nGarantiezertifikat Fronius Symo 8.2-3-M\nSeriennummer 32110487\nGarantie bis 02.06.2032"]);
    }

    static IEnumerable<HouseholdDocument> Insurance()
    {
        yield return new("gebaeude-police", "Wohngebäudeversicherung – Versicherungsschein", "Allianz Versicherungs-AG", "Vertrag",
            new(2020, 3, 14), ["Versicherung", "Haus"], "Police für das Wohnhaus Lindenweg 12 mit Vertragsbedingungen.",
            [.. Policy("Allianz Versicherungs-AG", "Wohngebäudeversicherung", "AS-9912-448-207",
                "Schäden durch Leitungswasser einschließlich Frost an Rohren sind mitversichert.",
                "Elementarschäden durch Überschwemmung und Rückstau sind bis zur Versicherungssumme gedeckt.")],
            [("Versicherungsnummer", "AS-9912-448-207")]);
        for (var year = 2021; year <= 2025; year++)
        {
            yield return new($"gebaeude-beitrag-{year}", $"Beitragsrechnung Wohngebäude {year}", "Allianz Versicherungs-AG", "Rechnung",
                new(year, 3, 14), ["Versicherung", "Haus"], $"Jahresbeitrag der Gebäudeversicherung {year}.",
                [$"Allianz Versicherungs-AG\n{Household}Beitragsrechnung {year} zur Wohngebäudeversicherung\nVersicherungsnummer AS-9912-448-207\n{Footer}"]);
            yield return new($"kfz-beitrag-{year}", $"Kfz-Versicherung {year}", "HUK-COBURG", "Rechnung", new(year, 11, 20),
                ["Versicherung", "Auto"], $"Beitragsrechnung für den VW Golf, Haftpflicht und Teilkasko, {year}.",
                [$"HUK-COBURG\n{Household}Beitragsrechnung Kfz-Versicherung {year}\nAmtliches Kennzeichen GP-AS 412\nSchadenfreiheitsklasse SF {year - 2010}\n{Footer}"]);
            yield return new($"kv-{year}", $"Beitragsbescheinigung Krankenversicherung {year}", "Techniker Krankenkasse", "Bescheinigung",
                new(year + 1, 1, 24), ["Krankenversicherung", "Steuer"], $"Bescheinigung der Beiträge {year} für das Finanzamt.",
                [$"Techniker Krankenkasse\nBescheinigung über Beiträge zur Kranken- und Pflegeversicherung für das Kalenderjahr {year}\nVersichertennummer A123456780"]);
        }
        yield return new("hausrat-police", "Hausratversicherung Versicherungsschein", "Württembergische", "Vertrag", new(2020, 4, 1),
            ["Versicherung"], "Hausrat mit Fahrraddiebstahl.",
            [.. Policy("Württembergische Versicherung AG", "Hausratversicherung", "44/8812/003",
                "Fahrraddiebstahl ist bis 3.000 € mitversichert.", "Glasbruch ist nicht versichert.")]);
        yield return new("hund-police", "Tierkrankenversicherung für Bello", "Agila Haustierversicherung", "Vertrag", new(2021, 9, 6),
            ["Hund", "Versicherung"], "Hundeversicherung mit Operationskostenschutz.",
            ["Agila Haustierversicherung AG\nVersicherungsschein Hundekrankenversicherung\nTiername Bello, Mischling, geboren 2020\nVertragsnummer AG-77120-H"]);
        yield return new("haftpflicht-schaden", "Schadenmeldung Privathaftpflicht", "Württembergische", "Schreiben", new(2023, 2, 8),
            ["Versicherung"], "Meldung eines Glasschadens beim Nachbarn.",
            ["Schadenmeldung zur Privat-Haftpflichtversicherung\nSchadennummer 23-118-20457\nUnser Sohn hat mit dem Fußball die Terrassentür der Nachbarn beschädigt."]);
        yield return new("leben-stand", "Standmitteilung Lebensversicherung", "Allianz Lebensversicherungs-AG", "Schreiben", new(2024, 10, 1),
            ["Versicherung", "Altersvorsorge"], "Wertentwicklung und garantierte Ablaufleistung.",
            ["Allianz Lebensversicherungs-AG\nJährliche Standmitteilung\nGarantierte Ablaufleistung 41.200 €"]);
    }

    static IEnumerable<string> Policy(string insurer, string product, string number, string page4, string page9)
    {
        for (var page = 1; page <= 12; page++)
            yield return $"{insurer}\n{product} Nr. {number}   Seite {page} von 12\n" + page switch
            {
                1 => $"{Household}Versicherungsschein\nBeginn der Versicherung 01.04.2020, Ablauf 01.04.2030",
                4 => "Umfang des Versicherungsschutzes\n" + page4,
                9 => "Besondere Vereinbarungen\n" + page9,
                _ => $"Allgemeine Versicherungsbedingungen, Abschnitt {page}\nDer Versicherungsnehmer hat der Versicherung jede Änderung "
                    + "anzuzeigen. Die Versicherung leistet nach Eintritt des Versicherungsfalls. Rechnungen sind im Original einzureichen.",
            };
    }

    static IEnumerable<HouseholdDocument> BankAndTax()
    {
        for (var month = 1; month <= 12; month++)
            yield return new($"kontoauszug-2025-{month:00}", $"Kontoauszug {month:00}/2025", "Kreissparkasse Göppingen", "Kontoauszug",
                new(2025, month, DateTime.DaysInMonth(2025, month)), ["Bank"], $"Girokonto, Umsätze im {s_months[month - 1]} 2025.",
                [$"Kreissparkasse Göppingen\nKontoauszug {month}/2025   IBAN DE89 3704 0044 0532 0130 00\n"
                    + $"02.{month:00}. Lastschrift Telekom Deutschland GmbH Rechnung 49,95-\n05.{month:00}. Lastschrift Stadtwerke Uhingen Strom Abschlag 98,00-\n"
                    + $"07.{month:00}. Lastschrift Allianz Versicherung 61,20-\n11.{month:00}. Amazon Payments 23,{month + 10}-\n"
                    + $"15.{month:00}. Vodafone GmbH 39,98-\n28.{month:00}. Gehalt Firma Kessler Maschinenbau 3.412,55+",
                 $"Seite 2\n29.{month:00}. HUK-COBURG Kfz-Versicherung 44,10-\n30.{month:00}. Bäckerei Schall Kartenzahlung 12,40-\nKontostand am Monatsende"]);
        for (var year = 2018; year <= 2024; year++)
            yield return new($"steuerbescheid-{year}", $"Einkommensteuerbescheid {year}", "Finanzamt Göppingen", "Bescheid",
                new(year + 1, 7, 22), ["Steuer"], $"Bescheid für {year} über Einkommensteuer und Solidaritätszuschlag.",
                [$"Finanzamt Göppingen\nBescheid für {year} über Einkommensteuer, Solidaritätszuschlag und Kirchensteuer\nSteuernummer 63 123 / 45678\nErstattung {Euro(300 + year - 2000)}",
                 "Erläuterungen zur Festsetzung\nDie Aufwendungen für Handwerkerleistungen wurden berücksichtigt."]);
        for (var year = 2021; year <= 2025; year++)
            yield return new($"grundsteuer-{year}", $"Grundsteuerbescheid {year}", "Stadt Uhingen", "Bescheid", new(year, 1, 15),
                ["Steuer", "Haus"], $"Festsetzung der Grundsteuer B für {year}.",
                [$"Stadt Uhingen, Kämmerei\nGrundsteuerbescheid {year}\nBuchungszeichen 5.0101.004711.8\nGrundstück Lindenweg 12\nFällig zum 15.02., 15.05., 15.08. und 15.11."]);
        yield return new("spende", "Zuwendungsbestätigung Tierheim", "Tierschutzverein Göppingen", "Bescheinigung", new(2025, 1, 20),
            ["Steuer", "Spende"], "Spendenquittung über 150 € für 2024.",
            ["Bestätigung über Geldzuwendungen im Sinne des § 10b EStG\nBetrag der Zuwendung 150,00 €, Tag der Zuwendung 12.12.2024"]);
        yield return new("depot", "Jahressteuerbescheinigung Depot 2024", "ING", "Bescheinigung", new(2025, 3, 3), ["Bank", "Steuer"],
            "Kapitalerträge und einbehaltene Kapitalertragsteuer.",
            ["ING-DiBa AG\nSteuerbescheinigung für das Kalenderjahr 2024\nHöhe der Kapitalerträge 412,77 €"]);
    }

    static IEnumerable<HouseholdDocument> Home()
    {
        for (var year = 2020; year <= 2024; year++)
        {
            yield return new($"nebenkosten-{year}", $"Nebenkostenabrechnung {year}", "Hausverwaltung Berger", "Abrechnung", new(year + 1, 5, 30),
                ["Wohnung"], $"Betriebskosten der vermieteten Wohnung in Uhingen, {year}.",
                [$"Hausverwaltung Berger\nNebenkostenabrechnung {year}\nObjekt Bahnhofstraße 3, 73066 Uhingen\nHausmeister, Müllabfuhr, Aufzug, Allgemeinstrom",
                 "Umlageschlüssel und Einzelnachweise\nDie Rechnungen können nach Terminvereinbarung eingesehen werden."]);
            if (year >= 2021)
                yield return new($"heizkosten-{year}", $"Heizkostenabrechnung {year}", "Techem", "Abrechnung", new(year + 1, 4, 12),
                    ["Wohnung", "Heizung"], $"Verbrauchsabhängige Abrechnung für Heizung und Warmwasser {year}.",
                    [$"Techem Energy Services GmbH\nHeizkostenabrechnung {year}\nLiegenschaft Bahnhofstraße 3\nEinheiten Heizkörper, Warmwasser"]);
        }
        for (var year = 2021; year <= 2025; year++)
        {
            yield return new($"heizung-wartung-{year}", $"Wartung Heizung {year}", "Müller Heizungsbau", "Rechnung", new(year, 10, 6),
                ["Heizung", "Handwerker"], "Jährliche Wartung der Gasheizung.",
                [$"Müller Heizungsbau, Inh. Karl Müller\n{Household}Rechnung HM-{year}-117\nWartung der Heizungsanlage Viessmann Vitodens\n{Footer}"]);
            yield return new($"schornstein-{year}", $"Feuerstättenschau {year}", "Bezirksschornsteinfeger Klaus Rau", "Rechnung", new(year, 3, 28),
                ["Haus", "Handwerker"], $"Überprüfung der Feuerstätte und des Abgaswegs {year}.",
                [$"Klaus Rau, bevollmächtigter Bezirksschornsteinfeger\n{Household}Rechnung über Schornsteinfegerarbeiten {year}\nAbgaswegeüberprüfung 68,{year - 2000} €"]);
        }
        yield return new("heizung-kauf", "Rechnung neue Gasheizung", "Müller Heizungsbau", "Rechnung", new(2018, 9, 14),
            ["Heizung", "Haus"], "Lieferung und Einbau des Brennwertgeräts Viessmann Vitodens 200.",
            [$"Müller Heizungsbau\n{Household}Rechnung HM-2018-088\nBrennwertgerät Viessmann Vitodens 200-W, Montage, Inbetriebnahme\nGesamt 9.870,00 €"],
            Amount: ("Betrag", 9870m));
        yield return new("mietvertrag", "Mietvertrag Bahnhofstraße 3", null, "Vertrag", new(2020, 1, 15), ["Wohnung"],
            "Unbefristeter Mietvertrag mit den Mietern Demir.",
            ["Mietvertrag für Wohnräume\nzwischen Anna Sommer als Vermieterin und Familie Demir als Mieter\nKaltmiete 780 €, Kaution drei Monatsmieten", "Hausordnung\nDie Ruhezeiten sind einzuhalten."]);
        yield return new("hauskauf", "Notarieller Kaufvertrag Lindenweg 12", "Notariat Dr. Weiß", "Vertrag", new(2015, 8, 21), ["Haus"],
            "Kauf des Grundstücks mit Wohnhaus.",
            ["Urkundenrolle Nr. 1184/2015\nKaufvertrag über das Grundstück Flurstück 2217/4, Gemarkung Uhingen", "Auflassung und Übergabe\nDer Kaufpreis ist zum 01.10.2015 fällig."]);
        yield return new("dach", "Angebot Dachsanierung", "Zimmerei Bühler", "Angebot", new(2024, 4, 9), ["Haus", "Handwerker"],
            "Angebot für Dämmung und Neueindeckung.",
            ["Zimmerei Bühler\nAngebot 24-0419\nAbbruch der alten Ziegel, Aufsparrendämmung, Neueindeckung mit Tondachziegeln\nAngebotssumme 38.900,00 €"]);
        yield return new("rohrbruch", "Rechnung Notdienst Rohrbruch", "Sanitär Häberle", "Rechnung", new(2023, 1, 30), ["Haus", "Handwerker"],
            "Reparatur einer geplatzten Leitung im Keller.",
            ["Sanitaer Haeberle\nRechnung 230077\nNotdienst am Sonntag, Rohrbruch im Keller, Leitung freigelegt und ersetzt\n412,30 €"]);
        yield return new("fenster", "Rechnung Fenstertausch", "Glaserei Groß", "Rechnung", new(2021, 6, 11), ["Haus", "Handwerker"],
            "Drei neue Kunststofffenster im Obergeschoss.",
            ["Glaserei Groß, Schloßstraße 8, Göppingen\nRechnung 2021/0611\nLieferung und Montage von drei Kunststofffenstern"]);
    }

    static IEnumerable<HouseholdDocument> Purchases()
    {
        yield return new("waschmaschine", "Rechnung Bosch Waschmaschine Serie 6", "MediaMarkt", "Rechnung", new(2023, 8, 19), ["Haushaltsgerät", "Garantie"],
            "Kauf der Waschmaschine mit Lieferung und Altgeräteentsorgung.",
            ["MediaMarkt Göppingen\nRechnung 9004417723\nBosch WGG244A10 Waschmaschine Frontlader 9 kg\nBetrag 649,00 €\nGarantie 2 Jahre"], Amount: ("Betrag", 649m));
        yield return new("kuehlschrank", "Garantieurkunde Liebherr Kühlschrank", "Liebherr", "Garantie", new(2022, 2, 25), ["Haushaltsgerät", "Garantie"],
            "Herstellergarantie für die Kühl-Gefrier-Kombination.",
            ["Liebherr-Hausgeräte\nGarantieurkunde\nGerät CNsfd 5223, Kühlschrank mit Gefrierfach\nSerien-Nr. 80.114.552.9"]);
        yield return new("spuelmaschine-anleitung", "Bedienungsanleitung Geschirrspüler", "Siemens", "Anleitung", new(2021, 1, 1), ["Haushaltsgerät"],
            "Gebrauchsanleitung für den Siemens iQ300.",
            [.. Enumerable.Range(1, 16).Select(page => $"Siemens iQ300 Geschirrspüler   Seite {page}\n" + page switch
            {
                7 => "Enthärtungsanlage einstellen\nStellen Sie die Wasserhärte über die Tasten ein und füllen Sie Spezialsalz nach.",
                13 => "Störungen beheben\nFehlercode E:15 zeigt an, dass der Wasserschutz ausgelöst hat. Schließen Sie den Wasserhahn.",
                _ => "Beachten Sie die Sicherheitshinweise. Das Gerät ist für den Haushalt bestimmt. Rechnung und Garantie aufbewahren.",
            })]);
        yield return new("kopfhoerer", "Bestellung Sony Kopfhörer WH-1000XM5", "Amazon", "Rechnung", new(2024, 11, 29), ["Elektronik"],
            "Kabellose Kopfhörer mit Geräuschunterdrückung.",
            ["Amazon EU S.à r.l.\nRechnung DE4QK77LAEUI\nBestellnummer 302-7741902-5521947\nSony WH-1000XM5 Kopfhörer schwarz\nGesamtpreis 289,00 €"], Amount: ("Betrag", 289m));
        yield return new("kaffeemaschine", "Bestellung Kaffeevollautomat", "Amazon", "Rechnung", new(2023, 12, 4), ["Haushaltsgerät"],
            "De'Longhi Magnifica S.",
            ["Amazon EU S.à r.l.\nBestellnummer 302-1180033-9917761\nDe'Longhi Magnifica S Kaffeevollautomat\nGesamtpreis 1.249,95 €"], Amount: ("Betrag", 1249.95m));
        yield return new("drucker", "Rechnung Laserdrucker", "Amazon", "Rechnung", new(2022, 9, 12), ["Elektronik"], "HP LaserJet für das Arbeitszimmer.",
            ["Amazon EU S.à r.l.\nBestellnummer 302-5529101-0043318\nHP LaserJet Pro\nGesamtpreis 149,99 €"], Amount: ("Betrag", 149.99m));
        yield return new("notebook", "Rechnung Notebook ThinkPad", "Cyberport", "Rechnung", new(2023, 3, 7), ["Elektronik", "Arbeit"], "Notebook für das Homeoffice.",
            ["Cyberport GmbH\nRechnung RE-2023-118842\nLenovo ThinkPad T14, Seriennummer PF3KXA91\nBetrag 1.379,00 €"], Amount: ("Betrag", 1379m));
        yield return new("fahrrad", "Kaufbeleg Fahrrad Cube", "Radhaus Göppingen", "Rechnung", new(2022, 4, 23), ["Fahrrad"], "Trekkingrad mit Rahmennummer.",
            ["Radhaus Goeppingen\nCube Kathmandu, Rahmennummer WOW22109877C\n1.099,00 €"]);
        // The scan was poor: umlauts and letters are misread, and the metadata was never completed.
        yield return new("matratze-ocr", "Scan 2021-05-04", null, null, null, [],
            "", ["Bettenhaus Hofmann Goppingen\nRechnuug 21-5533\nTaschenfederkern-Matratze 140x200, Lattenr0st\nGarantie 10 Jahre auf den Kern"]);
        yield return new("sofa", "Auftragsbestätigung Ecksofa", "Möbel Rieger", "Bestätigung", new(2024, 2, 17), ["Möbel"], "Lieferung in KW 22.",
            ["Möbel Rieger\nAuftragsbestätigung RE-2025-004231-A\nEcksofa Modell Bergen, Stoff grau, Lieferwoche 22"]);
        yield return new("handwerker-bad", "Rechnung Badsanierung", "Fliesen Kurz", "Rechnung", new(2025, 6, 24), ["Haus", "Handwerker"], "Fliesenarbeiten im Bad.",
            ["Fliesen Kurz GmbH\nRechnung Nr. RE-2025-004231\nKunde KD 00123456\nWandfliesen, Bodenfliesen, Silikonfugen\nEndbetrag 6.318,40 €"],
            [("Rechnungsnummer", "RE-2025-004231"), ("Kundennummer", "KD 00123456")], ("Betrag", 6318.40m));
    }

    static IEnumerable<HouseholdDocument> Vehicles()
    {
        yield return new("golf-kauf", "Kaufvertrag VW Golf VIII", "Autohaus Schmid", "Vertrag", new(2021, 2, 26), ["Auto"], "Gebrauchtwagen, Erstzulassung 2020.",
            ["Autohaus Schmid\nVerbindliche Bestellung eines gebrauchten Kraftfahrzeugs\nVolkswagen Golf VIII, Fahrgestellnummer WVWZZZCDZLW114477\nKaufpreis 21.900,00 €"]);
        for (var year = 2022; year <= 2025; year++)
            yield return new($"inspektion-{year}", $"Inspektion Golf {year}", "Autohaus Schmid", "Rechnung", new(year, 5, 12), ["Auto", "Werkstatt"],
                "Inspektion mit Ölwechsel.",
                [$"Autohaus Schmid, Volkswagen Service Partner\nRechnung W{year}4471\nInspektion mit Ölwechsel, Kilometerstand {(year - 2020) * 14}.311\n"
                    + (year == 2024 ? "Bremsbeläge vorne ersetzt" : "Keine Mängel festgestellt")]);
        yield return new("reifen", "Rechnung Winterreifen", "Reifen Maier", "Rechnung", new(2023, 10, 27), ["Auto"], "Vier Winterreifen mit Montage.",
            ["Reifen Maier\nContinental WinterContact 205/55 R16, Montage und Auswuchten\n512,00 €"]);
        yield return new("tuev", "Prüfbericht Hauptuntersuchung", "DEKRA", "Bescheinigung", new(2025, 2, 18), ["Auto"], "HU ohne Mängel bestanden.",
            ["DEKRA Automobil GmbH\nBericht über die Hauptuntersuchung (HU)\nKennzeichen GP-AS 412\nErgebnis: ohne festgestellte Mängel, nächste HU 02/2027"]);
        yield return new("wohnmobil", "Auftragsbestätigung Wohnmobil", "Caravan Center Alb", "Bestätigung", new(2025, 1, 31), ["Wohnmobil"],
            "Bestellung des Kastenwagens, Lieferung im Herbst.",
            ["Caravan Center Alb\nAuftragsbestätigung AB-25/0093\nKastenwagen Pössl Summit 600, Aufbaufarbe silber\nAnzahlung 8.000,00 €"]);
        yield return new("strafzettel", "Bußgeldbescheid Geschwindigkeit", "Landratsamt Göppingen", "Bescheid", new(2024, 8, 5), ["Auto"], "Überschreitung um 11 km/h.",
            ["Landratsamt Göppingen, Bußgeldstelle\nAktenzeichen 505.33.881204.7\nGeldbuße 40,00 €"]);
    }

    static IEnumerable<HouseholdDocument> Health()
    {
        for (var year = 2022; year <= 2025; year++)
            yield return new($"tierarzt-{year}", $"Tierarztrechnung {year}", "Tierarztpraxis Dr. Köhler", "Rechnung", new(year, 4, 3), ["Hund"],
                year == 2024 ? "Operation am Knie." : "Impfung und Untersuchung.",
                [$"Tierarztpraxis Dr. Koehler\nPatient: Bello, Hund\nRechnung {year}-0{year % 10}88\n" + (year == 2024 ? "Kreuzbandoperation, Narkose, Röntgen" : "Allgemeine Untersuchung, Impfung SHPPiL und Tollwut")]);
        yield return new("arztbrief", "Befundbericht Orthopädie", "Dr. med. Seidel", "Arztbrief", new(2024, 3, 21), ["Gesundheit"], "MRT des linken Knies, Meniskusschaden.",
            ["Orthopädische Gemeinschaftspraxis\nBefundbericht\nDiagnose: Innenmeniskusläsion links\nPhysiotherapie empfohlen"]);
        yield return new("zahnarzt", "Heil- und Kostenplan Zahnersatz", "Zahnarztpraxis Lorenz", "Kostenplan", new(2025, 9, 2), ["Gesundheit"], "Krone an Zahn 36.",
            ["Heil- und Kostenplan\nKeramikkrone Zahn 36, Festzuschuss 40 %, Eigenanteil 612,80 €"]);
        yield return new("brille", "Rechnung Gleitsichtbrille", "Optik Neumann", "Rechnung", new(2024, 5, 14), ["Gesundheit"], "Brillengläser mit Entspiegelung.",
            ["Optik Neumann\nGleitsichtgläser mit Superentspiegelung und Fassung\n489,00 €"]);
        yield return new("krankengeld", "Bescheid Kinderkrankengeld", "Techniker Krankenkasse", "Bescheid", new(2023, 11, 28), ["Krankenversicherung"], "Drei Tage im November.",
            ["Techniker Krankenkasse\nKinderkrankengeld bei Erkrankung Ihres Kindes\nZahlung 211,40 €"]);
        yield return new("impfung", "Impfbescheinigung Lena", "Kinderarztpraxis Vogt", "Bescheinigung", new(2022, 7, 5), ["Gesundheit"], "FSME und Tetanus.",
            ["Kinderarztpraxis Vogt\nImpfbescheinigung für Lena Sommer\nFSME, Tetanus-Diphtherie-Auffrischung"]);
    }

    static IEnumerable<HouseholdDocument> Authorities()
    {
        for (var year = 2021; year <= 2025; year++)
            yield return new($"rente-{year}", $"Renteninformation {year}", "Deutsche Rentenversicherung", "Schreiben", new(year, 9, 10), ["Altersvorsorge"],
                "Bisher erreichte Rentenanwartschaft und Hochrechnung.",
                [$"Deutsche Rentenversicherung Baden-Württemberg\nRenteninformation {year}\nVersicherungsnummer 24 150379 S 512\nRegelaltersrente"]);
        for (var year = 2023; year <= 2025; year++)
            yield return new($"rundfunk-{year}", $"Rundfunkbeitrag {year}", "ARD ZDF Deutschlandradio Beitragsservice", "Bescheid", new(year, 2, 1), ["Haushalt"],
                "Zahlungsaufforderung für den Rundfunkbeitrag.",
                [$"ARD ZDF Deutschlandradio Beitragsservice\nBeitragsnummer 442 118 903\nRundfunkbeiträge 01.{year} bis 12.{year}\n220,32 €"]);
        yield return new("kindergeld", "Kindergeldbescheid", "Familienkasse Baden-Württemberg", "Bescheid", new(2017, 3, 9), ["Familie"], "Festsetzung für Lena.",
            ["Familienkasse Baden-Württemberg West\nKindergeldnummer 617FK118834\nBescheid über die Festsetzung von Kindergeld"]);
        yield return new("elterngeld", "Elterngeldbescheid", "L-Bank", "Bescheid", new(2016, 12, 1), ["Familie"], "Bewilligung für zwölf Monate.",
            ["Landeskreditbank Baden-Württemberg\nBescheid über die Bewilligung von Elterngeld"]);
        yield return new("bauamt", "Baugenehmigung Carport", "Stadt Uhingen", "Bescheid", new(2019, 9, 30), ["Haus"], "Genehmigung mit Auflagen.",
            ["Stadt Uhingen, Baurechtsamt\nBaugenehmigung Az. 632.6-118/19\nErrichtung eines Carports auf dem Flurstück 2217/4"]);
        yield return new("zeugnis", "Halbjahreszeugnis Lena Klasse 3", "Hieberschule Uhingen", "Zeugnis", new(2025, 1, 31), ["Familie", "Schule"], "Schulbericht der Grundschule.",
            ["Hieberschule Uhingen\nHalbjahresinformation Klasse 3b\nLena arbeitet im Unterricht aufmerksam mit."]);
        yield return new("verein", "Mitgliedsbescheinigung Turnverein", "TV Uhingen", "Bescheinigung", new(2024, 1, 8), ["Familie"], "Jahresbeitrag Familie.",
            ["Turnverein Uhingen e. V.\nMitgliedsbeitrag Familie 160,00 € im Jahr"]);
        yield return new("ferienwohnung", "Buchungsbestätigung Ferienwohnung Ostsee", "Ferienhof Petersen", "Bestätigung", new(2025, 2, 6), ["Reise"], "Zwei Wochen im August auf Fehmarn.",
            ["Ferienhof Petersen, Fehmarn\nBuchungsbestätigung\nAnreise 02.08.2025, Abreise 16.08.2025, zwei Erwachsene, ein Kind, ein Hund"]);
        yield return new("arbeitsvertrag", "Arbeitsvertrag Kessler Maschinenbau", "Kessler Maschinenbau", "Vertrag", new(2012, 10, 1), ["Arbeit"], "Unbefristete Anstellung als Konstrukteur.",
            ["Kessler Maschinenbau GmbH\nArbeitsvertrag\nBeginn 01.10.2012, Vergütung, Urlaub 30 Tage, Verschwiegen-\nheit und Nebentätigkeit"]);
        yield return new("lohnsteuer", "Lohnsteuerbescheinigung 2024", "Kessler Maschinenbau", "Bescheinigung", new(2025, 1, 14), ["Arbeit", "Steuer"], "Ausdruck der elektronischen Bescheinigung.",
            ["Kessler Maschinenbau GmbH\nAusdruck der elektronischen Lohnsteuerbescheinigung für 2024\neTIN SMMRJNSC79C15A"]);
    }

    static IEnumerable<HouseholdDocument> English()
    {
        yield return new("flight", "Flight booking confirmation Lisbon", "TAP Air Portugal", "Bestätigung", new(2024, 6, 11), ["Reise"], "Return flights Stuttgart to Lisbon in October.",
            ["TAP Air Portugal\nBooking confirmation\nBooking reference QX7L2P\nStuttgart to Lisbon, 12 October 2024, two passengers, checked baggage included"]);
        yield return new("macbook", "AppleCare warranty MacBook Air", "Apple", "Garantie", new(2024, 7, 2), ["Elektronik", "Garantie"], "Proof of coverage for three years.",
            ["Apple Distribution International\nAppleCare+ Proof of Coverage\nMacBook Air 13-inch, Serial Number C02XK1WNJ1WK\nCoverage ends 1 July 2027"]);
        yield return new("software", "Invoice JetBrains subscription", "JetBrains", "Rechnung", new(2025, 4, 28), ["Arbeit", "Software"], "Annual renewal of the software licences.",
            ["JetBrains s.r.o.\nInvoice INVCZ7788120\nAll Products Pack, yearly subscription renewal\nTotal due 169.00 EUR"]);
        yield return new("hotel", "Hotel invoice London", "The Fielding Hotel", "Rechnung", new(2023, 9, 25), ["Reise"], "Three nights in Covent Garden.",
            ["The Fielding Hotel, London\nInvoice 44871\nThree nights, double room, breakfast included\nTotal GBP 612.00"]);
        yield return new("router-manual", "FRITZ!Box quick start guide", "AVM", "Anleitung", new(2023, 1, 1), ["Internet"], "Connecting and resetting the router.",
            ["FRITZ!Box 7590 AX\nQuick start guide\nConnecting the device and establishing the internet connection", "Factory settings\nHow to reset the router when you have forgotten the password"]);
    }

    /// <summary>Documents the searching person must never see: another person's private letter and one in the trash.</summary>
    static IEnumerable<HouseholdDocument> Unavailable()
    {
        yield return new("privat-diagnose", "Vertraulicher Befund Telekom Betriebsarzt", "Dr. med. Seidel", "Arztbrief", new(2025, 5, 5), ["Gesundheit"],
            "Privater Befund, Rechnung RE-2025-004231.", ["Schlafapnoe-Diagnostik\nKundennummer 4711009832\nVersicherung informiert"], Hidden: true);
        yield return new("papierkorb", "Stromrechnung 2024 doppelt", "Stadtwerke Uhingen", "Rechnung", new(2024, 12, 18), ["Strom"],
            "Doppelter Scan der Jahresabrechnung.", ["Stadtwerke Uhingen\nJahresabrechnung Strom 2024\nZählernummer 1ESY116202477"], Trashed: true);
    }

    static string Euro(decimal value) => value.ToString("N2", s_german) + " €";
}
