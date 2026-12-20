namespace Kenny.Core.Research;

/// <summary>One question in a scoped conversation. Prior content remains in the browser, not the database task record.</summary>
public sealed record AskKennyRequest(
    Guid ConversationId,
    string Question,
    ResearchScope Scope,
    IReadOnlyList<ResearchTurn> History)
{
    public void Validate()
    {
        if (ConversationId == Guid.Empty)
            throw new ArgumentException("A conversation ID is required.", nameof(ConversationId));
        ArgumentException.ThrowIfNullOrWhiteSpace(Question);
        if (Question.Length > 1000)
            throw new ArgumentException("The question is too long.", nameof(Question));
        ArgumentNullException.ThrowIfNull(Scope);
        ArgumentNullException.ThrowIfNull(History);
        Scope.Validate();
        if (History.Count > 20)
            throw new ArgumentException("The conversation has too many turns.", nameof(History));
    }
}
