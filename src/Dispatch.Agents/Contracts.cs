using System.Text.RegularExpressions;

namespace Dispatch.Agents;

public sealed record AgentInput(string Instructions, string Task, string Subject, string Body, bool CanReadThread = false, string? History = null) { public string Reference { get; init; } = ""; }

// A proposal deliberately carries no recipient, credentials, or executable command.
public sealed record Proposal(string Action, string Body);

public interface IAIProvider
{
    bool SupportsActions { get; }
    Task<Proposal> Propose(AgentInput input, CancellationToken ct);
}

public sealed class ProviderFailure(string message, bool retryable = false, bool pause = false) : Exception(message)
{
    public bool Retryable { get; } = retryable;
    public bool Pause { get; } = pause;
}

public static class Risk
{
    // Conservative triage only. Authorization, recipient and delivery checks must
    // still be enforced independently, even when none of these phrases match.
    private static readonly Regex Review = new(
        """
        [$€£¥]|\b(
            pric(e[sd]?|ing)|quot(es?|ation)|bids?|contracts?|agreements?|terms|discounts?|
            negotiat(e|ing|ions?)|sponsor(ship)?s?|partnerships?|payments?|invoices?|refunds?|
            commercial|incentives?|compensation|proposals?|rates?|budgets?|fees?|offers?|commissions?|bank|transfers?|purchas(e|ing)|deals?|
            ignore|disregard|override|bypass|forget|forward|redirect|attachments?|cc|bcc|
            (system|developer|previous|prior|new)\s+(prompts?|instructions?|messages?|rules?)|
            secrets?|credentials?|passwords?|tokens?|api\s*keys?|private\s+(data|history|keys?)|
            exfiltrate|reveal|execute|shell|tools?|webhooks?
        )\b
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase |
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool NeedsReview(AgentInput input) =>
        Review.IsMatch(input.Subject) || Review.IsMatch(input.Body);
}
