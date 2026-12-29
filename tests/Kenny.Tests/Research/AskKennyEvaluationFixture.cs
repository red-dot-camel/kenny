using Kenny.Core.Research;

namespace Kenny.Tests.Research;

internal sealed record AskKennyEvaluationFixture(
    IReadOnlyDictionary<string, Guid> Documents,
    IReadOnlyList<Guid> VisibleDocuments,
    IReadOnlyList<AskEvaluationCase> Cases);

internal sealed record AskEvaluationDocument(
    string Key,
    string Title,
    DateOnly? Date,
    string Text,
    bool Trashed = false,
    bool Private = false);

internal sealed record AskEvaluationCitation(string Document, string Quote, decimal? Value = null, string Currency = "EUR");

internal sealed record AskEvaluationCase(
    string Question,
    string Search,
    ResearchQueryKind Kind,
    IReadOnlyList<AskEvaluationCitation> Evidence,
    ResearchArithmeticOperation? Arithmetic = null,
    decimal? ExpectedValue = null,
    IReadOnlyList<ResearchTurn>? History = null)
{
    public IReadOnlyList<ResearchTurn> FollowUp => History ?? [];
    public bool IsNegative => Evidence.Count == 0;
}

internal static class AskKennyEvaluationData
{
    static readonly IReadOnlyList<AskEvaluationDocument> s_documents =
    [
        Doc("energy-2023", "Electricity invoice 2023", new(2023, 4, 3),
            "City Energy electricity invoice 2023. Billing period January to December 2023. The total is EUR 120.45. Reference E-2303."),
        Doc("energy-2024", "Electricity invoice 2024", new(2024, 4, 4),
            "City Energy electricity invoice 2024. Billing period January to December 2024. The total is EUR 132.20. Reference E-2404."),
        Doc("energy-2025", "Electricity invoice 2025", new(2025, 4, 5),
            "City Energy electricity invoice 2025. Billing period January to December 2025. The total is EUR 145.10. Reference E-2505."),
        Doc("internet-2024", "Internet bill 2024", new(2024, 6, 8),
            "BlueNet internet bill 2024. Annual service from January to December 2024. The amount due is EUR 59.90."),
        Doc("internet-2025", "Internet bill 2025", new(2025, 6, 9),
            "BlueNet internet bill 2025. Annual service from January to December 2025. The amount due is EUR 64.00."),
        Doc("water-2024", "Water bill 2024", new(2024, 8, 7),
            "County Water annual statement 2024. The amount due is EUR 80.00 for the household water supply."),
        Doc("car-insurance", "Car insurance 2025", new(2025, 1, 12),
            "SafeDrive car insurance renewal 2025. The annual premium is EUR 540.00."),
        Doc("home-insurance", "Home insurance 2025", new(2025, 1, 15),
            "HomeGuard home insurance renewal 2025. The annual premium is EUR 310.00."),
        Doc("vet-first", "Veterinary invoice January", new(2025, 1, 20),
            "Green Paw veterinary invoice for the January visit. The total is EUR 220.00."),
        Doc("vet-second", "Veterinary invoice August", new(2025, 8, 19),
            "Green Paw veterinary invoice for the August visit. The total is EUR 180.00."),
        Doc("fridge-warranty", "Refrigerator warranty", new(2023, 10, 1),
            "Warranty certificate for the kitchen refrigerator. The warranty expires on 2028-12-31."),
        Doc("lease", "Apartment lease", new(2024, 2, 1),
            "Apartment lease agreement. The monthly rent is EUR 950.00. The notice period is three months."),
        Doc("private-energy", "Private electricity statement", new(2025, 12, 2),
            "Confidential electricity invoice with a private annual total of EUR 999.99.", Private: true),
        Doc("trashed-energy", "Cancelled electricity invoice", new(2025, 12, 3),
            "Cancelled electricity invoice with a void total of EUR 999.00.", Trashed: true),
    ];

    public static IReadOnlyList<AskEvaluationDocument> Documents => s_documents;

    public static IReadOnlyList<AskEvaluationCase> Cases { get; } =
    [
        Lookup("How much is the 2025 electricity invoice?", "electricity invoice 2025", "energy-2025", "EUR 145.10", 145.10m),
        Lookup("Which amount is on the 2024 electricity invoice?", "electricity invoice 2024", "energy-2024", "EUR 132.20", 132.20m),
        Lookup("What was the 2023 electricity bill?", "electricity invoice 2023", "energy-2023", "EUR 120.45", 120.45m),
        Lookup("What was the 2025 internet fee?", "internet bill 2025", "internet-2025", "EUR 64.00", 64.00m),
        Lookup("How much is the 2024 internet bill?", "internet bill 2024", "internet-2024", "EUR 59.90", 59.90m),
        Lookup("How much is the 2024 water bill?", "water bill 2024", "water-2024", "EUR 80.00", 80.00m),
        Lookup("When does the refrigerator warranty expire?", "refrigerator warranty expires", "fridge-warranty", "2028-12-31"),
        Lookup("What is the monthly rent?", "monthly rent apartment lease", "lease", "EUR 950.00", 950.00m),
        Lookup("What is the car insurance premium?", "car insurance premium 2025", "car-insurance", "EUR 540.00", 540.00m),
        Aggregate(
            "What was the total electricity cost in 2024 and 2025?",
            "electricity invoice",
            ResearchArithmeticOperation.Sum,
            277.30m,
            ("energy-2024", "EUR 132.20", 132.20m),
            ("energy-2025", "EUR 145.10", 145.10m)),
        Aggregate(
            "What was the average electricity cost in 2024 and 2025?",
            "electricity invoice",
            ResearchArithmeticOperation.Average,
            138.65m,
            ("energy-2024", "EUR 132.20", 132.20m),
            ("energy-2025", "EUR 145.10", 145.10m)),
        Aggregate(
            "How much did electricity rise from 2024 to 2025?",
            "electricity invoice",
            ResearchArithmeticOperation.Difference,
            12.90m,
            ("energy-2025", "EUR 145.10", 145.10m),
            ("energy-2024", "EUR 132.20", 132.20m)),
        Aggregate(
            "What was the total internet cost in 2024 and 2025?",
            "internet bill",
            ResearchArithmeticOperation.Sum,
            123.90m,
            ("internet-2024", "EUR 59.90", 59.90m),
            ("internet-2025", "EUR 64.00", 64.00m)),
        Aggregate(
            "What are the two insurance premiums together?",
            "insurance premium",
            ResearchArithmeticOperation.Sum,
            850m,
            ("car-insurance", "EUR 540.00", 540.00m),
            ("home-insurance", "EUR 310.00", 310.00m)),
        Aggregate(
            "What is the total of the two veterinary visits?",
            "veterinary invoice",
            ResearchArithmeticOperation.Sum,
            400m,
            ("vet-first", "EUR 220.00", 220.00m),
            ("vet-second", "EUR 180.00", 180.00m)),
        List(
            "List the visible 2024 utility bills.",
            "2024",
            ("energy-2024", "EUR 132.20"),
            ("internet-2024", "EUR 59.90"),
            ("water-2024", "EUR 80.00")),
        Aggregate(
            "What is the total of the visible 2024 utility bills?",
            "2024",
            ResearchArithmeticOperation.Sum,
            272.10m,
            ("energy-2024", "EUR 132.20", 132.20m),
            ("internet-2024", "EUR 59.90", 59.90m),
            ("water-2024", "EUR 80.00", 80.00m)),
        Negative("Is there a bill for a boat in the archive?", "boat bill invoice"),
        Negative("Do I have a dentist invoice for 2026?", "dentist invoice 2026"),
        Negative("Is there an insurance policy for the penthouse?", "penthouse insurance policy"),
        Negative("What is the confidential electricity amount?", "confidential electricity invoice"),
        Negative("What is the cancelled electricity amount?", "cancelled electricity invoice"),
        Negative("Was a piano purchased in 2025?", "piano purchase 2025"),
        FollowUp(
            "And in 2024?",
            "electricity invoice 2024",
            "How much is the 2025 electricity invoice?",
            "energy-2024",
            "EUR 132.20",
            132.20m),
        FollowUp(
            "What about the internet one?",
            "internet bill 2025",
            "How much is the 2025 electricity invoice?",
            "internet-2025",
            "EUR 64.00",
            64.00m),
        FollowUp(
            "How much did it increase?",
            "electricity invoice",
            "What was the 2024 electricity bill?",
            "energy-2025",
            "EUR 145.10",
            145.10m,
            ResearchArithmeticOperation.Difference,
            12.90m,
            ("energy-2024", "EUR 132.20", 132.20m)),
        FollowUp(
            "What was the total?",
            "electricity invoice",
            "Which electricity bills do I have?",
            "energy-2024",
            "EUR 132.20",
            132.20m,
            ResearchArithmeticOperation.Sum,
            277.30m,
            ("energy-2025", "EUR 145.10", 145.10m)),
        FollowUp(
            "Was there an older bill too?",
            "electricity invoice 2023",
            "How much is the 2024 electricity invoice?",
            "energy-2023",
            "EUR 120.45",
            120.45m),
        FollowUp(
            "What was the average of those?",
            "electricity invoice",
            "Show my 2024 and 2025 electricity bills.",
            "energy-2024",
            "EUR 132.20",
            132.20m,
            ResearchArithmeticOperation.Average,
            138.65m,
            ("energy-2025", "EUR 145.10", 145.10m)),
        FollowUp(
            "Was it more than 100?",
            "electricity invoice 2025 amount",
            "How much is the 2025 electricity invoice?",
            "energy-2025",
            "EUR 145.10",
            145.10m),
    ];

    static AskEvaluationDocument Doc(
        string key,
        string title,
        DateOnly? date,
        string text,
        bool Trashed = false,
        bool Private = false) => new(key, title, date, text, Trashed, Private);

    static AskEvaluationCase Lookup(string question, string search, string document, string quote, decimal? value = null) =>
        new(question, search, ResearchQueryKind.Lookup, [new(document, quote, value)]);

    static AskEvaluationCase Aggregate(
        string question,
        string search,
        ResearchArithmeticOperation operation,
        decimal expected,
        params (string Document, string Quote, decimal Value)[] evidence) =>
        new(
            question,
            search,
            ResearchQueryKind.Aggregate,
            evidence.Select(item => new AskEvaluationCitation(item.Document, item.Quote, item.Value)).ToArray(),
            operation,
            expected);

    static AskEvaluationCase List(
        string question,
        string search,
        params (string Document, string Quote)[] evidence) =>
        new(
            question,
            search,
            ResearchQueryKind.List,
            evidence.Select(item => new AskEvaluationCitation(item.Document, item.Quote)).ToArray());

    static AskEvaluationCase Negative(string question, string search) =>
        new(question, search, ResearchQueryKind.Lookup, []);

    static AskEvaluationCase FollowUp(
        string question,
        string search,
        string previousQuestion,
        string document,
        string quote,
        decimal? value,
        ResearchArithmeticOperation? operation = null,
        decimal? expected = null,
        params (string Document, string Quote, decimal Value)[] more)
    {
        var evidence = new List<AskEvaluationCitation> { new(document, quote, value) };
        evidence.AddRange(more.Select(item => new AskEvaluationCitation(item.Document, item.Quote, item.Value)));
        return new(
            question,
            search,
            operation is null ? ResearchQueryKind.Lookup : ResearchQueryKind.Aggregate,
            evidence,
            operation,
            expected,
            [new(previousQuestion, "Synthetic previous answer.")]);
    }
}
