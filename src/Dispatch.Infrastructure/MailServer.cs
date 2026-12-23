using Dispatch.Domain;
using MailKit.Net.Smtp;
using MailKit.Security;

namespace Dispatch.Mail;

public sealed record MailServer(string Host, int Port, string Username, string Password, string SentFolder = "Sent")
{
    public override string ToString() => "MailServer (redacted)";

    public void Check()
    {
        if (Uri.CheckHostName(Host) == UriHostNameType.Unknown || Port is < 1 or > 65535 ||
            string.IsNullOrWhiteSpace(Username) || string.IsNullOrEmpty(Password) ||
            Username.Any(char.IsControl) || SentFolder.Any(char.IsControl) ||
            SentFolder.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
            throw new DomainError("Check the TLS server host, port, credentials and Sent folder.");
    }
}

public sealed class SmtpSender(MailServer server, string identity) : IMailSender
{
    async Task Connect(SmtpClient client, string address, CancellationToken ct)
    {
        server.Check();
        if (Rules.Email(address) != identity) throw new DomainError("SMTP sender does not match this mailbox.");
        await client.ConnectAsync(server.Host, server.Port, SecureSocketOptions.SslOnConnect, ct);
        await client.AuthenticateAsync(server.Username, server.Password, ct);
    }

    public async Task Validate(string identity, CancellationToken ct)
    {
        using var client = new SmtpClient { Timeout = 30_000 };
        await Connect(client, identity, ct);
        await client.DisconnectAsync(true, ct);
    }

    public async Task<Submission> Submit(Envelope envelope, CancellationToken ct)
    {
        using var client = new SmtpClient { Timeout = 30_000 };
        using var message = MessageMime.Compose(envelope);
        try
        {
            await Connect(client, envelope.From, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new(Outcome.Failed); // No submission was attempted.
        }
        try
        {
            await client.SendAsync(message, ct);
        }
        catch (SmtpCommandException e) when ((int)e.StatusCode is >= 400 and < 600)
        {
            return new(Outcome.Failed);
        }
        catch (Exception)
        {
            // The server may have received DATA before the connection failed.
            return new(Outcome.Unknown, envelope.MessageId);
        }
        try { await client.DisconnectAsync(true, ct); }
        catch (Exception) { /* QUIT cannot reverse an accepted submission. */ }
        return new(Outcome.Accepted, envelope.MessageId);
    }
}
