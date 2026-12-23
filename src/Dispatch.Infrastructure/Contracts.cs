namespace Dispatch.Mail;

public sealed record Letter(string External, string MessageId, string From, string To, string Subject, string Body,
    long At, bool Outbound = false, bool Safe = true, string? InReplyTo = null, string? NativeThread = null,
    bool Historical = false, string? Bounce = null);
public sealed record MailPage(IReadOnlyList<Letter> Messages, string Checkpoint, bool CaughtUp, bool SentVisible, int? Unread = null);
public sealed record Envelope(string From, string To, string Subject, string Body, string MessageId,
    string? InReplyTo, string? NativeThread, bool Automatic);
public enum Outcome { Captured, Accepted, Delivered, Failed, Unknown }
public record Submission(Outcome State, string? Reference = null);
public interface IMailReader
{
    Task<string> Identify(CancellationToken ct);
    Task<MailPage> Poll(string? checkpoint, CancellationToken ct);
    Task<Letter?> Fetch(string external, CancellationToken ct);
}
public interface IMailSender
{
    Task Validate(string identity, CancellationToken ct);
    Task<Submission> Submit(Envelope envelope, CancellationToken ct);
}
public sealed class Capture : IMailSender
{
    public Task Validate(string identity, CancellationToken ct) => Task.CompletedTask;
    public Task<Submission> Submit(Envelope envelope, CancellationToken ct) =>
        Task.FromResult(new Submission(Outcome.Captured, envelope.MessageId));
}
