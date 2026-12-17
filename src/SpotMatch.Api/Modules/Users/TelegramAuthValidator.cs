using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SpotMatch.Api.Modules.Users;

public sealed record ValidatedTelegramUser(
    long TelegramId,
    string? Username,
    string FirstName,
    string? LastName,
    string? PhotoUrl,
    string? LanguageCode);

public static class TelegramAuthValidator
{
    private static readonly TimeSpan MaxAuthAge = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxFutureSkew = TimeSpan.FromMinutes(5);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static ValidatedTelegramUser? ValidateWebAppInitData(
        string initData,
        string botToken,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(initData) || string.IsNullOrWhiteSpace(botToken))
        {
            return null;
        }

        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string? hashHex = null;

        foreach (var pair in initData.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx <= 0)
            {
                return null;
            }

            var key = Uri.UnescapeDataString(pair[..idx].Replace('+', ' '));
            var value = Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));

            if (key == "hash")
            {
                hashHex = value;
            }
            else
            {
                fields[key] = value;
            }
        }

        if (string.IsNullOrWhiteSpace(hashHex) ||
            !fields.TryGetValue("auth_date", out var authDateRaw) ||
            !IsFreshAuthDate(authDateRaw, now))
        {
            return null;
        }

        var dataCheckString = string.Join('\n', fields.Select(kv => $"{kv.Key}={kv.Value}"));
        var secretKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var computedHash = HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString));

        if (!TryHexEquals(hashHex, computedHash) || !fields.TryGetValue("user", out var userJson))
        {
            return null;
        }

        var parsed = JsonSerializer.Deserialize<TelegramWebAppUserPayload>(userJson, JsonOptions);
        if (parsed is null || parsed.Id <= 0 || string.IsNullOrWhiteSpace(parsed.FirstName))
        {
            return null;
        }

        return new ValidatedTelegramUser(
            parsed.Id,
            parsed.Username,
            parsed.FirstName,
            parsed.LastName,
            parsed.PhotoUrl,
            parsed.LanguageCode);
    }

    public static ValidatedTelegramUser? ValidateWebLogin(
        TelegramWebLoginRequest request,
        string botToken,
        DateTimeOffset now)
    {
        if (request.Id <= 0 ||
            string.IsNullOrWhiteSpace(request.FirstName) ||
            string.IsNullOrWhiteSpace(request.Hash) ||
            string.IsNullOrWhiteSpace(botToken))
        {
            return null;
        }

        if (!IsFreshAuthDate(request.AuthDate, now))
        {
            return null;
        }

        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["auth_date"] = request.AuthDate.ToString(),
            ["first_name"] = request.FirstName,
            ["id"] = request.Id.ToString()
        };

        if (!string.IsNullOrEmpty(request.LastName)) fields["last_name"] = request.LastName;
        if (!string.IsNullOrEmpty(request.PhotoUrl)) fields["photo_url"] = request.PhotoUrl;
        if (!string.IsNullOrEmpty(request.Username)) fields["username"] = request.Username;

        var dataCheckString = string.Join('\n', fields.Select(kv => $"{kv.Key}={kv.Value}"));
        var secretKey = SHA256.HashData(Encoding.UTF8.GetBytes(botToken));
        var computedHash = HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString));

        if (!TryHexEquals(request.Hash, computedHash))
        {
            return null;
        }

        return new ValidatedTelegramUser(
            request.Id,
            request.Username,
            request.FirstName,
            request.LastName,
            request.PhotoUrl,
            null);
    }

    private static bool IsFreshAuthDate(string rawUnixSeconds, DateTimeOffset now) =>
        long.TryParse(rawUnixSeconds, out var unixSeconds) && IsFreshAuthDate(unixSeconds, now);

    private static bool IsFreshAuthDate(long unixSeconds, DateTimeOffset now)
    {
        var authTime = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        return authTime <= now + MaxFutureSkew && now - authTime <= MaxAuthAge;
    }

    private static bool TryHexEquals(string hex, byte[] expected)
    {
        if (hex.Length != expected.Length * 2)
        {
            return false;
        }

        try
        {
            var actual = Convert.FromHexString(hex);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private sealed class TelegramWebAppUserPayload
    {
        [JsonPropertyName("id")]
        public long Id { get; init; }

        [JsonPropertyName("username")]
        public string? Username { get; init; }

        [JsonPropertyName("first_name")]
        public string FirstName { get; init; } = string.Empty;

        [JsonPropertyName("last_name")]
        public string? LastName { get; init; }

        [JsonPropertyName("photo_url")]
        public string? PhotoUrl { get; init; }

        [JsonPropertyName("language_code")]
        public string? LanguageCode { get; init; }
    }
}
