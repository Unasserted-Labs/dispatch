using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Dispatch.Domain;
using Microsoft.AspNetCore.WebUtilities;
using MimeKit;

namespace Dispatch.Mail;

public sealed partial class GmailSession
{
    const int PageSize = 20;
    record Cursor(string History, string? Page, string[] Remaining);
    static string[] Items(JsonElement data, string name) =>
        data.TryGetProperty(name, out var values) ? values.EnumerateArray().Select(v => v.GetString()!).ToArray() : [];

    public async Task<MailPage> Poll(string? checkpoint, CancellationToken ct)
    {
        var auth = await Access(ct);
        var cursor = string.IsNullOrEmpty(checkpoint) ? null : JsonSerializer.Deserialize<Cursor>(checkpoint);
        var ids = new List<string>();
        if (cursor?.Remaining.Length > 0) ids.AddRange(cursor.Remaining);
        else if (cursor != null)
        {
            var path = $"history?historyTypes=messageAdded&maxResults={PageSize}&startHistoryId={Uri.EscapeDataString(cursor.History)}";
            if (cursor.Page != null) path += "&pageToken=" + Uri.EscapeDataString(cursor.Page);
            var changes = await Get(auth, path, ct);
            if (changes is not { } data) cursor = null; // Expired history ID. Rebuild as historical only.
            else
            {
                if (data.TryGetProperty("history", out var history))
                    foreach (var change in history.EnumerateArray())
                        if (change.TryGetProperty("messagesAdded", out var added))
                            foreach (var item in added.EnumerateArray())
                                ids.Add(item.GetProperty("message").GetProperty("id").GetString()!);
                cursor = data.TryGetProperty("nextPageToken", out var token)
                    ? new(cursor.History, token.GetString(), [])
                    : new(data.GetProperty("historyId").GetString()!, null, []);
            }
        }
        var historical = cursor == null;
        if (cursor == null)
        {
            // Record the boundary before listing, so mail arriving during import is covered by the next poll.
            cursor = new(await Profile(auth, ct), null, []);
            foreach (var label in new[] { "INBOX", "SENT" })
            {
                var data = await Get(auth, $"messages?labelIds={label}&maxResults={PageSize / 2}", ct)
                    ?? throw new DomainError("Could not read the Gmail folder.", 502);
                if (data.TryGetProperty("messages", out var messages))
                    ids.AddRange(messages.EnumerateArray().Take(PageSize / 2).Select(m => m.GetProperty("id").GetString()!));
            }
        }
        var unique = ids.Distinct().ToArray();
        var page = new List<Letter>();
        foreach (var id in unique.Take(PageSize))
            if (await FetchMessage(auth, id, ct) is { } letter) page.Add(letter with { Historical = historical });
        // One history record can contain multiple additions. Carry excess IDs across committed pages.
        cursor = cursor with { Remaining = unique.Skip(PageSize).ToArray() };
        return new(page.OrderBy(m => m.At).ToArray(), JsonSerializer.Serialize(cursor),
            cursor.Page == null && cursor.Remaining.Length == 0, SentVisible: true);
    }

    public async Task<Letter?> Fetch(string external, CancellationToken ct) =>
        external.StartsWith("gmail/", StringComparison.Ordinal)
            ? await FetchMessage(await Access(ct), external[6..], ct) : null;

    async Task<Letter?> FetchMessage(Credentials auth, string id, CancellationToken ct)
    {
        if (id.Length is 0 or > 200 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        var path = "messages/" + id;
        var meta = await Get(auth, path + "?format=metadata&fields=id,threadId,labelIds,sizeEstimate,internalDate", ct);
        if (meta is not { } data) return null; // Deleted between list and get.
        var labels = Items(data, "labelIds");
        var sent = labels.Contains("SENT");
        if ((!sent && !labels.Contains("INBOX")) || labels.Any(l => l is "DRAFT" or "TRASH" or "SPAM")) return null;
        var external = "gmail/" + id;
        var thread = data.GetProperty("threadId").GetString();
        var at = long.Parse(data.GetProperty("internalDate").GetString()!);
        if (data.GetProperty("sizeEstimate").GetInt64() <= MessageMime.MaxBytes)
        {
            var message = await Get(auth, path + "?format=raw&fields=raw", ct);
            if (message == null) return null;
            try
            {
                var bytes = WebEncoders.Base64UrlDecode(message.Value.GetProperty("raw").GetString()!);
                if (bytes.Length <= MessageMime.MaxBytes)
                {
                    using var stream = new MemoryStream(bytes);
                    using var mime = await MimeMessage.LoadAsync(stream, ct);
                    return MessageMime.Read(mime, store.Address, external, sent) with { NativeThread = thread, At = at };
                }
            }
            catch (FormatException) { /* Unreadable content must never drive a reply. */ }
        }
        return new(external, $"skipped.{id}@dispatch.invalid", "", "", "Open in Gmail",
            "Message exceeds the import limit or is unreadable.", at, sent, Safe: false, NativeThread: thread);
    }

    public async Task<Submission> Submit(Envelope envelope, CancellationToken ct)
    {
        if (!CanSend || envelope.From != store.Address) return new(Outcome.Failed);
        Credentials auth;
        try
        {
            auth = await Access(ct);
            await Profile(auth, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return new(Outcome.Failed); }

        using var message = MessageMime.Compose(envelope);
        using var stream = new MemoryStream();
        var format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        await message.WriteToAsync(format, stream, ct);
        var payload = new Dictionary<string, string> { ["raw"] = WebEncoders.Base64UrlEncode(stream.ToArray()) };
        if (!string.IsNullOrEmpty(envelope.NativeThread)) payload["threadId"] = envelope.NativeThread;
        using var request = new HttpRequestMessage(HttpMethod.Post, Root + "messages/send") { Content = JsonContent.Create(payload) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Access);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if ((int)response.StatusCode is >= 400 and < 500 && response.StatusCode != HttpStatusCode.RequestTimeout)
                return new(Outcome.Failed);
            if (!response.IsSuccessStatusCode) return new(Outcome.Unknown);
            var receipt = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return new(Outcome.Accepted, receipt.GetProperty("id").GetString());
        }
        catch (Exception) { return new(Outcome.Unknown); } // Never retry a potentially accepted POST.
    }
}
