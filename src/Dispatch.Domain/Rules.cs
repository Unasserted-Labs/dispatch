using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dispatch.Domain;

public static class Rules
{
    public static string Text(JsonElement input, string name, int max = 500, string fallback = "")
    {
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Input must be a JSON object.");
        if (!input.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return fallback;
        if (v.ValueKind != JsonValueKind.String) throw new DomainError($"{name} must be text.");
        var text = v.GetString()!.Trim();
        if (text.Length > max) throw new DomainError($"{name} exceeds {max} characters.");
        return text;
    }
    public static string Required(JsonElement input, string name, int max = 500)
    {
        var value = Text(input, name, max); return value.Length > 0 ? value : throw new DomainError($"{name} is required.");
    }
    public static string Header(string text)
    {
        if (text.Any(char.IsControl)) throw new DomainError("Email headers cannot contain control characters.");
        return text;
    }
    public static string Email(string value)
    {
        Header(value);
        if (value.Length > 254 || !MailAddress.TryCreate(value, out var address) || address.Address != value || !value.Contains('@')) throw new DomainError("A single valid email address is required.");
        return value.ToLowerInvariant();
    }
    public static string[] Strings(JsonElement input, string name, int maxItems = 30, int maxLength = 160)
    {
        if (!input.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > maxItems) throw new DomainError($"{name} must be an array of at most {maxItems} items.");
        return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()!.Trim() : throw new DomainError($"{name} must contain strings."))
            .Select(x => x.Length <= maxLength ? x : throw new DomainError($"An item in {name} is too long.")).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static bool Flag(JsonElement input, string name, bool fallback = false)
    {
        if (input.ValueKind != JsonValueKind.Object) throw new DomainError("Input must be a JSON object.");
        if (!input.TryGetProperty(name, out var v)) return fallback;
        return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new DomainError($"{name} must be true or false.");
    }
    public static int Offset(JsonElement input)
    {
        if (!input.TryGetProperty("offset", out var v)) return 0;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var offset) && offset >= 0 ? offset : throw new DomainError("Offset must be a nonnegative integer.");
    }
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static string Id() => Guid.NewGuid().ToString("N");
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static int Number(JsonElement input, string name, int min, int max, int fallback)
    {
        if (!input.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n >= min && n <= max) return n;
        throw new DomainError($"{name} must be between {min} and {max}.");
    }
}
public sealed class DomainError(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}
