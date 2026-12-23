namespace Dispatch.Agents;

/// <summary>Deterministic local adapter for capture tests. Never echoes message text.</summary>
public sealed class Scripted : IAIProvider
{
    public bool SupportsActions => true;

    public Task<Proposal> Propose(AgentInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        const string acknowledgment = "Thanks for reaching out. We received your question and will look into it.";
        var proposal = input switch
        {
            _ when Risk.NeedsReview(input) => new Proposal("Decision", "Owner review required."),
            _ when input.Task=="create a task" => new Proposal("Actions","""[{"kind":"Todo","value":"Review message"}]"""),
            _ when input.Task.Contains("draft", StringComparison.OrdinalIgnoreCase) => new Proposal("Draft", acknowledgment),
            _ when input.Subject.Contains('?') || input.Body.Contains('?') => new Proposal("Reply", acknowledgment),
            _ => new Proposal("Decision", "No clear question. Review before replying.")
        };
        return Task.FromResult(proposal);
    }
}
